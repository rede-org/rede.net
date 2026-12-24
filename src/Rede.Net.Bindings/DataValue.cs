using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Rede.Net.Bindings;

/// <summary>
/// A Rede value as plain data, in a shape that can also cross a process boundary as JSON: a string, an integer, or an
/// object of named values. Values never change.
/// </summary>
public abstract class DataValue
{
    private protected DataValue()
    {
    }
}

/// <summary>A <c>String</c>.</summary>
public sealed class TextValue(string value) : DataValue
{
    public string Value { get; } = value;
}

/// <summary>An <c>Int</c>. The language doesn't fix its range yet, so it has none here and nothing is truncated.</summary>
public sealed class IntegerValue(BigInteger value) : DataValue
{
    public BigInteger Value { get; } = value;
}

/// <summary>The data of a context or record, or a call's arguments: named values in declaration order.</summary>
public sealed class DataObject(IReadOnlyList<KeyValuePair<string, DataValue>> fields) : DataValue
{
    public IReadOnlyList<KeyValuePair<string, DataValue>> Fields { get; } = fields;

    /// <summary>The value named <paramref name="name"/>; a context's primary value is named <c>itself</c>.</summary>
    /// <exception cref="KeyNotFoundException">There is no such value.</exception>
    public DataValue this[string name] => TryGet(name, out var value)
        ? value
        : throw new KeyNotFoundException($"There is no value named '{name}'.");

    /// <summary>The String named <paramref name="name"/>.</summary>
    public string GetText(string name) => Get<TextValue>(name, "a String").Value;

    /// <summary>The Int named <paramref name="name"/>.</summary>
    public BigInteger GetInteger(string name) => Get<IntegerValue>(name, "an Int").Value;

    /// <summary>The context or record named <paramref name="name"/>.</summary>
    public DataObject GetObject(string name) => Get<DataObject>(name, "a context or record");

    public bool TryGet(string name, [NotNullWhen(true)] out DataValue? value)
    {
        foreach (var field in Fields)
        {
            if (field.Key == name)
            {
                value = field.Value;
                return true;
            }
        }

        value = null;
        return false;
    }

    private T Get<T>(string name, string expected)
        where T : DataValue =>
        this[name] as T ?? throw new InvalidOperationException($"The value named '{name}' is not {expected}.");
}
