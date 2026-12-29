using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Rede.Net.Bindings;
using Rede.Net.Runtime.Bytecode;

namespace Rede.Net.Runtime.Tracing;

/// <summary>Writes a trace as indented text, one line per event, with <c>\n</c> line endings.</summary>
public sealed class TraceWriter(TextWriter output)
{
    /// <summary>Where the remarks in parentheses start.</summary>
    private const int RemarkColumn = 56;

    private int _depth;

    public void Write(TraceEvent traceEvent)
    {
        switch (traceEvent)
        {
            case ProgramStarted:
                Line("start");
                _depth++;
                break;
            case ContextGiven { Context: var given }:
                Line($"given {given.Context} {Format(given.Data)}");
                break;
            case OperationStarted { IsExternal: true } started:
                Line($"perform {started.Operation}", "(external → binding)");
                _depth++;
                break;
            case OperationStarted started:
                Line($"perform {started.Operation}", started.Cause == OperationCause.Initialization ? "(when initialized)" : "");
                _depth++;
                break;
            case OperationSkipped skipped:
                Line($"skip {skipped.Operation}", $"({ReasonFor(skipped)})");
                break;
            case EvaluationStarted started:
                var evaluated = string.Join(", ", started.Contexts.Select(context => $"{context.Context} {Format(context.Data)}"));
                Line(started.Contexts.Count == 1 ? $"evaluate {evaluated}" : $"evaluate <{evaluated}>");
                _depth++;
                break;
            case DataChanged changed:
                Line($"change {changed.Name}{string.Concat(changed.Path.Select(name => $"({name})"))} to {Format(changed.Value)}");
                break;
            case BindingCalled { Call.Arguments.Fields: var arguments }:
                Line("binding received " + (arguments.Count == 0
                    ? "nothing"
                    : string.Join(", ", arguments.Select(argument => $"{argument.Key} = {Format(argument.Value)}"))));
                break;
            case EvaluationFinished:
                _depth--;
                Line("evaluate finished");
                break;
            case OperationFinished finished:
                _depth--;
                if (!finished.IsExternal)
                {
                    Line($"{finished.Operation} finished");
                }

                break;
            case ProgramFinished:
                _depth--;
                Line("end");
                break;
            case ProgramFailed failed:
                _depth = 0;
                Line($"failed: {failed.Reason}");
                break;
        }
    }

    private static string ReasonFor(OperationSkipped skipped) => skipped switch
    {
        ConditionFailed failed =>
            $"{(failed.Negated ? "not " : "")}{Format(failed.Left)} {SignOf(failed.Comparison)} {Format(failed.Right)} doesn't hold",
        ConditionDividedByZero => "a condition divided by zero",
        ContextsNotGiven { Contexts: [var context] } => $"{context} wasn't given",
        ContextsNotGiven { Contexts: var contexts } => $"{string.Join(", ", contexts.SkipLast(1))} and {contexts[^1]} weren't given",
        _ => throw new ArgumentException($"Unknown event {skipped.GetType()}.", nameof(skipped)),
    };

    private static string SignOf(string comparison) => comparison switch
    {
        Comparisons.Equal => "=",
        Comparisons.Less => "<",
        Comparisons.Greater => ">",
        Comparisons.LessOrEqual => "<=",
        Comparisons.GreaterOrEqual => ">=",
        _ => throw new ArgumentException($"Unknown comparison '{comparison}'.", nameof(comparison)),
    };

    private void Line(string text, string remark = "")
    {
        var line = new StringBuilder().Append(' ', _depth * 2).Append(text);
        if (remark.Length > 0)
        {
            line.Append(' ', Math.Max(1, RemarkColumn - line.Length)).Append(remark);
        }

        output.Write(line.Append('\n').ToString());
    }

    /// <summary>Writes a value. Records can be nested deeper than calls can be, so what is left to write is kept in a list.</summary>
    private static string Format(DataValue value)
    {
        var text = new StringBuilder();
        var left = new Stack<object>([value]);
        while (left.TryPop(out var next))
        {
            switch (next)
            {
                case string written:
                    text.Append(written);
                    break;
                case TextValue { Value: var content }:
                    text.Append('"').Append(JsonEncodedText.Encode(content, JavaScriptEncoder.UnsafeRelaxedJsonEscaping)).Append('"');
                    break;
                case NumberValue { Value: var number }:
                    text.Append(number.ToString());
                    break;
                case DataObject { Fields: var fields }:
                    text.Append("{ ");
                    left.Push(fields.Count == 0 ? "}" : " }");
                    for (var index = fields.Count - 1; index >= 0; index--)
                    {
                        left.Push(fields[index].Value);
                        left.Push($"{(index == 0 ? "" : ", ")}{fields[index].Key}: ");
                    }

                    break;
                default:
                    throw new ArgumentException($"Unknown value {next.GetType()}.", nameof(value));
            }
        }

        return text.ToString();
    }
}
