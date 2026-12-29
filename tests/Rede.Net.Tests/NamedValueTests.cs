using System.Text.Json.Nodes;
using Rede.Net.Tests.Support;
using static Rede.Net.Tests.Support.Modules;

namespace Rede.Net.Tests;

/// <summary>S-NEW-1: new instances with their data given, and names that last as long as an operation.</summary>
public sealed class NamedValueTests
{
    private readonly TestBinding _binding = new();

    /// <summary>With Rede.Language's conformance cases as Rede.Compiler compiled them.</summary>
    [Theory]
    [InlineData("order-total", "3 items cost 15.")]
    [InlineData("named-values", "Hello, 1 and 0", "The total is 15.")]
    public void Named_values_give_the_expected_trace(string example, params string[] messages)
    {
        var (trace, failure) = _binding.Run(Example(example));

        Assert.Null(failure);
        Assert.Equal(ExampleTrace(example), trace);
        Assert.Equal(messages, Messages());
    }

    /// <summary>
    /// Count Down names its number before it causes itself with one less, and writes the name afterwards. If the names were
    /// shared, every line would show the last one.
    /// </summary>
    [Fact]
    public void An_operation_that_causes_itself_has_names_of_its_own_each_time()
    {
        _binding.Run(Load(module =>
        {
            module.AddType(Count);
            module.AddOperation($$"""
                { "id": "$app:Count Down", "parameters": [{ "name": "count", "type": "$app:Count" }],
                  "qualifications": [{{Condition("greater", false, Input("count"), Read("itself"), PushNum("0"))}}],
                  "body": [{{Input("count")}}, {{Read("itself")}}, {{Name("mine")}},
                    {{Named("mine")}}, {{PushNum("1")}}, {{Operator("subtract", "Num")}}, {{New("$app:Count", "itself")}}, {{Evaluate()}},
                    {{Named("mine")}}, {{Convert()}}, {{As(ConsoleMessage)}}, {{Evaluate()}}] }
                """);
            module.ReplaceBody(PushNum("3"), As("$app:Count"), Evaluate());
        }));

        Assert.Equal(["1", "2", "3"], Messages());
    }

    /// <summary>S-DATA-3. The box has a point at x 1. It is read and named, and then both are changed.</summary>
    [Fact]
    public void A_named_record_is_a_copy()
    {
        _binding.Run(Load(module =>
        {
            AddBox(module);
            module.ReplaceBody(
            [
                New("$app:Box"), Name("box"),
                Named("box"), Read("point"), Name("point"),
                PushNum("2"), Change("point x"),
                .. Say(Named("box"), Read("point"), Read("x")),
                PushNum("3"), Change("box point x"),
                .. Say(Named("point"), Read("x")),
                // Given to the box, it is copied again.
                Named("point"), Change("box point"),
                PushNum("4"), Change("point x"),
                .. Say(Named("box"), Read("point"), Read("x")),
                // Replaced as a whole, it still isn't the box's.
                PushNum("5"), New("$app:Point", "x"), Change("point"),
                .. Say(Named("box"), Read("point"), Read("x")),
                .. Say(Named("point"), Read("x")),
            ]);
        }));

        Assert.Equal(["1", "2", "2", "2", "5"], Messages());
    }

    [Fact]
    public void Two_names_of_one_context_are_the_same_context()
    {
        _binding.Run(Load(module =>
        {
            AddBox(module);
            module.ReplaceBody(
            [
                New("$app:Box"), Name("box"), Named("box"), Name("same"),
                PushNum("2"), Change("box point x"),
                .. Say(Named("same"), Read("point"), Read("x")),
                PushNum("3"), Change("same point x"),
                .. Say(Named("box"), Read("point"), Read("x")),
                // Another new one has the defaults.
                .. Say(New("$app:Box"), Read("point"), Read("x")),
            ]);
        }));

        Assert.Equal(["2", "3", "1"], Messages());
    }

    [Fact]
    public void Data_can_be_given_in_any_order()
    {
        var (trace, _) = _binding.Run(Load(module =>
        {
            AddBox(module);
            module.ReplaceBody(PushNum("7"), Push("b"), PushNum("9"), New("$app:Point", "x"), New("$app:Box", "size", "label", "point"), Evaluate());
        }));

        Assert.Contains("evaluate $app:Box { point: { x: 9 }, label: \"b\", size: 7 }\n", trace, StringComparison.Ordinal);
    }

    private const string Count = """
        { "id": "$app:Count", "kind": "context", "fields": [{ "name": "itself", "type": "Num", "isPrimary": true, "default": { "type": "Num", "value": "0" } }] }
        """;

    private static void AddBox(JsonNode module)
    {
        module.AddType("""{ "id": "$app:Point", "kind": "record", "fields": [{ "name": "x", "type": "Num", "default": { "type": "Num", "value": "1" } }] }""");
        module.AddType("""
            { "id": "$app:Box", "kind": "context", "fields": [
              { "name": "point", "type": "$app:Point" }, { "name": "label", "type": "String", "default": { "type": "String", "value": "" } },
              { "name": "size", "type": "Num", "default": { "type": "Num", "value": "0" } }] }
            """);
    }

    /// <summary>Writes the number that the instructions push.</summary>
    private static string[] Say(params string[] number) => [.. number, Convert(), As(ConsoleMessage), Evaluate()];

    private IEnumerable<string> Messages() => _binding.Calls.Select(call => call.Arguments.GetObject("message").GetText("itself"));
}
