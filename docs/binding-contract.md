# The runtime-binding contract, version 0

A binding implements a capability's external operations for one runtime (S-CAP-1). The contract has the same shape in any language, so that a binding can later run in another process or on another stack. Only in-process C# bindings are hosted so far.

## The call

The runtime names the operation by its symbol id and gives it each parameter's context as plain data:

```json
{ "operation": "rede.console:Write Console Message",
  "arguments": { "message": { "itself": "Hello World!" } } }
```

A `String` is a string. An `Int` is an integer of any size, since the language doesn't fix its range yet. A record is a nested object.

The binding answers by completing, or by failing with a message. There are no return values. The program waits for each call, and calls are made one at a time. A binding can't evaluate contexts or change Rede state.

## The declaration

A binding is a folder with a `rede.binding.json`. `//` comments, trailing commas and unknown properties are allowed.

```json
{
  "schemaVersion": 1,
  "id": "rede.net.console",
  "version": "0.1.0",
  "contractVersion": 0,
  "runtime": { "id": "rede.net", "versions": "0.1.*" },
  "capability": { "id": "rede.console", "versions": "0.1.*" },
  "operations": ["rede.console:Write Console Message"],
  "hosting": "in-process",
  "entry": "Rede.Net.Bindings.Console.dll"
}
```

`versions` is an exact version, `0.1.*`, `0.*` or `*`. Build metadata after a `+` is ignored.

Before loading any of a binding's code, the runtime refuses it when:

- its manifest is missing, unreadable or incomplete, or has another `schemaVersion`;
- its contract version, runtime or hosting isn't this runtime's;
- its capability range doesn't include the version the program uses;
- it declares an operation of another capability, or one that another given binding also performs.

A binding for a capability the program doesn't use is left out with a warning. An external operation that no binding performs is a warning at load, and an error only if it occurs.

## In C#

`entry` is an assembly in the binding's folder with exactly one public class that implements `ICapabilityBinding` and has a public parameterless constructor. It references `Rede.Net.Bindings` and doesn't ship it: the runtime provides that assembly. Any other assembly in the folder is the binding's own, kept apart from other bindings' and the runtime's.

```csharp
public sealed class MyBinding : ICapabilityBinding
{
    public Task PerformAsync(BindingCall request)
    {
        var text = request.Arguments.GetObject("message").GetText("itself");
        // Do it. Throw to fail: the message is shown with the Rede source location.
        return Task.CompletedTask;
    }
}
```
