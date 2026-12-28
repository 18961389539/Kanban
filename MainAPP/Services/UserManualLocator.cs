using Kanban.Localization;
using System.IO;
using Kanban.Collector.Core.Localization;
using Kanban.Collector.Core.Services;

namespace MainAPP.Services;

/// <summary>
/// 定位随界面语言选择的内置使用手册。中文界面用中文手册，其他语言用英文手册
/// （目前只有中/英两本手册，日文/葡文界面回退英文而不是中文）。
/// </summary>
public static class UserManualLocator
{
    public static string ExpectedFileName(AppSettings appSettings)
        => UsesChineseManual(appSettings) ? "MainAPP用户使用手册.md" : "MainAPP_User_Manual_EN.md";

    public static string? Resolve(AppSettings appSettings)
    {
        var fileName = ExpectedFileName(appSettings);
        var baseDir = AppContext.BaseDirectory;
        foreach (var dir in new[] { "手册", "Help", "Manual" })
        {
            var candidate = Path.Combine(baseDir, dir, fileName);
            if (File.Exists(candidate))
                return candidate;
        }

        var current = new DirectoryInfo(baseDir);
        for (var depth = 0; depth < 6 && current is not null; depth++)
        {
            var devCandidate = Path.Combine(current.FullName, "MainAPP", "手册", fileName);
            if (File.Exists(devCandidate))
                return devCandidate;
            current = current.Parent;
        }

        return null;
    }

    private static bool UsesChineseManual(AppSettings appSettings)
        => LocalizationCatalog.Normalize(appSettings.EffectiveLanguageCode)
            .StartsWith("zh", StringComparison.OrdinalIgnoreCase);
}
