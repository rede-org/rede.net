using System.Reflection;
using Rede.Net.Bindings;

namespace Rede.Net.Runtime;

/// <summary>What this runtime is and accepts: the facts its installed manifest, <c>rede.runtime.json</c>, repeats.</summary>
public static class RuntimeInfo
{
    /// <summary>The id bindings name as the runtime they target.</summary>
    public const string Id = "rede.net";

    /// <summary>This runtime's version, without build metadata.</summary>
    public static string Version { get; } =
        typeof(RuntimeInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];

    /// <summary>The <c>.redebc</c> versions it runs.</summary>
    public static IReadOnlyList<int> BytecodeVersions { get; } = [0];

    /// <summary>The binding contract versions it hosts.</summary>
    public static IReadOnlyList<int> BindingContractVersions { get; } = [BindingContract.Version];
}
