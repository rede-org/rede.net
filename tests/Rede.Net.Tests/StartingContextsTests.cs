using System.Text;
using Rede.Net.Runtime;
using Rede.Net.Runtime.Execution;
using Rede.Net.Tests.Support;
using static Rede.Net.Tests.Support.Modules;

namespace Rede.Net.Tests;

/// <summary>S-INIT-2: what an application is started with, and which operations then occur.</summary>
public sealed class StartingContextsTests
{
    private readonly TestBinding _binding = new();

    /// <summary>With Rede.Language's conformance case as Rede.Compiler compiled it. The operations are in the module's order.</summary>
    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "$app:Settings": {} }""", "Hello")]
    [InlineData("""{ "$app:Production": {} }""", "This is production.")]
    [InlineData("""{ "$app:Settings": { "greeting": "Hi" }, "$app:Production": {} }""", "This is production.", "Hi, production!", "Hi")]
    [InlineData("""{ "$app:Settings": { "greeting": "" }, "$app:Production": {} }""", "This is production.", "")]
    public void Operations_occur_if_the_contexts_they_require_were_given(string contexts, params string[] messages)
    {
        var program = Example("starting-with-contexts");

        Assert.Null(_binding.Run(program, contexts).Failure);

        Assert.Equal(messages, Messages());
        Assert.Empty(program.Warnings);
    }

    [Fact]
    public void A_trace_shows_what_was_given_and_what_was_not()
    {
        Assert.Equal(
            """
            start
              skip $app:Warn                                        ($app:Production wasn't given)
              skip $app:Greet In Production                         ($app:Settings and $app:Production weren't given)
              skip $app:Greet                                       ($app:Settings wasn't given)
            end

            """.ReplaceLineEndings("\n"),
            _binding.Run(Example("starting-with-contexts")).Trace);
        Assert.Equal(
            """
            start
              given $app:Settings { greeting: "" }
              given $app:Production { }
              perform $app:Warn                                     (when initialized)
                evaluate rede.console:Console Message { itself: "This is production." }
                  perform rede.console:Write Console Message        (external → binding)
                    binding received message = { itself: "This is production." }
                evaluate finished
              $app:Warn finished
              skip $app:Greet In Production                         (not "" = "" doesn't hold)
              perform $app:Greet                                    (when initialized)
                evaluate rede.console:Console Message { itself: "" }
                  perform rede.console:Write Console Message        (external → binding)
                    binding received message = { itself: "" }
                evaluate finished
              $app:Greet finished
            end

            """.ReplaceLineEndings("\n"),
            _binding.Run(Example("starting-with-contexts"), """{ "$app:Settings": { "greeting": "" }, "$app:Production": {} }""").Trace);
    }

    /// <summary>S-DATA-3. A second run starts with the contexts as they were given, not as the first run left them.</summary>
    [Fact]
    public void Operations_share_a_context_and_runs_do_not()
    {
        string[] body = [Input("m"), Evaluate(), Input("m"), Read("itself"), Push("!"), Operator("join", "String"), Change("m itself")];
        var program = Load(module =>
        {
            foreach (var name in (ReadOnlySpan<string>)["One", "Two"])
            {
                module.AddOperation($$"""
                    { "id": "$app:{{name}}", "parameters": [{ "name": "m", "type": "{{ConsoleMessage}}" }],
                      "qualifications": [{ "kind": "whenInitialized" }], "body": [{{string.Join(", ", body)}}] }
                    """);
            }

            module.ReplaceBody();
        });
        var contexts = StartingContexts.Read("""{ "rede.console:Console Message": { "itself": "hi" } }"""u8.ToArray(), program);

        TestBinding.Run(program, [_binding.Package()], contexts: contexts);
        TestBinding.Run(program, [_binding.Package()], contexts: contexts);

        Assert.Equal(["hi", "hi!", "hi", "hi!"], Messages());
    }

    /// <summary>An operation at startup never occurs because of an evaluation, though it requires that context.</summary>
    [Fact]
    public void Giving_a_context_does_not_evaluate_it_and_evaluating_one_does_not_start_anything()
    {
        var program = Load(module => module.AddOperation($$"""
            { "id": "$app:At Startup", "parameters": [{ "name": "m", "type": "{{ConsoleMessage}}" }], "qualifications": [{ "kind": "whenInitialized" }] }
            """));

        Assert.DoesNotContain("perform $app:At Startup", _binding.Run(program).Trace, StringComparison.Ordinal);
        _binding.Calls.Clear();
        var (trace, _) = _binding.Run(program, """{ "rede.console:Console Message": { "itself": "given" } }""");

        Assert.Equal(1, trace.Split("perform $app:At Startup").Length - 1);
        Assert.Equal(["Hello World!"], Messages());
    }

    [Fact]
    public void Data_that_are_left_out_have_their_defaults()
    {
        var (trace, _) = _binding.Run(Shapes(), """
            {
              // Comments and trailing commas are allowed.
              "$app:Box": {
                "size": -123456789012345678901234567890.123456789012345678901234567890,
                "corner": { "at": { "y": 7.50, }, },
              },
            }
            """);

        Assert.Contains(
            "given $app:Box { size: -123456789012345678901234567890.12345678901234567890123456789, label: \"none\", corner: { at: { x: 1, y: 7.5 }, note: \"n\" } }\n",
            trace,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "They aren't valid JSON: ")]
    [InlineData("""{ "$app:Box": {} """, "They aren't valid JSON: ")]
    [InlineData("[]", "They have to be an object with a property for each context.")]
    [InlineData("""{ "$app:Bax": {} }""", "'$app:Bax' is not a context of the program.")]
    [InlineData("""{ "$app:Point": {} }""", "'$app:Point' is not a context of the program.")]
    [InlineData("""{ "$app:Box": {}, "$app:Box": {} }""", "'$app:Box' is given more than once.")]
    [InlineData("""{ "$app:Box": 1 }""", "'$app:Box' has to be an object with its data.")]
    [InlineData("""{ "$app:Box": null }""", "'$app:Box' has to be an object with its data.")]
    [InlineData("""{ "$app:Box": { "Size": 1 } }""", "'$app:Box' has no data named 'Size'.")]
    [InlineData("""{ "$app:Box": { "size": 1, "size": 2 } }""", "'$app:Box(size)' is given more than once.")]
    [InlineData("""{ "$app:Box": { "size": "1" } }""", "'$app:Box(size)' is text, but has to be a Num.")]
    [InlineData("""{ "$app:Box": { "size": 1e3 } }""", "'$app:Box(size)' has an exponent, but a Num is written without one.")]
    [InlineData("""{ "$app:Box": { "label": 1 } }""", "'$app:Box(label)' is a number, but has to be a String.")]
    [InlineData("""{ "$app:Box": { "label": null } }""", "'$app:Box(label)' is null, but has to be a String.")]
    [InlineData("""{ "$app:Box": { "label": "\ud800" } }""", "They have text that isn't valid Unicode.")]
    [InlineData("""{ "$app:Box": { "corner": [] } }""", "'$app:Box(corner)' is a list, but has to be an object with the data of '$app:Corner'.")]
    [InlineData("""{ "$app:Box": { "corner": { "at": { "z": 1 } } } }""", "'$app:Box(corner)(at)' has no data named 'z'.")]
    [InlineData("""{ "$app:Box": { "corner": { "at": { "x": true } } } }""", "'$app:Box(corner)(at)(x)' is true or false, but has to be a Num.")]
    public void Contexts_that_do_not_suit_the_program_are_refused(string contexts, string problem) =>
        Assert.StartsWith(problem, Assert.Single(Refuse(Shapes(), contexts)), StringComparison.Ordinal);

    [Fact]
    public void Every_problem_is_named() =>
        Assert.Equal(
            ["'$app:Box(size)' is text, but has to be a Num.", "'$app:Box(corner)' has no data named 'at x'.", "'$app:Other' is not a context of the program."],
            Refuse(Shapes(), """{ "$app:Box": { "size": "1", "corner": { "at x": 1 } }, "$app:Other": {} }"""));

    [Fact]
    public void Records_nested_very_deeply_can_be_given()
    {
        const int Depth = 20_000;
        var program = Load(module =>
        {
            for (var level = 0; level < Depth; level++)
            {
                var field = level == Depth - 1
                    ? """{ "name": "inner", "type": "String", "default": { "type": "String", "value": "" } }"""
                    : $$"""{ "name": "inner", "type": "$app:Level {{level + 1}}" }""";
                module.AddType($$"""{ "id": "$app:Level {{level}}", "kind": "{{(level == 0 ? "context" : "record")}}", "fields": [{{field}}] }""");
            }
        });
        var contexts = new StringBuilder("""{ "$app:Level 0": """);
        for (var level = 0; level < Depth; level++)
        {
            contexts.Append("""{ "inner": """);
        }

        contexts.Append("\"deep\"").Append('}', Depth + 1);

        Assert.Contains("inner: \"deep\"", _binding.Run(program, contexts.ToString()).Trace, StringComparison.Ordinal);
    }

    private static IReadOnlyList<string> Refuse(RedeProgram program, string contexts) =>
        Assert.Throws<ContextsRefusedException>(() => StartingContexts.Read(Encoding.UTF8.GetBytes(contexts), program)).Problems;

    /// <summary>A context with a number, a text and records inside records.</summary>
    private static RedeProgram Shapes() => Load(module =>
    {
        module.AddType("""
            { "id": "$app:Point", "kind": "record", "fields": [
              { "name": "x", "type": "Num", "default": { "type": "Num", "value": "1" } }, { "name": "y", "type": "Num", "default": { "type": "Num", "value": "2" } }] }
            """);
        module.AddType("""
            { "id": "$app:Corner", "kind": "record", "fields": [
              { "name": "at", "type": "$app:Point" }, { "name": "note", "type": "String", "default": { "type": "String", "value": "n" } }] }
            """);
        module.AddType("""
            { "id": "$app:Box", "kind": "context", "fields": [
              { "name": "size", "type": "Num", "default": { "type": "Num", "value": "0" } }, { "name": "label", "type": "String", "default": { "type": "String", "value": "none" } },
              { "name": "corner", "type": "$app:Corner" }] }
            """);
    });

    private IEnumerable<string> Messages() => _binding.Calls.Select(call => call.Arguments.GetObject("message").GetText("itself"));
}
