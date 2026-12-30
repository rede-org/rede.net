using System.Runtime.CompilerServices;
using Rede.Net.Bindings;
using Rede.Net.Runtime.Bindings;
using Rede.Net.Runtime.Bytecode;
using Rede.Net.Runtime.Tracing;

namespace Rede.Net.Runtime.Execution;

public sealed record InterpreterOptions
{
    public const int DefaultMaxEvaluationDepth = 1000;

    /// <summary>
    /// How deep evaluations may nest before the run fails. The language lets each runtime choose its limit (S-TERM-1).
    /// </summary>
    public int MaxEvaluationDepth { get; init; } = DefaultMaxEvaluationDepth;

    /// <summary>Receives each <see cref="TraceEvent"/> as it happens.</summary>
    public Action<TraceEvent>? Trace { get; init; }
}

/// <summary>
/// Runs a program as Rede.Language's Execution Semantics say. Where they leave a question open, it does what
/// "Provisional behaviour" in .dev/Features/FeatureMap.html describes. Everything happens one step at a time, on the
/// calling thread.
/// </summary>
public sealed class Interpreter
{
    private readonly RedeProgram _program;
    private readonly BindingSet _bindings;
    private readonly InterpreterOptions _options;
    private readonly InstanceFactory _instances;

    /// <summary>
    /// For each group of contexts, as <see cref="GroupKey"/> names it, the operations that evaluating them performs, in
    /// module order.
    /// </summary>
    private readonly ILookup<string, BytecodeOperation> _qualifying;

    /// <summary>The evaluations in progress, outermost first.</summary>
    private readonly List<ActiveEvaluation> _evaluations = [];

    public Interpreter(RedeProgram program, BindingSet bindings, InterpreterOptions? options = null)
    {
        _program = program;
        _bindings = bindings;
        _options = options ?? new();
        _instances = new(program.Types);
        // An operation qualifies when it requires exactly the evaluated contexts, whatever their order, and it has no
        // qualifications (S-EVAL-1, S-EVAL-2). The only qualification so far, 'when initialized', holds only at startup.
        _qualifying = program.Module.Operations
            .Where(operation => operation is { Parameters.Count: > 0, Qualifications.Count: 0 })
            .ToLookup(operation => GroupKey(operation.Parameters.Select(parameter => parameter.Type)), StringComparer.Ordinal);
    }

    /// <summary>Starts the application and returns once everything that causes has finished.</summary>
    /// <exception cref="RedeRuntimeException">The run had to stop.</exception>
    public void Run()
    {
        _evaluations.Clear();
        Trace(new ProgramStarted());
        try
        {
            foreach (var operation in _program.Module.Operations.Where(operation => operation.IsWhenInitialized))
            {
                Perform(operation, OperationCause.Initialization, []);
            }
        }
        catch (RedeRuntimeException exception)
        {
            Trace(new ProgramFailed(exception.Message));
            throw;
        }

        Trace(new ProgramFinished());
    }

    /// <summary>Has an operation occur. Its inputs are the instances for its parameters, in the parameters' order.</summary>
    private void Perform(BytecodeOperation operation, OperationCause cause, IReadOnlyList<ContextInstance> inputs)
    {
        Trace(new OperationStarted(operation.Id, cause, operation.IsExternal));
        if (operation.IsExternal)
        {
            CallBinding(operation, inputs);
        }
        else
        {
            RunBody(operation, inputs);
        }

        Trace(new OperationFinished(operation.Id, operation.IsExternal));
    }

    private void RunBody(BytecodeOperation operation, IReadOnlyList<ContextInstance> inputs)
    {
        // Holds DataValues and ContextInstances. Validation has checked that each instruction finds what it needs.
        var stack = new Stack<object>();
        for (var index = 0; index < operation.Body.Count; index++)
        {
            switch (operation.Body[index])
            {
                case PushInstruction push:
                    stack.Push(InstanceFactory.CreateConstant(push.Value));
                    break;
                case InputInstruction input:
                    // The instance itself, never a copy (S-INPUT-1).
                    stack.Push(inputs[operation.Parameters.TakeWhile(parameter => parameter.Name != input.Name).Count()]);
                    break;
                case ReadInstruction read:
                    stack.Push(DataOf(stack.Pop())[read.Name]);
                    break;
                case AsInstruction @as:
                    stack.Push(_instances.CreateWithPrimary(@as.Context, (DataValue)stack.Pop()));
                    break;
                case EvaluateInstruction:
                    Evaluate([(ContextInstance)stack.Pop()], operation, index);
                    break;
                case EvaluateTogetherInstruction together:
                    // The last instance written is on top.
                    var instances = new ContextInstance[together.Count];
                    for (var position = instances.Length - 1; position >= 0; position--)
                    {
                        instances[position] = (ContextInstance)stack.Pop();
                    }

                    Evaluate(instances, operation, index);
                    break;
                case var unknown:
                    throw new InvalidOperationException($"Unknown instruction {unknown.GetType()}.");
            }
        }
    }

