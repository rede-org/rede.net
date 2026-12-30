using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace Rede.Net.Runtime.Bytecode;

// The .redebc model, as Rede.Compiler's .dev/Reference/Bytecode.md specifies it. Everything is referred to by symbol id,
// "<origin>:<name>", such as "rede.console:Console Message".
//
// Optional properties with a default use { get; set; } = default: the JSON source generator assigns the type's default
// to absent init-only properties, discarding the initializer.

/// <summary>A compiled Rede program: the root of a <c>.redebc</c> file.</summary>
public sealed record BytecodeModule
{
    public required int IrVersion { get; init; }
    public required string LanguageVersion { get; init; }
    public IReadOnlyList<BytecodeCapability> Capabilities { get; set; } = [];
    public IReadOnlyList<BytecodeType> Types { get; set; } = [];
    public IReadOnlyList<BytecodeOperation> Operations { get; set; } = [];

    /// <summary>Maps the module back to source. Absent when compiled without debug information.</summary>
    public BytecodeDebug? Debug { get; init; }
}

/// <summary>A capability the program uses.</summary>
public sealed record BytecodeCapability
{
    public required string Id { get; init; }
    public required string Version { get; init; }
}

[JsonConverter(typeof(JsonStringEnumConverter<BytecodeTypeKind>))]
public enum BytecodeTypeKind
{
    [JsonStringEnumMemberName("context")] Context,
    [JsonStringEnumMemberName("record")] Record,
}

/// <summary>A context (evaluable state) or a record (plain data).</summary>
public sealed record BytecodeType
{
    public required string Id { get; init; }
    public required BytecodeTypeKind Kind { get; init; }
    public IReadOnlyList<BytecodeField> Fields { get; set; } = [];
}

/// <summary>A data value of a context or record.</summary>
public sealed record BytecodeField
{
    public required string Name { get; init; }

    /// <summary>A built-in type (<see cref="BuiltInTypes"/>) or a record's symbol id.</summary>
    public required string Type { get; init; }

    public bool IsPrimary { get; set; }

    /// <summary>The effective default. Absent for a record type, meaning that record's own default instance.</summary>
    public BytecodeValue? Default { get; init; }
}

/// <summary>A constant of a built-in type, in canonical text form.</summary>
public sealed record BytecodeValue
{
    public required string Type { get; init; }
    public required string Value { get; init; }
}

/// <summary>The types that the language itself has.</summary>
public static class BuiltInTypes
{
    public const string Num = "Num";

    [SuppressMessage("Naming", "CA1720", Justification = "The Rede type's name.")]
    public const string String = "String";

    public static bool IsBuiltIn(string type) => type is Num or String;
}

public sealed record BytecodeOperation
{
    public required string Id { get; init; }

    /// <summary>The contexts the operation requires, in declaration order.</summary>
    public IReadOnlyList<BytecodeParameter> Parameters { get; set; } = [];

    public IReadOnlyList<BytecodeQualification> Qualifications { get; set; } = [];
    public IReadOnlyList<BytecodeOrdering> Ordering { get; set; } = [];

    /// <summary>True when a binding performs the operation (S-CAP-1).</summary>
    public bool IsExternal { get; set; }

    /// <summary>Instructions, run in order on an operand stack that is empty at the start and the end.</summary>
    public IReadOnlyList<BytecodeInstruction> Body { get; set; } = [];

    /// <summary>Whether the operation occurs when the application starts (S-INIT-1).</summary>
    [JsonIgnore]
    public bool IsWhenInitialized => Qualifications.Any(qualification => qualification is WhenInitializedQualification);
}

public sealed record BytecodeParameter
{
    public required string Name { get; init; }

    /// <summary>A context's symbol id.</summary>
    public required string Type { get; init; }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(WhenInitializedQualification), "whenInitialized")]
[JsonDerivedType(typeof(ConditionQualification), "condition")]
public abstract record BytecodeQualification;

/// <summary><c>when initialized</c> (S-INIT-1).</summary>
public sealed record WhenInitializedQualification : BytecodeQualification;

/// <summary><c>when count &gt; 0</c> (S-WHEN-1): a comparison of two values that must hold, or must not.</summary>
public sealed record ConditionQualification : BytecodeQualification
{
    /// <summary>Whether the comparison must not hold.</summary>
    public bool Negated { get; set; }

    /// <summary>One of <see cref="Comparisons"/>.</summary>
    public required string Comparison { get; init; }

    /// <summary>
    /// Instructions that start with an empty stack and leave the left value and then the right. They have no effects.
    /// </summary>
    public required IReadOnlyList<BytecodeInstruction> Values { get; init; }
}

