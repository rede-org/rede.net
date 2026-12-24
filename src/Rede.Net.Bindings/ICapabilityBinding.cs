namespace Rede.Net.Bindings;

/// <summary>
/// Performs a capability's external operations (S-CAP-1): contract version 0, hosted in process. The binding's
/// manifest, <c>rede.binding.json</c>, declares which operations; its entry assembly holds exactly one public class
/// implementing this interface, with a public parameterless constructor.
/// </summary>
/// <remarks>
/// A binding receives values and returns when it is done. It can't evaluate contexts or change Rede state. Calls are
/// made one at a time, and the program waits for each.
/// </remarks>
public interface ICapabilityBinding
{
    /// <summary>Performs one operation. Completing means it is done; throwing means it failed, for the exception's reason.</summary>
    Task PerformAsync(BindingCall request);
}

/// <summary>One occurrence of an external operation.</summary>
/// <param name="Operation">The operation's symbol id, such as <c>rede.console:Write Console Message</c>.</param>
/// <param name="Arguments">Each parameter's name with the value of the context that fills it, in declaration order.</param>
public sealed record BindingCall(string Operation, DataObject Arguments);

/// <summary>The contract this assembly describes.</summary>
public static class BindingContract
{
    public const int Version = 0;
}
