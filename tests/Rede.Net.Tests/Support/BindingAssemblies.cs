using System.Reflection;
using System.Reflection.Emit;
using Rede.Net.Bindings;

namespace Rede.Net.Tests.Support;

/// <summary>Builds small binding assemblies, for what the console binding can't show.</summary>
internal static class BindingAssemblies
{
    /// <summary>
    /// Writes an assembly with some binding classes into a folder. Given a version, it also writes a library of that
    /// version beside it. Performing an operation then fails with a message that comes from the library.
    /// </summary>
    public static void Write(string folder, string name, int bindings, Version? library)
    {
        MethodInfo? describe = null;
        if (library is not null)
        {
            var shared = new PersistedAssemblyBuilder(new AssemblyName("SharedLibrary") { Version = library }, typeof(object).Assembly);
            var type = shared.DefineDynamicModule("SharedLibrary").DefineType("Library", TypeAttributes.Public);
            var method = type.DefineMethod("Describe", MethodAttributes.Public | MethodAttributes.Static, typeof(string), []);
            var body = method.GetILGenerator();
            body.Emit(OpCodes.Ldstr, $"library {library}");
            body.Emit(OpCodes.Ret);
            describe = type.CreateType().GetMethod("Describe")!;
            shared.Save(Path.Combine(folder, "SharedLibrary.dll"));
        }

        var assembly = new PersistedAssemblyBuilder(new AssemblyName(name), typeof(object).Assembly);
        var module = assembly.DefineDynamicModule(name);
        for (var index = 0; index < bindings; index++)
        {
            var type = module.DefineType($"Binding{index}", TypeAttributes.Public, typeof(object), [typeof(ICapabilityBinding)]);
            type.DefineDefaultConstructor(MethodAttributes.Public);
            var perform = type.DefineMethod(
                nameof(ICapabilityBinding.PerformAsync), MethodAttributes.Public | MethodAttributes.Virtual, typeof(Task), [typeof(BindingCall)]);
            var body = perform.GetILGenerator();
            if (describe is null)
            {
                body.Emit(OpCodes.Ldstr, "");
            }
            else
            {
                body.Emit(OpCodes.Call, describe);
            }

            body.Emit(OpCodes.Newobj, typeof(InvalidOperationException).GetConstructor([typeof(string)])!);
            body.Emit(OpCodes.Throw);
            type.CreateType();
        }

        assembly.Save(Path.Combine(folder, name + ".dll"));
    }
}