public static class Comparisons
{
    public const string Equal = "equal";
    public const string Less = "less";
    public const string Greater = "greater";
    public const string LessOrEqual = "lessOrEqual";
    public const string GreaterOrEqual = "greaterOrEqual";

    public static bool IsKnown(string name) => name is Equal or Less or Greater or LessOrEqual or GreaterOrEqual;

    /// <summary>Whether a known comparison can compare two values of a type. Text can only be equal or not.</summary>
    public static bool CanCompare(string name, string type) => type == BuiltInTypes.Num || (type == BuiltInTypes.String && name == Equal);
}

public sealed record BytecodeOrdering
{
    /// <summary><c>before</c> or <c>after</c>.</summary>
    public required string Relation { get; init; }

    public required string Operation { get; init; }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "op")]
[JsonDerivedType(typeof(PushInstruction), "push")]
[JsonDerivedType(typeof(InputInstruction), "input")]
[JsonDerivedType(typeof(NamedInstruction), "named")]
[JsonDerivedType(typeof(NewInstruction), "new")]
[JsonDerivedType(typeof(ReadInstruction), "read")]
[JsonDerivedType(typeof(OperatorInstruction), "operator")]
[JsonDerivedType(typeof(NegativeInstruction), "negative")]
[JsonDerivedType(typeof(ConvertInstruction), "convert")]
[JsonDerivedType(typeof(TextInstruction), "text")]
[JsonDerivedType(typeof(AsInstruction), "as")]
[JsonDerivedType(typeof(NameInstruction), "name")]
[JsonDerivedType(typeof(ChangeInstruction), "change")]
[JsonDerivedType(typeof(EvaluateInstruction), "evaluate")]
[JsonDerivedType(typeof(EvaluateTogetherInstruction), "evaluateTogether")]
public abstract record BytecodeInstruction;

/// <summary>Pushes a constant. Stack: … → …, value.</summary>
public sealed record PushInstruction : BytecodeInstruction
{
    public required BytecodeValue Value { get; init; }
}

/// <summary>
/// A parameter's name used as a value (S-INPUT-1): pushes the very instance the operation was given for it. Stack:
/// … → …, instance.
/// </summary>
public sealed record InputInstruction : BytecodeInstruction
{
    /// <summary>The name of one of the operation's own parameters.</summary>
    public required string Name { get; init; }
}

/// <summary>
/// A name used as a value (S-NEW-1): pushes what has the name, as it is at that moment. A context is that instance itself.
/// Stack: … → …, value.
/// </summary>
public sealed record NamedInstruction : BytecodeInstruction
{
    /// <summary>One that a <see cref="NameInstruction"/> gave earlier in the body.</summary>
    public required string Name { get; init; }
}

/// <summary>
/// <c>Type [name[value]]</c> (S-NEW-1): a new instance with these data, and the rest at their defaults. The values were
/// pushed in the order of <see cref="Data"/>. Stack: …, value 1, …, value n → …, instance.
/// </summary>
public sealed record NewInstruction : BytecodeInstruction
{
    /// <summary>A context's or record's symbol id.</summary>
    public required string Type { get; init; }

    /// <summary>The names of the fields that are given, possibly none.</summary>
    public required IReadOnlyList<string> Data { get; init; }
}

/// <summary>
/// <c>value(name)</c> (S-DATA-1): the data of that name in a context or record, as it is at that moment. Stack:
/// …, instance → …, value.
/// </summary>
public sealed record ReadInstruction : BytecodeInstruction
{
    /// <summary>The field's name; <c>itself</c> for the primary value.</summary>
    public required string Name { get; init; }
}

/// <summary>
/// <c>a + b</c> and the other operators (S-NUM-2, S-TEXT-1). A context or record on the left takes part with its primary value,
/// and gives a new instance with the result in its place (S-NUM-3). Stack: …, left, right → …, result.
/// </summary>
public sealed record OperatorInstruction : BytecodeInstruction
{
    /// <summary>One of <see cref="Operators"/>.</summary>
    public required string Operator { get; init; }

    /// <summary>The type of the left value, and so of the result.</summary>
    public required string Type { get; init; }
}

public static class Operators
{
    public const string Add = "add";
    public const string Subtract = "subtract";
    public const string Multiply = "multiply";
    public const string Divide = "divide";
    public const string Remainder = "remainder";

    /// <summary><c>+</c> on text: the left text and then the right.</summary>
    public const string Join = "join";

