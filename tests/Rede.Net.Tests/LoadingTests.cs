using System.Text;
using System.Text.Json.Nodes;
using Rede.Net.Runtime;
using Rede.Net.Runtime.Bytecode;
using Rede.Net.Tests.Support;

namespace Rede.Net.Tests;

/// <summary>Reading and validating <c>.redebc</c>: what is accepted, and what is refused and why.</summary>
public sealed class LoadingTests
{
    [Fact]
    public void Hello_world_loads()
    {
        var program = RedeProgram.Load(File.ReadAllBytes(Modules.HelloWorldPath));

        Assert.Equal([Modules.OutputHelloWorld, Modules.WriteConsoleMessage], program.Module.Operations.Select(operation => operation.Id));
        Assert.Empty(program.Warnings);
    }

    [Fact]
    public void Unknown_properties_metadata_order_and_a_byte_order_mark_are_accepted()
    {
        var bytecode = Modules.HelloWorld(module =>
        {
            module["future"] = new JsonArray(null, 1);
            module["types"]![0]!["future"] = "x";
            // "op" after the other properties.
            module.Body()[1] = JsonNode.Parse($$"""{ "context": "{{Modules.ConsoleMessage}}", "future": {}, "op": "as" }""");
        });

        RedeProgram.Load(bytecode);
        RedeProgram.Load((byte[])[.. Encoding.UTF8.Preamble, .. bytecode]);
    }

    [Theory]
    [InlineData("""{ "format": "redebc", "bytecodeVersion": 1 }""", "Its bytecode version is 1, but this runtime runs version 0.")]
    [InlineData("""{ "format": "redebc", "bytecodeVersion": "0" }""", "Its bytecode version is \"0\", but this runtime runs version 0.")]
    [InlineData("""{ "format": "redebc" }""", "It has no \"bytecodeVersion\".")]
    [InlineData("""{ "format": "other", "bytecodeVersion": 0 }""", "It isn't Rede bytecode: \"format\" is not \"redebc\".")]
    [InlineData("[]", "It isn't Rede bytecode: \"format\" is not \"redebc\".")]
    [InlineData("", "It isn't valid Rede bytecode: ")]
    [InlineData("""{ "format": "redebc", "bytecodeVersion": 0 }""", "It isn't valid Rede bytecode: ")]
    public void Other_formats_and_versions_are_refused(string bytecode, string problem) =>
        Assert.StartsWith(problem, Refuse(Encoding.UTF8.GetBytes(bytecode)), StringComparison.Ordinal);

    /// <summary>The message is about the language, and not about something in the program that this runtime doesn't know.</summary>
    [Theory]
    [InlineData("0.3.0", "0.3.0")]
    [InlineData("0.3", "0.3.0")]
    [InlineData("0.2.1", "0.2.1")]
    [InlineData("0.20", "0.20.0")]
    [InlineData("0.2.0.0", "0.2.0.0")]
    [InlineData("0.", "0.")]
    [InlineData("2", "2")]
    [InlineData("", "")]
    public void Other_language_versions_are_refused(string version, string shown) =>
        Assert.Equal(
            $"The program is written in Rede {shown}, but this runtime supports 0.1.0 and 0.2.0.",
            Refuse(Modules.HelloWorld(module =>
            {
                module["languageVersion"] = version;
                module.ReplaceBody("""{ "op": "repeat" }""");
            })));

    /// <summary>Language versions had two parts at first.</summary>
    [Theory]
    [InlineData("0.1")]
    [InlineData("0.1.0")]
    [InlineData("0.2")]
    [InlineData("0.2.0")]
    public void A_language_version_may_leave_out_its_last_part(string version) =>
        Assert.Empty(Modules.Load(module => module["languageVersion"] = version).Warnings);

    [Fact]
    public void A_language_version_has_to_be_text() =>
        Assert.StartsWith("It isn't valid Rede bytecode: ", Refuse(Modules.HelloWorld(module => module["languageVersion"] = 0.2)), StringComparison.Ordinal);

