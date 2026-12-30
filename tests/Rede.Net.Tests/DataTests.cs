using System.Text.Json.Nodes;
using Rede.Net.Bindings;
using Rede.Net.Runtime;
using Rede.Net.Runtime.Bindings;
using Rede.Net.Runtime.Execution;
using Rede.Net.Runtime.Tracing;
using Rede.Net.Tests.Support;
using static Rede.Net.Tests.Support.Modules;

namespace Rede.Net.Tests;

/// <summary>What operations do with the data of contexts and records.</summary>
public sealed class DataTests
{
    private readonly TestBinding _binding = new();

    /// <summary>
    /// S-DATA-1, with Rede.Language's conformance case. It has no operation at startup, so this adds one that evaluates
    /// Segment [start[3 as Point]], Visitor ["Ada"] and 7 as Score.
    /// </summary>
    [Fact]
    public void Reading_data_gives_the_expected_trace()
    {
        var (trace, failure) = _binding.Run(Example("reading-data", module =>
        {
            module.MakePrimary("$app:Point", "x");
            module.SetDefault("$app:Point", "y", "-4.5");
            module.MakePrimary("$app:Segment", "start");
            module.MakePrimary("$app:Visitor", "first name");
            module.AddStart(
                PushNum("3"), As("$app:Point"), As("$app:Segment"), Evaluate(),
                Push("Ada"), As("$app:Visitor"), Evaluate(),
                PushNum("7"), As("$app:Score"), Evaluate());
        }));

        Assert.Null(failure);
        Assert.Equal(ExampleTrace("reading-data"), trace);
        Assert.Equal(["Ada"], Messages());
    }

    [Fact]
    public void A_value_can_be_read_from_records_nested_very_deeply()
    {
        const int Depth = 20_000;
        var program = Load(module =>
        {
            AddDeepHolder(module, Depth);
            module.ReplaceBody([PushNum("0"), As("$app:Holder"), .. Enumerable.Repeat(Read("inner"), Depth + 1), As(ConsoleMessage), Evaluate()]);
        });

        Assert.Null(_binding.Run(program).Failure);
        Assert.Equal(["deep"], Messages());
    }

    /// <summary>
    /// S-DATA-2, with Rede.Language's conformance case. The added operation evaluates Order [price[3], quantity[5]],
    /// &lt;Offset [x[10], y[-1]], Position [x[1], y[2]]&gt;, 9 as Score, 10 as Score and Segment [start[Point [x[3], y[4]]]].
    /// </summary>
    [Fact]
    public void Changing_data_gives_the_expected_trace()
    {
        var (trace, failure) = _binding.Run(Example("changing-data", module =>
        {
            module.MakePrimary("$app:Order", "price");
            module.SetDefault("$app:Order", "quantity", "5");
            module.MakePrimary("$app:Offset", "x");
            module.SetDefault("$app:Offset", "y", "-1");
            module.MakePrimary("$app:Position", "x");
            module.SetDefault("$app:Position", "y", "2");
            module.MakePrimary("$app:Segment", "start");
            module.MakePrimary("$app:Point", "x");
            module.SetDefault("$app:Point", "y", "4");
            module.AddStart(
                PushNum("3"), As("$app:Order"), Evaluate(),
                PushNum("10"), As("$app:Offset"), PushNum("1"), As("$app:Position"), Evaluate(2),
                PushNum("9"), As("$app:Score"), Evaluate(),
                PushNum("10"), As("$app:Score"), Evaluate(),
                PushNum("3"), As("$app:Point"), As("$app:Segment"), Evaluate());
        }));

        Assert.Null(failure);
        Assert.Equal(ExampleTrace("changing-data"), trace);
        Assert.Equal(["15"], Messages());
    }

