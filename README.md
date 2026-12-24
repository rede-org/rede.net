# Rede.Net

Rede.Net is the .NET runtime for Rede. It runs the bytecode (`.redebc`) that [Rede.Compiler](https://github.com/rede-org/rede-compiler) produces, and hosts the C# bindings that implement capabilities' external operations.

It runs hello world today: it loads and validates bytecode version 0, interprets it by Rede.Language's Execution Semantics, and calls bindings through [contract version 0](docs/binding-contract.md). Where the semantics leave a question open, it does what [Provisional semantics](docs/provisional-semantics.md) says.

## Using it

```powershell
dotnet build Rede.Net.slnx
dotnet test --solution Rede.Net.slnx

$redeNet = "src/Rede.Net.Cli/bin/Debug/net11.0/rede-net.exe"
$console = "src/Rede.Net.Bindings.Console/bin/Debug/net11.0"
& $redeNet run tests/Rede.Net.Tests/Fixtures/hello-world/hello.redebc $console    # Hello World!
```

```text
rede-net run <program.redebc> [<binding folder>...] [--trace] [--max-depth <n>]
rede-net version [--json]
rede-net help
```

`run` uses exactly the bindings it is given and never looks for others. A program's output goes to stdout; warnings, errors and the trace go to stderr. Both are UTF-8. An error starts with its place in the Rede source when the bytecode has debug information, as in `main.rede(3,9): error: …`.

| Exit code | Meaning |
|---|---|
| 0 | The program ended normally. |
| 1 | The program failed: a binding failed, an external operation without a binding occurred, or evaluations nested too deep. |
| 2 | Incorrect usage. |
| 3 | The bytecode was refused: unreadable, another version, or invalid. |
| 4 | A binding can't be loaded, or doesn't fit the program or this runtime. |
| 5 | An error in `rede-net` itself. |

`version --json` prints the facts of the installed manifest under the same names: `{"id":"rede.net","version":"0.1.0","bytecodeVersions":[0],"bindingContractVersions":[0]}`.

### Installing locally

```powershell
./eng/install-local.ps1
```

This builds and checks three packages, then installs them where Reder looks: `%LOCALAPPDATA%\Rede\` (other OSes: `~/.local/share/rede/`).

| Folder | Contents |
|---|---|
| `runtimes\rede.net\0.1.0\` | `rede.runtime.json` and `rede-net`, a self-contained program that needs no installed .NET |
| `bindings\rede.net.console\0.1.0\` | `rede.binding.json` and the console binding |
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
eng/                            Local install
tests/Rede.Net.Tests/           Loading, execution, binding and runner tests
```

The runtime implements the documented bytecode format itself instead of referencing Rede.Compiler, so this repository builds on its own. The format is specified in Rede.Compiler's `docs/bytecode.md`.

Warnings are errors, and `BannedSymbols.txt` bans clocks, random numbers and `Environment.NewLine` in shipping code, so that two runs of a program give identical traces.

## Contributing

Work goes through pull requests to `dev`. Building needs the .NET 11 SDK.

## License

[Apache License 2.0 with LLVM Exceptions](LICENSE) (`Apache-2.0 WITH LLVM-exception`)