    public static TheoryData<string, string, string> InvalidModules => new()
    {
        // path to replace, its new JSON, the problem
        { "capabilities", """[{ "id": "rede.console", "version": "0.1.0" }, { "id": "rede.console", "version": "0.2.0" }]""", "Capability 'rede.console' is listed more than once." },
        { "capabilities", "[]", "Operation 'rede.console:Write Console Message' is external, but comes from no capability of the module." },
        { "capabilities", "[null]", "\"capabilities\" has a null entry." },
        { "capabilities", "null", "It isn't valid Rede bytecode: " },
        { "types/0/id", "\"rede.console:Other\"", "Operation '$app:Output Hello World', instruction 1: 'as' names 'rede.console:Console Message', which is not a context or record." },
        { "types/0/id", "\"$app:Output Hello World\"", "Symbol '$app:Output Hello World' is declared more than once." },
        { "types/0/kind", "\"record\"", "parameter 'message' has type 'rede.console:Console Message', which is not a context." },
        { "types/0/kind", "\"behavior\"", "It isn't valid Rede bytecode: " },
        { "types/0/fields/0/isPrimary", "false", "'as' names 'rede.console:Console Message', which has no primary value." },
        { "types/0/fields/0/default", "null", "Field 'itself' of 'rede.console:Console Message' has type String but no default." },
        { "types/0/fields/0/default/type", "\"Num\"", "the value has type 'Num', not String." },
        { "types/0/fields/0/type", "\"$app:Missing\"", "has type '$app:Missing', which is neither a built-in type nor a record." },
        { "types/0/fields/0/type", "\"Int\"", "has type 'Int', which is neither a built-in type nor a record." },
        { "types/0/fields/0", """{ "name": "itself", "type": "Num", "isPrimary": true, "default": { "type": "Num", "value": "1.50" } }""", "'1.50' is not a Num in its shortest form." },
        { "types/0/fields/0", """{ "name": "itself", "type": "Num", "isPrimary": true, "default": { "type": "Num", "value": "0" } }""", "'as' received 'String', but the primary value of 'rede.console:Console Message' is 'Num'." },
        { "operations/1/id", "\"rede.console:Console Message\"", "Symbol 'rede.console:Console Message' is declared more than once." },
        { "operations/1/body", """[{ "op": "evaluate" }]""", "is external, so it can't have a body." },
        { "operations/1/parameters/0/type", "\"String\"", "parameter 'message' has type 'String', which is not a context." },
        { "operations/0/ordering", """[{ "relation": "during", "operation": "$app:Missing" }]""", "ordering relation 'during' is neither 'before' nor 'after'." },
        { "operations/0/ordering", """[{ "relation": "before", "operation": "$app:Missing" }]""", "is ordered against '$app:Missing', which is not an operation." },
        { "operations/0/qualifications", """[{ "kind": "whenever" }]""", "It isn't valid Rede bytecode: " },
        { "operations/0/body/0/op", "\"pull\"", "It isn't valid Rede bytecode: " },
        { "operations/0/body/0/value/type", "\"Float\"", "'push' has type 'Float', which is not a built-in type." },
        { "operations/0/body/1/context", "\"$app:Missing\"", "'as' names '$app:Missing', which is not a context or record." },
        { "operations/0/body/0/value", """{ "type": "Num", "value": "-0" }""", "'-0' is not a Num in its shortest form." },
        { "operations/0/body/0/value", """{ "type": "Num", "value": "007" }""", "'007' is not a Num in its shortest form." },
        { "operations/0/body/0/value", """{ "type": "Num", "value": "1e3" }""", "'1e3' is not a Num in its shortest form." },
        { "operations/0/body", """[{ "op": "as", "context": "rede.console:Console Message" }]""", "'as' needs a value on the stack." },
        { "operations/0/body", """[{ "op": "evaluate" }]""", "'evaluate' needs a context instance on the stack." },
        { "operations/0/body", """[{ "op": "push", "value": { "type": "String", "value": "" } }, { "op": "evaluate" }]""", "'evaluate' received 'String', which is not a context." },
        { "operations/0/body", """[{ "op": "push", "value": { "type": "String", "value": "" } }]""", "the body leaves 1 value(s) on the stack." },
        { "operations/0/body", """[{ "op": "push", "value": { "type": "String", "value": "" } }, { "op": "as", "context": "rede.console:Console Message" }, { "op": "evaluateTogether", "count": 1 }]""", "'evaluateTogether' has count 1, but needs at least 2." },
        { "operations/0/body", """[{ "op": "push", "value": { "type": "String", "value": "" } }, { "op": "as", "context": "rede.console:Console Message" }, { "op": "evaluateTogether", "count": 2 }]""", "'evaluateTogether' needs 2 context instances on the stack, but it has 1 value(s)." },
        { "operations/0/body", """[{ "op": "push", "value": { "type": "String", "value": "" } }, { "op": "push", "value": { "type": "String", "value": "" } }, { "op": "as", "context": "rede.console:Console Message" }, { "op": "evaluateTogether", "count": 2 }]""", "'evaluateTogether' received 'String', which is not a context." },
        { "operations/0/body/2", """{ "op": "evaluateTogether" }""", "It isn't valid Rede bytecode: " },
        { "operations/0/body/0", """{ "op": "input", "name": "a" }""", "Operation '$app:Output Hello World', instruction 0: 'input' names 'a', which is not a parameter of the operation." },
        { "operations/0/body/0", """{ "op": "input" }""", "It isn't valid Rede bytecode: " },
        { "operations/0/body", """[{ "op": "read", "name": "itself" }]""", "'read' needs a context or record on the stack." },
        { "operations/0/body/1", """{ "op": "read", "name": "itself" }""", "'read' received 'String', which has no data." },
        { "operations/0/body/2", """{ "op": "read", "name": "other" }""", "'read' names 'other', which 'rede.console:Console Message' doesn't have." },
        { "operations/0/body/2", """{ "op": "read" }""", "It isn't valid Rede bytecode: " },
        { "operations/0/body", """[{ "op": "push", "value": { "type": "Num", "value": "1" } }, { "op": "push", "value": { "type": "Num", "value": "1" } }, { "op": "operator", "operator": "power", "type": "Num" }]""", "'power' is not an operator." },
        { "operations/0/body", """[{ "op": "push", "value": { "type": "Num", "value": "1" } }, { "op": "operator", "operator": "add", "type": "Num" }]""", "'add' needs two values on the stack." },
        { "operations/0/body", """[{ "op": "push", "value": { "type": "Num", "value": "1" } }, { "op": "push", "value": { "type": "String", "value": "" } }, { "op": "operator", "operator": "add", "type": "Num" }]""", "'add' for 'Num' received 'Num' and 'String'." },
        { "operations/0/body", """[{ "op": "push", "value": { "type": "Num", "value": "1" } }, { "op": "push", "value": { "type": "Num", "value": "1" } }, { "op": "operator", "operator": "add", "type": "rede.console:Console Message" }]""", "'add' for 'rede.console:Console Message' received 'Num' and 'Num'." },
        { "operations/0/body", """[{ "op": "push", "value": { "type": "String", "value": "" } }, { "op": "as", "context": "rede.console:Console Message" }, { "op": "push", "value": { "type": "Num", "value": "1" } }, { "op": "operator", "operator": "add", "type": "rede.console:Console Message" }]""", "'add' for 'rede.console:Console Message' received 'rede.console:Console Message' and 'Num'." },
        { "operations/0/body", """[{ "op": "negative", "type": "Num" }]""", "'negative' needs a value on the stack." },
        { "operations/0/body", """[{ "op": "push", "value": { "type": "String", "value": "" } }, { "op": "negative", "type": "String" }]""", "'negative' for 'String' received 'String'." },
        { "operations/0/body/1", """{ "op": "convert", "type": "Num" }""", "'convert' can't convert to 'Num'." },
        { "operations/0/body/1", """{ "op": "convert", "type": "String" }""", "'convert' received 'String', which is not a Num." },
        { "operations/0/body", """[{ "op": "convert", "type": "String" }]""", "'convert' needs a value on the stack." },
        { "operations/0/body/1", """{ "op": "text", "count": 0 }""", "'text' has count 0, but needs at least 1." },
        { "operations/0/body/1", """{ "op": "text", "count": 2 }""", "'text' needs 2 texts on the stack, but it has 1 value(s)." },
        { "operations/0/body", """[{ "op": "push", "value": { "type": "Num", "value": "1" } }, { "op": "text", "count": 1 }]""", "'text' received 'Num', which is not a String." },
        { "operations/0/body", """[{ "op": "push", "value": { "type": "String", "value": "" } }, { "op": "push", "value": { "type": "Num", "value": "1" } }, { "op": "operator", "operator": "join", "type": "String" }]""", "'join' for 'String' received 'String' and 'Num'." },
        { "operations/0/body", """[{ "op": "push", "value": { "type": "String", "value": "" } }, { "op": "push", "value": { "type": "String", "value": "" } }, { "op": "operator", "operator": "add", "type": "String" }]""", "'add' for 'String' received 'String' and 'String'." },
        { "operations/0/qualifications", """[{ "kind": "condition", "comparison": "about", "values": [{ "op": "push", "value": { "type": "Num", "value": "1" } }, { "op": "push", "value": { "type": "Num", "value": "1" } }] }]""", "Operation '$app:Output Hello World', condition 0: 'about' is not a comparison." },
        { "operations/0/qualifications", """[{ "kind": "condition", "comparison": "equal", "values": [{ "op": "push", "value": { "type": "Num", "value": "1" } }] }]""", "Operation '$app:Output Hello World', condition 0: it leaves 1 value(s) on the stack instead of 2." },
        { "operations/0/qualifications", """[{ "kind": "condition", "comparison": "equal", "values": [{ "op": "push", "value": { "type": "Num", "value": "1" } }, { "op": "push", "value": { "type": "Num", "value": "1" } }, { "op": "push", "value": { "type": "Num", "value": "1" } }] }]""", "Operation '$app:Output Hello World', condition 0: it leaves 3 value(s) on the stack instead of 2." },
        { "operations/0/qualifications", """[{ "kind": "condition", "comparison": "equal", "values": [{ "op": "push", "value": { "type": "Num", "value": "1" } }, { "op": "push", "value": { "type": "String", "value": "" } }] }]""", "Operation '$app:Output Hello World', condition 0: 'equal' can't compare 'Num' with 'String'." },
        { "operations/0/qualifications", """[{ "kind": "condition", "comparison": "less", "values": [{ "op": "push", "value": { "type": "String", "value": "" } }, { "op": "push", "value": { "type": "String", "value": "" } }] }]""", "Operation '$app:Output Hello World', condition 0: 'less' can't compare 'String' with 'String'." },
        { "operations/0/qualifications", """[{ "kind": "condition", "comparison": "equal", "values": [{ "op": "push", "value": { "type": "Num", "value": "1" } }, { "op": "as", "context": "rede.console:Console Message" }] }]""", "Operation '$app:Output Hello World', condition 0, instruction 1: 'as' received 'Num'" },
        { "operations/0/qualifications", """[{ "kind": "condition", "comparison": "equal", "values": [{ "op": "push", "value": { "type": "String", "value": "" } }, { "op": "as", "context": "rede.console:Console Message" }, { "op": "evaluate" }] }]""", "Operation '$app:Output Hello World', condition 0: a condition can't evaluate, change or name anything." },
        { "operations/0/qualifications", """[{ "kind": "condition", "comparison": "equal", "values": [{ "op": "push", "value": { "type": "String", "value": "" } }, { "op": "change", "places": [] }] }]""", "Operation '$app:Output Hello World', condition 0: a condition can't evaluate, change or name anything." },
        { "operations/0/qualifications", """[{ "kind": "condition", "comparison": "equal", "values": [{ "op": "push", "value": { "type": "String", "value": "" } }, { "op": "name", "name": "a" }] }]""", "Operation '$app:Output Hello World', condition 0: a condition can't evaluate, change or name anything." },
        { "operations/0/qualifications", """[{ "kind": "condition", "comparison": "equal", "values": [{ "op": "input", "name": "message" }] }]""", "Operation '$app:Output Hello World', condition 0, instruction 0: 'input' names 'message'" },
        { "operations/0/qualifications", """[{ "kind": "condition", "comparison": "equal", "values": [null] }]""", "\"values\" has a null entry." },
        { "operations/0/qualifications", """[{ "kind": "condition", "values": [] }]""", "It isn't valid Rede bytecode: " },
        { "operations/0/qualifications", """[{ "kind": "unless" }]""", "It isn't valid Rede bytecode: " },
        { "debug/symbols/0/conditions", """[{ "instructions": [] }]""", "The debug information of 'rede.console:Console Message' doesn't map the instructions of its conditions." },
        { "debug/symbols/0/conditions", "[null]", "\"conditions\" has a null entry." },
        { "debug/symbols/0/id", "\"$app:Missing\"", "The debug information of '$app:Missing' is for a symbol that isn't declared." },
        { "debug/symbols/0/id", "\"$app:Output Hello World\"", "The debug information of '$app:Output Hello World' is given more than once." },
        { "debug/symbols/1/instructions", "[null]", "maps 1 instruction(s), but the body has 3." },
        { "debug/symbols/1/location/document", "2", "refers to document 2, which doesn't exist." },
    };

