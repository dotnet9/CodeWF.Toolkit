using LibraryResources = global::CodeWF.Toolkit.Logging.I18n.ResourceKeys;
using CodeWF.Toolkit.Logging.Extensions;
using Microsoft.Extensions.Logging;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace CodeWF.Toolkit.Logging;

public static class LogTemplateFormatter
{
    private static readonly HashSet<string> SupportedTokens =
    [
        "Timestamp", "Level", "Category", "CategoryName", "EventId", "EventName",
        "Message", "MessageTemplate", "UserMessage", "Properties", "Scopes", "Activity",
        "TraceId", "SpanId", "ParentId", "TraceState", "TraceFlags", "ActivityTags",
        "ActivityBaggage", "Exception", "NewLine", "ProcessId", "MachineName", "Date", "Time"
    ];
    private static readonly ConditionalWeakTable<string, CompiledLogTemplate> CompiledTemplates = new();

    public static string Format(CodeWFLogEvent logEvent, string outputTemplate, string fallbackTimestampFormat)
    {
        var template = GetCompiledTemplate(outputTemplate);
        var builder = new StringBuilder(outputTemplate.Length + logEvent.Message.Length + 32);
        foreach (var part in template.Parts)
        {
            builder.Append(part.TokenName is null
                ? part.Text
                : FormatToken(logEvent, part, fallbackTimestampFormat));
        }

        return builder.ToString();
    }

    public static IReadOnlyList<LogTemplateSegment> FormatSegments(
        CodeWFLogEvent logEvent,
        string outputTemplate,
        string fallbackTimestampFormat)
    {
        var template = GetCompiledTemplate(outputTemplate);
        var segments = new List<LogTemplateSegment>(template.Parts.Length);
        foreach (var part in template.Parts)
        {
            segments.Add(new LogTemplateSegment(
                part.TokenName is null
                    ? part.Text
                    : FormatToken(logEvent, part, fallbackTimestampFormat),
                part.TokenName));
        }

        return segments;
    }

    /// <summary>按出现顺序枚举模板中的全部占位符名（不含花括号与格式段）。</summary>
    public static IEnumerable<string> EnumerateTokens(string template)
    {
        foreach (var part in GetCompiledTemplate(template).Parts)
        {
            if (part.TokenName is not null)
            {
                yield return part.TokenName;
            }
        }
    }

    public static bool TryValidate(string? template, out string? error)
    {
        if (string.IsNullOrWhiteSpace(template))
        {
            error = global::CodeWF.Toolkit.Logging.LibraryText.Get(LibraryResources.Template.Required);
            return false;
        }

        for (var index = 0; index < template.Length; index++)
        {
            if (template[index] == '{')
            {
                if (index + 1 < template.Length && template[index + 1] == '{')
                {
                    index++;
                    continue;
                }

                var end = template.IndexOf('}', index + 1);
                if (end < 0)
                {
                    error = global::CodeWF.Toolkit.Logging.LibraryText.Format(LibraryResources.Template.MissingClosingBrace, index);
                    return false;
                }

                var rawToken = template[(index + 1)..end];
                if (rawToken.Contains('{'))
                {
                    error = global::CodeWF.Toolkit.Logging.LibraryText.Format(LibraryResources.Template.UnescapedOpeningBrace, index);
                    return false;
                }

                var (name, format) = SplitToken(rawToken);
                if (!SupportedTokens.Contains(name))
                {
                    error = global::CodeWF.Toolkit.Logging.LibraryText.Format(LibraryResources.Template.UnsupportedToken, name);
                    return false;
                }

                if (!TryValidateFormat(name, format, out error)) return false;
                index = end;
                continue;
            }

            if (template[index] != '}') continue;
            if (index + 1 < template.Length && template[index + 1] == '}')
            {
                index++;
                continue;
            }

            error = global::CodeWF.Toolkit.Logging.LibraryText.Format(LibraryResources.Template.UnescapedClosingBrace, index);
            return false;
        }

        _ = GetCompiledTemplate(template);
        error = null;
        return true;
    }

