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
            for (var level = 0; level < Depth; level++)
            {
                var field = level == Depth - 1
                    ? """{ "name": "inner", "type": "String", "default": { "type": "String", "value": "deep" } }"""
                    : $$"""{ "name": "inner", "type": "$app:Level {{level + 1}}" }""";
                module.AddType($$"""{ "id": "$app:Level {{level}}", "kind": "record", "fields": [{{field}}] }""");
            }

            module.AddType("""
                { "id": "$app:Holder", "kind": "context", "fields": [
                  { "name": "itself", "type": "Num", "isPrimary": true, "default": { "type": "Num", "value": "0" } }, { "name": "inner", "type": "$app:Level 0" }] }
                """);
            module.ReplaceBody([PushNum("0"), As("$app:Holder"), .. Enumerable.Repeat(Read("inner"), Depth + 1), As(ConsoleMessage), Evaluate()]);
        });

        Assert.Null(_binding.Run(program).Failure);
        Assert.Equal(["deep"], Messages());
    }

    private IEnumerable<string> Messages() => _binding.Calls.Select(call => call.Arguments.GetObject("message").GetText("itself"));
}
