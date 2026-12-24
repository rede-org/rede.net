using System.Numerics;
using System.Text.Json.Nodes;
using Rede.Net.Runtime.Bindings;
using Rede.Net.Runtime.Execution;
using Rede.Net.Tests.Support;

namespace Rede.Net.Tests;

/// <summary>What programs do, with a recording binding and no console. Rule ids are Rede.Language's.</summary>
public sealed class ExecutionTests
{
    private readonly TestBinding _binding = new();

    [Fact]
    public void Hello_world_gives_the_expected_trace()
    {
        var (trace, failure) = _binding.Run(Modules.Load());

        Assert.Null(failure);
        Assert.Equal(Modules.HelloWorldTrace(), trace);
        var call = Assert.Single(_binding.Calls);
        Assert.Equal(Modules.WriteConsoleMessage, call.Operation);
        Assert.Equal("Hello World!", call.Arguments.GetObject("message").GetText("itself"));
    }

    [Fact]
    public void Two_runs_give_identical_traces()
    {
        var program = Modules.Load(module =>
        {
            module.AddReaction("app:First", Modules.ConsoleMessage);
            module.AddReaction("app:Second", Modules.ConsoleMessage);
        });

        Assert.Equal(_binding.Run(program).Trace, _binding.Run(program).Trace);
    }

    /// <summary>S-EVAL-1: every operation that qualifies occurs, each once, before the evaluating operation continues.</summary>
    [Fact]
    public void One_evaluation_performs_every_qualifying_operation_once()
    {
        var (trace, _) = _binding.Run(Modules.Load(module => module.AddReaction("app:Also React", Modules.ConsoleMessage)));

        Assert.Single(_binding.Calls);
        Assert.Equal(1, Count(trace, "perform app:Also React"));
        Assert.Equal(1, Count(trace, "evaluate rede.console:Console Message"));
        Assert.True(trace.IndexOf("app:Also React finished", StringComparison.Ordinal) < trace.IndexOf("evaluate finished", StringComparison.Ordinal));
    }

    [Fact]
    public void An_evaluation_that_nothing_qualifies_for_does_nothing()
    {
        var (trace, failure) = _binding.Run(Modules.Load(module =>
        {
            module.AddType(Purpose("app:Unheard"));
            module.ReplaceBody(Modules.Evaluate("?", "app:Unheard"));
        }));

        Assert.Null(failure);
        Assert.Empty(_binding.Calls);
        Assert.Contains("    evaluate app:Unheard { itself: \"?\" }\n    evaluate finished\n", trace, StringComparison.Ordinal);
    }

    /// <summary>Provisional: an operation that needs more than the evaluated context, or a circumstance, isn't selected.</summary>
    [Fact]
    public void Operations_needing_more_than_the_evaluated_context_do_not_occur()
    {
        var (trace, _) = _binding.Run(Modules.Load(module =>
        {
            module.AddOperation($$"""
                { "id": "app:Needs Two", "parameters": [{ "name": "a", "type": "{{Modules.ConsoleMessage}}" }, { "name": "b", "type": "{{Modules.ConsoleMessage}}" }] }
                """);
            module.AddOperation("""{ "id": "app:Needs None" }""");
        }));

        Assert.DoesNotContain("app:Needs", trace, StringComparison.Ordinal);
    }

    /// <summary>S-INIT-1.</summary>
    [Fact]
    public void Every_operation_when_initialized_occurs_once()
    {
        var (trace, _) = _binding.Run(Modules.Load(module =>
            module.AddOperation("""{ "id": "app:Also Start", "qualifications": [{ "kind": "whenInitialized" }] }""")));

        Assert.Equal(1, Count(trace, "perform app:Output Hello World"));
        Assert.Equal(1, Count(trace, "perform app:Also Start"));
    }

    [Fact]
    public void A_program_with_nothing_at_startup_does_nothing()
    {
        var (trace, _) = _binding.Run(Modules.Load(module => module["operations"]![1]!["qualifications"] = new JsonArray()));

        Assert.Equal("start\nend\n", trace);
    }

