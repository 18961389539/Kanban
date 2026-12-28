using Kanban.Localization;
using System.Collections.Generic;
using Kanban.Contracts.Dtos;
using Kanban.Collector.Core.Localization;
using Kanban.Collector.Core.Models;
using Kanban.Collector.Core.Services;
using Xunit;
using System.Globalization;
using System.IO;
using System.Xml.Linq;
using MainAPP.Resources;
using MainAPP.Services;

namespace MainAPP.Tests.Unit;

/// <summary>
/// 多语言测试：CSV 配置语言 resx key 一致性（防翻译缺失）、语言映射、启动应用、AppSettings 持久化。
/// </summary>
[Trait("Category", "Unit")]
[Collection("LocalizationSensitive")]
public class LocalizationTests
{
    private static string CreateOverrideFile(string content, System.Text.Encoding? encoding = null)
    {
        var path = Path.Combine(Path.GetTempPath(), $"KanbanLocalizationOverride_{Guid.NewGuid():N}.csv");
        File.WriteAllText(path, content, encoding ?? new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return path;
    }

    private static IReadOnlyList<string> ConfiguredLanguages()
    {
        var csvPath = Path.Combine(AppContext.BaseDirectory,
            "..", "..", "..", "..", "MainAPP", "Resources", "Localization.csv");
        return File.ReadLines(csvPath)
            .First()
            .TrimStart('\ufeff')
            .Split(',')
            .Skip(2)
            .ToArray();
    }

    private static Dictionary<string, string> ReadKeys(string language)
        => LocalizationCatalog.Keys("Wpf").ToDictionary(
            key => key,
            key => LocalizationCatalog.Get("Wpf", key, language) ?? "");

    [Fact]
    public void AllConfiguredLocales_HaveIdenticalKeySets_AndNonEmptyValues()
    {
        var resources = ConfiguredLanguages().ToDictionary(language => language, ReadKeys);
        var first = resources.Values.First();

        Assert.NotEmpty(first);
        foreach (var (language, values) in resources)
        {
            Assert.Equal(first.Keys.OrderBy(k => k), values.Keys.OrderBy(k => k));

            foreach (var key in first.Keys)
                Assert.False(string.IsNullOrWhiteSpace(values[key]), $"{language} 值缺失: {key}");
        }
    }

    [Fact]
    public void GetCultureName_MapsAllLanguages()
    {
        Assert.Equal("zh-CN", Localization.GetCultureName(AppLanguage.Zh));
        Assert.Equal("en-US", Localization.GetCultureName(AppLanguage.En));
        Assert.Equal("ja-JP", Localization.GetCultureName(AppLanguage.Ja));
        Assert.Equal("pt-BR", Localization.GetCultureName(AppLanguage.PtBr));
    }

    [Fact]
    public void LanguageCatalog_MatchesCsvHeader_AndSupportsDynamicCodes()
    {
        var csvPath = Path.Combine(AppContext.BaseDirectory,
            "../../../../MainAPP/Resources/Localization.csv");
        var header = File.ReadLines(csvPath, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
            .First()
            .TrimStart('\ufeff')
            .Split(',');

        Assert.Equal(header.Skip(2), LocalizationCatalog.LanguageCodes);
        Assert.Equal("zh-CN", LocalizationCatalog.Normalize("ZH-cn"));
        Assert.True(LocalizationCatalog.IsSupported("pt-br"));
        Assert.False(LocalizationCatalog.IsSupported("xx-YY"));
    }

    [Fact]
    public void AppSettings_LanguageCode_TakesPrecedenceOverLegacyEnum()
    {
        var app = new AppSettings
        {
            Language = AppLanguage.En,
            LanguageCode = "PT-br",
        };

        Assert.Equal("pt-BR", app.EffectiveLanguageCode);
        Assert.Equal(AppLanguage.PtBr, AppSettings.LegacyLanguage(app.EffectiveLanguageCode));
    }

    [Fact]
    public void AppSettings_NewConfiguredLanguage_IsNotOverwrittenByLegacyEnum()
    {
        var app = new AppSettings { LanguageCode = "zh-CN" };
        app.LanguageCode = LocalizationCatalog.LanguageCodes.First();

        Assert.Equal(LocalizationCatalog.DefaultLanguage, app.EffectiveLanguageCode);
    }

    [Theory]
    [InlineData("en-GB", "en-US")]
    [InlineData("ja-JP", "ja-JP")]
    [InlineData("pt-PT", "pt-BR")]
    [InlineData("zh-TW", "zh-CN")]
    [InlineData("fr-FR", "zh-CN")]
    public void DetectSystemLanguageCode_MapsUiCultureToSupportedLanguage(string uiCulture, string expected)
    {
        Assert.Equal(expected, AppSettings.DetectSystemLanguageCode(CultureInfo.GetCultureInfo(uiCulture)));
    }

    [Fact]
    public void Apply_SetsCurrentUICulture()
    {
        Localization.Apply(AppLanguage.En);
        Assert.Equal("en-US", CultureInfo.CurrentUICulture.Name);

        Localization.Apply(AppLanguage.Ja);
        Assert.Equal("ja-JP", CultureInfo.CurrentUICulture.Name);

        Localization.Apply(AppLanguage.PtBr);
        Assert.Equal("pt-BR", CultureInfo.CurrentUICulture.Name);

        Localization.Apply(AppLanguage.Zh); // 还原，避免影响并行测试
        Assert.Equal("zh-CN", CultureInfo.CurrentUICulture.Name);
    }

    [Fact]
    public void Apply_Forces24HourTimePatterns_EvenForEnglishCulture()
    {
        Localization.Apply(AppLanguage.En);
        Assert.Equal("HH:mm", CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern);
        Assert.Equal("HH:mm:ss", CultureInfo.CurrentCulture.DateTimeFormat.LongTimePattern);
        Assert.Equal("20:05", new DateTime(2026, 9, 16, 20, 5, 0).ToString("t"));
        Localization.Apply(AppLanguage.Zh);
    }

    [Fact]
    public void Strings_ResolvesPerCulture()
    {
        Localization.Apply(AppLanguage.Zh);
        Assert.Equal("主页", Strings.Nav_Home);
        Assert.Equal("运行", Strings.Status_Running);

        Localization.Apply(AppLanguage.En);
        Assert.Equal("Home", Strings.Nav_Home);
        Assert.Equal("Running", Strings.Status_Running);

        Localization.Apply(AppLanguage.Ja);
        Assert.Equal("ホーム", Strings.Nav_Home);
        Assert.Equal("稼働中", Strings.Status_Running);

        Localization.Apply(AppLanguage.PtBr);
        Assert.Equal("Início", Strings.Nav_Home);
        Assert.Equal("Em execução", Strings.Status_Running);
        Assert.Equal("Português", Strings.Language_Portuguese);

        Localization.Apply(AppLanguage.Zh);
    }

    [Fact]
    public void P1_LocalizedRuntimeHelpAndAssistantSurfaces_FollowUiLanguage()
    {
        var manualPath = Path.Combine(Path.GetTempPath(), $"KanbanHelp_{Guid.NewGuid():N}.md");
        File.WriteAllText(manualPath, "# Manual\n\n## 1. Alarm\nCheck first.\n");
        try
        {
            Localization.Apply(AppLanguage.En);
            ServerText.ApplyLanguage("en-US");

            // Core 运行时默认文案、数据源展示后缀与地址解析错误
            Assert.Equal("PLC not connected", ServerText.Get("Sv_Diag_PlcNotConnected", "PLC 未连接"));
            Assert.Equal("T (scheduled)", new DataSource { Name = "T" }.DisplayName);
            Assert.Equal("Unrecognized address format: BAD", PlcAddressParser.Parse("bad").ErrorMessage);

            // 帮助渲染器的 lang 与工具栏跟随界面语言
            var html = MarkdownHelpRenderer.RenderFile(manualPath, Path.GetTempPath());
            Assert.Contains("<html lang=\"en-US\">", html, StringComparison.Ordinal);
            Assert.Contains("Zoom out", html, StringComparison.Ordinal);
            Assert.Contains("Back to top", html, StringComparison.Ordinal);

            // AI 助手：工具标题与系统语言指令跟随界面语言
            Assert.Equal("Chart", AssistantToolCatalog.DisplayTitle("render_chart"));
            Assert.Contains("Always respond in English", AssistantPrompt.FullSystem, StringComparison.Ordinal);

            // 非中文界面手册回退英文而不是中文（ja/pt 暂无独立手册）
            Assert.Equal("MainAPP_User_Manual_EN.md",
                UserManualLocator.ExpectedFileName(new AppSettings { LanguageCode = "ja-JP" }));
            Assert.Equal("MainAPP_User_Manual_EN.md",
                UserManualLocator.ExpectedFileName(new AppSettings { LanguageCode = "pt-BR" }));
            Assert.Equal("MainAPP用户使用手册.md",
                UserManualLocator.ExpectedFileName(new AppSettings { LanguageCode = "zh-CN" }));
        }
        finally
        {
            ServerText.ApplyLanguage("zh-CN");
            Localization.Apply(AppLanguage.Zh);
            File.Delete(manualPath);
        }
    }

    [Fact]
    public void P2_DefaultData_LocalizesByConfiguredLanguage()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "kanban_p2_defaults_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var settings = new AppSettings { ConfigDirectory = tempDir };
            Directory.CreateDirectory(Path.GetDirectoryName(settings.SettingsFilePath)!);
            File.WriteAllText(settings.SettingsFilePath, """{"LanguageCode":"en-US","Shifts":[]}""");
            settings.Load();

            // 缺省标题与班次随配置语言生成（不依赖 ServerText.ApplyLanguage 的调用时机）
            Assert.Equal("Production Dashboard", settings.AppTitle);
            Assert.Equal(new[] { "Day shift", "Night shift" }, settings.Shifts.Select(s => s.Name).ToArray());

            ServerText.ApplyLanguage("en-US");
            var users = new UserStore(settings);
            users.Load();
            Assert.Equal("Administrator", users.Find("admin")!.DisplayName);
            Assert.Equal("Engineer", users.Find("engineer")!.DisplayName);
            Assert.Equal("Operator", users.Find("operator")!.DisplayName);

            var source = new DataSource
            {
                ExtensionData = new Dictionary<string, System.Text.Json.JsonElement>
                {
                    ["PlcAddress"] = System.Text.Json.JsonSerializer.SerializeToElement("D0"),
                },
            };
            source.MigrateLegacySingleValue();
            Assert.Equal("Value 1", source.Values.Single().Name);
        }
        finally
        {
            ServerText.ApplyLanguage("zh-CN");
            try { Directory.Delete(tempDir, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void AppSettings_Language_DefaultsToZh_AndPersistsRoundTrip()
    {
        var app = new AppSettings();
        Assert.Equal(AppLanguage.Zh, app.Language); // 默认中文

        app.Language = AppLanguage.PtBr;
        var json = System.Text.Json.JsonSerializer.Serialize(app, AppSettings.JsonOptions);
        var restored = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json, AppSettings.JsonOptions);
        Assert.NotNull(restored);
        Assert.Equal(AppLanguage.PtBr, restored!.Language);
    }

    [Fact]
    public void OverrideLoader_AppliesExistingKeys_AndAllowsPartialLanguageColumns()
    {
        var path = CreateOverrideFile("""
Resource,Key,zh-CN,en-US,ja-JP,pt-BR
Wpf,Nav_Home,,,,Página inicial
Core,PlcIpEmpty,,PLC host is empty,,
""");
        try
        {
            var result = LocalizationOverrideLoader.Load(
                path,
                Strings.IsKnownKey,
                Strings.GetEmbeddedValue);

            Assert.True(result.FileFound);
            Assert.True(result.IsValid, string.Join("; ", result.Errors));
            Assert.Equal(2, result.AppliedCount);

            Localization.Apply(AppLanguage.PtBr);
            Assert.Equal("Página inicial", Strings.Nav_Home);
            Localization.Apply(AppLanguage.En);
            ValidationMessages.ApplyLanguage(Localization.GetCultureName(AppLanguage.En));
            Assert.Equal("PLC host is empty", ValidationMessages.PlcIpEmpty);
        }
        finally
        {
            LocalizationOverrideStore.Clear();
            ValidationMessages.ApplyLanguage(null);
            Localization.Apply(AppLanguage.Zh);
            File.Delete(path);
        }
    }

    [Fact]
    public void OverrideLoader_RejectsUnknownKey_AndClearsAllOverrides()
    {
        var path = CreateOverrideFile("""
Resource,Key,zh-CN,en-US,ja-JP,pt-BR
Wpf,Nav_Home,主页覆盖,,,
Wpf,NotAnExistingKey,无效,,,
""");
        try
        {
            var result = LocalizationOverrideLoader.Load(
                path,
                Strings.IsKnownKey,
                Strings.GetEmbeddedValue);

            Assert.False(result.IsValid);
            Assert.Contains(result.Errors, error => error.Contains("不存在资源 Key"));
            Localization.Apply(AppLanguage.Zh);
            Assert.Equal("主页", Strings.Nav_Home);
        }
        finally
        {
            LocalizationOverrideStore.Clear();
            File.Delete(path);
        }
    }

    [Fact]
    public void OverrideLoader_RejectsPlaceholderMismatch_AndFallsBackToEmbeddedText()
    {
        var path = CreateOverrideFile("""
Resource,Key,zh-CN,en-US,ja-JP,pt-BR
Wpf,Common_RestartRequired,翻译 {0},,,
""");
        try
        {
            var result = LocalizationOverrideLoader.Load(
                path,
                Strings.IsKnownKey,
                Strings.GetEmbeddedValue);

            Assert.False(result.IsValid);
            Assert.Contains(result.Errors, error => error.Contains("占位符不一致"));
            Localization.Apply(AppLanguage.Zh);
            Assert.Equal("语言切换将在重启后生效。", Strings.Common_RestartRequired);
        }
        finally
        {
            LocalizationOverrideStore.Clear();
            File.Delete(path);
        }
    }

    [Fact]
    public void OverrideLoader_ValidatesWpfKeysWithoutWpfResourceManager()
    {
        var path = CreateOverrideFile("""
Resource,Key,zh-CN,en-US,ja-JP,pt-BR
Wpf,NotAnExistingKey,无效值,,,
""");
        try
        {
            var result = LocalizationOverrideLoader.Load(path);

            Assert.False(result.IsValid);
            Assert.Contains(result.Errors, error => error.Contains("不存在资源 Key"));
            Assert.Empty(LocalizationOverrideStore.Snapshot());
        }
        finally
        {
            LocalizationOverrideStore.Clear();
            File.Delete(path);
        }
    }

    [Fact]
    public void OverrideLoader_AcceptsSemicolonAndCaseInsensitiveLanguageHeaders()
    {
        var path = CreateOverrideFile("""
Resource;Key;ZH-cn;EN-us;JA-jp;PT-br
Wpf;Nav_Home;;Página inicial;;
""");
        try
        {
            var result = LocalizationOverrideLoader.Load(path);

            Assert.True(result.IsValid, string.Join("; ", result.Errors));
            Assert.Equal(1, result.AppliedCount);
            Localization.Apply(AppLanguage.En);
            Assert.Equal("Página inicial", Strings.Nav_Home);
        }
        finally
        {
            LocalizationOverrideStore.Clear();
            Localization.Apply(AppLanguage.Zh);
            File.Delete(path);
        }
    }

    [Fact]
    public void OverrideLoader_AcceptsTabSeparatedUtf8WithBom()
    {
        var path = CreateOverrideFile(
            "Resource\tKey\tzh-CN\ten-US\tja-JP\tpt-BR\nWpf\tNav_Home\t\tTab home\t\t\n",
            new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        try
        {
            var result = LocalizationOverrideLoader.Load(path);

            Assert.True(result.IsValid, string.Join("; ", result.Errors));
            Assert.Equal(1, result.AppliedCount);
            Localization.Apply(AppLanguage.En);
            Assert.Equal("Tab home", Strings.Nav_Home);
        }
        finally
        {
            LocalizationOverrideStore.Clear();
            Localization.Apply(AppLanguage.Zh);
            File.Delete(path);
        }
    }

    [Fact]
    public void OverrideLoader_RejectsMalformedCompositeFormat()
    {
        var path = CreateOverrideFile("""
Resource,Key,zh-CN,en-US,ja-JP,pt-BR
Wpf,Nav_Home,"坏 {0",,,
""");
        try
        {
            var result = LocalizationOverrideLoader.Load(path);

            Assert.False(result.IsValid);
            Assert.Contains(result.Errors, error => error.Contains("占位符不一致"));
            Assert.Empty(LocalizationOverrideStore.Snapshot());
        }
        finally
        {
            LocalizationOverrideStore.Clear();
            File.Delete(path);
        }
    }
}
