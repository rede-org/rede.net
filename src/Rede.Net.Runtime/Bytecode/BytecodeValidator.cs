using Rede.Net.Bindings;

namespace Rede.Net.Runtime.Bytecode;

/// <summary>
/// Checks that a module satisfies the "Validation" section of Rede.Compiler's .dev/Reference/Bytecode.md. The interpreter relies
/// on every one of these checks.
/// </summary>
internal sealed class BytecodeValidator
{
    private readonly BytecodeModule _module;
    private readonly Dictionary<string, BytecodeType> _types = new(StringComparer.Ordinal);
    private readonly HashSet<string> _operations = new(StringComparer.Ordinal);
    private readonly HashSet<string> _capabilities = new(StringComparer.Ordinal);
    private readonly List<string> _problems = [];

    private BytecodeValidator(BytecodeModule module) => _module = module;

    /// <summary>Returns every problem found; empty when the module is valid.</summary>
    public static IReadOnlyList<string> Validate(BytecodeModule module)
    {
        var validator = new BytecodeValidator(module);
        validator.Validate();
        return validator._problems;
    }

    private void Validate()
    {
        // Index everything first, since declarations may refer to later ones.
        foreach (var capability in _module.Capabilities)
        {
            Require(_capabilities.Add(capability.Id), $"Capability '{capability.Id}' is listed more than once.");
        }

        foreach (var type in _module.Types)
        {
            Require(_types.TryAdd(type.Id, type), $"Symbol '{type.Id}' is declared more than once.");
        }

        foreach (var operation in _module.Operations)
        {
            Require(
                _operations.Add(operation.Id) && !_types.ContainsKey(operation.Id),
                $"Symbol '{operation.Id}' is declared more than once.");
        }

        foreach (var type in _module.Types)
        {
            ValidateType(type);
        }

        ValidateNoTypeContainsItself();

        foreach (var operation in _module.Operations)
        {
            ValidateOperation(operation);
        }

        if (_module.Debug is { } debug)
        {
            ValidateDebug(debug);
        }
    }

