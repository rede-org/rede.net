using Rede.Net.Runtime.Bytecode;

namespace Rede.Net.Runtime;

/// <summary>A module that has been read and validated, so it can be run. Only valid modules become programs.</summary>
public sealed class RedeProgram
{
    private readonly Dictionary<string, BytecodeSymbol> _symbols;

    private RedeProgram(BytecodeModule module)
    {
        Module = module;
        Types = module.Types.ToDictionary(type => type.Id, StringComparer.Ordinal);
        _symbols = (module.Debug?.Symbols ?? []).ToDictionary(symbol => symbol.Id, StringComparer.Ordinal);
    }

    public BytecodeModule Module { get; }

    /// <summary>Contexts and records by symbol id.</summary>
    internal IReadOnlyDictionary<string, BytecodeType> Types { get; }

    /// <summary>Parts of the program that this runtime can't honor yet, for people. They don't stop it from running.</summary>
    public IEnumerable<string> Warnings =>
        from operation in Module.Operations
        where operation.Ordering.Count > 0
        select $"The ordering of operation '{operation.Id}' is ignored: the language doesn't define stated orders yet (S-ORD-1).";

    /// <summary>Reads and validates the contents of a <c>.redebc</c> file.</summary>
    /// <exception cref="BytecodeRefusedException">The module can't be run.</exception>
    public static RedeProgram Load(ReadOnlyMemory<byte> bytecode)
    {
        var module = BytecodeReader.Read(bytecode);
        var problems = BytecodeValidator.Validate(module);
        if (problems.Count > 0)
        {
            throw new BytecodeRefusedException(problems);
        }

        // Valid, but nothing can supply contexts at startup yet (S-INIT-1). rede-lang rejects these too (RL2013).
        var undefined = module.Operations
            .Where(operation => operation.IsWhenInitialized && operation.Parameters.Count > 0)
            .Select(operation => $"Operation '{operation.Id}' occurs when initialized but has parameters, and nothing can supply contexts at startup yet (S-INIT-1).")
            .ToList();
        return undefined.Count == 0 ? new RedeProgram(module) : throw new BytecodeRefusedException(undefined);
    }

    /// <summary>Where a declaration starts, when the debug section says.</summary>
    internal SourceLocation? LocationOf(string symbolId) => Resolve(_symbols.GetValueOrDefault(symbolId)?.Location);

    /// <summary>Where a body instruction starts, when the debug section says.</summary>
    internal SourceLocation? LocationOf(string operationId, int instruction) =>
        _symbols.TryGetValue(operationId, out var symbol) && instruction < symbol.Instructions.Count
            ? Resolve(symbol.Instructions[instruction])
            : null;

    /// <summary>Where one of an operation's conditions starts, when the debug section says.</summary>
    internal SourceLocation? LocationOfCondition(string operationId, int condition) =>
        Resolve(_symbols.GetValueOrDefault(operationId)?.Conditions?[condition].Location);

    private SourceLocation? Resolve(BytecodeLocation? location) =>
        location is null ? null : new(Module.Debug!.Documents[location.Document].Path, location.StartLine, location.StartColumn);
}

/// <summary>A place in Rede source, 1-based.</summary>
public sealed record SourceLocation(string Path, int Line, int Column)
{
    public override string ToString() => $"{Path}({Line},{Column})";
}
