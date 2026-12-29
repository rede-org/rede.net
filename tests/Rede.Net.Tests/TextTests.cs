using System.Text.Json.Nodes;
using Rede.Net.Tests.Support;
using static Rede.Net.Tests.Support.Modules;

namespace Rede.Net.Tests;

/// <summary>Text made from values.</summary>
public sealed class TextTests
{
    private readonly TestBinding _binding = new();

    /// <summary>S-TO-1, with Rede.Language's conformance case. The added operation evaluates 1.50 as Score.</summary>
    [Fact]
    public void Converting_gives_the_expected_trace()
    {
        var (trace, failure) = _binding.Run(Example("converting", module =>
            module.AddStart(PushNum("1.5"), As("$app:Score"), Evaluate())));

        Assert.Null(failure);
        Assert.Equal(ExampleTrace("converting"), trace);
        Assert.Equal(["1.5", "3", "-2.5"], Messages());
    }

    /// <summary>S-TEXT-1: digits, a sign if negative, and a point only if needed. NumberTests has more of these.</summary>
    [Theory]
    [InlineData("0")]
    [InlineData("-7")]
    [InlineData("0.5")]
    [InlineData("1000000000000000000000000000000000000000000000000000000000000")]
    [InlineData("-0.000000000000000000000000000000000000000000000000000000000001")]
    public void A_number_becomes_the_text_it_is_written_as(string number)
    {
        _binding.Run(Load(module => module.ReplaceBody(PushNum(number), Convert(), As(ConsoleMessage), Evaluate())));

        Assert.Equal([number], Messages());
    }

    /// <summary>S-TEXT-1, with Rede.Language's conformance case. The added operation evaluates what it needs.</summary>
    [Fact]
    public void Text_with_values_gives_the_expected_trace()
    {
        var (trace, failure) = _binding.Run(Example("text-with-values", module =>
        {
            module.MakePrimary("$app:Visitor", "first name");
            module.SetDefault("$app:Visitor", "visits", "1.5");
            module.AddStart(
                Push("Ada"), As("$app:Visitor"), Evaluate(),
                PushNum("7"), As("$app:Score"), Evaluate(),
                Push("hi"), As(ConsoleMessage), PushNum("7"), As("$app:Score"), Evaluate(2));
        }));

        Assert.Null(failure);
        Assert.Equal(ExampleTrace("text-with-values"), trace);
        Assert.Equal(["Hello Ada, visit 2.5!", "7", "Score: 7 of 100", "hi, 7", "Log: hi"], Messages());
    }

    [Fact]
    public void Parts_keep_their_order()
    {
        _binding.Run(Load(module => module.ReplaceBody(
            Push("a"), Push(""), Push("b"), Text(3), Text(1), Push("c"), Text(2), As(ConsoleMessage), Evaluate())));

        Assert.Equal(["abc"], Messages());
    }

    /// <summary>S-NUM-3: joining to a context gives a new one with its other data.</summary>
    [Fact]
    public void Joining_to_a_context_does_not_change_it()
    {
        _binding.Run(Load(module =>
        {
            module["types"]![0]!["fields"]!.AsArray().Add(JsonNode.Parse("""{ "name": "label", "type": "String", "default": { "type": "String", "value": "note" } }"""));
            module.AddType("""{ "id": "$app:Go", "kind": "context", "fields": [{ "name": "itself", "type": "String", "isPrimary": true, "default": { "type": "String", "value": "" } }] }""");
            module.AddOperation($$"""
                { "id": "$app:Shout", "parameters": [{ "name": "message", "type": "{{ConsoleMessage}}" }, { "name": "go", "type": "$app:Go" }],
                  "body": [{{Input("message")}}, {{Push("!")}}, {{Operator("join", ConsoleMessage)}}, {{Evaluate()}}, {{Input("message")}}, {{Evaluate()}}] }
                """);
            module.ReplaceBody(Push("hi"), As(ConsoleMessage), Push(""), As("$app:Go"), Evaluate(2));
        }));

        Assert.Equal(["hi!", "hi"], Messages());
        Assert.All(_binding.Calls, call => Assert.Equal("note", call.Arguments.GetObject("message").GetText("label")));
    }

    private IEnumerable<string> Messages() => _binding.Calls.Select(call => call.Arguments.GetObject("message").GetText("itself"));
}
