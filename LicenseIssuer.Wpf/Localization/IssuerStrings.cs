using System.Globalization;
using Kanban.Localization;

namespace LicenseIssuer.Wpf.Localization;

/// <summary>
/// 激活码签发工具文案入口。译文统一维护在 MainAPP/Resources/Localization.csv（Wpf 资源，Iss_ 前缀）；
/// 工具无语言设置，按系统 UI 文化（CultureInfo.CurrentUICulture）读取，缺失译文时回退中文。
/// </summary>
public static class IssuerStrings
{
    private static string Get(string key, string fallback)
        => LocalizationCatalog.Get("Wpf", key, CultureInfo.CurrentUICulture.Name) ?? fallback;

    private static string Format(string key, string fallback, params object[] args)
        => string.Format(CultureInfo.CurrentCulture, Get(key, fallback), args);

    public static string Title => Get("Iss_Title", "激活码签发工具");
    public static string Heading => Get("Iss_Heading", "激活码签发");
    public static string Subtitle => Get("Iss_Subtitle", "粘贴客户提供的机器码，生成激活码后发给客户");
    public static string MachineCodeLabel => Get("Iss_MachineCodeLabel", "机器码（8 位，A-Z 与 2-7）");
    public static string AuthTypeLabel => Get("Iss_AuthTypeLabel", "授权类型");
    public static string Permanent => Get("Iss_Permanent", "永久授权");
    public static string ExpireHint => Get("Iss_ExpireHint", "（到期日，按 UTC）");
    public static string Generate => Get("Iss_Generate", "生成激活码");
    public static string ActivationCodeLabel => Get("Iss_ActivationCodeLabel", "激活码");
    public static string Copy => Get("Iss_Copy", "复制");
    public static string Copied => Get("Iss_Copied", "激活码已复制到剪贴板。");
    public static string CopyUnavailable => Get("Iss_CopyUnavailable", "剪贴板暂不可用，请稍后重试。");
    public static string ErrMachineCodeFormat => Get("Iss_ErrMachineCodeFormat", "机器码不是合法的 Base32 编码（仅允许 A-Z 与 2-7）。");
    public static string ErrExpireRequired => Get("Iss_ErrExpireRequired", "请选择到期日期，或勾选「永久授权」。");

    public static string ErrMachineCodeLength(int length)
        => Format("Iss_ErrMachineCodeLength", "机器码必须为 8 字符，当前 {0} 位。", length);

    public static string TypeLimited(string expireDate)
        => Format("Iss_TypeLimited", "限期授权（到期 {0}）", expireDate);

    public static string GeneratedCopied(string typeText, string savedPath)
        => Format("Iss_GeneratedCopied", "已生成{0}，激活码已复制到剪贴板。记录已保存：{1}", typeText, savedPath);

    public static string GeneratedNotCopied(string typeText, string savedPath)
        => Format("Iss_GeneratedNotCopied", "已生成{0}，记录已保存：{1}；剪贴板暂不可用，请点击“复制”。", typeText, savedPath);

    public static string GeneratedFailed(string detail)
        => Format("Iss_GeneratedFailed", "生成失败：{0}", detail);
}