    /// <summary>The built-in type that an operator works on, or null if there is no such operator.</summary>
    public static string? OperandType(string name) => name switch
    {
        Add or Subtract or Multiply or Divide or Remainder => BuiltInTypes.Num,
        Join => BuiltInTypes.String,
        _ => null,
    };
}

/// <summary><c>-a</c> (S-NUM-2, S-NUM-3). Stack: …, value → …, result.</summary>
public sealed record NegativeInstruction : BytecodeInstruction
{
    /// <summary>The type of the value, and so of the result.</summary>
    public required string Type { get; init; }
}

/// <summary><c>number to String</c> (S-TO-1). Stack: …, number → …, text.</summary>
public sealed record ConvertInstruction : BytecodeInstruction
{
    /// <summary>What the number becomes: a <c>String</c>, the only possibility so far.</summary>
    public required string Type { get; init; }
}

/// <summary>
/// <c>"a \(b) c"</c> (S-TEXT-1): joins texts in the order they were pushed. Stack: …, part 1, …, part n → …, text.
/// </summary>
public sealed record TextInstruction : BytecodeInstruction
{
    /// <summary>How many parts the text has: at least 1.</summary>
    public required int Count { get; init; }
}

/// <summary><c>value as Type</c> (S-AS-1). Stack: …, value → …, instance.</summary>
public sealed record AsInstruction : BytecodeInstruction
{
    /// <summary>A context's or record's symbol id. The name is from when it could only be a context.</summary>
    public required string Context { get; init; }
}

/// <summary>
/// <c>name is value</c> (S-NEW-1): names a value until the operation has finished. Stack: …, value → ….
/// </summary>
public sealed record NameInstruction : BytecodeInstruction
{
    /// <summary>A body gives each name once, and never one of the operation's parameters.</summary>
    public required string Name { get; init; }
}

/// <summary>
/// <c>target is value</c> (S-DATA-2): sets the places from the first to the last, each to the value that was pushed for
/// it. Stack: …, value 1, …, value n → ….
/// </summary>
public sealed record ChangeInstruction : BytecodeInstruction
{
    /// <summary>At least one.</summary>
    public required IReadOnlyList<BytecodePlace> Places { get; init; }
}

/// <summary>Data that can be changed, such as <c>segment(start)(x)</c>.</summary>
public sealed record BytecodePlace
{
    /// <summary>What the data are in: one of the operation's own parameters, or a name it gave earlier.</summary>
    public required string Name { get; init; }

    /// <summary>
    /// The names of the fields that lead to the data, from the outside in. Empty for a named number, text or record that is
    /// replaced as a whole.
    /// </summary>
    public required IReadOnlyList<string> Path { get; init; }

    public override string ToString() => Name + string.Concat(Path.Select(name => $"({name})"));
}

/// <summary><c>evaluate</c> (S-EVAL-1). Stack: …, instance → ….</summary>
public sealed record EvaluateInstruction : BytecodeInstruction;

/// <summary>
/// <c>evaluate &lt;a, b&gt;</c> (S-EVAL-2). The instances were pushed in the order written. Stack: …, instance 1, …,
/// instance n → ….
/// </summary>
public sealed record EvaluateTogetherInstruction : BytecodeInstruction
{
    /// <summary>How many contexts are evaluated together: at least 2.</summary>
    public required int Count { get; init; }
}

/// <summary>Maps declarations and instructions to source. Never changes behavior.</summary>
public sealed record BytecodeDebug
{
    public IReadOnlyList<BytecodeDocument> Documents { get; set; } = [];
    public IReadOnlyList<BytecodeSymbol> Symbols { get; set; } = [];
}

public sealed record BytecodeDocument
{
    public required string Path { get; init; }
}

public sealed record BytecodeSymbol
{
    public required string Id { get; init; }
    public BytecodeLocation? Location { get; init; }

    /// <summary>Each body instruction's location, by index; null where there is none.</summary>
    public IReadOnlyList<BytecodeLocation?> Instructions { get; set; } = [];

    /// <summary>One entry for each of the operation's conditions, in order. Absent if there are none.</summary>
    public IReadOnlyList<BytecodeConditionLocations>? Conditions { get; init; }
}

/// <summary>Where a condition and each of its <see cref="ConditionQualification.Values"/> start.</summary>
public sealed record BytecodeConditionLocations
{
    public BytecodeLocation? Location { get; init; }
    public IReadOnlyList<BytecodeLocation?> Instructions { get; set; } = [];
}

/// <summary>Where something starts in a document: 1-based, with columns in UTF-16 code units.</summary>
public sealed record BytecodeLocation
{
    public required int Document { get; init; }
    public required int StartLine { get; init; }
    public required int StartColumn { get; init; }
}
