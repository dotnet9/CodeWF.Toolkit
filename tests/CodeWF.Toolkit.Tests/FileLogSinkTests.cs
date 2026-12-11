using CodeWF.Toolkit.Logging;
using CodeWF.Toolkit.Logging.Extensions;

using Microsoft.Extensions.Logging;

using Xunit;

namespace CodeWF.Toolkit.Tests;

/// <summary>FileLogSink 文件名模板与滚动/清理行为的单元测试（2026-12-11 文件名规则宿主化）。</summary>
public sealed class FileLogSinkTests
{
    private static CodeWFLogEvent Event(DateTimeOffset timestamp, string message) => new()
    {
        Sequence = 0,
        Timestamp = timestamp,
        Level = LogLevel.Information,
        CategoryName = "CodeWF.Toolkit.Logging.Logger",
        Message = message,
    };

    private static async Task<string> WriteOne(string directory, FileLogOptions options, DateTimeOffset timestamp, string message, string? outputTemplate = null)
    {
        options.DirectoryPath = directory;
        await using var sink = new FileLogSink(options, new FileOutputTemplateController(outputTemplate));
        await sink.WriteAsync(Event(timestamp, message), CancellationToken.None);
        return Path.Combine(directory, ResolveWrittenName(directory));
    }

    private static string ResolveWrittenName(string directory)
    {
        var files = Directory.GetFiles(directory, "*.log");
        Assert.True(files.Length > 0, "no log file written");
        return files[0];
    }

