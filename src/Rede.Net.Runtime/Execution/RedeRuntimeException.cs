namespace Rede.Net.Runtime.Execution;

/// <summary>A run that had to stop.</summary>
/// <param name="message">What went wrong, naming the operation concerned.</param>
/// <param name="location">
/// The <c>evaluate</c> that led to it, the declaration of an operation that occurred at startup, or a division by zero.
/// Null without debug information.
/// </param>
/// <param name="innerException">What the binding threw, when one did.</param>
public sealed class RedeRuntimeException(string message, SourceLocation? location, Exception? innerException = null)
    : Exception(message, innerException)
{
    public SourceLocation? Location { get; } = location;
}
