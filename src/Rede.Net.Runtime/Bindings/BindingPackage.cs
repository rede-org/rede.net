using System.Reflection;
using System.Runtime.Loader;
using Rede.Net.Bindings;

namespace Rede.Net.Runtime.Bindings;

/// <summary>A binding a program is to run with: its declaration, and how to create its implementation.</summary>
/// <param name="Manifest">What it declares.</param>
/// <param name="Create">Called once, after the declaration has been accepted.</param>
public sealed record BindingPackage(BindingManifest Manifest, Func<ICapabilityBinding> Create)
{
    /// <summary>Reads the binding in a folder. None of its code is loaded until <see cref="Create"/> is called.</summary>
    /// <exception cref="BindingLoadException">The folder holds no readable binding.</exception>
    public static BindingPackage FromFolder(string folder)
    {
        var manifest = BindingManifest.Read(folder);
        return new(manifest, () => CreateFrom(Path.GetFullPath(folder), manifest));
    }

    private static ICapabilityBinding CreateFrom(string folder, BindingManifest manifest)
    {
        var entry = Path.GetFullPath(Path.Combine(folder, manifest.Entry));
        if (!entry.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new BindingLoadException($"The entry of binding '{manifest.Id}', '{manifest.Entry}', is outside its folder.");
        }

        if (!File.Exists(entry))
        {
            throw new BindingLoadException($"The entry of binding '{manifest.Id}' wasn't found: '{entry}'.");
        }

        try
        {
            var candidates = new BindingLoadContext(manifest.Id, folder).LoadFromAssemblyPath(entry)
                .GetExportedTypes()
                .Where(type => type is { IsClass: true, IsAbstract: false } && type.IsAssignableTo(typeof(ICapabilityBinding)))
                .ToList();
            return candidates.Count == 1
                ? (ICapabilityBinding)Activator.CreateInstance(candidates[0])!
                : throw new BindingLoadException(
                    $"The entry of binding '{manifest.Id}' must have one public class implementing {nameof(ICapabilityBinding)}, but has {candidates.Count}.");
        }
        catch (Exception exception) when (exception is not BindingLoadException)
        {
            // Anything can go wrong in someone else's assembly, its constructor included.
            var cause = exception is TargetInvocationException { InnerException: { } inner } ? inner : exception;
            throw new BindingLoadException($"Binding '{manifest.Id}' can't be loaded: {cause.Message}", exception);
        }
    }

    /// <summary>Keeps each binding's dependencies apart from other bindings' and the runtime's. Only the contract is shared.</summary>
    private sealed class BindingLoadContext(string name, string folder) : AssemblyLoadContext(name)
    {
        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name == typeof(ICapabilityBinding).Assembly.GetName().Name)
            {
                return null; // The runtime's own copy, so that both sides mean the same interface.
            }

            var path = Path.Combine(folder, assemblyName.Name + ".dll");
            return File.Exists(path) ? LoadFromAssemblyPath(path) : null;
        }
    }
}