    [Theory]
    [MemberData(nameof(InvalidModules))]
    public void Invalid_modules_are_refused(string path, string json, string problem)
    {
        var refused = Refuse(Modules.HelloWorld(module =>
        {
            var steps = path.Split('/');
            var parent = steps[..^1].Aggregate(module, (node, step) => (int.TryParse(step, out var index) ? node[index] : node[step])!);
            var value = JsonNode.Parse(json);
            if (int.TryParse(steps[^1], out var last))
            {
                parent[last] = value;
            }
            else
            {
                parent[steps[^1]] = value;
            }
        }));

        Assert.Contains(problem, refused, StringComparison.Ordinal);
    }

    [Fact]
    public void Records_that_contain_themselves_are_refused()
    {
        var refused = Refuse(Modules.HelloWorld(module =>
        {
            module.AddType("""{ "id": "$app:A", "kind": "record", "fields": [{ "name": "b", "type": "$app:B" }] }""");
            module.AddType("""{ "id": "$app:B", "kind": "record", "fields": [{ "name": "a", "type": "$app:A" }] }""");
            module.AddType("""{ "id": "$app:C", "kind": "record", "fields": [] }""");
        }));

        Assert.Contains("Type '$app:A' has no finite default instance", refused, StringComparison.Ordinal);
        Assert.Contains("Type '$app:B' has no finite default instance", refused, StringComparison.Ordinal);
        Assert.DoesNotContain("$app:C", refused, StringComparison.Ordinal);
    }

