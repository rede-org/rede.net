using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Rede.Net.Bindings;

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
            case OperationStarted { IsExternal: true } started:
                Line($"perform {started.Operation}", "(external → binding)");
                _depth++;
                break;
            case OperationStarted started:
                Line($"perform {started.Operation}", started.Cause == OperationCause.Initialization ? "(when initialized)" : "");
                _depth++;
                break;
            case EvaluationStarted started:
                var evaluated = string.Join(", ", started.Instances.Select(instance => $"{instance.Context} {Format(instance.Value)}"));
                Line(started.Instances.Count == 1 ? $"evaluate {evaluated}" : $"evaluate <{evaluated}>");
                _depth++;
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

    private void Line(string text, string remark = "")
    {
        var line = new StringBuilder().Append(' ', _depth * 2).Append(text);
        if (remark.Length > 0)
        {
            line.Append(' ', Math.Max(1, RemarkColumn - line.Length)).Append(remark);
        }

        output.Write(line.Append('\n').ToString());
    }

    private static string Format(DataValue value) => value switch
    {
        TextValue text => $"\"{JsonEncodedText.Encode(text.Value, JavaScriptEncoder.UnsafeRelaxedJsonEscaping)}\"",
        IntegerValue integer => integer.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
        DataObject { Fields.Count: 0 } => "{ }",
        DataObject data => $"{{ {string.Join(", ", data.Fields.Select(field => $"{field.Key}: {Format(field.Value)}"))} }}",
        _ => throw new ArgumentException($"Unknown value {value.GetType()}.", nameof(value)),
    };
}