    public static string FormatProperties(IReadOnlyList<LogProperty> properties)
    {
        return properties.Count == 0
            ? string.Empty
            : string.Join(", ", properties.Select(property =>
                $"{property.Name}={LogValueFormatter.ToDisplayString(property.Value)}"));
    }

    public static string FormatScopes(IReadOnlyList<LogScope> scopes)
    {
        if (scopes.Count == 0) return string.Empty;

        return string.Join(" => ", scopes.Select(scope =>
        {
            var properties = FormatProperties(scope.Properties);
            if (string.IsNullOrWhiteSpace(scope.Text)) return properties;
            return string.IsNullOrWhiteSpace(properties) ? scope.Text : $"{scope.Text} {{{properties}}}";
        }));
    }

    public static string FormatActivity(CodeWFLogEvent logEvent)
    {
        var parts = new List<string>(4);
        AddPart(parts, "TraceId", logEvent.TraceId);
        AddPart(parts, "SpanId", logEvent.SpanId);
        AddPart(parts, "ParentId", logEvent.ParentId);
        AddPart(parts, "TraceState", logEvent.TraceState);
        return string.Join(" ", parts);
    }

    internal static CompiledLogTemplate GetCompiledTemplate(string template)
    {
        ArgumentNullException.ThrowIfNull(template);
        return CompiledTemplates.GetValue(template, static value => Compile(value));
    }

    private static string FormatToken(
        CodeWFLogEvent logEvent,
        TemplatePart token,
        string fallbackTimestampFormat)
    {
        return token.TokenName switch
        {
            "Timestamp" => FormatTimestamp(logEvent.Timestamp, token.Format, fallbackTimestampFormat),
            "Date" => FormatTimestamp(logEvent.Timestamp, token.Format ?? "yyyy-MM-dd", fallbackTimestampFormat),
            "Time" => FormatTimestamp(logEvent.Timestamp, token.Format ?? "HH:mm:ss", fallbackTimestampFormat),
            "Level" => FormatLevel(logEvent, token.Format),
            "Category" or "CategoryName" => logEvent.CategoryName,
            "EventId" => FormatEventId(logEvent.EventId),
            "EventName" => logEvent.EventId.Name,
            "Message" => logEvent.Message,
            "MessageTemplate" => logEvent.MessageTemplate,
            "UserMessage" => string.IsNullOrWhiteSpace(logEvent.UserMessage)
                ? logEvent.Message
                : logEvent.UserMessage,
            "Properties" => FormatProperties(logEvent.Properties),
            "Scopes" => FormatScopes(logEvent.Scopes),
            "Activity" => FormatActivity(logEvent),
            "TraceId" => logEvent.TraceId,
            "SpanId" => logEvent.SpanId,
            "ParentId" => logEvent.ParentId,
            "TraceState" => logEvent.TraceState,
            "TraceFlags" => logEvent.TraceFlags.ToString(),
            "ActivityTags" => FormatProperties(logEvent.ActivityTags),
            "ActivityBaggage" => FormatProperties(logEvent.ActivityBaggage),
            "Exception" => logEvent.Exception?.ToString(),
            "NewLine" => Environment.NewLine,
            "ProcessId" => Environment.ProcessId.ToString(CultureInfo.InvariantCulture),
            "MachineName" => Environment.MachineName,
            _ => "{" + token.Text + "}"
        } ?? string.Empty;
    }

