using Rede.Net.Bindings;
using Rede.Net.Runtime.Bytecode;

namespace Rede.Net.Runtime.Execution;

/// <summary>
/// A context instance: the unit of state that can be evaluated (S-MODEL-1). An operation is given the instance itself,
/// never a copy (S-INPUT-1), so this is a class: it is equal only to itself, and can't be copied using <c>with</c>.
/// </summary>
public sealed class ContextInstance(string context, DataObject value)
{
    /// <summary>The context's symbol id.</summary>
    public string Context { get; } = context;

    public DataObject Value { get; } = value;
}

/// <summary>Creates values and instances. Every instance gets values of its own, never ones shared with another.</summary>
internal sealed class InstanceFactory(IReadOnlyDictionary<string, BytecodeType> types)
{
    /// <summary><c>value as Type</c> (S-AS-1): a <see cref="ContextInstance"/>, or a record's <see cref="DataObject"/>.</summary>
    public object CreateWithPrimary(string typeId, DataValue primary)
    {
        var type = types[typeId];
        var data = Create(type, primary);
        return type.Kind == BytecodeTypeKind.Context ? new ContextInstance(typeId, data) : data;
    }

    /// <summary>
    /// A new instance with another primary value, and the other data of <paramref name="original"/> (S-NUM-3). Values
    /// can't change, so the two can hold the same ones.
    /// </summary>
    public object CreateWithOtherPrimary(string typeId, DataObject original, DataValue primary)
    {
        var type = types[typeId];
        var name = type.Fields.First(field => field.IsPrimary).Name;
        var data = new DataObject([.. original.Fields.Select(field => field.Key == name ? new(name, primary) : field)]);
        return type.Kind == BytecodeTypeKind.Context ? new ContextInstance(typeId, data) : data;
    }

    /// <summary>The primary value of a context or record.</summary>
    public DataValue PrimaryOf(string typeId, DataObject data) => data[types[typeId].Fields.First(field => field.IsPrimary).Name];

    public static DataValue CreateConstant(BytecodeValue constant) => constant.Type switch
    {
        BuiltInTypes.Num => new NumberValue(Number.Parse(constant.Value)),
        BuiltInTypes.String => new TextValue(constant.Value),
        _ => throw new ArgumentException($"'{constant.Type}' is not a built-in type.", nameof(constant)),
    };

    /// <summary>
    /// Creates an instance with every value at its effective default (S-STATE-1), except a given primary value. Records
    /// can be nested deeper than the thread's stack allows calls to be, so those in progress are kept in a list instead.
    /// </summary>
    private DataObject Create(BytecodeType type, DataValue? primary = null)
    {
        var open = new Stack<(BytecodeType Type, List<KeyValuePair<string, DataValue>> Values)>();
        open.Push((type, []));
        while (true)
        {
            var (current, values) = open.Peek();
            if (values.Count < current.Fields.Count)
            {
                var field = current.Fields[values.Count];
                if (field.IsPrimary && open.Count == 1 && primary is not null)
                {
                    values.Add(new(field.Name, primary));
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
