using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Serilog;

namespace Kanban.Collector.Core.Services;

/// <summary>
/// 审计载荷归档：BeforeJson/AfterJson 超过数据库内联上限（4000 字符）时，
/// 完整 JSON 写入 {配置目录}/audit-full/{yyyyMMdd}/ 独立文件，数据库只保存引用
/// （truncated / full / sha256 / length / preview），查询、导出与界面可按引用还原完整内容。
/// 归档失败时降级为仅预览结构（仍保证是合法 JSON 且 sha256 可校验）。
/// </summary>
public static class AuditPayloadArchive
{
    /// <summary>数据库内联上限（与 AuditDbContext 列 MaxLength 对齐）。</summary>
    public const int InlineLimitChars = 4000;
    /// <summary>完整载荷归档目录名（位于配置目录下）。</summary>
    public const string FolderName = "audit-full";
    /// <summary>引用结构中携带的预览长度。</summary>
    private const int PreviewChars = 1200;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>
    /// 内联上限内的 JSON 原样返回；超长时落盘完整内容并返回引用 JSON。
    /// </summary>
    public static string? ArchiveIfNeeded(AppSettings settings, string? json)
    {
        if (string.IsNullOrEmpty(json) || json.Length <= InlineLimitChars) return json;
        try
        {
            var day = DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            var directory = settings.GetFilePath(Path.Combine(FolderName, day));
            Directory.CreateDirectory(directory);
            var fileName = $"{DateTime.Now:yyyyMMdd-HHmmss-fff}_{Guid.NewGuid():N}.json";
            File.WriteAllText(Path.Combine(directory, fileName), json);

            var sha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
            var relative = $"{FolderName}/{day}/{fileName}";
            return BuildReference(relative, sha256, json.Length, json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Log.Warning(ex, "审计完整载荷归档失败，降级为截断预览");
            return BuildPreviewOnly(json);
        }
    }

    /// <summary>
    /// 把数据库中的引用还原为完整 JSON；非引用、文件缺失或路径非法时原样返回。
    /// </summary>
    public static string? Expand(AppSettings? settings, string? json)
    {
        if (settings is null || string.IsNullOrEmpty(json)) return json;
        if (!json.Contains("\"truncated\"", StringComparison.Ordinal)) return json;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("truncated", out var truncated) || truncated.ValueKind != JsonValueKind.True
                || !root.TryGetProperty("full", out var fullElement) || fullElement.ValueKind != JsonValueKind.String)
                return json;

            var relative = fullElement.GetString();
            if (string.IsNullOrWhiteSpace(relative)) return json;

            // 仅允许访问 audit-full 目录内的相对路径，防止路径穿越
            var normalized = relative.Replace('\\', '/');
            if (normalized.Contains("..", StringComparison.Ordinal)
                || !normalized.StartsWith(FolderName + "/", StringComparison.Ordinal))
                return json;

            var path = settings.GetFilePath(normalized.Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(path) ? File.ReadAllText(path) : json;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Log.Warning(ex, "展开审计完整载荷失败，回退为内联引用");
            return json;
        }
    }

    /// <summary>清理超过保留天数的审计完整载荷目录，返回删除的天目录数。</summary>
    public static int CleanupOld(AppSettings settings, int retentionDays)
    {
        if (retentionDays <= 0) return 0;
        try
        {
            var root = settings.GetFilePath(FolderName);
            if (!Directory.Exists(root)) return 0;
            var cutoff = DateTime.Today.AddDays(-retentionDays);
            var removed = 0;
            foreach (var directory in Directory.EnumerateDirectories(root))
            {
                var name = Path.GetFileName(directory);
                if (!DateTime.TryParseExact(name, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                    || day >= cutoff)
                    continue;
                Directory.Delete(directory, recursive: true);
                removed++;
            }
            return removed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "清理审计完整载荷失败");
            return 0;
        }
    }

    private static string BuildReference(string relativePath, string sha256, int length, string json)
    {
        var previewLength = Math.Min(json.Length, PreviewChars);
        var reference = JsonSerializer.Serialize(new
        {
            truncated = true,
            full = relativePath,
            sha256,
            length,
            preview = json[..previewLength],
        }, JsonOptions);

        // 引用本身必须不超过内联上限（正常 1200 预览 + 元数据远小于 4000，极端情况再压缩预览）
        if (reference.Length > InlineLimitChars)
        {
            reference = JsonSerializer.Serialize(new
            {
                truncated = true,
                full = relativePath,
                sha256,
                length,
                preview = json[..Math.Min(json.Length, 200)],
            }, JsonOptions);
        }
        return reference;
    }

    private static string BuildPreviewOnly(string json)
    {
        var sha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
        // 不含 full 字段的引用：预览长度取内联上限的 1/4，保证总长受控
        var previewLength = Math.Min(json.Length, InlineLimitChars / 4);
        return JsonSerializer.Serialize(new
        {
            truncated = true,
            sha256,
            length = json.Length,
            preview = json[..previewLength],
        }, JsonOptions);
    }
}