    [Fact]
    public async Task DefaultTemplate_ByDay_SingleFileWithoutProcessId()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tklog-" + Guid.NewGuid().ToString("N"));
        try
        {
            var timestamp = new DateTimeOffset(2026, 1, 2, 10, 0, 0, TimeSpan.Zero);
            var path = await WriteOne(directory, new FileLogOptions { DirectoryPath = directory }, timestamp, "hello");

            Assert.Equal("2026-01-02.log", Path.GetFileName(path));
            Assert.DoesNotContain("Log_", Path.GetFileName(path));
            Assert.Contains("hello", File.ReadAllText(path));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task Template_StaticPrefixAndFormat_ComposesName()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tklog-" + Guid.NewGuid().ToString("N"));
        try
        {
            var options = new FileLogOptions
            {
                DirectoryPath = directory,
                FileNameTemplate = "调度服务-{Date:yyyy-MM-dd}.log",
            };
            var timestamp = new DateTimeOffset(2026, 1, 2, 10, 0, 0, TimeSpan.Zero);
            var path = await WriteOne(directory, options, timestamp, "hello");

            Assert.Contains("调度服务-2026-01-02.log", Path.GetFileName(path));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task Template_ProcessId_ExpandsToCurrentProcess()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tklog-" + Guid.NewGuid().ToString("N"));
        try
        {
            var options = new FileLogOptions
            {
                DirectoryPath = directory,
                FileNameTemplate = "{Date}.{ProcessId}.log",
            };
            var timestamp = new DateTimeOffset(2026, 1, 2, 10, 0, 0, TimeSpan.Zero);
            var path = await WriteOne(directory, options, timestamp, "hello");

            Assert.Contains(Environment.ProcessId.ToString(), Path.GetFileName(path));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task Template_UnderscoreDateFormat_IsLegalFileName()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tklog-" + Guid.NewGuid().ToString("N"));
        try
        {
            var options = new FileLogOptions { DirectoryPath = directory, FileNameTemplate = "log-{Date:yyyy_MM_dd}.log" };
            var timestamp = new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
            var path = await WriteOne(directory, options, timestamp, "hello");

            Assert.Contains("log-2026_12_11.log", Path.GetFileName(path));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task Template_IllegalFileNameChars_AreSanitized()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tklog-" + Guid.NewGuid().ToString("N"));
        try
        {
            var options = new FileLogOptions { DirectoryPath = directory, FileNameTemplate = "{Date}_{Time:HH:mm:ss}.log" };
            var timestamp = new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
            var path = await WriteOne(directory, options, timestamp, "hello");

            // 冒号在 Windows 文件名非法：自动转下划线而非抛异常。
            Assert.Contains("10_00_00", Path.GetFileName(path));
            Assert.DoesNotContain(':', Path.GetFileName(path));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task Template_MachineName_ExpandsToHost()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tklog-" + Guid.NewGuid().ToString("N"));
        try
        {
            var options = new FileLogOptions { DirectoryPath = directory, FileNameTemplate = "{MachineName}-{Date}.log" };
            var timestamp = new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
            var path = await WriteOne(directory, options, timestamp, "hello");

            Assert.Contains(Environment.MachineName, Path.GetFileName(path));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task Rolling_SizeOverflow_AppendsSequence()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tklog-" + Guid.NewGuid().ToString("N"));
        try
        {
            var options = new FileLogOptions { DirectoryPath = directory, FileNameTemplate = "{Date}.log", MaxFileSizeBytes = 120 };
            var directoryInfo = Directory.CreateDirectory(directory);
            var timestamp = new DateTimeOffset(2026, 1, 2, 10, 0, 0, TimeSpan.Zero);
            await using (var sink = new FileLogSink(options, new FileOutputTemplateController()))
            {
                for (var i = 0; i < 5; i++)
                {
                    await sink.WriteAsync(Event(timestamp.AddMinutes(i), new string('x', 40) + i), CancellationToken.None);
                }
            }

            var files = directoryInfo.GetFiles("*.log").OrderBy(f => f.Name).ToList();
            Assert.True(files.Count >= 2, $"expected rolling files, got {files.Count}");
            Assert.Contains(files, file => file.Name.Contains("_1"));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task DateChange_RollsToNewDayFile()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tklog-" + Guid.NewGuid().ToString("N"));
        try
        {
            var options = new FileLogOptions { DirectoryPath = directory, FileNameTemplate = "{Date}.log" };
            {
                await using var sink = new FileLogSink(options, new FileOutputTemplateController());
                await sink.WriteAsync(Event(new DateTimeOffset(2026, 1, 2, 23, 59, 0, TimeSpan.Zero), "day1"), CancellationToken.None);
                await sink.WriteAsync(Event(new DateTimeOffset(2026, 1, 3, 0, 1, 0, TimeSpan.Zero), "day2"), CancellationToken.None);
            }

            // 断言在 sink 释放后执行（句柄关闭，读取不受 FileShare 限制）。
            Assert.True(File.Exists(Path.Combine(directory, "2026-01-02.log")));
            Assert.True(File.Exists(Path.Combine(directory, "2026-01-03.log")));
            Assert.Contains("day1", File.ReadAllText(Path.Combine(directory, "2026-01-02.log")));
            Assert.Contains("day2", File.ReadAllText(Path.Combine(directory, "2026-01-03.log")));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void Validate_RejectsContentPlaceholderInFileName()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tklog-" + Guid.NewGuid().ToString("N"));
        var options = new FileLogOptions { DirectoryPath = directory, FileNameTemplate = "{Message}.log" };
        var error = Assert.Throws<ArgumentException>(() => options.Validate());
        Assert.Equal("FileNameTemplate", error.ParamName);
    }

    [Fact]
    public void Validate_AcceptsIdentifierPlaceholders()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tklog-" + Guid.NewGuid().ToString("N"));
        var options = new FileLogOptions { DirectoryPath = directory, FileNameTemplate = "{Date:yyyy-MM-dd}.{ProcessId}.{Level}.log" };
        options.Validate();
    }

    [Fact]
    public async Task OutputTemplate_OmitsCategoryPrefix()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tklog-" + Guid.NewGuid().ToString("N"));
        try
        {
            var options = new FileLogOptions
            {
                DirectoryPath = directory,
                OutputTemplate = "{Timestamp:yyyy-MM-dd HH:mm:ss} 【{Level:zh}】 {Message}{NewLine}",
            };
            var timestamp = new DateTimeOffset(2026, 1, 2, 10, 0, 0, TimeSpan.Zero);
            var path = await WriteOne(directory, options, timestamp, "hello", options.OutputTemplate);

            var content = File.ReadAllText(path);
            Assert.Contains("hello", content);
            Assert.DoesNotContain("(CodeWF.Toolkit.Logging.Logger)", content);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task Cleanup_RemovesFilesOlderThanRetentionDays()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tklog-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var stale = Path.Combine(directory, "2025-01-01.log");
            File.WriteAllText(stale, "old");
            File.SetLastWriteTimeUtc(stale, DateTimeOffset.UtcNow.AddDays(-40).UtcDateTime);
            var fresh = Path.Combine(directory, "2026-01-02.log");
            File.WriteAllText(fresh, "fresh");

            var options = new FileLogOptions { DirectoryPath = directory, FileNameTemplate = "{Date}.log", RetentionDays = 30 };
            {
                await using var sink = new FileLogSink(options, new FileOutputTemplateController());
                await sink.WriteAsync(Event(new DateTimeOffset(2026, 1, 2, 10, 0, 0, TimeSpan.Zero), "keep"), CancellationToken.None);
            }

            Assert.False(File.Exists(stale));
            Assert.True(File.Exists(fresh));
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }
}
