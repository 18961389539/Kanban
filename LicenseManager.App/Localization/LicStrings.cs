using System.Globalization;
using Kanban.Localization;

namespace LicenseManager.Localization;

/// <summary>
/// 激活对话框文案入口。译文统一维护在 MainAPP/Resources/Localization.csv（Wpf 资源，Lic_ 前缀）；
/// MainAPP 启动时已应用界面语言，这里按当前 UI 文化读取，缺失译文时回退中文。
/// </summary>
public static class LicStrings
{
    /// <summary>由 MainAPP 启动时注入本地化覆盖查询（与 MainAPP.Resources.Strings.TryGetOverride 同源）。</summary>
    public static Func<string, CultureInfo, string?>? TryGetOverride { get; set; }

    private static string Get(string key, string fallback)
    {
        var culture = CultureInfo.CurrentUICulture;
        if (TryGetOverride?.Invoke(key, culture) is string overrideValue)
            return overrideValue;
        return LocalizationCatalog.Get("Wpf", key, culture.Name) ?? fallback;
    }

    public static string Title => Get("Lic_Title", "软件激活");
    public static string MachineCodePrompt => Get("Lic_MachineCodePrompt", "当前机器码（请将此码发送给管理员以获取激活码）：");
    public static string Copy => Get("Lic_Copy", "复制");
    public static string ProductKeyPrompt => Get("Lic_ProductKeyPrompt", "请输入激活码：");
    public static string ProductKeyPlaceholder => Get("Lic_ProductKeyPlaceholder", "粘贴激活码（支持旧版和新版格式）");
    public static string Cancel => Get("Lic_Cancel", "取消");
    public static string Activate => Get("Lic_Activate", "激活");
    public static string Activated => Get("Lic_Activated", "激活成功！");
    public static string MachineCodeCopied => Get("Lic_MachineCodeCopied", "机器码已复制到剪贴板");
    public static string CopyFailed => Get("Lic_CopyFailed", "复制失败，请手动记录机器码");
    public static string FingerprintFailed => Get("Lic_FingerprintFailed", "无法采集任何硬件标识（CPU/主板/磁盘/MachineGuid/MAC 均失败），无法生成机器码。");

    public static string LockoutSeconds(int seconds)
        => string.Format(CultureInfo.CurrentCulture,
            Get("Lic_LockoutSeconds", "错误次数过多，已锁定。请 {0} 秒后重试。"), seconds);

    public static string LockoutMinutes(int minutes)
        => string.Format(CultureInfo.CurrentCulture,
            Get("Lic_LockoutMinutes", "错误次数过多，已锁定 {0} 分钟。"), minutes);

    public static string InvalidKeyRemaining(int remainingAttempts)
        => string.Format(CultureInfo.CurrentCulture,
            Get("Lic_InvalidKeyRemaining", "激活码无效或与当前机器不匹配，剩余尝试次数：{0}。"), remainingAttempts);

    public static string InvalidKey => Get("Lic_InvalidKey", "激活码无效或与当前机器不匹配。");

    public static string KeyExpired(string expireDate)
        => string.Format(CultureInfo.CurrentCulture,
            Get("Lic_KeyExpired", "该激活码已于 {0} 过期。"), expireDate);

    public static string SigningKeyMissing(string path)
        => string.Format(CultureInfo.CurrentCulture,
            Get("Lic_SigningKeyMissing", "签发私钥不存在：{0}。请先在签发机初始化 license-signing-key.pem。"), path);

    public static string SigningKeyMismatch
        => Get("Lic_SigningKeyMismatch", "签发私钥与客户端内置公钥不匹配。请恢复正确的 license-signing-key.pem，或重新发布包含匹配公钥的客户端。");

    public static string SigningKeyLoadFailed(string path)
        => string.Format(CultureInfo.CurrentCulture,
            Get("Lic_SigningKeyLoadFailed", "签发私钥无法加载：{0}。"), path);
}
