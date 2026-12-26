using System.Text;
using Rede.Net.Bindings;
using Rede.Net.Bindings.Console;
using Rede.Net.Runtime;
using Rede.Net.Runtime.Bindings;
using Rede.Net.Tests.Support;

namespace Rede.Net.Tests;

/// <summary>The console binding alone, and which bindings the runtime accepts.</summary>
public sealed class BindingTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Theory]
    [InlineData("Hello World!")]
    [InlineData("Grüße, 世界 🌍")]
    [InlineData("")]
    public async Task The_console_binding_writes_the_message_as_a_line(string text)
    {
        using var output = new MemoryStream();

        await new ConsoleBinding(output).PerformAsync(Message(Modules.WriteConsoleMessage, text));

        Assert.Equal(Encoding.UTF8.GetBytes(text + "\n"), output.ToArray());
    }

    [Fact]
    public async Task The_console_binding_refuses_other_operations() =>
        await Assert.ThrowsAsync<NotSupportedException>(() => new ConsoleBinding(new MemoryStream()).PerformAsync(Message("rede.console:Other", "")));

    [Fact]
    public void The_console_bindings_manifest_matches_its_assembly()
    {
        var manifest = BindingManifest.Read(AppContext.BaseDirectory);

        Assert.Equal(RuntimeInfo.Version, manifest.Version);
        Assert.Equal([Modules.WriteConsoleMessage], manifest.Operations);
        Assert.Equal(typeof(ConsoleBinding).Assembly.GetName().Name + ".dll", manifest.Entry);
    }

    [Theory]
    [InlineData("0.1.0", "0.1.0", true)]
    [InlineData("0.1.0", "0.1.0+build.5", true)]
    [InlineData("0.1.0+a", "0.1.0+b", true)]
    [InlineData("0.1.0", "0.1.1", false)]
    [InlineData("0.1.*", "0.1.7", true)]
    [InlineData("0.1.*", "0.10.0", false)]
    [InlineData("0.*", "0.10.0", true)]
    [InlineData("0.*", "1.0.0", false)]
    [InlineData("*", "12.3.4", true)]
    public void Version_ranges_follow_the_shared_rules(string range, string version, bool included) =>
        Assert.Equal(included, VersionRange.Includes(range, version));

    [Fact]
    public void A_binding_for_the_programs_capability_is_accepted_without_warnings() =>
        Assert.Empty(BindingSet.Create(Modules.Load(), [new TestBinding().Package()]).Warnings);

    public static TheoryData<string, BindingManifest> UnsuitableManifests => new()
    {
        { "has manifest schema version 2, but this runtime reads version 1", TestBinding.Manifest with { SchemaVersion = 2 } },
        { "implements binding contract version 1, but this runtime hosts version 0", TestBinding.Manifest with { ContractVersion = 1 } },
        { "targets runtime 'rede.python' *", TestBinding.Manifest with { Runtime = new() { Id = "rede.python", Versions = "*" } } },
        { "targets runtime 'rede.net' 9.*", TestBinding.Manifest with { Runtime = new() { Id = "rede.net", Versions = "9.*" } } },
        { "is for versions 0.2.* of capability 'rede.console', but the program uses 0.1.0", TestBinding.Manifest with { Capability = new() { Id = "rede.console", Versions = "0.2.*" } } },
        { "needs hosting 'process'", TestBinding.Manifest with { Hosting = "process" } },
        { "declares an operation that isn't one of its capability 'rede.console'", TestBinding.Manifest with { Operations = ["$app:Output Hello World"] } },
        { "declares an operation that isn't one of its capability 'rede.console'", TestBinding.Manifest with { Operations = [null!] } },
    };

    [Theory]
    [MemberData(nameof(UnsuitableManifests), DisableDiscoveryEnumeration = true)]
    public void An_unsuitable_binding_is_refused_before_it_is_created(string problem, BindingManifest manifest)
    {
        var package = new BindingPackage(manifest, () => throw new InvalidOperationException("Created."));

        var exception = Assert.Throws<BindingLoadException>(() => BindingSet.Create(Modules.Load(), [package]));

        Assert.Contains(problem, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Two_bindings_for_one_operation_are_refused()
    {
        var exception = Assert.Throws<BindingLoadException>(() => BindingSet.Create(
            Modules.Load(),
            [new TestBinding().Package(), new TestBinding().Package(manifest => manifest with { Id = "test.other" })]));

        Assert.Equal("Bindings 'test.console' and 'test.other' both perform 'rede.console:Write Console Message'.", exception.Message);
    }

    [Fact]
    public void A_binding_for_a_capability_the_program_does_not_use_is_left_out_with_a_warning()
    {
        var package = new BindingPackage(
            TestBinding.Manifest with { Capability = new() { Id = "rede.files", Versions = "*" }, Operations = ["rede.files:Delete"] },
            () => throw new InvalidOperationException("Created."));

        var warnings = BindingSet.Create(Modules.Load(), [package]).Warnings;

        Assert.Equal(2, warnings.Count);
        Assert.Contains("the program doesn't use capability 'rede.files'", warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void A_manifest_may_have_comments_trailing_commas_and_unknown_properties()
    {
        var folder = _folder.AddConsoleBinding(editManifest: manifest =>
            manifest.Replace("{\n  \"schemaVersion\": 1,", "{ // comment\n  \"schemaVersion\": 1, \"future\": [1,],", StringComparison.Ordinal));

        Assert.Equal("rede.net.console", BindingManifest.Read(folder).Id);
    }

    [Theory]
    [InlineData("\"schemaVersion\": 1,", "", "schemaVersion")]
    [InlineData("\"id\": \"rede.net.console\"", "\"id\": null", "can't be read")]
    [InlineData("{", "", "can't be read")]
    [InlineData("Rede.Net.Bindings.Console.dll", "Missing.dll", "wasn't found")]
    [InlineData("Rede.Net.Bindings.Console.dll", "../Outside.dll", "is outside its folder")]
    [InlineData("Rede.Net.Bindings.Console.dll", "rede.binding.json", "can't be loaded")]
    public void A_folder_without_a_usable_binding_is_refused(string text, string replacement, string problem)
    {
        var folder = _folder.AddConsoleBinding(editManifest: manifest => manifest.Replace(text, replacement, StringComparison.Ordinal));

        var exception = Assert.Throws<BindingLoadException>(() => BindingSet.Create(Modules.Load(), [BindingPackage.FromFolder(folder)]));

        Assert.Contains(problem, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void An_entry_without_exactly_one_binding_is_refused(int bindings)
    {
        var folder = _folder.AddConsoleBinding();
        BindingAssemblies.Write(folder, "Rede.Net.Bindings.Console", bindings, library: null);

        var exception = Assert.Throws<BindingLoadException>(() => BindingSet.Create(Modules.Load(), [BindingPackage.FromFolder(folder)]));

        Assert.Contains($"must have one public class implementing ICapabilityBinding, but has {bindings}.", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>Two bindings bring different versions of one library, and each uses its own.</summary>
    [Fact]
    public async Task Bindings_use_their_own_versions_of_a_library()
    {
        var bindings = new List<ICapabilityBinding>();
        foreach (var version in (int[])[1, 2])
        {
            var folder = _folder.AddConsoleBinding($"binding {version}");
            BindingAssemblies.Write(folder, "Rede.Net.Bindings.Console", bindings: 1, library: new Version(version, 0, 0, 0));
            bindings.Add(BindingPackage.FromFolder(folder).Create());
        }

        var used = new List<string>();
        foreach (var binding in bindings)
        {
            used.Add((await Assert.ThrowsAsync<InvalidOperationException>(() => binding.PerformAsync(Message("any", "")))).Message);
        }

        Assert.Equal(["library 1.0.0.0", "library 2.0.0.0"], used);
    }

    private static BindingCall Message(string operation, string text) =>
        new(operation, new([KeyValuePair.Create<string, DataValue>("message", new DataObject([KeyValuePair.Create<string, DataValue>("itself", new TextValue(text))]))]));
}