    /// <summary>S-INPUT-1 and S-DATA-2: everyone who is given a context has the same one.</summary>
    [Fact]
    public void A_change_is_seen_by_whoever_evaluated_the_context_and_by_later_operations()
    {
        // Both respond to the message, after it has been written.
        _binding.Run(Load(module =>
        {
            module.AddOperation($$"""
                { "id": "$app:Mark", "parameters": [{ "name": "m", "type": "{{ConsoleMessage}}" }],
                  "body": [{{Input("m")}}, {{Read("itself")}}, {{Push("!")}}, {{Operator("join", "String")}}, {{Change("m itself")}}] }
                """);
            module.AddOperation($$"""
                { "id": "$app:Mark Again", "parameters": [{ "name": "n", "type": "{{ConsoleMessage}}" }],
                  "body": [{{Input("n")}}, {{Read("itself")}}, {{Push("?")}}, {{Operator("join", "String")}}, {{Change("n itself")}}] }
                """);
            module.AddType(Go);
            module.AddOperation($$"""
                { "id": "$app:Twice", "parameters": [{ "name": "it", "type": "{{ConsoleMessage}}" }, { "name": "go", "type": "$app:Go" }],
                  "body": [{{Input("it")}}, {{Evaluate()}}, {{Input("it")}}, {{Evaluate()}}] }
                """);
            module.ReplaceBody(Push("hi"), As(ConsoleMessage), PushNum("0"), As("$app:Go"), Evaluate(2));
        }));

        Assert.Equal(["hi", "hi!?"], Messages());
    }

    [Fact]
    public void In_one_context_given_twice_a_change_through_one_name_shows_through_the_other()
    {
        _binding.Run(Load(module =>
        {
            module.AddType(Go);
            module.AddOperation($$"""
                { "id": "$app:Pair", "parameters": [{ "name": "a", "type": "{{ConsoleMessage}}" }, { "name": "b", "type": "{{ConsoleMessage}}" }],
                  "body": [{{Push("changed")}}, {{Change("a itself")}}, {{Input("b")}}, {{Evaluate()}}] }
                """);
            module.AddOperation($$"""
                { "id": "$app:Both", "parameters": [{ "name": "a", "type": "{{ConsoleMessage}}" }, { "name": "go", "type": "$app:Go" }],
                  "body": [{{Input("a")}}, {{Input("a")}}, {{Evaluate(2)}}] }
                """);
            module.ReplaceBody(Push("hi"), As(ConsoleMessage), PushNum("0"), As("$app:Go"), Evaluate(2));
        }));

        Assert.Equal(["changed"], Messages());
    }

    /// <summary>S-DATA-3. The pair starts as left (1, 2), right (1, 2) and its number 5.</summary>
    [Fact]
    public void A_record_that_was_read_or_copied_keeps_its_values()
    {
        // Reads left, changes left(x), and only then sets right to what was read. Changing right(y) leaves left alone.
        Assert.Equal(
            ["left 9 2, right 1 7, itself 5"],
            ShowPairs(
                Input("pair"), Read("left"), PushNum("9"), Change("pair left x"), Change("pair right"),
                PushNum("7"), Change("pair right y"),
                Input("pair"), Evaluate()));

        // left is right, then left(x) is 9.
        Assert.Equal(
            ["left 9 2, right 1 2, itself 5"],
            ShowPairs(Input("pair"), Read("right"), Change("pair left"), PushNum("9"), Change("pair left x"), Input("pair"), Evaluate()));
    }

    /// <summary>S-DATA-2: every value is worked out first, and then the places are set in order.</summary>
    [Fact]
    public void Several_places_are_set_in_order_after_every_value_is_known()
    {
        // pair(left, right) is {pair(right), pair(left)}
        Assert.Equal(
            ["left 1 2, right 9 2, itself 5"],
            ShowPairs(
                PushNum("9"), Change("pair left x"),
                Input("pair"), Read("right"), Input("pair"), Read("left"), Change("pair left", "pair right"),
                Input("pair"), Evaluate()));

        // pair(left, left(y), itself) is {8 as Point, 6, 0}
        Assert.Equal(
            ["left 8 6, right 1 2, itself 0"],
            ShowPairs(
                PushNum("8"), As("$app:Point"), PushNum("6"), PushNum("0"), Change("pair left", "pair left y", "pair itself"),
                Input("pair"), Evaluate()));
    }

    /// <summary>What a binding or a tool was given stays as it was.</summary>
    [Fact]
    public void Kept_arguments_and_events_do_not_change()
    {
        var program = PairProgram(
            Input("pair"), Evaluate(), PushNum("9"), Change("pair left x"), Input("pair"), Evaluate());
        var events = new List<TraceEvent>();

        new Interpreter(program, BindingSet.Create(program, [_binding.Package()]), new() { Trace = events.Add }).Run();

        string[] expected = ["left 1 2, right 1 2, itself 5", "left 9 2, right 1 2, itself 5"];
        Assert.Equal(expected, _binding.Calls.Select(call => Show(call.Arguments.GetObject("pair"))));
        Assert.Equal(
            expected,
            events.OfType<EvaluationStarted>().Where(started => started.Contexts.Count == 1).Select(started => Show(started.Contexts[0].Data)));
        // The outer evaluation started before the change and finished after it.
        Assert.Equal(expected[0], Show(events.OfType<EvaluationStarted>().First().Contexts[0].Data));
        Assert.Equal(expected[1], Show(events.OfType<EvaluationFinished>().Last().Contexts[0].Data));
    }