    [Fact]
    public void Two_types_with_one_id_are_refused() =>
        Assert.Equal(
            $"Symbol '{Modules.ConsoleMessage}' is declared more than once.",
            Refuse(Modules.HelloWorld(module => module["types"]!.AsArray().Add(module["types"]![0]!.DeepClone()))));

    /// <summary>S-NEW-1, in an operation that is given a message, whose only data is its text.</summary>
    [Theory]
    [InlineData("""{ "op": "name", "name": "a" }""", "'name' needs a value on the stack.")]
    [InlineData("""1, { "op": "name", "name": "message" }""", "'name' gives the name 'message', which the operation already has.")]
    [InlineData("""1, { "op": "name", "name": "a" }, 1, { "op": "name", "name": "a" }""", "'name' gives the name 'a', which the operation already has.")]
    [InlineData("""{ "op": "named", "name": "a" }""", "'named' uses 'a', which hasn't been given as a name.")]
    [InlineData("""{ "op": "named", "name": "message" }""", "'named' uses 'message', which hasn't been given as a name.")]
    [InlineData("""1, { "op": "change", "places": [{ "name": "a", "path": [] }] }""", "'change' names 'a', which is no place that can be changed.")]
    [InlineData("""{ "op": "input", "name": "message" }, { "op": "name", "name": "a" }, { "op": "input", "name": "message" }, { "op": "change", "places": [{ "name": "a", "path": [] }] }""",
        "'change' names 'a', which is no place that can be changed.")]
    [InlineData("""1, { "op": "name", "name": "a" }, { "op": "input", "name": "message" }, { "op": "change", "places": [{ "name": "a", "path": [] }] }""",
        "'change' received 'rede.console:Console Message' for 'a', which is 'Num'.")]
    [InlineData("""{ "op": "new", "type": "Num", "data": [] }""", "'new' names 'Num', which is not a context or record.")]
    [InlineData("""{ "op": "new", "type": "rede.console:Console Message", "data": [null] }""", "\"data\" has a null entry.")]
    [InlineData("""{ "op": "new", "type": "rede.console:Console Message", "data": ["itself"] }""", "'new' needs 1 value(s) on the stack, but it has 0.")]
    [InlineData("""1, { "op": "new", "type": "rede.console:Console Message", "data": ["title"] }""", "'new' gives 'title', which 'rede.console:Console Message' doesn't have.")]
    [InlineData("""1, { "op": "new", "type": "rede.console:Console Message", "data": ["itself"] }""", "'new' received 'Num' for 'itself', which is 'String'.")]
    [InlineData("""1, 1, { "op": "new", "type": "rede.console:Console Message", "data": ["itself", "itself"] }""", "'new' gives the same data more than once.")]
    public void Wrong_names_and_new_instances_are_refused(string body, string problem) =>
        Assert.Contains(
            problem,
            Refuse(Modules.HelloWorld(module => module.AddOperation($$"""
                { "id": "$app:Try", "parameters": [{ "name": "message", "type": "{{Modules.ConsoleMessage}}" }],
                  "body": [{{body.Replace("1,", Modules.PushNum("1") + ",", StringComparison.Ordinal)}}] }
                """))),
            StringComparison.Ordinal);