    /// <summary>The data of a context or record, as they are now (S-DATA-1).</summary>
    private static DataObject DataOf(object instance) => instance is ContextInstance context ? context.Value : (DataObject)instance;

    /// <summary>
    /// Performs every operation the instances qualify together, each once, and returns when all have finished (S-EVAL-1,
    /// S-EVAL-2). They occur in the module's order, which is the same on every run (S-ORD-1).
    /// </summary>
    private void Evaluate(IReadOnlyList<ContextInstance> instances, BytecodeOperation evaluating, int instruction)
    {
        _evaluations.Add(new(instances, evaluating.Id, _program.LocationOf(evaluating.Id, instruction)));
        if (_evaluations.Count > _options.MaxEvaluationDepth || !RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            // A very high limit isn't reached: the thread's stack runs out first.
            throw new RedeRuntimeException(
                $"The limit of {_evaluations.Count - 1} nested evaluations was reached. They may be causing each other without end: {DescribeEvaluations()}.",
                _evaluations[^1].Location);
        }

        Trace(new EvaluationStarted(instances));
        foreach (var operation in _qualifying[GroupKey(instances.Select(instance => instance.Context))])
        {
            Perform(operation, OperationCause.Evaluation, Inputs(operation, instances));
        }

        Trace(new EvaluationFinished(instances));
        _evaluations.RemoveAt(_evaluations.Count - 1);
    }

    /// <summary>The contexts' symbol ids in a fixed order, so that the same types and as many of each give the same key.</summary>
    private static string GroupKey(IEnumerable<string> contexts) => string.Join('\n', contexts.Order(StringComparer.Ordinal));

    /// <summary>Gives each parameter the first instance of its type that no earlier parameter was given (S-EVAL-2).</summary>
    private static List<ContextInstance> Inputs(BytecodeOperation operation, IReadOnlyList<ContextInstance> instances)
    {
        var unused = instances.ToList();
        var inputs = new List<ContextInstance>();
        foreach (var parameter in operation.Parameters)
        {
            var index = unused.FindIndex(instance => instance.Context == parameter.Type);
            inputs.Add(unused[index]);
            unused.RemoveAt(index);
        }

        return inputs;
    }

    /// <summary>Has the operation's binding perform it with the inputs' data, and waits (S-CAP-1).</summary>
    private void CallBinding(BytecodeOperation operation, IReadOnlyList<ContextInstance> inputs)
    {
        var location = _evaluations.Count > 0 ? _evaluations[^1].Location : _program.LocationOf(operation.Id);
        if (!_bindings.TryGet(operation.Id, out var binding, out var bindingId))
        {
            throw new RedeRuntimeException(
                $"No binding performs the external operation '{operation.Id}' of capability {BindingSet.Describe(operation, _program)}.", location);
        }

        var call = new BindingCall(
            operation.Id,
            new([.. operation.Parameters.Zip(inputs, (parameter, input) => KeyValuePair.Create<string, DataValue>(parameter.Name, input.Value))]));
        Trace(new BindingCalled(bindingId, call));
        try
        {
            binding.PerformAsync(call).GetAwaiter().GetResult();
        }
        catch (Exception exception)
        {
            throw new RedeRuntimeException(
                $"Binding '{bindingId}' failed to perform '{operation.Id}' of capability {BindingSet.Describe(operation, _program)}: {exception.Message}",
                location,
                exception);
        }
    }

    /// <summary>The evaluations in progress, or the innermost few of a long chain.</summary>
    private string DescribeEvaluations()
    {
        const int Shown = 6;
        var skipped = Math.Max(0, _evaluations.Count - Shown);
        return (skipped > 0 ? "… → " : "")
            + string.Join(" → ", _evaluations.Skip(skipped).Select(evaluation => $"'{evaluation.Operation}' evaluates {Describe(evaluation.Instances)}"));

        static string Describe(IReadOnlyList<ContextInstance> instances)
        {
            var contexts = string.Join(", ", instances.Select(instance => $"'{instance.Context}'"));
            return instances.Count == 1 ? contexts : $"<{contexts}>";
        }
    }

    private void Trace(TraceEvent traceEvent) => _options.Trace?.Invoke(traceEvent);

    private sealed record ActiveEvaluation(IReadOnlyList<ContextInstance> Instances, string Operation, SourceLocation? Location);
}
