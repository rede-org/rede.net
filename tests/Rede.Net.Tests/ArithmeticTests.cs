using System.Numerics;
using System.Text.Json.Nodes;
using Rede.Net.Bindings;
using Rede.Net.Runtime.Execution;
using Rede.Net.Tests.Support;
using static Rede.Net.Tests.Support.Modules;

namespace Rede.Net.Tests;

/// <summary>S-NUM-2 and S-NUM-3. Rede.Compiler never calculates, so only these tests check the results.</summary>
public sealed class ArithmeticTests
{
    private const string Thirds = "0.3333333333333333333333333333333333";

    private readonly TestBinding _binding = new();

    [Theory]
    [InlineData("0.1", "+", "0.2", "0.3")]
    [InlineData("0.5", "+", "0.5", "1")]
    [InlineData("99999999999999999999999999999999999999", "+", "0.00000000000000000000000000000000000001", "99999999999999999999999999999999999999.00000000000000000000000000000000000001")]
    [InlineData("1", "-", "1.5", "-0.5")]
    [InlineData("-1", "-", "-1", "0")]
    [InlineData("1.50", "*", "2", "3")]
    [InlineData("-0.5", "*", "0.02", "-0.01")]
    [InlineData("123456789012345678901234567890", "*", "123456789012345678901234567890", "15241578753238836750495351562536198787501905199875019052100")]
    [InlineData("7", "/", "2", "3.5")]
    [InlineData("-7", "/", "2", "-3.5")]
    [InlineData("7", "/", "-2", "-3.5")]
    [InlineData("0", "/", "-2", "0")]
    [InlineData("6", "/", "0.03", "200")]
    [InlineData("1", "/", "3", Thirds)]
    [InlineData("-1", "/", "3", "-" + Thirds)]
    [InlineData("2", "/", "3", "0.6666666666666666666666666666666667")]
    [InlineData("-2", "/", "3", "-0.6666666666666666666666666666666667")]
    [InlineData("100", "/", "3", "33.33333333333333333333333333333333")]
    [InlineData("1", "/", "7000", "0.0001428571428571428571428571428571429")]
    [InlineData("1", "/", "300000000000000000000000000000000000000000", "0.000000000000000000000000000000000000000003333333333333333333333333333333333")]
    [InlineData("20000000000000000000000000000000000000000", "/", "3", "6666666666666666666666666666666667000000")]
    [InlineData("7", "%", "2", "1")]
    [InlineData("-7", "%", "2", "1")]
    [InlineData("7", "%", "-2", "-1")]
    [InlineData("-7", "%", "-2", "-1")]
    [InlineData("6", "%", "-2", "0")]
    [InlineData("7.5", "%", "2", "1.5")]
    [InlineData("-7.5", "%", "2", "0.5")]
    [InlineData("1", "%", "0.3", "0.1")]
    [InlineData("-0.1", "%", "3", "2.9")]
    public void Results_are_what_the_rules_say(string left, string sign, string right, string result) =>
        Assert.Equal(result, Calculate(sign, Number.Parse(left), Number.Parse(right)).ToString());

    /// <summary>1 / 2^200 has 200 decimals, far more than 34 significant digits. All of them are kept.</summary>
    [Fact]
    public void Quotients_whose_digits_end_are_exact_however_long()
    {
        var quotient = Arithmetic.Divide(new(1), new(BigInteger.Pow(2, 200)));

        Assert.Equal(200, quotient.Decimals);
        Assert.Equal(new Number(1), Arithmetic.Multiply(quotient, new(BigInteger.Pow(2, 200))));
    }

