using Rede.Net.Bindings;
using Rede.Net.Runtime.Execution;

namespace Rede.Net.Runtime.Tracing;

/// <summary>
/// Something that happened during a run, reported as it happens. Events nest: whatever comes between a start and its
/// finish happened within it. Two runs of one program with the same bindings give the same events.
/// </summary>
public abstract record TraceEvent;

public sealed record ProgramStarted : TraceEvent;

/// <summary>An operation occurs, for the given reason.</summary>
public sealed record OperationStarted(string Operation, OperationCause Cause, bool IsExternal) : TraceEvent;

/// <summary>
/// It was an operation's turn, but it doesn't occur, for the reason that the kind of event gives. That isn't an error.
/// </summary>
public abstract record OperationSkipped(string Operation) : TraceEvent;

/// <summary>
/// A condition doesn't hold for these values (S-WHEN-1). Conditions after it weren't checked. The comparison is one of
/// <see cref="Bytecode.Comparisons"/>, and if the condition is negated, it does hold.
/// </summary>
public sealed record ConditionFailed(
    string Operation, DataValue Left, string Comparison, DataValue Right, bool Negated, SourceLocation? Location) : OperationSkipped(Operation);

/// <summary>A condition divided by zero, so it doesn't hold, whether or not it is negated (S-WHEN-1).</summary>
public sealed record ConditionDividedByZero(string Operation, SourceLocation? Location) : OperationSkipped(Operation);

/// <summary>One context instance is evaluated, or several together, in the order written.</summary>
public sealed record EvaluationStarted(IReadOnlyList<ContextInstance> Instances) : TraceEvent;

/// <summary>A binding is called to perform the external operation that just started.</summary>
public sealed record BindingCalled(string Binding, BindingCall Call) : TraceEvent;

/// <summary>Every operation the evaluation caused has finished.</summary>
public sealed record EvaluationFinished(IReadOnlyList<ContextInstance> Instances) : TraceEvent;

public sealed record OperationFinished(string Operation, bool IsExternal) : TraceEvent;

public sealed record ProgramFinished : TraceEvent;

/// <summary>The run stopped here. Nothing that had started finishes.</summary>
public sealed record ProgramFailed(string Reason) : TraceEvent;

public enum OperationCause
{
    /// <summary>The application started (S-INIT-1).</summary>
    Initialization,

    /// <summary>The evaluation around it (S-EVAL-1, S-EVAL-2).</summary>
    Evaluation,
}
