using Rede.Net.Bindings;
using Rede.Net.Runtime.Bytecode;

namespace Rede.Net.Runtime.Execution;

/// <summary>
/// A context instance: the unit of state that can be evaluated (S-MODEL-1). An operation is given the instance itself,
/// never a copy (S-INPUT-1), so this is a class: it is equal only to itself, and can't be copied using <c>with</c>.
/// Whoever has it sees every change to its data. Anything that must not, such as a trace event, takes the data instead.
/// </summary>
internal sealed class ContextInstance(string context, DataObject data)
{
    /// <summary>The context's symbol id.</summary>
    public string Context { get; } = context;

    /// <summary>
    /// The data it has now. Values never change, so a change (S-DATA-2) replaces them. That also makes giving a record
    /// the same as copying it (S-DATA-3).
    /// </summary>
    public DataObject Data { get; set; } = data;
}

/// <summary>Creates values and instances. Every instance gets values of its own, never ones shared with another.</summary>
internal sealed class InstanceFactory(IReadOnlyDictionary<string, BytecodeType> types)
{
    /// <summary>
    /// A new instance with the data given, by name, and defaults for the rest (S-NEW-1, S-STATE-1): a
    /// <see cref="ContextInstance"/>, or a record's <see cref="DataObject"/>.
    /// </summary>
    public object Create(string typeId, IReadOnlyDictionary<string, DataValue> given)
    {
        var data = CreateData(typeId, given);
        return types[typeId].Kind == BytecodeTypeKind.Context ? new ContextInstance(typeId, data) : data;
    }

    /// <summary>The data of such an instance.</summary>
    public DataObject CreateData(string typeId, IReadOnlyDictionary<string, DataValue> given) => Create(types[typeId], given);

    /// <summary><c>value as Type</c> (S-AS-1).</summary>
    public object CreateWithPrimary(string typeId, DataValue primary) =>
        Create(typeId, new Dictionary<string, DataValue>(StringComparer.Ordinal) { [PrimaryName(typeId)] = primary });

    /// <summary>
    /// A new instance with another primary value, and the other data of <paramref name="original"/> (S-NUM-3). Values
    /// can't change, so the two can hold the same ones.
    /// </summary>
    public object CreateWithOtherPrimary(string typeId, DataObject original, DataValue primary)
    {
        var type = types[typeId];
        var data = With(original, PrimaryName(typeId), primary);
        return type.Kind == BytecodeTypeKind.Context ? new ContextInstance(typeId, data) : data;
    }

    /// <summary>
    /// Data with one value replaced, which the path leads to from the outside in. Everything beside the path is the same as
    /// in the original. An empty path leads to the original itself, which can then be a number or text too. Records can be nested deeper than calls can be, so this goes down the path and back up in loops.
    /// </summary>
    public static DataValue Replace(DataValue original, IReadOnlyList<string> path, DataValue value)
    {
        var outer = new DataObject[path.Count];
        var inner = original;
        for (var level = 0; level < path.Count; level++)
        {
            outer[level] = (DataObject)inner;
            inner = outer[level][path[level]];
        }

        for (var level = path.Count - 1; level >= 0; level--)
        {
            value = With(outer[level], path[level], value);
        }

        return value;
    }

    private static DataObject With(DataObject original, string name, DataValue value) =>
        new([.. original.Fields.Select(field => field.Key == name ? new(name, value) : field)]);

    /// <summary>The primary value of a context or record.</summary>
    public DataValue PrimaryOf(string typeId, DataObject data) => data[PrimaryName(typeId)];

    private string PrimaryName(string typeId) => types[typeId].Fields.First(field => field.IsPrimary).Name;

    public static DataValue CreateConstant(BytecodeValue constant) => constant.Type switch
    {
        BuiltInTypes.Num => new NumberValue(Number.Parse(constant.Value)),
        BuiltInTypes.String => new TextValue(constant.Value),
        _ => throw new ArgumentException($"'{constant.Type}' is not a built-in type.", nameof(constant)),
    };

    /// <summary>
    /// Creates an instance with every value at its effective default (S-STATE-1), except those that are given. Records
    /// can be nested deeper than the thread's stack allows calls to be, so those in progress are kept in a list instead.
    /// </summary>
    private DataObject Create(BytecodeType type, IReadOnlyDictionary<string, DataValue> given)
    {
        var open = new Stack<(BytecodeType Type, List<KeyValuePair<string, DataValue>> Values)>();
        open.Push((type, []));
        while (true)
        {
            var (current, values) = open.Peek();
            if (values.Count < current.Fields.Count)
            {
                var field = current.Fields[values.Count];
                if (open.Count == 1 && given.TryGetValue(field.Name, out var value))
                {
                    values.Add(new(field.Name, value));
                }
                else if (field.Default is { } constant)
                {
                    values.Add(new(field.Name, CreateConstant(constant)));
                }
                else
                {
                    open.Push((types[field.Type], []));
                }

                continue;
            }

            open.Pop();
            var created = new DataObject(values);
            if (!open.TryPeek(out var outer))
            {
                return created;
            }

            outer.Values.Add(new(outer.Type.Fields[outer.Values.Count].Name, created));
        }
    }
}
