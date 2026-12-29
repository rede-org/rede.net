using System.Numerics;
using System.Text.Json.Nodes;
using Rede.Net.Bindings;
using Rede.Net.Runtime;
using Rede.Net.Runtime.Bindings;
using Rede.Net.Runtime.Execution;
using Rede.Net.Runtime.Tracing;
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
            module.AddReaction("$app:First", Modules.ConsoleMessage);
            module.AddReaction("$app:Second", Modules.ConsoleMessage);
        });

        Assert.Equal(_binding.Run(program).Trace, _binding.Run(program).Trace);
    }

    /// <summary>S-EVAL-1: every operation that qualifies occurs, each once, before the evaluating operation continues.</summary>
    [Fact]
    public void One_evaluation_performs_every_qualifying_operation_once()
    {
        var (trace, _) = _binding.Run(Modules.Load(module => module.AddReaction("$app:Also React", Modules.ConsoleMessage)));

        Assert.Single(_binding.Calls);
        Assert.Equal(1, Count(trace, "perform $app:Also React"));
        Assert.Equal(1, Count(trace, "evaluate rede.console:Console Message"));
        Assert.True(trace.IndexOf("$app:Also React finished", StringComparison.Ordinal) < trace.IndexOf("evaluate finished", StringComparison.Ordinal));
    }

    /// <summary>S-ORD-1: the compiler chooses the order, and the runtime keeps to it.</summary>
    [Fact]
    public void Operations_with_the_same_cause_occur_in_the_modules_order()
    {
        var (trace, _) = _binding.Run(Modules.Load(module =>
        {
            foreach (var name in (ReadOnlySpan<string>)["C", "A", "B"])
            {
                module.AddReaction($"$app:{name}", Modules.ConsoleMessage);
                module.AddOperation($$"""{ "id": "$app:Start {{name}}", "qualifications": [{ "kind": "whenInitialized" }] }""");
            }
        }));

        string[] expected = ["$app:C", "$app:A", "$app:B", "$app:Start C", "$app:Start A", "$app:Start B"];
        var positions = expected.Select(id => trace.IndexOf($"perform {id}", StringComparison.Ordinal)).ToList();
        Assert.DoesNotContain(-1, positions);
        Assert.Equal(positions.Order(), positions);
    }

    [Fact]
    public void An_evaluation_that_nothing_qualifies_for_does_nothing()
    {
        var (trace, failure) = _binding.Run(Modules.Load(module =>
        {
            module.AddType(Purpose("$app:Unheard"));
            module.ReplaceBody(Modules.Evaluate("?", "$app:Unheard"));
        }));

        Assert.Null(failure);
        Assert.Empty(_binding.Calls);
        Assert.Contains("    evaluate $app:Unheard { itself: \"?\" }\n    evaluate finished\n", trace, StringComparison.Ordinal);
    }

    /// <summary>S-EVAL-1: an operation that requires more or fewer contexts than the evaluated one doesn't qualify.</summary>
    [Fact]
    public void Operations_needing_more_than_the_evaluated_context_do_not_occur()
    {
        var (trace, _) = _binding.Run(Modules.Load(module =>
        {
            module.AddOperation($$"""
                { "id": "$app:Needs Two", "parameters": [{ "name": "a", "type": "{{Modules.ConsoleMessage}}" }, { "name": "b", "type": "{{Modules.ConsoleMessage}}" }] }
                """);
            module.AddOperation("""{ "id": "$app:Needs None" }""");
        }));

        Assert.DoesNotContain("$app:Needs", trace, StringComparison.Ordinal);
    }

    /// <summary>S-EVAL-2, with Rede.Language's conformance case as Rede.Compiler compiled it.</summary>
    [Fact]
    public void Several_contexts_give_the_expected_trace()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "Fixtures", "several-contexts");

        var (trace, failure) = _binding.Run(RedeProgram.Load(File.ReadAllBytes(Path.Combine(folder, "several-contexts.redebc"))));

        Assert.Null(failure);
        Assert.Equal(File.ReadAllText(Path.Combine(folder, "trace.txt")), trace);
        Assert.Equal(["Greeted a visitor.", "Done."], _binding.Calls.Select(call => call.Arguments.GetObject("message").GetText("itself")));
    }

    /// <summary>S-EVAL-2: the same types and as many of each, whatever the order.</summary>
    [Fact]
    public void Contexts_evaluated_together_qualify_only_operations_that_require_exactly_them()
    {
        var (trace, _) = _binding.Run(Modules.Load(module =>
        {
            module.AddType(Purpose("$app:A"));
            module.AddType(Purpose("$app:B"));
            foreach (var types in (ReadOnlySpan<string>)["A", "B", "AA", "AB", "BA", "ABB", "AAB", "BAA", "ABA", "AAAB"])
            {
                var parameters = types.Select((type, index) => $$"""{ "name": "p{{index}}", "type": "$app:{{type}}" }""");
                module.AddOperation($$"""{ "id": "$app:On {{types}}", "parameters": [{{string.Join(", ", parameters)}}] }""");
            }

            module.ReplaceBody(Modules.EvaluateTogether(("1", "$app:A"), ("2", "$app:B"), ("3", "$app:A")));
        }));

        var performed = trace.Split('\n').Where(line => line.Contains("perform $app:On", StringComparison.Ordinal)).Select(line => line.Trim());
        Assert.Equal(["perform $app:On AAB", "perform $app:On BAA", "perform $app:On ABA"], performed);
    }

    /// <summary>S-EVAL-2: contexts of one type go to that type's parameters in the order written. A binding gets them all.</summary>
    [Fact]
    public void Contexts_evaluated_together_go_to_the_parameters_of_their_types()
    {
        _binding.Run(Modules.Load(module =>
        {
            module.AddType(Purpose("$app:Other"));
            module["operations"]![1]!["parameters"] = JsonNode.Parse($$"""
                [{ "name": "other", "type": "$app:Other" }, { "name": "first", "type": "{{Modules.ConsoleMessage}}" }, { "name": "second", "type": "{{Modules.ConsoleMessage}}" }]
                """);
            module.ReplaceBody(Modules.EvaluateTogether(("1", Modules.ConsoleMessage), ("2", "$app:Other"), ("3", Modules.ConsoleMessage)));
        }));

        var arguments = Assert.Single(_binding.Calls).Arguments;
        Assert.Equal(["other", "first", "second"], arguments.Fields.Select(argument => argument.Key));
        Assert.Equal(["2", "1", "3"], arguments.Fields.Select(argument => ((DataObject)argument.Value).GetText("itself")));
    }

    /// <summary>A group is one evaluation: it counts once toward the limit, and errors name all of it.</summary>
    [Fact]
    public void Endless_evaluations_of_several_contexts_name_them_all()
    {
        var (_, failure) = _binding.Run(
            Modules.Load(module =>
            {
                module.AddType(Purpose("$app:A"));
                module.AddType(Purpose("$app:B"));
                var together = Modules.EvaluateTogether(("", "$app:A"), ("", "$app:B"));
                module.AddOperation($$"""
                    { "id": "$app:Again", "parameters": [{ "name": "b", "type": "$app:B" }, { "name": "a", "type": "$app:A" }], "body": [{{together}}] }
                    """);
                module.ReplaceBody(together);
            }),
            maxDepth: 3);

        Assert.Equal(
            "The limit of 3 nested evaluations was reached. They may be causing each other without end: "
            + "'$app:Output Hello World' evaluates <'$app:A', '$app:B'>"
            + string.Concat(Enumerable.Repeat(" → '$app:Again' evaluates <'$app:A', '$app:B'>", 3)) + ".",
            failure!.Message);
    }

    /// <summary>S-INPUT-1, with Rede.Language's conformance case as Rede.Compiler compiled it.</summary>
    [Fact]
    public void Input_contexts_give_the_expected_trace()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "Fixtures", "input-contexts");

        var (trace, failure) = _binding.Run(RedeProgram.Load(File.ReadAllBytes(Path.Combine(folder, "input-contexts.redebc"))));

        Assert.Null(failure);
        Assert.Equal(File.ReadAllText(Path.Combine(folder, "trace.txt")), trace);
        Assert.Equal(["Hello World, from Rede!", "Success!"], _binding.Calls.Select(call => call.Arguments.GetObject("message").GetText("itself")));
    }

    /// <summary>S-INPUT-1 with S-EVAL-2: inputs evaluated together go to parameters in the order written.</summary>
    [Fact]
    public void Inputs_evaluated_together_go_to_parameters_in_the_order_written()
    {
        _binding.Run(PairProgram("b", "a"));

        Assert.Equal(["2", "1"], Assert.Single(_binding.Calls).Arguments.Fields.Select(argument => ((DataObject)argument.Value).GetText("itself")));
    }

    /// <summary>S-INPUT-1: the instance that was evaluated, never a copy, however often it is used.</summary>
    [Fact]
    public void An_input_is_the_same_instance_every_time()
    {
        var program = Modules.Load(module =>
        {
            module.AddType(Purpose("$app:Request"));
            module.AddOperation($$"""
                { "id": "$app:Twice", "parameters": [{ "name": "a", "type": "{{Modules.ConsoleMessage}}" }, { "name": "r", "type": "$app:Request" }],
                  "body": [{ "op": "input", "name": "a" }, { "op": "evaluate" }, { "op": "input", "name": "a" }, { "op": "evaluate" }] }
                """);
            module.ReplaceBody(Modules.EvaluateTogether(("hi", Modules.ConsoleMessage), ("", "$app:Request")));
        });
        var evaluations = new List<IReadOnlyList<ContextInstance>>();

        new Interpreter(program, BindingSet.Create(program, [_binding.Package()]), new()
        {
            Trace = traceEvent =>
            {
                if (traceEvent is EvaluationStarted started)
                {
                    evaluations.Add(started.Instances);
                }
            },
        }).Run();

        Assert.Equal([2, 1, 1], evaluations.Select(instances => instances.Count));
        Assert.Same(evaluations[0][0], evaluations[1][0]);
        Assert.Same(evaluations[0][0], evaluations[2][0]);
        Assert.Equal(["hi", "hi"], _binding.Calls.Select(call => call.Arguments.GetObject("message").GetText("itself")));
    }

    /// <summary>S-INPUT-1: in <c>evaluate &lt;a, a&gt;</c>, the one instance counts as two contexts.</summary>
    [Fact]
    public void One_input_evaluated_with_itself_fills_two_parameters()
    {
        _binding.Run(PairProgram("a", "a"));

        var arguments = Assert.Single(_binding.Calls).Arguments;
        Assert.Equal("1", arguments.GetObject("first").GetText("itself"));
        Assert.Same(arguments.GetObject("first"), arguments.GetObject("second"));
    }

    /// <summary>S-INPUT-1 and S-TERM-1: an operation that evaluates its only input causes itself.</summary>
    [Fact]
    public void An_operation_that_evaluates_its_only_input_stops_at_the_limit()
    {
        var (_, failure) = _binding.Run(
            Modules.Load(module => module.AddOperation($$"""
                { "id": "$app:Repeat", "parameters": [{ "name": "a", "type": "{{Modules.ConsoleMessage}}" }],
                  "body": [{ "op": "input", "name": "a" }, { "op": "evaluate" }] }
                """)),
            maxDepth: 5);

        Assert.Contains("The limit of 5 nested evaluations was reached.", failure!.Message, StringComparison.Ordinal);
        Assert.Contains("'$app:Repeat' evaluates 'rede.console:Console Message'", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>S-INIT-1: once, even when the qualification is repeated.</summary>
    [Fact]
    public void Every_operation_when_initialized_occurs_once()
    {
        var (trace, _) = _binding.Run(Modules.Load(module =>
            module.AddOperation("""{ "id": "$app:Also Start", "qualifications": [{ "kind": "whenInitialized" }, { "kind": "whenInitialized" }] }""")));

        Assert.Equal(1, Count(trace, "perform $app:Output Hello World"));
        Assert.Equal(1, Count(trace, "perform $app:Also Start"));
    }

    [Fact]
    public void A_program_with_nothing_at_startup_does_nothing()
    {
        var (trace, _) = _binding.Run(Modules.Load(module => module["operations"]![0]!["qualifications"] = new JsonArray()));

        Assert.Equal("start\nend\n", trace);
    }

    /// <summary>S-EVAL-1: evaluations caused by an evaluation finish before the body continues.</summary>
    [Fact]
    public void Evaluations_cascade_and_are_waited_for()
    {
        _binding.Run(Modules.Load(module =>
        {
            module.AddType(Purpose("$app:Request"));
            module.AddReaction("$app:Answer", "$app:Request", ("one", Modules.ConsoleMessage), ("two", Modules.ConsoleMessage));
            module.ReplaceBody(Modules.Evaluate("", "$app:Request"), Modules.Evaluate("three", Modules.ConsoleMessage));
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
                { "id": "$app:Inner", "kind": "record", "fields": [
                  { "name": "n", "type": "Num", "default": { "type": "Num", "value": "-123456789012345678901234567890" } }] }
                """);
            module.AddType("""{ "id": "$app:Outer", "kind": "record", "fields": [{ "name": "inner", "type": "$app:Inner" }] }""");
            var fields = module["types"]![0]!["fields"]!.AsArray();
            fields.Add(JsonNode.Parse("""{ "name": "label", "type": "String", "default": { "type": "String", "value": "stand-in" } }"""));
            fields.Add(JsonNode.Parse("""{ "name": "first", "type": "$app:Outer" }"""));
            fields.Add(JsonNode.Parse("""{ "name": "second", "type": "$app:Outer" }"""));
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

    /// <summary>S-NUM-1 and S-AS-1, with Rede.Language's conformance case as Rede.Compiler compiled it.</summary>
    [Fact]
    public void Num_values_give_the_expected_trace()
    {
        var (trace, failure) = _binding.Run(Modules.Example("num-values"));

        Assert.Null(failure);
        Assert.Equal(Modules.ExampleTrace("num-values"), trace);
    }

    /// <summary>S-AS-1: <c>7 as Points as Total</c>. The record becomes the context's primary value.</summary>
    [Fact]
    public void As_makes_a_record_too()
    {
        var (trace, failure) = _binding.Run(Modules.Load(module =>
        {
            module.AddType("""
                { "id": "$app:Points", "kind": "record", "fields": [
                  { "name": "itself", "type": "Num", "isPrimary": true, "default": { "type": "Num", "value": "0" } },
                  { "name": "unit", "type": "String", "default": { "type": "String", "value": "pt" } }] }
                """);
            module.AddType("""{ "id": "$app:Total", "kind": "context", "fields": [{ "name": "itself", "type": "$app:Points", "isPrimary": true }] }""");
            module.ReplaceBody(
                """{ "op": "push", "value": { "type": "Num", "value": "7" } }""",
                """{ "op": "as", "context": "$app:Points" }, { "op": "as", "context": "$app:Total" }, { "op": "evaluate" }""");
        }));

        Assert.Null(failure);
        Assert.Contains("evaluate $app:Total { itself: { itself: 7, unit: \"pt\" } }\n", trace, StringComparison.Ordinal);
    }

    /// <summary>S-STATE-1 has no limit on nesting, so neither loading, creating nor tracing may overflow the stack.</summary>
    [Fact]
    public void Records_can_be_nested_very_deeply()
    {
        const int Depth = 20_000;
        var program = Modules.Load(module =>
        {
            for (var level = 0; level < Depth; level++)
            {
                var fields = level == Depth - 1 ? "" : $$"""{ "name": "inner", "type": "$app:Level {{level + 1}}" }""";
                module.AddType($$"""{ "id": "$app:Level {{level}}", "kind": "record", "fields": [{{fields}}] }""");
            }

            module["types"]![0]!["fields"]!.AsArray().Add(JsonNode.Parse("""{ "name": "levels", "type": "$app:Level 0" }"""));
        });

        var (trace, failure) = _binding.Run(program);

        Assert.Null(failure);
        // The message is shown when it is evaluated, and again when the binding receives it.
        Assert.Equal(2 * (Depth - 1), Count(trace, "inner: "));
    }

    [Fact]
    public void Traces_show_every_kind_of_value()
    {
        var (trace, _) = _binding.Run(Modules.Load(module =>
        {
            module.AddType("""{ "id": "$app:Point", "kind": "record", "fields": [{ "name": "x", "type": "Num", "default": { "type": "Num", "value": "-0.5" } }] }""");
            module.AddType("""{ "id": "$app:Empty", "kind": "record", "fields": [] }""");
            var fields = module["types"]![0]!["fields"]!.AsArray();
            fields.Add(JsonNode.Parse("""{ "name": "at", "type": "$app:Point" }"""));
            fields.Add(JsonNode.Parse("""{ "name": "extra", "type": "$app:Empty" }"""));
            module.Body()[0]!["value"]!["value"] = "\"é\"\n";
        }));

        Assert.Contains("binding received message = { itself: \"\\\"é\\\"\\n\", at: { x: -0.5 }, extra: { } }\n", trace, StringComparison.Ordinal);
    }

    /// <summary>S-CAP-1 and S-ERR-1.</summary>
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

        var (trace, failure) = binding.Run(Modules.Load(module => module.AddReaction("$app:Never", Modules.ConsoleMessage)));

        Assert.Equal("Binding 'test.console' failed to perform 'rede.console:Write Console Message' of capability 'rede.console' 0.1.0: The console is on fire.", failure!.Message);
        Assert.Equal("tests/conformance/hello-world/main.rede(5,9)", failure.Location!.ToString());
        Assert.IsType<InvalidOperationException>(failure.InnerException);
        Assert.DoesNotContain("$app:Never", trace, StringComparison.Ordinal);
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

    /// <summary>S-TERM-1.</summary>
    [Theory]
    [InlineData(10)]
    [InlineData(InterpreterOptions.DefaultMaxEvaluationDepth)]
    [InlineData(int.MaxValue)]
    public void Endless_evaluations_fail_and_name_the_chain(int maxDepth)
    {
        var program = Modules.Load(module =>
        {
            module.AddType(Purpose("$app:Ping"));
            module.AddType(Purpose("$app:Pong"));
            module.AddReaction("$app:On Ping", "$app:Ping", ("", "$app:Pong"));
            module.AddReaction("$app:On Pong", "$app:Pong", ("", "$app:Ping"));
            module.ReplaceBody(Modules.Evaluate("", "$app:Ping"));
        });

        var (_, failure) = _binding.Run(program, maxDepth);

        Assert.Contains("'$app:On Ping' evaluates '$app:Pong' → '$app:On Pong' evaluates '$app:Ping'", failure!.Message, StringComparison.Ordinal);
        if (maxDepth < int.MaxValue)
        {
            Assert.Contains($"The limit of {maxDepth} nested evaluations was reached.", failure.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// An operation is given messages "1" and "2" as inputs a and b, with a Request, and evaluates two of its inputs
    /// together. The external operation takes two messages.
    /// </summary>
    private static RedeProgram PairProgram(string first, string second) => Modules.Load(module =>
    {
        module.AddType(Purpose("$app:Request"));
        module["operations"]![1]!["parameters"] = JsonNode.Parse($$"""
            [{ "name": "first", "type": "{{Modules.ConsoleMessage}}" }, { "name": "second", "type": "{{Modules.ConsoleMessage}}" }]
            """);
        module.AddOperation($$"""
            { "id": "$app:Pass On",
              "parameters": [{ "name": "a", "type": "{{Modules.ConsoleMessage}}" }, { "name": "b", "type": "{{Modules.ConsoleMessage}}" }, { "name": "r", "type": "$app:Request" }],
              "body": [{ "op": "input", "name": "{{first}}" }, { "op": "input", "name": "{{second}}" }, { "op": "evaluateTogether", "count": 2 }] }
            """);
        module.ReplaceBody(Modules.EvaluateTogether(("1", Modules.ConsoleMessage), ("2", Modules.ConsoleMessage), ("", "$app:Request")));
    });

    private static string Purpose(string id) =>
        $$"""{ "id": "{{id}}", "kind": "context", "fields": [{ "name": "itself", "type": "String", "isPrimary": true, "default": { "type": "String", "value": "" } }] }""";

    private static int Count(string text, string part) => text.Split(part).Length - 1;
}