    /// <summary>Checks results against the rules' own definitions instead of against more examples.</summary>
    [Fact]
    public void Quotients_and_remainders_satisfy_their_definitions()
    {
        var random = new Random(20);
        for (var round = 0; round < 20_000; round++)
        {
            var (a, b) = (Any(random), Any(random));
            if (b.Digits.IsZero)
            {
                continue;
            }

            // r = a - b * q for a whole q, and r is between 0 and b, without b.
            var r = Arithmetic.Remainder(a, b);
            Assert.True(Arithmetic.Divide(Arithmetic.Subtract(a, r), b).IsWhole);
            Assert.True(r.Digits.IsZero || r.Digits.Sign == b.Digits.Sign);
            Assert.True(Abs(r) < Abs(b));

            // Either a = b * q exactly, or q has 34 digits, and is off by less than half of the last one.
            var q = Arithmetic.Divide(a, b);
            var error = Abs(Arithmetic.Subtract(a, Arithmetic.Multiply(q, b)));
            if (!error.Digits.IsZero)
            {
                var digits = BigInteger.Abs(q.Digits).ToString(null as IFormatProvider).TrimEnd('0').Length;
                Assert.InRange(digits, 1, 34);
                var last = LastPlace(q);
                Assert.True(Arithmetic.Multiply(error, new(2)) < Arithmetic.Multiply(last, Abs(b)), $"{a} / {b} = {q}");
            }
        }
    }

    /// <summary>S-NUM-2 and S-NUM-3, with Rede.Language's conformance case. The added operation evaluates what it needs.</summary>
    [Fact]
    public void Arithmetic_gives_the_expected_trace()
    {
        var (trace, failure) = _binding.Run(Example("arithmetic", module =>
        {
            module.SetDefault("$app:Bonus", "reason", "luck");
            module.MakePrimary("$app:Position", "x");
            module.SetDefault("$app:Position", "y", "0.2");
            module.AddStart(
                PushNum("2.5"), As("$app:Bonus"), PushNum("10"), As("$app:Score"), Evaluate(2),
                PushNum("7"), As("$app:Bonus"), Evaluate(),
                PushNum("0.1"), As("$app:Position"), Evaluate());

            // Half evaluates a Bonus, which causes Half again without end. Only the first time is of interest here.
            var half = module["operations"]!.AsArray().Single(operation => (string?)operation!["id"] == "$app:Half")!;
            module.AddType("""
                { "id": "$app:Halved", "kind": "context", "fields": [
                  { "name": "itself", "type": "Num", "isPrimary": true, "default": { "type": "Num", "value": "0" } },
                  { "name": "reason", "type": "String", "default": { "type": "String", "value": "" } }] }
                """);
            foreach (var evaluate in (int[])[16, 7])
            {
                half["body"]!.AsArray().Insert(evaluate, JsonNode.Parse(As("$app:Halved")));
                half["body"]!.AsArray().Insert(evaluate, JsonNode.Parse(Read("itself")));
            }

            module.AsObject().Remove("debug");
        }));

        Assert.Null(failure);
        Assert.Equal(ExampleTrace("arithmetic"), trace);
    }

    /// <summary>S-NUM-3: a new instance with the other data of the left side, which stays as it was.</summary>
    [Theory]
    [InlineData("context")]
    [InlineData("record")]
    public void A_context_or_record_gives_a_new_one_and_does_not_change(string kind)
    {
        var (trace, failure) = _binding.Run(Load(module =>
        {
            module.AddType($$"""
                { "id": "$app:Amount", "kind": "{{kind}}", "fields": [
                  { "name": "unit", "type": "String", "default": { "type": "String", "value": "kg" } },
                  { "name": "itself", "type": "Num", "isPrimary": true, "default": { "type": "Num", "value": "0" } }] }
                """);
            var evaluate = kind == "context" ? Evaluate() : $"{As("$app:Held")}, {Evaluate()}";
            var amount = kind == "context" ? Input("it") : $"{Input("it")}, {Read("itself")}";
            module.AddOperation($$"""
                { "id": "$app:Calculate", "parameters": [{ "name": "it", "type": "{{(kind == "context" ? "$app:Amount" : "$app:Held")}}" }, { "name": "go", "type": "{{ConsoleMessage}}" }],
                  "body": [{{amount}}, {{PushNum("1")}}, {{Operator("add", "$app:Amount")}}, {{Negative("$app:Amount")}}, {{evaluate}},
                    {{Input("it")}}, {{Evaluate()}}] }
                """);
            if (kind == "record")
            {
                module.AddType("""{ "id": "$app:Held", "kind": "context", "fields": [{ "name": "itself", "type": "$app:Amount", "isPrimary": true }] }""");
            }

            module.ReplaceBody(
                [PushNum("2.5"), As("$app:Amount"), .. kind == "context" ? [] : new[] { As("$app:Held") }, Push(""), As(ConsoleMessage), Evaluate(2)]);
        }));

        Assert.Null(failure);
        var evaluated = trace.Split('\n').Where(line => line.StartsWith("        evaluate $app:", StringComparison.Ordinal)).Select(line => line.Trim());
        Assert.Equal(
            kind == "context"
                ? ["evaluate $app:Amount { unit: \"kg\", itself: -3.5 }", "evaluate $app:Amount { unit: \"kg\", itself: 2.5 }"]
                : ["evaluate $app:Held { itself: { unit: \"kg\", itself: -3.5 } }", "evaluate $app:Held { itself: { unit: \"kg\", itself: 2.5 } }"],
            evaluated);
    }