    /// <summary>In an operation that is given a message, whose only data is its text.</summary>
    [Theory]
    [InlineData("[]", "'change' has no places.")]
    [InlineData("[null]", "\"places\" has a null entry.")]
    [InlineData("""[{ "name": "message", "path": [null] }]""", "\"path\" has a null entry.")]
    [InlineData("""[{ "name": "other", "path": ["itself"] }]""", "'change' names 'other(itself)', which is no place that can be changed.")]
    [InlineData("""[{ "name": "message", "path": [] }]""", "'change' names 'message', which is no place that can be changed.")]
    [InlineData("""[{ "name": "message", "path": ["title"] }]""", "'change' names 'message(title)', which is no place that can be changed.")]
    [InlineData("""[{ "name": "message", "path": ["itself", "itself"] }]""", "'change' names 'message(itself)(itself)', which is no place that can be changed.")]
    [InlineData("""[{ "name": "message", "path": ["itself"] }]""", "'change' received 'Num' for 'message(itself)', which is 'String'.")]
    [InlineData("""[{ "name": "message", "path": ["itself"] }, { "name": "message", "path": ["itself"] }]""", "'change' needs 2 value(s) on the stack, but it has 1.")]
    public void Changes_that_can_not_be_made_are_refused(string places, string problem) =>
        Assert.Contains(
            problem,
            Refuse(Modules.HelloWorld(module => module.AddOperation($$"""
                { "id": "$app:Change", "parameters": [{ "name": "message", "type": "{{Modules.ConsoleMessage}}" }],
                  "body": [{{Modules.PushNum("1")}}, { "op": "change", "places": {{places}} }] }
                """))),
            StringComparison.Ordinal);

