using System.Text;
using Rede.Net.Bindings;
using Rede.Net.Runtime;
using Rede.Net.Runtime.Bindings;
using Rede.Net.Runtime.Execution;
using Rede.Net.Runtime.Tracing;

namespace Rede.Net.Tests.Support;

/// <summary>A console binding that records its calls, or does what a test gives it to do.</summary>
internal sealed class TestBinding(Func<BindingCall, Task>? perform = null) : ICapabilityBinding
{
    public static BindingManifest Manifest { get; } = new()
    {
        SchemaVersion = 1,
        Id = "test.console",
        Version = "1.0.0",
        ContractVersion = 0,
        Runtime = new() { Id = "rede.net", Versions = "*" },
        Capability = new() { Id = "rede.console", Versions = "0.1.*" },
        Operations = [Modules.WriteConsoleMessage],
        Hosting = "in-process",
        Entry = "unused.dll",
    };

    public List<BindingCall> Calls { get; } = [];

    public Task PerformAsync(BindingCall request)
    {
        Calls.Add(request);
        return perform?.Invoke(request) ?? Task.CompletedTask;
    }

    public BindingPackage Package(Func<BindingManifest, BindingManifest>? edit = null) => new(edit?.Invoke(Manifest) ?? Manifest, () => this);

    /// <summary>Runs a program with this binding and returns its trace, also when the run fails.</summary>
    public (string Trace, RedeRuntimeException? Failure) Run(RedeProgram program, int maxDepth = InterpreterOptions.DefaultMaxEvaluationDepth) =>
        Run(program, [Package()], maxDepth);

    /// <summary>The same, started with contexts as JSON.</summary>
    public (string Trace, RedeRuntimeException? Failure) Run(RedeProgram program, string contexts) =>
        Run(program, [Package()], contexts: StartingContexts.Read(Encoding.UTF8.GetBytes(contexts), program));

    public static (string Trace, RedeRuntimeException? Failure) Run(
        RedeProgram program, IReadOnlyList<BindingPackage> packages, int maxDepth = InterpreterOptions.DefaultMaxEvaluationDepth, StartingContexts? contexts = null)
    {
        using var trace = new StringWriter();
        var interpreter = new Interpreter(
            program,
            BindingSet.Create(program, packages),
            new() { Trace = new TraceWriter(trace).Write, MaxEvaluationDepth = maxDepth });
        RedeRuntimeException? failure = null;
        try
        {
            interpreter.Run(contexts);
        }
        catch (RedeRuntimeException exception)
        {
            failure = exception;
        }

        return (trace.ToString(), failure);
    }
}
