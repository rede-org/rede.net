using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Rede.Net.Cli;
using Rede.Net.Runtime;
using Rede.Net.Tests.Support;

namespace Rede.Net.Tests;

/// <summary><c>rede-net</c> as its own process, the way people and other tools start it.</summary>
public sealed class RunnerTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Hello_world_prints_its_message()
    {
        var run = Run("run", Modules.HelloWorldPath, _folder.AddConsoleBinding());

        Assert.Equal((CliApp.Success, "Hello World!\n", ""), run);
    }

    /// <summary>The program that language 0.2.0 was planned around: state that an operation changes for whoever evaluated it.</summary>
    [Fact]
    public void Order_total_prints_its_total()
    {
        var run = Run("run", Modules.ExamplePath("order-total"), _folder.AddConsoleBinding());

        Assert.Equal((CliApp.Success, "3 items cost 15.\n", ""), run);
    }

    [Fact]
    public void Output_is_utf_8()
    {
        var program = _folder.Write("grüße 世界.redebc", Modules.HelloWorld(module => module.Body()[0]!["value"]!["value"] = "Grüße, 世界 🌍"));

        var run = Run("run", program, _folder.AddConsoleBinding());

        Assert.Equal((CliApp.Success, "Grüße, 世界 🌍\n", ""), run);
    }

    [Fact]
    public void A_trace_goes_to_stderr()
    {
        var run = Run("run", "--trace", Modules.HelloWorldPath, _folder.AddConsoleBinding());

        Assert.Equal((CliApp.Success, "Hello World!\n", Modules.HelloWorldTrace()), run);
    }

    [Fact]
    public void Without_the_binding_the_run_fails_naming_the_operation_and_the_source()
    {
        var (exitCode, stdout, stderr) = Run("run", Modules.HelloWorldPath);

        Assert.Equal(CliApp.RuntimeFailure, exitCode);
        Assert.Empty(stdout);
        Assert.StartsWith("warning: No binding performs 'rede.console:Write Console Message'", stderr, StringComparison.Ordinal);
        Assert.Contains("\ntests/conformance/hello-world/main.rede(5,9): error: No binding performs the external operation 'rede.console:Write Console Message'", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void Refused_bytecode_has_its_own_exit_code()
    {
        var newer = _folder.Write("newer.redebc", Modules.HelloWorld(module => module["bytecodeVersion"] = 1));

        Assert.Equal((CliApp.BytecodeRefused, "", "error: The bytecode was refused. Its bytecode version is 1, but this runtime runs version 0.\n"), Run("run", newer));
        Assert.Equal(CliApp.BytecodeRefused, Run("run", Path.Combine(_folder.Path, "missing.redebc")).ExitCode);
        var newerLanguage = _folder.Write("newer language.redebc", Modules.HelloWorld(module => module["languageVersion"] = "0.3.0"));
        Assert.Equal(
            (CliApp.BytecodeRefused, "", "error: The bytecode was refused. The program is written in Rede 0.3.0, but this runtime supports 0.1.0 and 0.2.0.\n"),
            Run("run", newerLanguage));
    }

    [Fact]
    public void A_binding_that_cannot_be_loaded_has_its_own_exit_code()
    {
        var otherVersion = _folder.AddConsoleBinding(editManifest: manifest =>
            manifest.Replace("\"rede.console\", \"versions\": \"0.1.*\"", "\"rede.console\", \"versions\": \"0.2.*\"", StringComparison.Ordinal));

        Assert.Equal(CliApp.BindingLoadFailure, Run("run", Modules.HelloWorldPath, otherVersion).ExitCode);
        Assert.Equal(CliApp.BindingLoadFailure, Run("run", Modules.HelloWorldPath, Path.Combine(_folder.Path, "missing")).ExitCode);
    }

    /// <summary>S-INIT-2, from a file whose path has spaces and letters outside ASCII.</summary>
    [Fact]
    public void Contexts_are_given_in_a_file()
    {
        var contexts = _folder.Write("die Einstellungen é.json", Encoding.UTF8.GetBytes("""{ "$app:Settings": { "greeting": "Grüße" } }"""));
        var (program, binding) = (Modules.ExamplePath("starting-with-contexts"), _folder.AddConsoleBinding());

        Assert.Equal((CliApp.Success, "Grüße\n", ""), Run("run", program, binding, "--contexts", contexts));
        Assert.Equal((CliApp.Success, "", ""), Run("run", program, binding));
    }

    /// <summary>They are checked before the bindings, of which one is missing here.</summary>
    [Fact]
    public void Contexts_that_can_not_be_used_have_their_own_exit_code()
    {
        var contexts = _folder.Write("contexts.json", Encoding.UTF8.GetBytes("""{ "$app:Settings": { "greting": "Hi" }, "$app:Other": {} }"""));
        var (program, binding) = (Modules.ExamplePath("starting-with-contexts"), Path.Combine(_folder.Path, "missing"));

        Assert.Equal(
            (CliApp.ContextsRefused, "",
                "error: The contexts can't be used. '$app:Settings' has no data named 'greting'.\n"
                + "error: The contexts can't be used. '$app:Other' is not a context of the program.\n"),
            Run("run", program, binding, "--contexts", contexts));
        Assert.Equal(CliApp.ContextsRefused, Run("run", program, "--contexts", Path.Combine(_folder.Path, "missing.json")).ExitCode);
    }

    [Theory]
    [InlineData]
    [InlineData("walk")]
    [InlineData("run")]
    [InlineData("run", "--fast")]
    [InlineData("run", "program.redebc", "--max-depth")]
    [InlineData("run", "program.redebc", "--max-depth", "0")]
    [InlineData("run", "program.redebc", "--contexts")]
    [InlineData("run", "program.redebc", "--contexts", "a.json", "--contexts", "b.json")]
    [InlineData("version", "--xml")]
    public void Incorrect_usage_has_its_own_exit_code(params string[] args)
    {
        var (exitCode, stdout, stderr) = Run(args);

        Assert.Equal(CliApp.UsageError, exitCode);
        Assert.Empty(stdout);
        Assert.Contains("Usage:", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void Version_json_has_the_manifests_facts()
    {
        var (exitCode, stdout, _) = Run("version", "--json");

        Assert.Equal(CliApp.Success, exitCode);
        using var version = JsonDocument.Parse(stdout);
        var commit = RuntimeInfo.Commit is { } built ? $"\"commit\":\"{built}\"," : "";
        Assert.Equal($$"""{"id":"rede.net","version":"0.2.0",{{commit}}"bytecodeVersions":[0],"languageVersions":["0.1.0","0.2.0"],"bindingContractVersions":[0]}""", version.RootElement.GetRawText());
    }

    [Fact]
    public void Version_shows_the_commit_it_was_built_from()
    {
        var (_, stdout, _) = Run("version");

        Assert.Equal(RuntimeInfo.Commit is not null, stdout.Contains($"(commit {RuntimeInfo.Commit?[..7]}, ", StringComparison.Ordinal));
    }

    [Fact]
    public void An_error_in_the_runner_itself_has_its_own_exit_code()
    {
        using var stdout = new BrokenWriter();
        using var stderr = new StringWriter();

        Assert.Equal(CliApp.InternalError, CliApp.Run(["version"], stdout, stderr));
        Assert.StartsWith("internal error: System.InvalidOperationException: Broken.", stderr.ToString(), StringComparison.Ordinal);
    }

    /// <summary>The console's encoding outlives the runner. Only Windows has this setting.</summary>
    [Fact]
    public async Task The_consoles_encoding_is_restored()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows consoles have a code page.");
        var runner = Path.Combine(AppContext.BaseDirectory, "rede-net.dll");
        var script = Path.Combine(_folder.Path, "check.cmd");
        // chcp sets the code pages of both input and output, but shows only the one of input.
        File.WriteAllText(script, $"@chcp 850 >nul\r\n@dotnet \"{runner}\" version >nul\r\n@powershell -NoProfile -Command \"[Console]::OutputEncoding.CodePage\"\r\n");
        // A window that isn't shown still has a console of its own, so the tests' console isn't touched.
        var start = new ProcessStartInfo("cmd.exe", ["/d", "/c", @".\check.cmd"])
        {
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            WorkingDirectory = _folder.Path,
        };
        using var process = Process.Start(start)!;
        var stdout = await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);

        Assert.Equal("850", stdout.Trim());
    }

    private static (int ExitCode, string Stdout, string Stderr) Run(params string[] args)
    {
        // The test host's folder has the runner too, since this project references it.
        var start = new ProcessStartInfo("dotnet", [Path.Combine(AppContext.BaseDirectory, "rede-net.dll"), .. args])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        Assert.True(process.WaitForExit(TimeSpan.FromSeconds(60)));
        return (process.ExitCode, stdout.Result, stderr.Result);
    }

    private sealed class BrokenWriter : StringWriter
    {
        public override void WriteLine(string? value) => throw new InvalidOperationException("Broken.");
    }
}