    /// <summary>An input is a context, so it can't be the value of <c>as</c>.</summary>
    [Fact]
    public void An_input_as_the_value_of_as_is_refused() =>
        Assert.Contains(
            $"'as' received '{Modules.ConsoleMessage}', but the primary value of '{Modules.ConsoleMessage}' is 'String'.",
            Refuse(Modules.HelloWorld(module => module.AddOperation($$"""
                { "id": "$app:Again", "parameters": [{ "name": "a", "type": "{{Modules.ConsoleMessage}}" }],
                  "body": [{ "op": "input", "name": "a" }, { "op": "as", "context": "{{Modules.ConsoleMessage}}" }, { "op": "evaluate" }] }
                """))),
            StringComparison.Ordinal);

    /// <summary>S-INIT-2: at most one context of each type can be given.</summary>
    [Fact]
    public void Operations_at_startup_that_require_two_contexts_of_one_type_are_refused() =>
        Assert.Contains(
            "Operation '$app:Output Hello World' occurs when initialized, so it can't require two contexts of one type.",
            Refuse(Modules.HelloWorld(module => module["operations"]![0]!["parameters"] = JsonNode.Parse($$"""
                [{ "name": "a", "type": "{{Modules.ConsoleMessage}}" }, { "name": "b", "type": "{{Modules.ConsoleMessage}}" }]
                """))),
            StringComparison.Ordinal);

    /// <summary>The last colon separates a symbol id's origin from its name, since package ids may have colons of their own.</summary>
    [Fact]
    public void A_capabilitys_id_may_contain_colons()
    {
        var program = Modules.Load(module =>
        {
            module["capabilities"]!.AsArray().Add(JsonNode.Parse("""{ "id": "npm:files", "version": "1.0.0" }"""));
            module.AddOperation("""{ "id": "npm:files:Delete", "isExternal": true }""");
        });

        Assert.Equal("npm:files", SymbolIds.OriginOf(program.Module.Operations[^1].Id));
    }

    [Fact]
    public void Ordering_is_accepted_with_a_warning()
    {
        var program = Modules.Load(module => module["operations"]![0]!["ordering"] =
            JsonNode.Parse($$"""[{ "relation": "before", "operation": "{{Modules.WriteConsoleMessage}}" }]"""));

        Assert.Contains("ordering of operation '$app:Output Hello World' is ignored", Assert.Single(program.Warnings), StringComparison.Ordinal);
    }

    private static string Refuse(byte[] bytecode) =>
        string.Join("\n", Assert.Throws<BytecodeRefusedException>(() => RedeProgram.Load(bytecode)).Problems);
}
