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
