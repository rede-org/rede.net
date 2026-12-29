using System.Text;
using System.Text.Json.Nodes;
using Rede.Net.Runtime;

namespace Rede.Net.Tests.Support;

/// <summary>Bytecode for tests: hello world as Rede.Compiler compiled it, and edits of it.</summary>
internal static class Modules
{
    public const string ConsoleMessage = "rede.console:Console Message";
    public const string WriteConsoleMessage = "rede.console:Write Console Message";
    public const string OutputHelloWorld = "$app:Output Hello World";

    public static string HelloWorldPath { get; } = Path.Combine(AppContext.BaseDirectory, "Fixtures", "hello-world", "hello.redebc");

    public static string HelloWorldTrace() =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "hello-world", "trace.txt"));

    /// <summary>Hello world, after <paramref name="edit"/> has changed its JSON.</summary>
    public static byte[] HelloWorld(Action<JsonNode>? edit = null)
    {
        var module = JsonNode.Parse(File.ReadAllBytes(HelloWorldPath))!;
        edit?.Invoke(module);
        return Encoding.UTF8.GetBytes(module.ToJsonString());
    }

    public static RedeProgram Load(Action<JsonNode>? edit = null) => RedeProgram.Load(HelloWorld(edit));

    /// <summary>One of Rede.Language's conformance cases, as Rede.Compiler compiled it, after an edit of its JSON.</summary>
    public static RedeProgram Example(string name, Action<JsonNode>? edit = null)
    {
        var module = JsonNode.Parse(File.ReadAllBytes(ExamplePath(name)))!;
        edit?.Invoke(module);
        return RedeProgram.Load(Encoding.UTF8.GetBytes(module.ToJsonString()));
    }

    public static string ExamplePath(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name, $"{name}.redebc");

    /// <summary>The trace that the rules say an example has. It was worked out by hand, since nothing else runs programs.</summary>
    public static string ExampleTrace(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name, "trace.txt"));

    /// <summary>Hello world's body: its three instructions.</summary>
    public static JsonArray Body(this JsonNode module) => module["operations"]![0]!["body"]!.AsArray();

    public static void AddType(this JsonNode module, string json) => module["types"]!.AsArray().Add(JsonNode.Parse(json));

    public static void AddOperation(this JsonNode module, string json) => module["operations"]!.AsArray().Add(JsonNode.Parse(json));

    /// <summary>Adds an operation at startup, for an example that has none.</summary>
    public static void AddStart(this JsonNode module, params string[] instructions) =>
        module.AddOperation($$"""
            { "id": "$app:Start", "qualifications": [{ "kind": "whenInitialized" }], "body": [{{string.Join(", ", instructions)}}] }
            """);

    /// <summary>Marks a field as primary, so that <see cref="As"/> can make the type with a value for it.</summary>
    public static void MakePrimary(this JsonNode module, string type, string field) => module.Field(type, field)["isPrimary"] = true;

    public static void SetDefault(this JsonNode module, string type, string field, string value) => module.Field(type, field)["default"]!["value"] = value;

    private static JsonNode Field(this JsonNode module, string type, string field) =>
        module["types"]!.AsArray().Single(node => (string?)node!["id"] == type)!["fields"]!.AsArray().Single(node => (string?)node!["name"] == field)!;

    public static string Push(string text) => $$"""{ "op": "push", "value": { "type": "String", "value": "{{text}}" } }""";

    public static string PushNum(string number) => $$"""{ "op": "push", "value": { "type": "Num", "value": "{{number}}" } }""";

    public static string Input(string name) => $$"""{ "op": "input", "name": "{{name}}" }""";

    public static string Read(string name) => $$"""{ "op": "read", "name": "{{name}}" }""";

    public static string Operator(string name, string type) => $$"""{ "op": "operator", "operator": "{{name}}", "type": "{{type}}" }""";

    public static string Negative(string type) => $$"""{ "op": "negative", "type": "{{type}}" }""";

    public static string Convert(string type = "String") => $$"""{ "op": "convert", "type": "{{type}}" }""";

    public static string Text(int count) => $$"""{ "op": "text", "count": {{count}} }""";

    public static string As(string type) => $$"""{ "op": "as", "context": "{{type}}" }""";

    /// <summary>A new instance. The values of these data were pushed in this order.</summary>
    public static string New(string type, params string[] data) =>
        $$"""{ "op": "new", "type": "{{type}}", "data": [{{string.Join(", ", data.Select(name => $"\"{name}\""))}}] }""";

    public static string Name(string name) => $$"""{ "op": "name", "name": "{{name}}" }""";

    public static string Named(string name) => $$"""{ "op": "named", "name": "{{name}}" }""";

    /// <summary>Each place is a name and the fields that lead to the data, such as <c>segment start x</c>.</summary>
    public static string Change(params string[] places) =>
        $$"""{ "op": "change", "places": [{{string.Join(", ", places.Select(Place))}}] }""";

    private static string Place(string place)
    {
        var names = place.Split(' ');
        return $$"""{ "name": "{{names[0]}}", "path": [{{string.Join(", ", names[1..].Select(name => $"\"{name}\""))}}] }""";
    }

    /// <summary>A condition. Its values are the instructions that leave the left value and then the right.</summary>
    public static string Condition(string comparison, bool negated, params string[] values) =>
        $$"""{ "kind": "condition", "negated": {{(negated ? "true" : "false")}}, "comparison": "{{comparison}}", "values": [{{string.Join(", ", values)}}] }""";

    /// <summary>The instruction for one context, or for several that were pushed.</summary>
    public static string Evaluate(int count = 1) =>
        count == 1 ? """{ "op": "evaluate" }""" : $$"""{ "op": "evaluateTogether", "count": {{count}} }""";

    /// <summary>Adds an application operation that takes a context and evaluates each text given as another.</summary>
    public static void AddReaction(this JsonNode module, string id, string context, params (string Text, string Context)[] evaluations) =>
        module.AddOperation($$"""
            {
              "id": "{{id}}",
              "parameters": [{ "name": "it", "type": "{{context}}" }],
              "body": [{{string.Join(", ", evaluations.Select(evaluation => Evaluate(evaluation.Text, evaluation.Context)))}}]
            }
            """);

    /// <summary>Replaces hello world's body, dropping the debug section that described it.</summary>
    public static void ReplaceBody(this JsonNode module, params string[] instructions)
    {
        module["operations"]![0]!["body"] = JsonNode.Parse($"[{string.Join(", ", instructions)}]");
        module.AsObject().Remove("debug");
    }

    /// <summary>The instructions of <c>evaluate "text" as Context</c>.</summary>
    public static string Evaluate(string text, string context) =>
        $$"""{ "op": "push", "value": { "type": "String", "value": "{{text}}" } }, { "op": "as", "context": "{{context}}" }, { "op": "evaluate" }""";

    /// <summary>The instructions of <c>evaluate &lt;"text" as Context, …&gt;</c>.</summary>
    public static string EvaluateTogether(params (string Text, string Context)[] contexts) =>
        string.Concat(contexts.Select(context =>
            $$"""{ "op": "push", "value": { "type": "String", "value": "{{context.Text}}" } }, { "op": "as", "context": "{{context.Context}}" }, """))
        + $$"""{ "op": "evaluateTogether", "count": {{contexts.Length}} }""";
}