    [Fact]
    public void A_value_can_be_changed_in_records_nested_very_deeply()
    {
        const int Depth = 20_000;
        var path = string.Concat(Enumerable.Repeat(" inner", Depth + 1));
        var program = Load(module =>
        {
            AddDeepHolder(module, Depth);
            module.AddOperation($$"""
                { "id": "$app:Change", "parameters": [{ "name": "holder", "type": "$app:Holder" }],
                  "body": [{{Push("changed")}}, {{Change("holder" + path)}},
                    {{Input("holder")}}, {{string.Join(", ", Enumerable.Repeat(Read("inner"), Depth + 1))}}, {{As(ConsoleMessage)}}, {{Evaluate()}}] }
                """);
            module.ReplaceBody(PushNum("0"), As("$app:Holder"), Evaluate());
        });

        Assert.Null(_binding.Run(program).Failure);
        Assert.Equal(["changed"], Messages());
    }

    private const string Go = """
        { "id": "$app:Go", "kind": "context", "fields": [{ "name": "itself", "type": "Num", "isPrimary": true, "default": { "type": "Num", "value": "0" } }] }
        """;

    /// <summary>What the external operation is given when the body, which has a pair, evaluates it.</summary>
    private static IEnumerable<string> ShowPairs(params string[] body)
    {
        var binding = new TestBinding();
        Assert.Null(binding.Run(PairProgram(body)).Failure);
        return binding.Calls.Select(call => Show(call.Arguments.GetObject("pair")));
    }

    private static string Show(DataObject pair)
    {
        return $"left {Point("left")}, right {Point("right")}, itself {pair.GetNumber("itself")}";

        string Point(string name) => $"{pair.GetObject(name).GetNumber("x")} {pair.GetObject(name).GetNumber("y")}";
    }

    private static RedeProgram PairProgram(params string[] body) => Load(module =>
    {
        module.AddType(Go);
        module.AddType("""
            { "id": "$app:Point", "kind": "record", "fields": [
              { "name": "x", "type": "Num", "isPrimary": true, "default": { "type": "Num", "value": "1" } }, { "name": "y", "type": "Num", "default": { "type": "Num", "value": "2" } }] }
            """);
        module.AddType("""
            { "id": "$app:Pair", "kind": "context", "fields": [
              { "name": "left", "type": "$app:Point" }, { "name": "right", "type": "$app:Point" },
              { "name": "itself", "type": "Num", "isPrimary": true, "default": { "type": "Num", "value": "0" } }] }
            """);
        module["operations"]![1]!["parameters"] = JsonNode.Parse("""[{ "name": "pair", "type": "$app:Pair" }]""");
        module.AddOperation($$"""
            { "id": "$app:Edit", "parameters": [{ "name": "pair", "type": "$app:Pair" }, { "name": "go", "type": "$app:Go" }], "body": [{{string.Join(", ", body)}}] }
            """);
        module.ReplaceBody(PushNum("5"), As("$app:Pair"), PushNum("0"), As("$app:Go"), Evaluate(2));
    });

    /// <summary>Adds a context that has records nested as deep as said, with a text in the innermost.</summary>
    private static void AddDeepHolder(JsonNode module, int depth)
    {
        for (var level = 0; level < depth; level++)
        {
            var field = level == depth - 1
                ? """{ "name": "inner", "type": "String", "default": { "type": "String", "value": "deep" } }"""
                : $$"""{ "name": "inner", "type": "$app:Level {{level + 1}}" }""";
            module.AddType($$"""{ "id": "$app:Level {{level}}", "kind": "record", "fields": [{{field}}] }""");
        }

        module.AddType("""
            { "id": "$app:Holder", "kind": "context", "fields": [
              { "name": "itself", "type": "Num", "isPrimary": true, "default": { "type": "Num", "value": "0" } }, { "name": "inner", "type": "$app:Level 0" }] }
            """);
    }

    private IEnumerable<string> Messages() => _binding.Calls.Select(call => call.Arguments.GetObject("message").GetText("itself"));
}
