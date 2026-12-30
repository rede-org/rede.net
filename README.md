# Rede.Net

Rede.Net is the .NET runtime for Rede. It runs the bytecode (`.redebc`) that [Rede.Compiler](https://github.com/rede-org/rede-compiler) produces, and hosts the C# bindings that implement capabilities' external operations.

**Status:** Rede.Net 0.2.0 runs programs in languages 0.1.0 and 0.2.0, from bytecode to lines on the console. It's an early version of a language that is still being defined, so expect everything to change.

```text
.rede source ─► Rede.Language ─► analyzed program ─► Rede.Compiler ─► .redebc ─► Rede.Net ─► what the program does
                                                                                    ▲
                                                                             capability bindings
```

| Project | Its part |
|---|---|
| [Rede.Language](https://github.com/rede-org/rede-language) | Defines Rede, and checks and analyzes programs |
| [Rede.Compiler](https://github.com/rede-org/rede-compiler) | Compiles analyzed programs to bytecode |
| Rede.Net | Runs bytecode on .NET |
| [Reder](https://github.com/lstertz/Reder) | A development environment for Rede, and one example of a tool that uses all three |

## Features

The [feature map](.dev/Features/FeatureMap.html) is the source of truth for what the runtime does. It lists every feature, which of Rede's rules are supported, and what the runtime does where the language leaves a question open. Each feature has a page on what it does, how it works and why. What is wrong now is in the [known issues](.dev/Issues/KnownIssues.html). The contracts for [writing a binding](.dev/Features/N004_CapabilityBindings.html) and for [tools that run Rede programs](.dev/Features/N008_PackagingAndLocalInstall.html) are there too.

The pages are HTML. GitHub shows only their source, so clone the repository and open them in a browser.

## Using it

```powershell
dotnet build Rede.Net.slnx
dotnet test --solution Rede.Net.slnx

$redeNet = "src/Rede.Net.Cli/bin/Debug/net11.0/rede-net.exe"
$console = "src/Rede.Net.Bindings.Console/bin/Debug/net11.0"
& $redeNet run tests/Rede.Net.Tests/Fixtures/hello-world/hello.redebc $console    # Hello World!
```

```text
rede-net run <program.redebc> [<binding folder>...] [--contexts <file.json>] [--trace] [--max-depth <n>]
rede-net version [--json]
rede-net help
```

`run` uses exactly the bindings it is given and never looks for others. `--contexts` starts the program with [the contexts in a file](.dev/Features/N015_StartingWithContexts.html), such as `{ "$app:Settings": { "greeting": "Hi" } }`. A program's output goes to stdout; warnings, errors and the trace go to stderr. Both are UTF-8. An error starts with its place in the Rede source when the bytecode has debug information, as in `main.rede(3,9): error: …`.

| Exit code | Meaning |
|---|---|
| 0 | The program ended normally. |
| 1 | The program failed: a binding failed, an external operation without a binding occurred, it divided by zero, or evaluations nested too deep. |
| 2 | Incorrect usage. |
| 3 | The bytecode was refused: unreadable, invalid, or in another version of the format or the language. |
| 4 | A binding can't be loaded, or doesn't fit the program or this runtime. |
| 5 | An error in `rede-net` itself. |
| 6 | The contexts can't be used: unreadable, or they don't suit the program. |

`version --json` prints the facts of the installed manifest under the same names, and the commit it was built from: `{"id":"rede.net","version":"0.2.0","commit":"…","bytecodeVersions":[0],"languageVersions":["0.1.0","0.2.0"],"bindingContractVersions":[0]}`. `version` prints them for people.

### Installing locally

```powershell
./eng/install-local.ps1
```

This builds and checks three packages, then installs them in the shared Rede folder: `%LOCALAPPDATA%\Rede\` (other OSes: `~/.local/share/rede/`). Any tool can find them there; Reder is one that does.

| Folder | Contents |
|---|---|
| `runtimes\rede.net\0.2.0\` | `rede.runtime.json` and `rede-net`, a self-contained program that needs no installed .NET |
| `bindings\rede.net.console\0.2.0\` | `rede.binding.json` and the console binding |
| `capabilities\rede.console\0.1.0\` | The stand-in console capability's declarations |

## Layout

```text
src/Rede.Net.Bindings/          The binding contract in C#: all that a binding references
src/Rede.Net.Runtime/
  Bytecode/                     The .redebc model, its reader and its validator
  Bindings/                     Binding manifests, loading, and checks against the program
  Execution/                    The interpreter
  Tracing/                      What happened during a run, as events and as text
src/Rede.Net.Bindings.Console/  The binding for rede.console
src/Rede.Net.Cli/               rede-net, the runner
capabilities/console/           The stand-in rede.console 0.1.0, copied from Rede.Language's conformance tests
.dev/Features/                  The feature map and a page for each feature
.dev/Issues/                    What is wrong now and needs work
eng/                            Local install
tests/Rede.Net.Tests/           Loading, execution, binding and runner tests
```

The runtime implements the documented [bytecode format](https://github.com/rede-org/rede-compiler/blob/main/.dev/Reference/Bytecode.md) itself instead of referencing Rede.Compiler, so this repository builds on its own.

Warnings are errors, and `BannedSymbols.txt` bans clocks, random numbers and `Environment.NewLine` in shipping code, so that two runs of a program give identical traces.

## Contributing

Work goes through pull requests to `dev`. Building needs the .NET 11 SDK. A change to what the runtime does also updates its page in `.dev/Features/`, and the feature map if needed.

## License

[Apache License 2.0 with LLVM Exceptions](LICENSE) (`Apache-2.0 WITH LLVM-exception`)
