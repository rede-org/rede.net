using System.Reflection;
using Rede.Net.Bindings;

namespace Rede.Net.Runtime;

/// <summary>What this runtime is and accepts: the facts its installed manifest, <c>rede.runtime.json</c>, repeats.</summary>
public static class RuntimeInfo
{
    /// <summary>The id bindings name as the runtime they target.</summary>
    public const string Id = "rede.net";

    // The SDK writes "<version>+<commit>" when it builds from a Git checkout.
    private static readonly string[] Build =
        typeof(RuntimeInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+', 2);

    /// <summary>This runtime's version, without build metadata.</summary>
    public static string Version { get; } = Build[0];

    /// <summary>The commit it was built from, which tells apart builds of one version. Null outside a Git checkout.</summary>
    public static string? Commit { get; } = Build.ElementAtOrDefault(1);

    /// <summary>The <c>.redebc</c> versions it runs.</summary>
    public static IReadOnlyList<int> BytecodeVersions { get; } = [0];

    /// <summary>
    /// Every version of the Rede language whose programs it runs, as <c>rede.project.json</c> writes them. The bytecode
    /// version doesn't tell, since a new language version can add instructions without changing it.
    /// </summary>
    public static IReadOnlyList<string> LanguageVersions { get; } = ["0.1", "0.2"];

    /// <summary>The binding contract versions it hosts.</summary>
    public static IReadOnlyList<int> BindingContractVersions { get; } = [BindingContract.Version];
}
