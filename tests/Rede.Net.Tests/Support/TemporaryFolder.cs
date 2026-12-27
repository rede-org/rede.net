using Rede.Net.Runtime.Bindings;

namespace Rede.Net.Tests.Support;

/// <summary>A folder for one test. Its name has a space and letters outside ASCII, as users' folders do.</summary>
internal sealed class TemporaryFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("rede net é 世 ").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows())
        {
            // Windows keeps an assembly this process has loaded until the process ends, so its small file stays behind.
        }
    }

    public string Write(string name, byte[] contents)
    {
        var path = System.IO.Path.Combine(Path, name);
        File.WriteAllBytes(path, contents);
        return path;
    }

    /// <summary>Puts the console binding, as built, in a folder of its own, with its manifest edited.</summary>
    public string AddConsoleBinding(string name = "console binding", Func<string, string>? editManifest = null)
    {
        var folder = Directory.CreateDirectory(System.IO.Path.Combine(Path, name)).FullName;
        foreach (var file in new[] { BindingManifest.FileName, "Rede.Net.Bindings.Console.dll" })
        {
            File.Copy(System.IO.Path.Combine(AppContext.BaseDirectory, file), System.IO.Path.Combine(folder, file));
        }

        if (editManifest is not null)
        {
            var manifest = System.IO.Path.Combine(folder, BindingManifest.FileName);
            var original = File.ReadAllText(manifest);
            var edited = editManifest(original);
            Assert.NotEqual(original, edited);
            File.WriteAllText(manifest, edited);
        }

        return folder;
    }
}