    /// <summary>S-EVAL-1: evaluations caused by an evaluation finish before the body continues.</summary>
    [Fact]
    public void Evaluations_cascade_and_are_waited_for()
    {
        _binding.Run(Modules.Load(module =>
        {
            module.AddType(Purpose("app:Request"));
            module.AddReaction("app:Answer", "app:Request", ("one", Modules.ConsoleMessage), ("two", Modules.ConsoleMessage));
            module.ReplaceBody(Modules.Evaluate("", "app:Request"), Modules.Evaluate("three", Modules.ConsoleMessage));
        }));

        Assert.Equal(["one", "two", "three"], _binding.Calls.Select(call => call.Arguments.GetObject("message").GetText("itself")));
    }

    /// <summary>S-AS-1 and S-STATE-1.</summary>
    [Fact]
    public void As_gives_other_values_their_defaults_and_new_records()
    {
        _binding.Run(Modules.Load(module =>
        {
            module.AddType("""
                { "id": "app:Inner", "kind": "record", "fields": [
                  { "name": "n", "type": "Int", "default": { "type": "Int", "value": "-123456789012345678901234567890" } }] }
                """);
            module.AddType("""{ "id": "app:Outer", "kind": "record", "fields": [{ "name": "inner", "type": "app:Inner" }] }""");
            var fields = module["types"]![0]!["fields"]!.AsArray();
            fields.Add(JsonNode.Parse("""{ "name": "label", "type": "String", "default": { "type": "String", "value": "stand-in" } }"""));
            fields.Add(JsonNode.Parse("""{ "name": "first", "type": "app:Outer" }"""));
            fields.Add(JsonNode.Parse("""{ "name": "second", "type": "app:Outer" }"""));
            module.ReplaceBody(Modules.Evaluate("a", Modules.ConsoleMessage), Modules.Evaluate("b", Modules.ConsoleMessage));
        }));

        var messages = _binding.Calls.Select(call => call.Arguments.GetObject("message")).ToList();
        Assert.Equal(["a", "b"], messages.Select(message => message.GetText("itself")));
        Assert.All(messages, message => Assert.Equal("stand-in", message.GetText("label")));
        var records = messages.SelectMany(message => new[] { message.GetObject("first"), message.GetObject("second") }).ToList();
        Assert.Equal(4, records.Distinct(ReferenceEqualityComparer.Instance).Count());
        Assert.Equal(4, records.Select(record => record.GetObject("inner")).Distinct(ReferenceEqualityComparer.Instance).Count());
        Assert.All(records, record =>
            Assert.Equal(BigInteger.Parse("-123456789012345678901234567890", null), record.GetObject("inner").GetInteger("n")));
    }

    [Fact]
    public void Traces_show_every_kind_of_value()
    {
        var (trace, _) = _binding.Run(Modules.Load(module =>
        {
            module.AddType("""{ "id": "app:Point", "kind": "record", "fields": [{ "name": "x", "type": "Int", "default": { "type": "Int", "value": "-1" } }] }""");
            module.AddType("""{ "id": "app:Empty", "kind": "record", "fields": [] }""");
            var fields = module["types"]![0]!["fields"]!.AsArray();
            fields.Add(JsonNode.Parse("""{ "name": "at", "type": "app:Point" }"""));
            fields.Add(JsonNode.Parse("""{ "name": "extra", "type": "app:Empty" }"""));
            module.Body()[0]!["value"]!["value"] = "\"é\"\n";
        }));

        Assert.Contains("binding received message = { itself: \"\\\"é\\\"\\n\", at: { x: -1 }, extra: { } }\n", trace, StringComparison.Ordinal);
    }

