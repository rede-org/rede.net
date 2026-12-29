using System.Text;
using System.Text.Json;
using Rede.Net.Bindings;
using Rede.Net.Runtime.Bytecode;
using Rede.Net.Runtime.Tracing;

namespace Rede.Net.Runtime.Execution;

/// <summary>
/// The contexts that an application is started with (S-INIT-2), at most one of each type. They have been checked against
/// the program that they were read for, and have all of their data.
/// </summary>
public sealed class StartingContexts
{
    private StartingContexts(IReadOnlyList<ContextData> contexts) => Contexts = contexts;

    public static StartingContexts None { get; } = new([]);

    /// <summary>In the order given. Each run makes instances of its own from them, so one run can't affect another.</summary>
    internal IReadOnlyList<ContextData> Contexts { get; }

    /// <summary>
    /// Reads a JSON object with a property for each context, named by symbol id. Its value has the data to set, in the
    /// shape that bindings receive. Data that are left out have their defaults.
    /// </summary>
    /// <exception cref="ContextsRefusedException">The application must not start with these contexts.</exception>
    public static StartingContexts Read(ReadOnlyMemory<byte> utf8Json, RedeProgram program)
    {
        if (utf8Json.Span.StartsWith(Encoding.UTF8.Preamble))
        {
            utf8Json = utf8Json[Encoding.UTF8.Preamble.Length..];
        }

        // Records have no limit on nesting, so their data doesn't either.
        var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = int.MaxValue };
        try
        {
            using var document = JsonDocument.Parse(utf8Json, options);
            var reader = new Reader(program);
            reader.Read(document.RootElement);
            return reader.Problems.Count == 0 ? new(reader.Contexts) : throw new ContextsRefusedException(reader.Problems);
        }
        catch (JsonException exception)
        {
            throw new ContextsRefusedException([$"They aren't valid JSON: {exception.Message}"]);
        }
        catch (InvalidOperationException)
        {
            // The JSON library finds such text only when it is used.
            throw new ContextsRefusedException(["They have text that isn't valid Unicode."]);
        }
    }

    /// <summary>
    /// Checks everything and finds every problem. Problems name what is wrong but never its value, which may be a secret.
    /// </summary>
    private sealed class Reader(RedeProgram program)
    {
        private readonly InstanceFactory _instances = new(program.Types);

        /// <summary>The context being read, and the records inside it that lead to where the reader is.</summary>
        private readonly Stack<OpenObject> _open = [];

        public List<ContextData> Contexts { get; } = [];

        public List<string> Problems { get; } = [];

        public void Read(JsonElement root)
        {
            if (root.ValueKind != JsonValueKind.Object)
            {
                Problems.Add("They have to be an object with a property for each context.");
                return;
            }

            var given = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in root.EnumerateObject())
            {
                var context = property.Name;
                if (!given.Add(context))
                {
                    Problems.Add($"'{context}' is given more than once.");
                }
                else if (program.Types.GetValueOrDefault(context) is not { Kind: BytecodeTypeKind.Context } type)
                {
                    Problems.Add($"'{context}' is not a context of the program.");
                }
                else if (property.Value.ValueKind != JsonValueKind.Object)
                {
                    Problems.Add($"'{context}' has to be an object with its data.");
                }
                else
                {
                    Contexts.Add(new(context, ReadData(type, property.Value)));
                }
            }
        }

        /// <summary>Records can be nested deeper than calls can be, so those in progress are kept in a list instead.</summary>
        private DataObject ReadData(BytecodeType context, JsonElement json)
        {
            _open.Push(new(context.Id, context, json.EnumerateObject()));
            while (true)
            {
                var current = _open.Peek();
                if (current.Left.MoveNext())
                {
                    ReadField(current, current.Left.Current);
                    continue;
                }

                _open.Pop();
                var data = _instances.CreateData(current.Type.Id, current.Given);
                if (!_open.TryPeek(out var outer))
                {
                    return data;
                }

                outer.Given[current.Name] = data;
            }
        }

        private void ReadField(OpenObject current, JsonProperty property)
        {
            var name = property.Name;
            if (current.Type.Fields.FirstOrDefault(field => field.Name == name) is not { } field)
            {
                Problems.Add($"'{Where()}' has no data named '{name}'.");
            }
            else if (!current.Seen.Add(name))
            {
                Problems.Add($"'{Where()}({name})' is given more than once.");
            }
            else
            {
                switch (field.Type, property.Value.ValueKind)
                {
                    case (BuiltInTypes.String, JsonValueKind.String):
                        current.Given[name] = new TextValue(property.Value.GetString()!);
                        break;
                    case (BuiltInTypes.Num, JsonValueKind.Number):
                        // From its text, since the JSON library's own numbers would lose digits.
                        if (Number.TryParse(property.Value.GetRawText(), out var number))
                        {
                            current.Given[name] = new NumberValue(number);
                        }
                        else
                        {
                            Problems.Add($"'{Where()}({name})' has an exponent, but a Num is written without one.");
                        }

                        break;
                    case (BuiltInTypes.String or BuiltInTypes.Num, var kind):
                        Problems.Add($"'{Where()}({name})' is {Describe(kind)}, but has to be a {field.Type}.");
                        break;
                    case (_, JsonValueKind.Object):
                        _open.Push(new(name, program.Types[field.Type], property.Value.EnumerateObject()));
                        break;
                    case (_, var kind):
                        Problems.Add($"'{Where()}({name})' is {Describe(kind)}, but has to be an object with the data of '{field.Type}'.");
                        break;
                }
            }
        }

        /// <summary>The context or record being read, such as <c>$app:Segment(start)</c>.</summary>
        private string Where() => string.Concat(_open.Reverse().Select((open, depth) => depth == 0 ? open.Name : $"({open.Name})"));

        private static string Describe(JsonValueKind kind) => kind switch
        {
            JsonValueKind.String => "text",
            JsonValueKind.Number => "a number",
            JsonValueKind.True or JsonValueKind.False => "true or false",
            JsonValueKind.Null => "null",
            JsonValueKind.Array => "a list",
            _ => "an object",
        };
    }

    private sealed class OpenObject(string name, BytecodeType type, JsonElement.ObjectEnumerator left)
    {
        /// <summary>A field, so that the enumerator, a struct, is advanced and not a copy of it.</summary>
        public JsonElement.ObjectEnumerator Left = left;

        public string Name { get; } = name;
        public BytecodeType Type { get; } = type;
        public HashSet<string> Seen { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, DataValue> Given { get; } = new(StringComparer.Ordinal);
    }
}

/// <summary>Contexts that a program can't be started with, with every reason found.</summary>
public sealed class ContextsRefusedException(IReadOnlyList<string> problems) : Exception(string.Join("\n", problems))
{
    public IReadOnlyList<string> Problems { get; } = problems;
}
