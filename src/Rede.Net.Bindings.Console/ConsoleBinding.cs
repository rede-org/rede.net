using System.Text;

namespace Rede.Net.Bindings.Console;

/// <summary>Performs <c>rede.console</c>'s operations on standard output, as UTF-8 with <c>\n</c> line endings.</summary>
public sealed class ConsoleBinding(Stream output) : ICapabilityBinding
{
    private const string WriteConsoleMessage = "rede.console:Write Console Message";

    public ConsoleBinding()
        : this(System.Console.OpenStandardOutput())
    {
    }

    public async Task PerformAsync(BindingCall request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Operation != WriteConsoleMessage)
        {
            throw new NotSupportedException($"This binding doesn't perform '{request.Operation}'.");
        }

        var text = request.Arguments.GetObject("message").GetText("itself");
        await output.WriteAsync(Encoding.UTF8.GetBytes(text + "\n")).ConfigureAwait(false);
        await output.FlushAsync().ConfigureAwait(false);
    }
}