    private static CompiledLogTemplate Compile(string template)
    {
        var parts = new List<TemplatePart>();
        var literal = new StringBuilder();
        for (var index = 0; index < template.Length; index++)
        {
            var current = template[index];
            if (current == '{')
            {
                if (index + 1 < template.Length && template[index + 1] == '{')
                {
                    literal.Append('{');
                    index++;
                    continue;
                }

                var end = template.IndexOf('}', index + 1);
                if (end > index)
                {
                    AddLiteralPart(parts, literal);
                    var rawToken = template[(index + 1)..end];
                    var (name, format) = SplitToken(rawToken);
                    parts.Add(new TemplatePart(rawToken, name, format));
                    index = end;
                    continue;
                }
            }

            if (current == '}' && index + 1 < template.Length && template[index + 1] == '}')
            {
                literal.Append('}');
                index++;
                continue;
            }

            literal.Append(current);
        }

        AddLiteralPart(parts, literal);
        return new CompiledLogTemplate(parts.ToArray());
    }

    private static void AddLiteralPart(List<TemplatePart> parts, StringBuilder literal)
    {
        if (literal.Length == 0) return;
        parts.Add(new TemplatePart(literal.ToString(), null, null));
        literal.Clear();
    }

    internal sealed class CompiledLogTemplate(TemplatePart[] parts)
    {
        internal TemplatePart[] Parts { get; } = parts;
    }

    internal readonly record struct TemplatePart(string Text, string? TokenName, string? Format);

    private static (string Name, string? Format) SplitToken(string token)
    {
        var separator = token.IndexOf(':');
        return separator < 0
            ? (token.Trim(), null)
            : (token[..separator].Trim(), token[(separator + 1)..]);
    }

    private static bool TryValidateFormat(string name, string? format, out string? error)
    {
        if (string.IsNullOrWhiteSpace(format))
        {
            error = null;
            return true;
        }

        if (name is "Timestamp" or "Date" or "Time")
        {
            try { _ = DateTimeOffset.Now.ToString(format, CultureInfo.InvariantCulture); }
            catch (FormatException)
            {
                error = global::CodeWF.Toolkit.Logging.LibraryText.Format(LibraryResources.Template.InvalidTimestamp, format);
                return false;
            }
            error = null;
            return true;
        }

        if (name == "Level" && format is "localized" or "zh" or "u3" or "u4")
        {
            error = null;
            return true;
        }

        error = global::CodeWF.Toolkit.Logging.LibraryText.Format(LibraryResources.Template.UnsupportedFormat, name, format);
        return false;
    }

    private static string FormatTimestamp(DateTimeOffset timestamp, string? format, string fallbackTimestampFormat)
    {
        try
        {
            return timestamp.ToString(
                string.IsNullOrWhiteSpace(format) ? fallbackTimestampFormat : format,
                CultureInfo.InvariantCulture);
        }
        catch (FormatException)
        {
            return timestamp.ToString(fallbackTimestampFormat, CultureInfo.InvariantCulture);
        }
    }

    private static string FormatLevel(CodeWFLogEvent logEvent, string? format)
    {
        return format switch
        {
            "localized" => string.IsNullOrWhiteSpace(logEvent.LocalizedLevel)
                ? logEvent.Level.Description()
                : logEvent.LocalizedLevel,
            "zh" => logEvent.Level.Description(),
            "u3" => ToUpperInvariant(logEvent.Level, 3),
            "u4" => ToUpperInvariant(logEvent.Level, 4),
            _ => logEvent.Level.ToString()
        };
    }

    private static string ToUpperInvariant(LogLevel level, int length)
    {
        var text = level switch
        {
            LogLevel.Information => "Info",
            LogLevel.Warning => "Warn",
            LogLevel.Critical => "Critical",
            _ => level.ToString()
        };

        return text.Length <= length
            ? text.ToUpperInvariant()
            : text[..length].ToUpperInvariant();
    }

    private static string FormatEventId(EventId eventId)
    {
        if (eventId.Id == 0 && string.IsNullOrWhiteSpace(eventId.Name)) return string.Empty;
        return string.IsNullOrWhiteSpace(eventId.Name)
            ? eventId.Id.ToString(CultureInfo.InvariantCulture)
            : $"{eventId.Id}:{eventId.Name}";
    }

    private static void AddPart(List<string> parts, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            parts.Add($"{name}={value}");
    }
}
