using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rede.Net.Runtime.Bytecode;

[JsonSerializable(typeof(BytecodeModule))]
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    AllowOutOfOrderMetadataProperties = true,
    RespectNullableAnnotations = true)]
internal sealed partial class BytecodeJsonContext : JsonSerializerContext;

/// <summary>
/// Decodes the version-0 (JSON) encoding of <c>.redebc</c>. Another encoding of the same model needs only another
/// reader. Contents aren't checked here; see <see cref="BytecodeValidator"/>.
/// </summary>
internal static class BytecodeReader
{
    private const string FormatName = "redebc";

    /// <exception cref="BytecodeRefusedException">The data isn't bytecode of a version this runtime runs.</exception>
    public static BytecodeModule Read(ReadOnlyMemory<byte> utf8Json)
    {
        if (utf8Json.Span.StartsWith(Encoding.UTF8.Preamble))
        {
            utf8Json = utf8Json[Encoding.UTF8.Preamble.Length..];
        }

        try
        {
            using var document = JsonDocument.Parse(utf8Json);
            CheckHeader(document.RootElement);
            var module = document.RootElement.Deserialize(BytecodeJsonContext.Default.BytecodeModule)!;
            CheckNoNullEntries(module);
            return module;
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException)
        {
            throw new BytecodeRefusedException($"It isn't valid Rede bytecode: {exception.Message}");
        }
    }

    private static void CheckHeader(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("format", out var format)
            || format.ValueKind != JsonValueKind.String
            || format.GetString() != FormatName)
        {
            throw new BytecodeRefusedException($"It isn't Rede bytecode: \"format\" is not \"{FormatName}\".");
        }

        if (!root.TryGetProperty("bytecodeVersion", out var version))
        {
            throw new BytecodeRefusedException("It has no \"bytecodeVersion\".");
        }

        if (version.ValueKind != JsonValueKind.Number
            || !version.TryGetInt32(out var number)
            || !RuntimeInfo.BytecodeVersions.Contains(number))
        {
            throw new BytecodeRefusedException(
                $"Its bytecode version is {version.GetRawText()}, but this runtime runs version {string.Join(", ", RuntimeInfo.BytecodeVersions)}.");
        }

        // Before decoding, which would only say that it doesn't know some instruction of a newer language.
        if (root.TryGetProperty("languageVersion", out var language)
            && language.ValueKind == JsonValueKind.String
            && WithThreeParts(language.GetString()!) is var languageVersion
            && !RuntimeInfo.LanguageVersions.Contains(languageVersion))
        {
            throw new BytecodeRefusedException(
                $"The program is written in Rede {languageVersion}, but this runtime supports {string.Join(" and ", RuntimeInfo.LanguageVersions)}.");
        }
    }

    /// <summary>Language versions had two parts at first, and <c>0.2</c> is the same version as <c>0.2.0</c>.</summary>
    private static string WithThreeParts(string languageVersion) =>
        languageVersion.Split('.') is [var major, var minor] && IsNumber(major) && IsNumber(minor) ? $"{languageVersion}.0" : languageVersion;

    private static bool IsNumber(string part) => part.Length > 0 && part.All(char.IsAsciiDigit);

    /// <summary>The serializer rejects null properties, but lets null through as an entry of a list.</summary>
    private static void CheckNoNullEntries(BytecodeModule module)
    {
        Check(module.Capabilities, "capabilities");
        Check(module.Types, "types");
        foreach (var type in module.Types)
        {
            Check(type.Fields, "fields");
        }

        Check(module.Operations, "operations");
        foreach (var operation in module.Operations)
        {
            Check(operation.Parameters, "parameters");
            Check(operation.Qualifications, "qualifications");
            foreach (var condition in operation.Qualifications.OfType<ConditionQualification>())
            {
                CheckInstructions(condition.Values, "values");
            }

            Check(operation.Ordering, "ordering");
            CheckInstructions(operation.Body, "body");
        }

        if (module.Debug is { } debug)
        {
            Check(debug.Documents, "documents");
            Check(debug.Symbols, "symbols");
            foreach (var symbol in debug.Symbols)
            {
                Check(symbol.Conditions ?? [], "conditions");
            }
        }

        static void CheckInstructions(IReadOnlyList<BytecodeInstruction> instructions, string name)
        {
            Check(instructions, name);
            foreach (var created in instructions.OfType<NewInstruction>())
            {
                Check(created.Data, "data");
            }

            foreach (var change in instructions.OfType<ChangeInstruction>())
            {
                Check(change.Places, "places");
                foreach (var place in change.Places)
                {
                    Check(place.Path, "path");
                }
            }
        }

        static void Check<T>(IReadOnlyList<T> entries, string name)
            where T : class
        {
            if (entries.Any(entry => entry is null))
            {
                throw new BytecodeRefusedException($"It isn't valid Rede bytecode: \"{name}\" has a null entry.");
            }
        }
    }
}
