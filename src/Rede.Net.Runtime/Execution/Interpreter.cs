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
    /// For each group of contexts, as <see cref="GroupKey"/> names it, the operations that evaluating them performs if
    /// their conditions hold, in module order.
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
        // An operation can only qualify when it requires exactly the evaluated contexts, whatever their order (S-EVAL-1,
        // S-EVAL-2). 'when initialized' holds only at startup. Conditions are checked at the operation's turn.
        _qualifying = program.Module.Operations
            .Where(operation => operation is { Parameters.Count: > 0, IsWhenInitialized: false })
            .ToLookup(operation => GroupKey(operation.Parameters.Select(parameter => parameter.Type)), StringComparer.Ordinal);
    }

    /// <summary>
    /// Starts the application, with contexts if any were given for this program, and returns once everything that causes
    /// has finished.
    /// </summary>
    /// <exception cref="RedeRuntimeException">The run had to stop.</exception>
    public void Run(StartingContexts? contexts = null)
    {
        _evaluations.Clear();
        Trace(new ProgramStarted());
        try
        {
            var given = new Dictionary<string, ContextInstance>(StringComparer.Ordinal);
            foreach (var context in (contexts ?? StartingContexts.None).Contexts)
            {
                given.Add(context.Context, new(context.Context, context.Data));
                Trace(new ContextGiven(context));
            }

            foreach (var operation in _program.Module.Operations.Where(operation => operation.IsWhenInitialized))
            {
                Start(operation, given);
            }
        }
        catch (RedeRuntimeException exception)
        {
            Trace(new ProgramFailed(exception.Message));
            throw;
        }

        Trace(new ProgramFinished());
    }

    /// <summary>
    /// Has an operation occur at startup if every context it requires was given (S-INIT-1, S-INIT-2). Operations that
    /// require the same context get the same instance.
    /// </summary>
    private void Start(BytecodeOperation operation, Dictionary<string, ContextInstance> given)
    {
        var required = operation.Parameters.Select(parameter => parameter.Type).ToList();
        var missing = required.Where(context => !given.ContainsKey(context)).ToList();
        if (missing.Count > 0)
        {
            Trace(new ContextsNotGiven(operation.Id, missing));
            return;
        }

        Perform(operation, OperationCause.Initialization, [.. required.Select(context => given[context])]);
    }

    /// <summary>
    /// Has an operation occur if its conditions hold now that it is its turn (S-WHEN-1). Its inputs are the instances for
    /// its parameters, in the parameters' order.
    /// </summary>
    private void Perform(BytecodeOperation operation, OperationCause cause, IReadOnlyList<ContextInstance> inputs)
    {
        if (CheckConditions(operation, inputs) is { } skipped)
        {
            Trace(skipped);
            return;
        }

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

    /// <summary>Returns why an operation doesn't occur, or null if every condition holds. The first that doesn't settles it.</summary>
    private OperationSkipped? CheckConditions(BytecodeOperation operation, IReadOnlyList<ContextInstance> inputs)
    {
        var position = 0;
        foreach (var condition in operation.Qualifications.OfType<ConditionQualification>())
        {
            var values = new Occurrence(operation, inputs);
            try
            {
                foreach (var instruction in condition.Values)
                {
                    Work(instruction, values);
                }
            }
            catch (DivideByZeroException)
            {
                return new ConditionDividedByZero(operation.Id, _program.LocationOfCondition(operation.Id, position));
            }

            var (right, left) = ((DataValue)values.Stack.Pop(), (DataValue)values.Stack.Pop());
            if (Compare(condition.Comparison, left, right) == condition.Negated)
            {
                return new ConditionFailed(
                    operation.Id, left, condition.Comparison, right, condition.Negated, _program.LocationOfCondition(operation.Id, position));
            }

            position++;
        }

        return null;
    }

    private static bool Compare(string comparison, DataValue left, DataValue right)
    {
        if (left is TextValue text)
        {
            // Validation allows only 'equal' for text. The stored characters have to be the same.
            return string.Equals(text.Value, ((TextValue)right).Value, StringComparison.Ordinal);
        }

        var (a, b) = (((NumberValue)left).Value, ((NumberValue)right).Value);
        return comparison switch
        {
            Comparisons.Equal => a == b,
            Comparisons.Less => a < b,
            Comparisons.Greater => a > b,
            Comparisons.LessOrEqual => a <= b,
            Comparisons.GreaterOrEqual => a >= b,
            _ => throw new InvalidOperationException($"Unknown comparison '{comparison}'."),
        };
    }

    /// <summary>
    /// Evaluations nest through this method, so its stack frame has to stay small: whatever else instructions need is in
    /// methods that have returned by then.
    /// </summary>
    private void RunBody(BytecodeOperation operation, IReadOnlyList<ContextInstance> inputs)
    {
        var occurrence = new Occurrence(operation, inputs);
        for (var index = 0; index < operation.Body.Count; index++)
        {
            if (TakeEvaluated(operation.Body[index], occurrence.Stack) is { } instances)
            {
                Evaluate(instances, operation, index);
            }
            else
            {
                RunInstruction(operation.Body[index], index, occurrence);
            }
        }
    }

    /// <summary>What an instruction evaluates, taken from the stack, or null if it isn't one that evaluates.</summary>
    private static ContextInstance[]? TakeEvaluated(BytecodeInstruction instruction, Stack<object> stack)
    {
        var count = instruction switch
        {
            EvaluateInstruction => 1,
            EvaluateTogetherInstruction together => together.Count,
            _ => 0,
        };
        if (count == 0)
        {
            return null;
        }

        // The last instance written is on top.
        var instances = new ContextInstance[count];
        for (var position = count - 1; position >= 0; position--)
        {
            instances[position] = (ContextInstance)stack.Pop();
        }

        return instances;
    }

    /// <summary>Runs an instruction of a body that only works with values. Dividing by zero there stops the program (S-ERR-1).</summary>
    private void RunInstruction(BytecodeInstruction instruction, int index, Occurrence occurrence)
    {
        try
        {
            Work(instruction, occurrence);
        }
        catch (DivideByZeroException exception)
        {
            var operation = occurrence.Operation.Id;
            throw new RedeRuntimeException($"Operation '{operation}' divided by zero.", _program.LocationOf(operation, index), exception);
        }
    }

    /// <summary>Works out what an instruction of a body or a condition says, on the occurrence's stack.</summary>
    /// <exception cref="DivideByZeroException">What that means depends on where the instruction is.</exception>
    private void Work(BytecodeInstruction instruction, Occurrence occurrence)
    {
        var stack = occurrence.Stack;
        switch (instruction)
        {
            case PushInstruction push:
                stack.Push(InstanceFactory.CreateConstant(push.Value));
                break;
            case InputInstruction input:
                // The instance itself, never a copy (S-INPUT-1).
                stack.Push(occurrence.Input(input.Name));
                break;
            case NamedInstruction named:
                stack.Push(occurrence.Names[named.Name]);
                break;
            case NameInstruction name:
                // A context keeps being that instance. Everything else is as good as copied, since values never change (S-DATA-3).
                occurrence.Names.Add(name.Name, stack.Pop());
                break;
            case NewInstruction { Type: var type, Data: var data }:
                // The value for the last field is on top.
                var given = new Dictionary<string, DataValue>(StringComparer.Ordinal);
                foreach (var field in data.Reverse())
                {
                    given.Add(field, (DataValue)stack.Pop());
                }

                stack.Push(_instances.Create(type, given));
                break;
            case ReadInstruction read:
                stack.Push(DataOf(stack.Pop())[read.Name]);
                break;
            case OperatorInstruction { Operator: var name, Type: var type }:
                var right = (DataValue)stack.Pop();
                stack.Push(WithPrimary(type, stack.Pop(), left => Calculate(name, left, right)));
                break;
            case NegativeInstruction { Type: var type }:
                stack.Push(WithPrimary(type, stack.Pop(), value => new NumberValue(Arithmetic.Negative(((NumberValue)value).Value))));
                break;
            case ConvertInstruction:
                stack.Push(new TextValue(((NumberValue)stack.Pop()).Value.ToString()));
                break;
            case TextInstruction { Count: var count }:
                // The last part is on top.
                var parts = new string[count];
                for (var position = count - 1; position >= 0; position--)
                {
                    parts[position] = ((TextValue)stack.Pop()).Value;
                }

                stack.Push(new TextValue(string.Concat(parts)));
                break;
            case AsInstruction @as:
                stack.Push(_instances.CreateWithPrimary(@as.Context, (DataValue)stack.Pop()));
                break;
            case ChangeInstruction { Places: var places }:
                Change(places, occurrence);
                break;
            default:
                throw new InvalidOperationException($"Unknown instruction {instruction.GetType()}.");
        }
    }

    /// <summary>
    /// Sets the places from the first to the last (S-DATA-2). Every value has been worked out before, and each place is
    /// found in the data that the one before it left.
    /// </summary>
    private void Change(IReadOnlyList<BytecodePlace> places, Occurrence occurrence)
    {
        // The value for the last place is on top.
        var values = new DataValue[places.Count];
        for (var position = places.Count - 1; position >= 0; position--)
        {
            values[position] = (DataValue)occurrence.Stack.Pop();
        }

        foreach (var (place, value) in places.Zip(values))
        {
            if (occurrence.Names.TryGetValue(place.Name, out var named) && named is DataValue current)
            {
                // Only this name gets the new value. Whatever else has the current one keeps it.
                occurrence.Names[place.Name] = InstanceFactory.Replace(current, place.Path, value);
            }
            else
            {
                var context = (ContextInstance?)named ?? occurrence.Input(place.Name);
                context.Data = (DataObject)InstanceFactory.Replace(context.Data, place.Path, value);
            }

            Trace(new DataChanged(place.Name, place.Path, value));
        }
    }

    /// <summary>
    /// Replaces a value by what is calculated from it. For a context or record that is its primary value, and the result
    /// is a new instance (S-NUM-3).
    /// </summary>
    private object WithPrimary(string type, object value, Func<DataValue, DataValue> calculate)
    {
        if (BuiltInTypes.IsBuiltIn(type))
        {
            return calculate((DataValue)value);
        }

        var data = DataOf(value);
        return _instances.CreateWithOtherPrimary(type, data, calculate(_instances.PrimaryOf(type, data)));
    }

    private static DataValue Calculate(string name, DataValue left, DataValue right)
    {
        if (name == Operators.Join)
        {
            return new TextValue(((TextValue)left).Value + ((TextValue)right).Value);
        }

        var (a, b) = (((NumberValue)left).Value, ((NumberValue)right).Value);
        return new NumberValue(name switch
        {
            Operators.Add => Arithmetic.Add(a, b),
            Operators.Subtract => Arithmetic.Subtract(a, b),
            Operators.Multiply => Arithmetic.Multiply(a, b),
            Operators.Divide => Arithmetic.Divide(a, b),
            Operators.Remainder => Arithmetic.Remainder(a, b),
            _ => throw new InvalidOperationException($"Unknown operator '{name}'."),
        });
    }

    /// <summary>The data of a context or record, as they are now (S-DATA-1).</summary>
    private static DataObject DataOf(object instance) => instance is ContextInstance context ? context.Data : (DataObject)instance;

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

        Trace(new EvaluationStarted(DataNow(instances)));
        foreach (var operation in _qualifying[GroupKey(instances.Select(instance => instance.Context))])
        {
            Perform(operation, OperationCause.Evaluation, Inputs(operation, instances));
        }

        Trace(new EvaluationFinished(DataNow(instances)));
        _evaluations.RemoveAt(_evaluations.Count - 1);
    }

    /// <summary>The contexts with the data they have now, for a trace event, which must not show later changes.</summary>
    private static List<ContextData> DataNow(IReadOnlyList<ContextInstance> instances) =>
        [.. instances.Select(instance => new ContextData(instance.Context, instance.Data))];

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
            new([.. operation.Parameters.Zip(inputs, (parameter, input) => KeyValuePair.Create<string, DataValue>(parameter.Name, input.Data))]));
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

    /// <summary>One occurrence of an operation, with the instances for its parameters, in the parameters' order.</summary>
    private sealed class Occurrence(BytecodeOperation operation, IReadOnlyList<ContextInstance> inputs)
    {
        public BytecodeOperation Operation { get; } = operation;

        /// <summary>Holds DataValues and ContextInstances. Validation has checked that each instruction finds what it needs.</summary>
        public Stack<object> Stack { get; } = new();

        /// <summary>What the body has named so far (S-NEW-1). Each occurrence has names of its own.</summary>
        public Dictionary<string, object> Names { get; } = new(StringComparer.Ordinal);

        public ContextInstance Input(string name) => inputs[Operation.Parameters.TakeWhile(parameter => parameter.Name != name).Count()];
    }

    private sealed record ActiveEvaluation(IReadOnlyList<ContextInstance> Instances, string Operation, SourceLocation? Location);
}
