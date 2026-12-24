using System.Globalization;
using System.Numerics;
using Rede.Net.Bindings;
using Rede.Net.Runtime.Bytecode;

namespace Rede.Net.Runtime.Execution;

/// <summary>A context instance: the unit of state that can be evaluated (S-MODEL-1).</summary>
internal sealed record ContextInstance(string Context, DataObject Value);

/// <summary>Creates values and instances. Every instance gets values of its own, never ones shared with another.</summary>
internal sealed class InstanceFactory(IReadOnlyDictionary<string, BytecodeType> types)
{
    /// <summary><c>value as Context</c> (S-AS-1).</summary>
    public ContextInstance CreateContext(string contextId, DataValue primary) => new(contextId, Create(types[contextId], primary));

    public static DataValue CreateConstant(BytecodeValue constant) => constant.Type switch
    {
        BuiltInTypes.Int => new IntegerValue(BigInteger.Parse(constant.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)),
        BuiltInTypes.String => new TextValue(constant.Value),
        _ => throw new ArgumentException($"'{constant.Type}' is not a built-in type.", nameof(constant)),
    };

    /// <summary>Creates an instance with every value at its effective default (S-STATE-1), except a given primary value.</summary>
    private DataObject Create(BytecodeType type, DataValue? primary = null) =>
        new([.. type.Fields.Select(field => KeyValuePair.Create(field.Name, field switch
        {
            { IsPrimary: true } when primary is not null => primary,
            { Default: { } constant } => CreateConstant(constant),
            _ => Create(types[field.Type]),
        }))]);
}