    /// <summary>S-ERR-1: the error names the operation and, if known, the place of the division.</summary>
    [Theory]
    [InlineData("divide", true)]
    [InlineData("remainder", true)]
    [InlineData("divide", false)]
    public void Dividing_by_zero_stops_the_program(string division, bool hasDebug)
    {
        var (trace, failure) = _binding.Run(Load(module =>
        {
            module.AddType("""
                { "id": "$app:Share", "kind": "context", "fields": [{ "name": "itself", "type": "Num", "isPrimary": true, "default": { "type": "Num", "value": "1" } }] }
                """);
            module.AddOperation($$"""
                { "id": "$app:Divide", "parameters": [{ "name": "share", "type": "$app:Share" }],
                  "body": [{{Input("share")}}, {{PushNum("0")}}, {{Operator(division, "$app:Share")}}, {{Evaluate()}}] }
                """);
            module["operations"]![0]!["body"] = JsonNode.Parse($"[{PushNum("1")}, {As("$app:Share")}, {Evaluate()}]");
            if (hasDebug)
            {
                module["debug"]!["symbols"]!.AsArray().Add(JsonNode.Parse("""
                    { "id": "$app:Divide", "instructions": [null, null, { "document": 0, "startLine": 9, "startColumn": 14 }, null] }
                    """));
            }
            else
            {
                module.AsObject().Remove("debug");
            }
        }));

        Assert.Equal("Operation '$app:Divide' divided by zero.", failure!.Message);
        Assert.Equal(hasDebug ? "(9,14)" : null, failure.Location is { } location ? $"({location.Line},{location.Column})" : null);
        Assert.EndsWith("failed: Operation '$app:Divide' divided by zero.\n", trace, StringComparison.Ordinal);
    }

    private static Number Calculate(string sign, Number left, Number right) => sign switch
    {
        "+" => Arithmetic.Add(left, right),
        "-" => Arithmetic.Subtract(left, right),
        "*" => Arithmetic.Multiply(left, right),
        "/" => Arithmetic.Divide(left, right),
        _ => Arithmetic.Remainder(left, right),
    };

    /// <summary>A number with up to 45 digits, and up to 45 decimals.</summary>
    private static Number Any(Random random)
    {
        var digits = BigInteger.Parse(string.Concat(Enumerable.Range(0, random.Next(1, 46)).Select(_ => (char)('0' + random.Next(10)))), null);
        return new(random.Next(2) == 0 ? digits : -digits, random.Next(46));
    }

    private static Number Abs(Number value) => value.Digits.Sign < 0 ? Arithmetic.Negative(value) : value;

    /// <summary>One in the last of a number's 34 significant digits.</summary>
    private static Number LastPlace(Number value)
    {
        var missing = 34 - BigInteger.Abs(value.Digits).ToString(null as IFormatProvider).Length + value.Decimals;
        return missing >= 0 ? new(1, missing) : new(BigInteger.Pow(10, -missing));
    }
}
