using System.IO;
using System.Text;
using Kanban.Collector.Core.Services;
using MainAPP.Services;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MainAPP.Tests.Unit;

[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public sealed class AssistantFileReaderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "kanban-assistant-files-" + Guid.NewGuid().ToString("N"));

    public AssistantFileReaderTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void ReadLog_FiltersByDateLevelAndKeyword_NewestFirst()
    {
        var baseDir = Path.Combine(_root, "base");
        var logs = Path.Combine(baseDir, "Logs");
        Directory.CreateDirectory(logs);
        var today = Path.Combine(logs, "kanban_20261218.log");
        var yesterday = Path.Combine(logs, "kanban_20261217.log");
        File.WriteAllText(today, string.Join("\n",
            "2026-12-18 08:00:00.000 [INF] App: 启动完成",
            "2026-12-18 08:01:00.000 [WRN] Plc: 连接变慢 温度",
            "2026-12-18 08:02:00.000 [ERR] Plc: 读取失败 温度过高",
            "2026-12-18 08:03:00.000 [ERR] Plc: 重连成功") + "\n");
        File.WriteAllText(yesterday, "2026-12-17 08:00:00.000 [ERR] Plc: 昨天的错误\n");
        File.SetLastWriteTimeUtc(today, new DateTime(2026, 12, 18, 1, 0, 0, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(yesterday, new DateTime(2026, 12, 17, 1, 0, 0, DateTimeKind.Utc));
        var reader = new AssistantFileReader(new AppSettings(), baseDir, Path.Combine(_root, "data"));

        var filtered = reader.ReadLog("2026-12-18", "错误", "温度");

        Assert.Contains("kanban_20261218.log", filtered, StringComparison.Ordinal);
        Assert.Contains("读取失败 温度过高", filtered, StringComparison.Ordinal);
        Assert.DoesNotContain("启动完成", filtered, StringComparison.Ordinal);
        Assert.DoesNotContain("连接变慢", filtered, StringComparison.Ordinal);
        Assert.DoesNotContain("重连成功", filtered, StringComparison.Ordinal);

        var all = reader.ReadLog("2026-12-18", "", "");
        Assert.True(all.IndexOf("重连成功", StringComparison.Ordinal) < all.IndexOf("读取失败", StringComparison.Ordinal));

        var latest = reader.ReadLog("", "", "");
        Assert.Contains("kanban_20261218.log", latest, StringComparison.Ordinal);
        Assert.DoesNotContain("昨天的错误", latest, StringComparison.Ordinal);

        var missing = reader.ReadLog("2026-01-01", "", "");
        Assert.Contains("没有 2026-01-01 的日志", missing, StringComparison.Ordinal);
        Assert.Contains("2026-12-18", missing, StringComparison.Ordinal);
        Assert.Contains("日志日期只支持", reader.ReadLog("明天", "", ""), StringComparison.Ordinal);
        Assert.Contains("日志级别只支持", reader.ReadLog("2026-12-18", "严重", ""), StringComparison.Ordinal);
    }

    [Fact]
    public void ReadLog_WithoutLogDirectory_SaysSo()
    {
        var reader = new AssistantFileReader(new AppSettings(), Path.Combine(_root, "empty"), Path.Combine(_root, "data"));

        Assert.Contains("没有日志", reader.ReadLog("", "", ""), StringComparison.Ordinal);
    }

    [Fact]
    public void Exports_ListAndReadTextFiles_AndDescribeBinaryFiles()
    {
        var dataRoot = Path.Combine(_root, "data");
        var exports = Path.Combine(dataRoot, "Config", "Exports");
        var reports = Path.Combine(dataRoot, "Config", "Reports");
        Directory.CreateDirectory(exports);
        Directory.CreateDirectory(reports);
        var csv = Path.Combine(exports, "oee.csv");
        var pdf = Path.Combine(reports, "日报_2026-12-17.pdf");
        File.WriteAllText(csv, "设备,合格,不良\n注塑机A1,10,2\n注塑机B1,8,0\n", new UTF8Encoding(true));
        File.WriteAllBytes(pdf, [0x25, 0x50, 0x44, 0x46, 0x2D]);
        File.SetLastWriteTime(csv, new DateTime(2026, 12, 18, 9, 0, 0, DateTimeKind.Local));
        File.SetLastWriteTime(pdf, new DateTime(2026, 12, 17, 9, 0, 0, DateTimeKind.Local));
        var reader = new AssistantFileReader(new AppSettings(), Path.Combine(_root, "base"), dataRoot);

        var list = reader.ListExports();
        Assert.Contains("共 2 个", list, StringComparison.Ordinal);
        Assert.Contains("Exports/oee.csv", list, StringComparison.Ordinal);
        Assert.Contains("Reports/日报_2026-12-17.pdf", list, StringComparison.Ordinal);
        Assert.True(list.IndexOf("oee.csv", StringComparison.Ordinal) < list.IndexOf("日报", StringComparison.Ordinal));

        var head = reader.ReadExport("oee.csv", "");
        Assert.Contains("共 3 行", head, StringComparison.Ordinal);
        Assert.Contains("设备,合格,不良", head, StringComparison.Ordinal);
        Assert.DoesNotContain("\ufeff", head, StringComparison.Ordinal);

        var hit = reader.ReadExport("Exports/oee.csv", "B1");
        Assert.Contains("包含“B1”的 1 行", hit, StringComparison.Ordinal);
        Assert.Contains("3: 注塑机B1,8,0", hit, StringComparison.Ordinal);
        Assert.DoesNotContain("注塑机A1", hit, StringComparison.Ordinal);

        var binary = reader.ReadExport("日报_2026-12-17.pdf", "");
        Assert.Contains("Reports/日报_2026-12-17.pdf", binary, StringComparison.Ordinal);
        Assert.Contains("只能看到文件信息", binary, StringComparison.Ordinal);

        Assert.Contains("没有找到导出文件", reader.ReadExport("missing.csv", ""), StringComparison.Ordinal);
    }

    [Fact]
    public void ReadExport_RejectsPathsOutsideTheExportDirectories()
    {
        var dataRoot = Path.Combine(_root, "data");
        Directory.CreateDirectory(Path.Combine(dataRoot, "Config", "Exports"));
        File.WriteAllText(Path.Combine(_root, "secret.txt"), "不该读到的内容");
        var reader = new AssistantFileReader(new AppSettings(), Path.Combine(_root, "base"), dataRoot);

        foreach (var name in new[] { "../secret.txt", "Exports/../secret.txt", "..\\secret.txt", "Exports/sub/a.csv", "/etc/passwd" })
        {
            var text = reader.ReadExport(name, "");
            Assert.Contains("文件名无效", text, StringComparison.Ordinal);
            Assert.DoesNotContain("不该读到的内容", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ReadManual_ReturnsContentsAndMatchesHeadingOrBody()
    {
        var baseDir = Path.Combine(_root, "base");
        var dir = Path.Combine(baseDir, "手册");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "MainAPP用户使用手册.md"), string.Join("\n",
            "# 测试手册",
            "",
            "## 1. 报警",
            "<!-- page-help:alarm -->",
            "报警时要先看报警中心。",
            "<!-- /page-help -->",
            "",
            "### 1.1 确认报警",
            "确认前先到现场查看。",
            "",
            "## 2. 导出",
            "导出文件写到 Exports 文件夹。"), Encoding.UTF8);
        var reader = new AssistantFileReader(new AppSettings(), baseDir, Path.Combine(_root, "data"));

        var toc = reader.ReadManual("");
        Assert.Contains("目录", toc, StringComparison.Ordinal);
        Assert.Contains("## 1. 报警", toc, StringComparison.Ordinal);
        Assert.Contains("### 1.1 确认报警", toc, StringComparison.Ordinal);
        Assert.Contains("## 2. 导出", toc, StringComparison.Ordinal);
        Assert.DoesNotContain("page-help", toc, StringComparison.Ordinal);

        var heading = reader.ReadManual("报警");
        Assert.Contains("报警时要先看报警中心", heading, StringComparison.Ordinal);
        Assert.Contains("确认前先到现场查看", heading, StringComparison.Ordinal);
        Assert.DoesNotContain("导出文件写到", heading, StringComparison.Ordinal);
        Assert.DoesNotContain("page-help", heading, StringComparison.Ordinal);

        var body = reader.ReadManual("Exports");
        Assert.Contains("导出文件写到 Exports 文件夹", body, StringComparison.Ordinal);

        var cleaned = reader.ReadManual("报警怎么");
        Assert.Contains("报警时要先看报警中心", cleaned, StringComparison.Ordinal);

        Assert.Contains("没有找到", reader.ReadManual("不存在xyz"), StringComparison.Ordinal);
    }

    [Fact]
    public void RegisteredReader_ResolvesFromTheServiceCollection()
    {
        var services = new ServiceCollection();
        services.AddSingleton(new AppSettings());
        services.AddSingleton<AssistantFileReader>();
        services.AddSingleton<IAssistantFileReader>(sp => sp.GetRequiredService<AssistantFileReader>());
        using var provider = services.BuildServiceProvider();

        Assert.IsType<AssistantFileReader>(provider.GetRequiredService<IAssistantFileReader>());
    }

    [Fact]
    public void ReadManual_UsesEnglishManualForEnglishUi_AndHandlesMissingManual()
    {
        var baseDir = Path.Combine(_root, "en");
        var dir = Path.Combine(baseDir, "手册");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "MainAPP_User_Manual_EN.md"), "# Manual\n\n## 1. Alarm\nCheck the alarm center first.\n");
        var settings = new AppSettings { LanguageCode = "en-US" };
        var reader = new AssistantFileReader(settings, baseDir, Path.Combine(_root, "data"));

        var toc = reader.ReadManual("");
        Assert.Contains("MainAPP_User_Manual_EN.md", toc, StringComparison.Ordinal);
        Assert.Contains("## 1. Alarm", toc, StringComparison.Ordinal);

        var missing = new AssistantFileReader(settings, Path.Combine(_root, "missing"), Path.Combine(_root, "data"));
        Assert.Contains("没有找到内置使用手册", missing.ReadManual(""), StringComparison.Ordinal);
    }
}
