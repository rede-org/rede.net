using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Rede.Net.Runtime;
using Rede.Net.Runtime.Bindings;
using Rede.Net.Runtime.Bytecode;
using Rede.Net.Runtime.Execution;
using Rede.Net.Runtime.Tracing;

namespace Rede.Net.Cli;

/// <summary>
/// <c>rede-net</c>: runs bytecode. While a program runs, stdout carries only what its bindings write there; warnings,
/// errors and traces go to stderr. Tools and scripts rely on the exit codes, so they are a contract.
/// </summary>
internal static class CliApp
{
    public const int Success = 0;
    public const int RuntimeFailure = 1;
    public const int UsageError = 2;
    public const int BytecodeRefused = 3;
    public const int BindingLoadFailure = 4;
    public const int InternalError = 5;
    public const int ContextsRefused = 6;

    private const string Usage = """
        Usage:
          rede-net run <program.redebc> [<binding folder>...] [--contexts <file.json>] [--trace] [--max-depth <n>]
              Runs a program with exactly the bindings given.
              --contexts starts it with the contexts in a file: { "$app:Settings": { "greeting": "Hi" } }
              --trace writes what happens to stderr.
              --max-depth sets how deep evaluations may nest before the run fails (default 1000).
          rede-net version [--json]
          rede-net help

        Exit codes: 0 normal end, 1 the program failed, 2 incorrect usage, 3 bytecode refused,
                    4 a binding can't be loaded, 5 an error in rede-net itself,
                    6 the contexts can't be used.
        """;

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        try
        {
            return args switch
            {
                ["run", .. var rest] => RunProgram(rest, stderr),
                ["version"] => Print(stdout, $"rede-net {RuntimeInfo.Version} ({(RuntimeInfo.Commit is { } commit ? $"commit {commit[..Math.Min(7, commit.Length)]}, " : "")}Rede {Join(RuntimeInfo.LanguageVersions)}, bytecode {Join(RuntimeInfo.BytecodeVersions)}, binding contract {Join(RuntimeInfo.BindingContractVersions)})"),
                ["version", "--json"] => Print(stdout, JsonSerializer.Serialize(new VersionInfo(), CliJsonContext.Default.VersionInfo)),
                ["help" or "--help" or "-h"] => Print(stdout, Usage.ReplaceLineEndings("\n")),
                [] => Misused(stderr, "No command given."),
                _ => Misused(stderr, $"Unknown command '{string.Join(' ', args)}'."),
            };
        }
        catch (BytecodeRefusedException exception)
        {
            foreach (var problem in exception.Problems)
            {
                stderr.WriteLine($"error: The bytecode was refused. {problem}");
            }

            return BytecodeRefused;
        }
        catch (ContextsRefusedException exception)
        {
            foreach (var problem in exception.Problems)
            {
                stderr.WriteLine($"error: The contexts can't be used. {problem}");
            }

            return ContextsRefused;
        }
        catch (BindingLoadException exception)
        {
            stderr.WriteLine($"error: {exception.Message}");
            return BindingLoadFailure;
        }
        catch (RedeRuntimeException exception)
        {
            stderr.WriteLine($"{(exception.Location is { } location ? $"{location}: " : "")}error: {exception.Message}");
            return RuntimeFailure;
        }
        catch (Exception exception)
        {
            stderr.WriteLine($"internal error: {exception}");
            return InternalError;
        }
    }

    private static int RunProgram(string[] args, TextWriter stderr)
    {
        var paths = new List<string>();
        string? contextsPath = null;
        var trace = false;
        var maxDepth = InterpreterOptions.DefaultMaxEvaluationDepth;
        for (var index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--trace":
                    trace = true;
                    break;
                case "--contexts":
                    if (contextsPath is not null || ++index == args.Length)
                    {
                        return Misused(stderr, "--contexts needs one file, and can be given once.");
                    }

                    contextsPath = args[index];
                    break;
                case "--max-depth":
                    if (++index == args.Length
                        || !int.TryParse(args[index], NumberStyles.None, CultureInfo.InvariantCulture, out maxDepth)
                        || maxDepth == 0)
                    {
                        return Misused(stderr, "--max-depth needs a whole number above 0.");
                    }

                    break;
                case ['-', ..] option:
                    return Misused(stderr, $"Unknown option '{option}'.");
                case var path:
                    paths.Add(path);
                    break;
            }
        }

        if (paths.Count == 0)
        {
            return Misused(stderr, "run needs a .redebc file.");
        }

        var program = RedeProgram.Load(ReadBytecode(paths[0]));
        var contexts = contextsPath is null ? StartingContexts.None : StartingContexts.Read(ReadContexts(contextsPath), program);
        var bindings = BindingSet.Create(program, [.. paths.Skip(1).Select(BindingPackage.FromFolder)]);
        foreach (var warning in program.Warnings.Concat(bindings.Warnings))
        {
            stderr.WriteLine($"warning: {warning}");
        }

        new Interpreter(program, bindings, new()
        {
            MaxEvaluationDepth = maxDepth,
            Trace = trace ? new TraceWriter(stderr).Write : null,
        }).Run(contexts);
        return Success;
    }

    /// <summary>Reads the whole file and closes it, since a build may replace it while the program runs.</summary>
    private static byte[] ReadBytecode(string path)
    {
        try
        {
            return File.ReadAllBytes(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new BytecodeRefusedException($"It can't be read: {exception.Message}");
        }
    }

    /// <summary>Reads the whole file and closes it, since a tool may delete it once the program has started.</summary>
    private static byte[] ReadContexts(string path)
    {
        try
        {
            return File.ReadAllBytes(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ContextsRefusedException([$"They can't be read: {exception.Message}"]);
        }
    }

    private static int Print(TextWriter stdout, string text)
    {
        stdout.WriteLine(text);
        return Success;
    }

    private static int Misused(TextWriter stderr, string message)
    {
        stderr.WriteLine($"error: {message}");
        stderr.WriteLine(Usage.ReplaceLineEndings("\n"));
        return UsageError;
    }

    private static string Join<T>(IReadOnlyList<T> versions) => string.Join(", ", versions);
}

/// <summary>
/// What <c>version --json</c> prints: the facts of <c>rede.runtime.json</c>, under the same names, and the commit.
/// </summary>
internal sealed record VersionInfo
{
    public string Id { get; } = RuntimeInfo.Id;
    public string Version { get; } = RuntimeInfo.Version;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Commit { get; } = RuntimeInfo.Commit;

    public IReadOnlyList<int> BytecodeVersions { get; } = RuntimeInfo.BytecodeVersions;
    public IReadOnlyList<string> LanguageVersions { get; } = RuntimeInfo.LanguageVersions;
    public IReadOnlyList<int> BindingContractVersions { get; } = RuntimeInfo.BindingContractVersions;
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(VersionInfo))]
internal sealed partial class CliJsonContext : JsonSerializerContext;
