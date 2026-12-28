using System.Globalization;
using Kanban.Localization;

namespace Kanban.Collector.Core.Localization;

/// <summary>
/// 服务端 / 采集端面向用户的消息（审计明细、配置校验、健康检查、历史查询错误等）。
/// 译文统一维护在 Localization.csv 的 Core 资源中，与 ValidationMessages 共用同一语言快照。
/// </summary>
public static class ServerText
{
    private static CultureInfo s_culture = CultureInfo.GetCultureInfo("zh-CN");

    public static void ApplyLanguage(string? languageCode)
    {
        if (string.IsNullOrWhiteSpace(languageCode))
        {
            s_culture = CultureInfo.GetCultureInfo("zh-CN");
            return;
        }

        try
        {
            s_culture = CultureInfo.GetCultureInfo(languageCode);
        }
        catch (CultureNotFoundException)
        {
            s_culture = CultureInfo.GetCultureInfo("zh-CN");
        }
    }

    public static string Get(string key, string fallback)
        => LocalizationCatalog.Get("Core", key, s_culture.Name) ?? fallback;

    public static string Format(string key, string fallback, params object?[] args)
        => string.Format(s_culture, Get(key, fallback), args);
}
