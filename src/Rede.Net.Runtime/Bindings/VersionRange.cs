namespace Rede.Net.Runtime.Bindings;

/// <summary>
/// The version ranges manifests use: exact (<c>0.1.0</c>), a trailing wildcard (<c>0.1.*</c>, <c>0.*</c>) or any
/// (<c>*</c>). Build metadata after a <c>+</c> is ignored. These are the rules of Rede.Language's
/// <c>ToolVersionPattern</c>, which other tools that read manifests should follow too.
/// </summary>
internal static class VersionRange
{
    public static bool Includes(string range, string version)
    {
        range = range.Trim();
        version = WithoutBuildMetadata(version.Trim());
        return range == "*"
            || (range.EndsWith(".*", StringComparison.Ordinal)
                ? version.StartsWith(range[..^1], StringComparison.OrdinalIgnoreCase)
                : version.Equals(WithoutBuildMetadata(range), StringComparison.OrdinalIgnoreCase));
    }

    private static string WithoutBuildMetadata(string version) => version.Split('+')[0];
}