    /// <summary>S-CAP-1.</summary>
    [Fact]
    public void An_external_operation_without_a_binding_fails_when_it_occurs()
    {
        var program = Modules.Load();

        Assert.Contains(Modules.WriteConsoleMessage, Assert.Single(BindingSet.Create(program, []).Warnings), StringComparison.Ordinal);
        var (trace, failure) = TestBinding.Run(program, []);

        Assert.Equal("No binding performs the external operation 'rede.console:Write Console Message' of capability 'rede.console' 0.1.0.", failure!.Message);
        Assert.Equal("tests/conformance/hello-world/main.rede(5,9)", failure.Location!.ToString());
        Assert.EndsWith($"failed: {failure.Message}\n", trace, StringComparison.Ordinal);
    }

    [Fact]
    public void An_external_operation_without_a_binding_is_no_error_when_it_does_not_occur()
    {
        var program = Modules.Load(module => module.ReplaceBody());

        Assert.Null(TestBinding.Run(program, []).Failure);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_failing_binding_stops_the_run_and_points_at_the_evaluate(bool asynchronously)
    {
        var binding = new TestBinding(async _ =>
        {
            if (asynchronously)
            {
                await Task.Yield();
            }

            throw new InvalidOperationException("The console is on fire.");
        });

        var (trace, failure) = binding.Run(Modules.Load(module => module.AddReaction("app:Never", Modules.ConsoleMessage)));

        Assert.Equal("Binding 'test.console' failed to perform 'rede.console:Write Console Message': The console is on fire.", failure!.Message);
        Assert.Equal("tests/conformance/hello-world/main.rede(5,9)", failure.Location!.ToString());
        Assert.IsType<InvalidOperationException>(failure.InnerException);
        Assert.DoesNotContain("app:Never", trace, StringComparison.Ordinal);
    }

    [Fact]
    public void Failures_without_debug_information_have_no_location()
    {
        var program = Modules.Load(module => module.AsObject().Remove("debug"));

        Assert.Null(TestBinding.Run(program, []).Failure!.Location);
    }

    [Fact]
    public void An_asynchronous_binding_is_waited_for()
    {
        var steps = new List<string>();
        var binding = new TestBinding(async _ =>
        {
            steps.Add("called");
            await Task.Delay(20);
            steps.Add("done");
        });

        binding.Run(Modules.Load(module =>
            module.ReplaceBody(Modules.Evaluate("a", Modules.ConsoleMessage), Modules.Evaluate("b", Modules.ConsoleMessage))));

        Assert.Equal(["called", "done", "called", "done"], steps);
    }

    /// <summary>Provisional: the language doesn't say what evaluations that cause each other without end do.</summary>
    [Theory]
    [InlineData(10)]
    [InlineData(InterpreterOptions.DefaultMaxEvaluationDepth)]
    [InlineData(int.MaxValue)]
    public void Endless_evaluations_fail_and_name_the_chain(int maxDepth)
    {
        var program = Modules.Load(module =>
        {
            module.AddType(Purpose("app:Ping"));
            module.AddType(Purpose("app:Pong"));
            module.AddReaction("app:On Ping", "app:Ping", ("", "app:Pong"));
            module.AddReaction("app:On Pong", "app:Pong", ("", "app:Ping"));
            module.ReplaceBody(Modules.Evaluate("", "app:Ping"));
        });

        var (_, failure) = _binding.Run(program, maxDepth);

        Assert.Contains("'app:On Ping' evaluates 'app:Pong' → 'app:On Pong' evaluates 'app:Ping'", failure!.Message, StringComparison.Ordinal);
        if (maxDepth < int.MaxValue)
        {
            Assert.Contains($"nested {maxDepth + 1} deep", failure.Message, StringComparison.Ordinal);
        }
    }

    private static string Purpose(string id) =>
        $$"""{ "id": "{{id}}", "kind": "context", "fields": [{ "name": "itself", "type": "String", "isPrimary": true, "default": { "type": "String", "value": "" } }] }""";

    private static int Count(string text, string part) => text.Split(part).Length - 1;
}
