using System.Text.Json.Nodes;
using Rede.Net.Runtime.Bindings;
using Rede.Net.Runtime.Execution;
using Rede.Net.Runtime.Tracing;
using Rede.Net.Tests.Support;
using static Rede.Net.Tests.Support.Modules;

namespace Rede.Net.Tests;

/// <summary>S-WHEN-1: for which values an operation occurs.</summary>
public sealed class ConditionTests
{
    private readonly TestBinding _binding = new();

    /// <summary>With Rede.Language's conformance case as Rede.Compiler compiled it.</summary>
    [Fact]
    public void Conditions_give_the_expected_trace()
    {
        var (trace, failure) = _binding.Run(Example("conditions"));

        Assert.Null(failure);
        Assert.Equal(ExampleTrace("conditions"), trace);
    }

    [Theory]
    [InlineData("equal", false, true, false)]
    [InlineData("less", true, false, false)]
    [InlineData("greater", false, false, true)]
    [InlineData("lessOrEqual", true, true, false)]
    [InlineData("greaterOrEqual", false, true, true)]
    public void Numbers_are_compared_by_value(string comparison, bool whenLess, bool whenEqual, bool whenGreater)
    {
        foreach (var (left, right, holds) in new[]
        {
            ("-10", "9.5", whenLess), ("9.5", "10", whenLess), ("10", "10", whenEqual), ("-0.5", "-0.5", whenEqual), ("10", "9.5", whenGreater),
            ("100000000000000000000000000000000000000000.1", "100000000000000000000000000000000000000000", whenGreater),
        })
        {
            Assert.Equal(holds, Occurs(Condition(comparison, false, PushNum(left), PushNum(right))));
            Assert.Equal(!holds, Occurs(Condition(comparison, true, PushNum(left), PushNum(right))));
        }
    }

    /// <summary>é can be one character, or an e and an accent. Those are different characters, so the texts aren't equal.</summary>
    [Theory]
    [InlineData("yes", "yes", true)]
    [InlineData("yes", "Yes", false)]
    [InlineData("yes", "yes ", false)]
    [InlineData("\u00e9", "\u00e9", true)]
    [InlineData("\u00e9", "e\u0301", false)]
    [InlineData("a\u200bb", "ab", false)]
    public void Text_is_equal_only_if_every_character_is(string left, string right, bool holds)
    {
        Assert.Equal(holds, Occurs(Condition("equal", false, Push(left), Push(right))));
        Assert.Equal(!holds, Occurs(Condition("equal", true, Push(left), Push(right))));
    }

    [Fact]
    public void Every_condition_has_to_hold()
    {
        var (yes, no) = (Condition("less", false, PushNum("1"), PushNum("2")), Condition("less", false, PushNum("2"), PushNum("1")));

        Assert.True(Occurs(yes, yes));
        Assert.False(Occurs(yes, no));
        Assert.False(Occurs(no, yes));
    }

    /// <summary>That isn't an error, and the program goes on.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Dividing_by_zero_in_a_condition_prevents_the_operation(bool negated)
    {
        var (trace, failure) = _binding.Run(Load(module =>
        {
            Qualify(module, 0, Condition("equal", negated, PushNum("1"), PushNum("0"), Operator("divide", "Num"), PushNum("1")));
            module.AddStart(Push("after"), As(ConsoleMessage), Evaluate());
        }));

        Assert.Null(failure);
        Assert.StartsWith(
            "start\n  skip $app:Output Hello World                          (a condition divided by zero)\n  perform $app:Start", trace, StringComparison.Ordinal);
        Assert.Equal("after", Assert.Single(_binding.Calls).Arguments.GetObject("message").GetText("itself"));
    }

    [Fact]
    public void An_external_operation_can_have_conditions()
    {
        var (trace, _) = _binding.Run(Load(module =>
        {
            Qualify(module, 1, Condition("equal", true, Input("message"), Read("itself"), Push("quiet")));
            module.ReplaceBody(Evaluate("quiet", ConsoleMessage), Evaluate("loud", ConsoleMessage));
        }));

        Assert.Equal("loud", Assert.Single(_binding.Calls).Arguments.GetObject("message").GetText("itself"));
        Assert.Contains("      skip rede.console:Write Console Message           (not \"quiet\" = \"quiet\" doesn't hold)\n", trace, StringComparison.Ordinal);
    }

    /// <summary>The first operation changes the message, so the second doesn't occur, though it would have at first.</summary>
    [Fact]
    public void A_condition_sees_what_earlier_operations_changed()
    {
        var (trace, _) = _binding.Run(Load(module =>
        {
            module.AddOperation($$"""
                { "id": "$app:Empty", "parameters": [{ "name": "m", "type": "{{ConsoleMessage}}" }], "body": [{{Push("")}}, {{Change("m itself")}}] }
                """);
            module.AddOperation($$"""
                { "id": "$app:Not Empty", "parameters": [{ "name": "m", "type": "{{ConsoleMessage}}" }],
                  "qualifications": [{{Condition("equal", true, Input("m"), Read("itself"), Push(""))}}] }
                """);
        }));

        Assert.Contains("      skip $app:Not Empty                               (not \"\" = \"\" doesn't hold)\n", trace, StringComparison.Ordinal);
    }

    /// <summary>Tools get the values and the place in the source, which the text of a trace doesn't have.</summary>
    [Fact]
    public void The_event_says_which_condition_failed()
    {
        var program = Example("conditions");
        var skipped = new List<ConditionFailed>();

        new Interpreter(program, BindingSet.Create(program, [_binding.Package()]), new()
        {
            Trace = traceEvent =>
            {
                if (traceEvent is ConditionFailed failed)
                {
                    skipped.Add(failed);
                }
            },
        }).Run();

        // when not count % 5 = 0, in line 12, is the second condition of Fizz. It fails for 0, where counting ends.
        var fizz = skipped.First(failed => failed.Operation == "$app:Fizz");
        Assert.Equal(("equal", true, "tests/conformance/conditions/main.rede(12,57)"), (fizz.Comparison, fizz.Negated, fizz.Location!.ToString()));
    }

    /// <summary>Whether hello world occurs with these conditions beside its <c>when initialized</c>.</summary>
    private static bool Occurs(params string[] conditions)
    {
        var binding = new TestBinding();
        var (_, failure) = binding.Run(Load(module => Qualify(module, 0, conditions)));
        Assert.Null(failure);
        return binding.Calls.Count == 1;
    }

    private static void Qualify(JsonNode module, int operation, params string[] conditions)
    {
        foreach (var condition in conditions)
        {
            module["operations"]![operation]!["qualifications"]!.AsArray().Add(JsonNode.Parse(condition));
        }
    }
}
