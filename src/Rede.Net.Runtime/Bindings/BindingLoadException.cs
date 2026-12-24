namespace Rede.Net.Runtime.Bindings;

/// <summary>A binding that was asked for can't be used with this runtime and program.</summary>
public sealed class BindingLoadException(string message, Exception? innerException = null) : Exception(message, innerException);
