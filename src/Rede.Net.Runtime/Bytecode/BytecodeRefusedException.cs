namespace Rede.Net.Runtime.Bytecode;

/// <summary>A module that this runtime won't run, with every reason found.</summary>
public sealed class BytecodeRefusedException(IReadOnlyList<string> problems) : Exception(string.Join("\n", problems))
{
    public BytecodeRefusedException(string problem)
        : this([problem])
    {
    }

    public IReadOnlyList<string> Problems { get; } = problems;
}