    private void ValidateType(BytecodeType type)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in type.Fields)
        {
            var where = $"Field '{field.Name}' of '{type.Id}'";
            Require(names.Add(field.Name), $"{where} is declared more than once.");
            if (BuiltInTypes.IsBuiltIn(field.Type))
            {
                if (field.Default is null)
                {
                    _problems.Add($"{where} has type {field.Type} but no default.");
                }
                else
                {
                    ValidateValue(field.Default, field.Type, where);
                }
            }
            else if (!_types.TryGetValue(field.Type, out var fieldType) || fieldType.Kind != BytecodeTypeKind.Record)
            {
                _problems.Add($"{where} has type '{field.Type}', which is neither a built-in type nor a record.");
            }
            else
            {
                Require(field.Default is null, $"{where} has a record type, so it can't have a default of its own.");
            }
        }

        Require(type.Fields.Count(field => field.IsPrimary) <= 1, $"Type '{type.Id}' has more than one primary value.");
    }

    /// <summary>
    /// Default instances contain those of their records, so a type that contains itself has none. A type is finite once
    /// everything it contains is; what never becomes finite contains itself, or contains a type that does.
    /// </summary>
    private void ValidateNoTypeContainsItself()
    {
        var containers = _types.Values
            .SelectMany(type => type.Fields.Where(field => _types.ContainsKey(field.Type)), (type, field) => (Container: type.Id, Contained: field.Type))
            .ToLookup(pair => pair.Contained, pair => pair.Container, StringComparer.Ordinal);
        var unfinished = _types.Values.ToDictionary(
            type => type.Id, type => type.Fields.Count(field => _types.ContainsKey(field.Type)), StringComparer.Ordinal);
        var finite = new Queue<string>(unfinished.Where(type => type.Value == 0).Select(type => type.Key));
        while (finite.TryDequeue(out var id))
        {
            foreach (var container in containers[id])
            {
                if (--unfinished[container] == 0)
                {
                    finite.Enqueue(container);
                }
            }
        }

        foreach (var type in _types.Values.Where(type => unfinished[type.Id] > 0))
        {
            _problems.Add($"Type '{type.Id}' has no finite default instance, because it contains itself or a type that does.");
        }
    }

    private void ValidateOperation(BytecodeOperation operation)
    {
        var where = $"Operation '{operation.Id}'";
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var parameter in operation.Parameters)
        {
            Require(names.Add(parameter.Name), $"{where} has more than one parameter named '{parameter.Name}'.");
            Require(IsContext(parameter.Type), $"{where}: parameter '{parameter.Name}' has type '{parameter.Type}', which is not a context.");
        }

        foreach (var ordering in operation.Ordering)
        {
            Require(ordering.Relation is "before" or "after", $"{where}: ordering relation '{ordering.Relation}' is neither 'before' nor 'after'.");
            Require(_operations.Contains(ordering.Operation), $"{where} is ordered against '{ordering.Operation}', which is not an operation.");
        }

        if (operation.IsExternal)
        {
            Require(operation.Body.Count == 0, $"{where} is external, so it can't have a body.");
            Require(_capabilities.Contains(SymbolIds.OriginOf(operation.Id)), $"{where} is external, but comes from no capability of the module.");
            return;
        }

        ValidateBody(where, operation);
    }

    /// <summary>Follows the operand stack by type. Stops at the first problem that leaves the stack unknown.</summary>
    private void ValidateBody(string where, BytecodeOperation operation)
    {
        var body = operation.Body;
        var stack = new Stack<string>();
        for (var index = 0; index < body.Count; index++)
        {
            var at = $"{where}, instruction {index}";
            switch (body[index])
            {
                case PushInstruction { Value: var value }:
                    if (!Require(BuiltInTypes.IsBuiltIn(value.Type), $"{at}: 'push' has type '{value.Type}', which is not a built-in type."))
                    {
                        return;
                    }

                    ValidateValue(value, value.Type, at);
                    stack.Push(value.Type);
                    break;

                case InputInstruction { Name: var name }:
                    var parameter = operation.Parameters.FirstOrDefault(parameter => parameter.Name == name);
                    if (parameter is null)
                    {
                        _problems.Add($"{at}: 'input' names '{name}', which is not a parameter of the operation.");
                        return;
                    }

                    stack.Push(parameter.Type);
                    break;

                case ReadInstruction { Name: var name }:
                    if (!stack.TryPop(out var readType))
                    {
                        _problems.Add($"{at}: 'read' needs a context or record on the stack.");
                        return;
                    }

                    if (!_types.ContainsKey(readType))
                    {
                        _problems.Add($"{at}: 'read' received '{readType}', which has no data.");
                        return;
                    }

                    if (FieldOf(readType, name) is not { } read)
                    {
                        _problems.Add($"{at}: 'read' names '{name}', which '{readType}' doesn't have.");
                        return;
                    }

                    stack.Push(read.Type);
                    break;

                case OperatorInstruction { Operator: var name, Type: var type }:
                    if (Operators.OperandType(name) is not { } operandType)
                    {
                        _problems.Add($"{at}: '{name}' is not an operator.");
                        return;
                    }

                    if (!stack.TryPop(out var right) || !stack.TryPop(out var left))
                    {
                        _problems.Add($"{at}: '{name}' needs two values on the stack.");
                        return;
                    }

                    Require(
                        left == type && right == operandType && IsOrHolds(type, operandType),
                        $"{at}: '{name}' for '{type}' received '{left}' and '{right}'.");
                    stack.Push(type);
                    break;

                case NegativeInstruction { Type: var type }:
                    if (!stack.TryPop(out var negated))
                    {
                        _problems.Add($"{at}: 'negative' needs a value on the stack.");
                        return;
                    }

                    Require(negated == type && IsOrHolds(type, BuiltInTypes.Num), $"{at}: 'negative' for '{type}' received '{negated}'.");
                    stack.Push(type);
                    break;

                case ConvertInstruction { Type: var type }:
                    if (!Require(type == BuiltInTypes.String, $"{at}: 'convert' can't convert to '{type}'."))
                    {
                        return;
                    }

                    if (!stack.TryPop(out var converted))
                    {
                        _problems.Add($"{at}: 'convert' needs a value on the stack.");
                        return;
                    }

                    Require(converted == BuiltInTypes.Num, $"{at}: 'convert' received '{converted}', which is not a Num.");
                    stack.Push(type);
                    break;

                case TextInstruction { Count: var parts }:
                    if (!Require(parts >= 1, $"{at}: 'text' has count {parts}, but needs at least 1.")
                        || !Require(stack.Count >= parts, $"{at}: 'text' needs {parts} texts on the stack, but it has {stack.Count} value(s)."))
                    {
                        return;
                    }

                    for (var popped = 0; popped < parts; popped++)
                    {
                        var part = stack.Pop();
                        Require(part == BuiltInTypes.String, $"{at}: 'text' received '{part}', which is not a String.");
                    }

                    stack.Push(BuiltInTypes.String);
                    break;

                case AsInstruction { Context: var context }:
                    if (!_types.TryGetValue(context, out var created))
                    {
                        _problems.Add($"{at}: 'as' names '{context}', which is not a context or record.");
                        return;
                    }

                    var primary = created.Fields.FirstOrDefault(field => field.IsPrimary);
                    if (primary is null)
                    {
                        _problems.Add($"{at}: 'as' names '{context}', which has no primary value.");
                        return;
                    }

                    if (!stack.TryPop(out var valueType))
                    {
                        _problems.Add($"{at}: 'as' needs a value on the stack.");
                        return;
                    }

                    Require(valueType == primary.Type, $"{at}: 'as' received '{valueType}', but the primary value of '{context}' is '{primary.Type}'.");
                    stack.Push(context);
                    break;

                case EvaluateInstruction:
                    if (!stack.TryPop(out var evaluated))
                    {
                        _problems.Add($"{at}: 'evaluate' needs a context instance on the stack.");
                        return;
                    }

                    Require(IsContext(evaluated), $"{at}: 'evaluate' received '{evaluated}', which is not a context.");
                    break;

                case EvaluateTogetherInstruction { Count: var count }:
                    if (!Require(count >= 2, $"{at}: 'evaluateTogether' has count {count}, but needs at least 2.")
                        || !Require(stack.Count >= count, $"{at}: 'evaluateTogether' needs {count} context instances on the stack, but it has {stack.Count} value(s)."))
                    {
                        return;
                    }

                    for (var popped = 0; popped < count; popped++)
                    {
                        var member = stack.Pop();
                        Require(IsContext(member), $"{at}: 'evaluateTogether' received '{member}', which is not a context.");
                    }

                    break;
            }
        }

        Require(stack.Count == 0, $"{where}: the body leaves {stack.Count} value(s) on the stack.");
    }

    private void ValidateDebug(BytecodeDebug debug)
    {
        var bodyLengths = _module.Operations
            .DistinctBy(operation => operation.Id)
            .ToDictionary(operation => operation.Id, operation => operation.Body.Count, StringComparer.Ordinal);
        var described = new HashSet<string>(StringComparer.Ordinal);
        foreach (var symbol in debug.Symbols)
        {
            var where = $"The debug information of '{symbol.Id}'";
            Require(described.Add(symbol.Id), $"{where} is given more than once.");
            if (!Require(_types.ContainsKey(symbol.Id) || _operations.Contains(symbol.Id), $"{where} is for a symbol that isn't declared."))
            {
                continue;
            }

            var length = bodyLengths.GetValueOrDefault(symbol.Id);
            Require(
                symbol.Instructions.Count == 0 || symbol.Instructions.Count == length,
                $"{where} maps {symbol.Instructions.Count} instruction(s), but the body has {length}.");
            foreach (var location in symbol.Instructions.Prepend(symbol.Location))
            {
                Require(
                    location is null || (location.Document >= 0 && location.Document < debug.Documents.Count),
                    $"{where} refers to document {location?.Document}, which doesn't exist.");
            }
        }
    }

    private void ValidateValue(BytecodeValue value, string expectedType, string where)
    {
        if (Require(value.Type == expectedType, $"{where}: the value has type '{value.Type}', not {expectedType}.")
            && expectedType == BuiltInTypes.Num)
        {
            // Only the shortest form is valid: equal numbers then have equal texts.
            Require(
                Number.TryParse(value.Value, out var number) && number.ToString() == value.Value,
                $"{where}: '{value.Value}' is not a Num in its shortest form.");
        }
    }

    /// <summary>Whether a type is the built-in one, or a context or record whose primary value is.</summary>
    private bool IsOrHolds(string type, string builtIn) =>
        type == builtIn || _types.GetValueOrDefault(type)?.Fields.FirstOrDefault(field => field.IsPrimary)?.Type == builtIn;

    private BytecodeField? FieldOf(string type, string name) =>
        _types.GetValueOrDefault(type)?.Fields.FirstOrDefault(field => field.Name == name);

    private bool IsContext(string type) => _types.TryGetValue(type, out var declared) && declared.Kind == BytecodeTypeKind.Context;

    private bool Require(bool condition, string problem)
    {
        if (!condition)
        {
            _problems.Add(problem);
        }

        return condition;
    }
}

internal static class SymbolIds
{
    /// <summary>
    /// The origin in <c>"&lt;origin&gt;:&lt;name&gt;"</c>: <c>$app</c> or a capability's id. An id may contain colons and a
    /// name never does, so the last one separates them.
    /// </summary>
    public static string OriginOf(string symbolId) =>
        symbolId.LastIndexOf(':', StringComparison.Ordinal) is >= 0 and var separator ? symbolId[..separator] : "";
}
