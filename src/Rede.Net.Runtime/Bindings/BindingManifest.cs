using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rede.Net.Runtime.Bindings;

/// <summary>What a binding declares about itself, in <c>rede.binding.json</c>.</summary>
public sealed record BindingManifest
{
    public const string FileName = "rede.binding.json";

    public required int SchemaVersion { get; init; }
    public required string Id { get; init; }
    public required string Version { get; init; }

    /// <summary>The runtime-binding contract it implements.</summary>
    public required int ContractVersion { get; init; }

    /// <summary>The runtime it targets.</summary>
    public required VersionedReference Runtime { get; init; }

    /// <summary>The capability it fulfills.</summary>
    public required VersionedReference Capability { get; init; }

    /// <summary>The symbol ids of the external operations it performs.</summary>
    public required IReadOnlyList<string> Operations { get; init; }

    /// <summary>How the runtime hosts it. Only <c>in-process</c> so far.</summary>
    public required string Hosting { get; init; }

    /// <summary>The assembly to load, relative to the manifest.</summary>
    public required string Entry { get; init; }

    /// <summary>Reads the manifest in a binding's folder.</summary>
    /// <exception cref="BindingLoadException">There is no readable manifest.</exception>
    public static BindingManifest Read(string folder)
    {
        var path = Path.Combine(folder, FileName);
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(path), BindingJsonContext.Default.BindingManifest)
                ?? throw new JsonException("it is null.");
        }
        catch (Exception exception) when (exception is DirectoryNotFoundException or FileNotFoundException)
        {
            throw new BindingLoadException($"There is no binding in '{folder}': {FileName} wasn't found.", exception);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            throw new BindingLoadException($"The binding manifest '{path}' can't be read: {exception.Message}", exception);
        }
    }
}

/// <summary>Something named by id, with the range of its versions that will do (see <see cref="VersionRange"/>).</summary>
public sealed record VersionedReference
{
    public required string Id { get; init; }
    public required string Versions { get; init; }
}

[JsonSerializable(typeof(BindingManifest))]
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    RespectNullableAnnotations = true)]
internal sealed partial class BindingJsonContext : JsonSerializerContext;
