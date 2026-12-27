using System.Diagnostics.CodeAnalysis;
using Rede.Net.Bindings;
using Rede.Net.Runtime.Bytecode;

namespace Rede.Net.Runtime.Bindings;

/// <summary>The bindings one program runs with: exactly those the caller chose, checked against the program.</summary>
public sealed class BindingSet
{
    private readonly Dictionary<string, (string BindingId, ICapabilityBinding Binding)> _byOperation;

    private BindingSet(Dictionary<string, (string, ICapabilityBinding)> byOperation, IReadOnlyList<string> warnings)
    {
        _byOperation = byOperation;
        Warnings = warnings;
    }

    /// <summary>Things worth telling the user that don't stop the program, such as external operations nothing performs.</summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>Checks every declaration, then creates the implementations.</summary>
    /// <exception cref="BindingLoadException">A binding doesn't fit the runtime or the program, or can't be created.</exception>
    public static BindingSet Create(RedeProgram program, IReadOnlyList<BindingPackage> packages)
    {
        var capabilities = program.Module.Capabilities.ToDictionary(capability => capability.Id, capability => capability.Version, StringComparer.Ordinal);
        var warnings = new List<string>();
        var claimed = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var manifest in packages.Select(package => package.Manifest))
        {
            Check(manifest);
            if (!capabilities.TryGetValue(manifest.Capability.Id, out var version))
            {
                warnings.Add($"Binding '{manifest.Id}' isn't needed: the program doesn't use capability '{manifest.Capability.Id}'.");
            }
            else if (!VersionRange.Includes(manifest.Capability.Versions, version))
            {
                throw new BindingLoadException(
                    $"Binding '{manifest.Id}' is for versions {manifest.Capability.Versions} of capability '{manifest.Capability.Id}', but the program uses {version}.");
            }

            foreach (var operation in manifest.Operations)
            {
                if (!claimed.TryAdd(operation, manifest.Id))
                {
                    throw new BindingLoadException($"Bindings '{claimed[operation]}' and '{manifest.Id}' both perform '{operation}'.");
                }
            }
        }

        var byOperation = new Dictionary<string, (string, ICapabilityBinding)>(StringComparer.Ordinal);
        foreach (var package in packages.Where(package => capabilities.ContainsKey(package.Manifest.Capability.Id)))
        {
            var binding = package.Create();
            foreach (var operation in package.Manifest.Operations)
            {
                byOperation.Add(operation, (package.Manifest.Id, binding));
            }
        }

        warnings.AddRange(
            from operation in program.Module.Operations
            where operation.IsExternal && !byOperation.ContainsKey(operation.Id)
            select $"No binding performs '{operation.Id}' of capability {Describe(operation, program)}. The program fails if it occurs.");
        return new(byOperation, warnings);
    }

    internal bool TryGet(string operationId, [NotNullWhen(true)] out ICapabilityBinding? binding, [NotNullWhen(true)] out string? bindingId)
    {
        var found = _byOperation.TryGetValue(operationId, out var entry);
        (bindingId, binding) = entry;
        return found;
    }

    /// <summary>The capability an external operation belongs to, with its version.</summary>
    internal static string Describe(BytecodeOperation operation, RedeProgram program)
    {
        var capability = program.Module.Capabilities.First(capability => capability.Id == SymbolIds.OriginOf(operation.Id));
        return $"'{capability.Id}' {capability.Version}";
    }

    /// <summary>Checks what doesn't depend on the program.</summary>
    private static void Check(BindingManifest manifest)
    {
        var problem = manifest switch
        {
            { SchemaVersion: not 1 } => $"has manifest schema version {manifest.SchemaVersion}, but this runtime reads version 1",
            _ when !RuntimeInfo.BindingContractVersions.Contains(manifest.ContractVersion) =>
                $"implements binding contract version {manifest.ContractVersion}, but this runtime hosts version {string.Join(", ", RuntimeInfo.BindingContractVersions)}",
            _ when manifest.Runtime.Id != RuntimeInfo.Id || !VersionRange.Includes(manifest.Runtime.Versions, RuntimeInfo.Version) =>
                $"targets runtime '{manifest.Runtime.Id}' {manifest.Runtime.Versions}, but this is '{RuntimeInfo.Id}' {RuntimeInfo.Version}",
            { Hosting: not "in-process" } => $"needs hosting '{manifest.Hosting}', but this runtime hosts bindings only 'in-process'",
            _ when manifest.Operations.Any(operation => operation is null || SymbolIds.OriginOf(operation) != manifest.Capability.Id) =>
                $"declares an operation that isn't one of its capability '{manifest.Capability.Id}'",
            _ => null,
        };
        if (problem is not null)
        {
            throw new BindingLoadException($"Binding '{manifest.Id}' {problem}.");
        }
    }
}
