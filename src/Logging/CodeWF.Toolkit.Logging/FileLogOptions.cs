using LibraryResources = global::CodeWF.Toolkit.Logging.I18n.ResourceKeys;
namespace CodeWF.Toolkit.Logging;

using Microsoft.Extensions.Logging;

/// <summary>
/// 文件日志配置。
/// </summary>
public sealed record FileLogOptions
{
    private static readonly HashSet<string> FileNameTemplateAllowedTokens =
        ["Date", "Time", "Timestamp", "ProcessId", "MachineName", "Level"];

    /// <summary>
    /// 最终日志目录。组件不会自动追加子目录。
    /// </summary>
    public required string DirectoryPath { get; set; }

    /// <summary>
    /// 单个日志文件最大字节数。
    /// </summary>
    public long MaxFileSizeBytes { get; set; } = 1_000L * 1024 * 1024;

    public int RetentionDays { get; set; } = 30;

    public int? RetainedFileCountLimit { get; set; }

    public long? MaxDirectorySizeBytes { get; set; }

    public LogLevel MinimumLevel { get; set; } = LogLevel.Trace;

    /// <summary>
    /// 累积到此数量后立即刷新文件缓冲区。
    /// </summary>
    public int BatchSize { get; set; } = 200;

    /// <summary>
    /// 文件缓冲区最长刷新间隔。
    /// </summary>
    public TimeSpan FlushInterval { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// 日志时间格式。
    /// </summary>
    public string TimestampFormat { get; set; } = "yyyy-MM-dd HH:mm:ss.fff";

    /// <summary>
    /// 文本输出模板；为空时使用 CodeWF 默认详细格式。
    /// </summary>
    public string? OutputTemplate { get; set; }

    /// <summary>
    /// 日志文件名模板（声明式，与 <see cref="OutputTemplate"/> 同一格式化引擎）。占位符：
    /// {Date} / {Date:格式}——事件时间日期部分（默认 yyyy-MM-dd）；
    /// {Time} / {Time:格式}——事件时间时刻部分；{ProcessId}——当前进程 ID；
    /// {Level}——事件级别。静态业务前缀/后缀直接混写
    /// （如 "调度服务-{Date:yyyy-MM-dd}.log"、"{Date:yyyy-MM-dd}.{ProcessId}.log"）。
    /// 未设置时默认 {Date}.log（按天单文件）；文件超出 <see cref="MaxFileSizeBytes"/>
    /// 滚动时，组件在模板结果基础名后追加 _序号。
    /// 仅允许上述占位符与静态文本；{Message} 等内容占位符会在 Validate 阶段拒绝。
    /// </summary>
    public string FileNameTemplate { get; set; } = "{Date}.log";

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(DirectoryPath))
            throw new ArgumentException(global::CodeWF.Toolkit.Logging.LibraryText.Get(LibraryResources.Validation.DirectoryRequired), nameof(DirectoryPath));
        if (MaxFileSizeBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(MaxFileSizeBytes), global::CodeWF.Toolkit.Logging.LibraryText.Get(LibraryResources.Validation.FileSizePositive));
        if (RetentionDays <= 0)
            throw new ArgumentOutOfRangeException(nameof(RetentionDays), global::CodeWF.Toolkit.Logging.LibraryText.Get(LibraryResources.Validation.RetentionDaysPositive));
        if (RetainedFileCountLimit <= 0)
            throw new ArgumentOutOfRangeException(nameof(RetainedFileCountLimit), global::CodeWF.Toolkit.Logging.LibraryText.Get(LibraryResources.Validation.FileCountPositive));
        if (MaxDirectorySizeBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(MaxDirectorySizeBytes), global::CodeWF.Toolkit.Logging.LibraryText.Get(LibraryResources.Validation.DirectorySizePositive));
        if (!Enum.IsDefined(MinimumLevel))
            throw new ArgumentOutOfRangeException(nameof(MinimumLevel), global::CodeWF.Toolkit.Logging.LibraryText.Get(LibraryResources.Validation.FileLevel));
        if (BatchSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(BatchSize), global::CodeWF.Toolkit.Logging.LibraryText.Get(LibraryResources.Validation.BatchSizePositive));
        if (FlushInterval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(FlushInterval), global::CodeWF.Toolkit.Logging.LibraryText.Get(LibraryResources.Validation.FlushIntervalPositive));
        if (string.IsNullOrWhiteSpace(TimestampFormat))
            throw new ArgumentException(global::CodeWF.Toolkit.Logging.LibraryText.Get(LibraryResources.Validation.TimestampRequired), nameof(TimestampFormat));
        if (OutputTemplate is not null && !LogTemplateFormatter.TryValidate(OutputTemplate, out var templateError))
            throw new ArgumentException(templateError, nameof(OutputTemplate));
        // 文件名模板占位符白名单：放行时间/进程/机器/级别等标识类占位符，
        // 拒绝 {Message}/{Exception} 等内容占位符——日志内容灌进文件名会造成文件名不可预期。
        if (!LogTemplateFormatter.TryValidate(FileNameTemplate, out var fileNameError))
            throw new ArgumentException(fileNameError, nameof(FileNameTemplate));
        foreach (var token in LogTemplateFormatter.EnumerateTokens(FileNameTemplate))
        {
            if (!FileNameTemplateAllowedTokens.Contains(token))
                throw new ArgumentException(
                    global::CodeWF.Toolkit.Logging.LibraryText.Format(
                        LibraryResources.Template.UnsupportedFileNameToken, token), nameof(FileNameTemplate));
        }

        try
        {
            _ = DateTimeOffset.Now.ToString(TimestampFormat);
        }
        catch (FormatException ex)
        {
            throw new ArgumentException(global::CodeWF.Toolkit.Logging.LibraryText.Get(LibraryResources.Validation.TimestampInvalid), nameof(TimestampFormat), ex);
        }
    }
}
