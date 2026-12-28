using Kanban.Localization;
using Kanban.Collector.Core.Localization;
using Xunit;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace MainAPP.Tests.Unit;

/// <summary>
/// 多语言资源一致性守卫：CI 自动阻止 key 缺失、漏翻译、重复 key 合入。
/// 涵盖：Localization.csv、生成的 LocalizationCatalog、屏端 L.T 调用，以及非中文资源的中文残留检测。
/// </summary>
[Trait("Category", "Unit")]
[Trait("Speed", "Fast")]
[Trait("Requires", "None")]
public sealed class LocalizationGuardTests
{
    private static string RepoPath(params string[] parts)
    {
        var path = AppDomain.CurrentDomain.BaseDirectory;
        foreach (var part in parts)
            path = Path.Combine(path, part);
        return path;
    }

    private static string CatalogPath() =>
        RepoPath("..", "..", "..", "..", "Kanban.Localization", "LocalizationCatalog.cs");

    private static IReadOnlyList<string> ConfiguredLanguages()
    {
        var csvPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
            "../../../../MainAPP/Resources/Localization.csv");
        return File.ReadLines(csvPath)
            .First()
            .TrimStart('\ufeff')
            .Split(',')
            .Skip(2)
            .ToArray();
    }

    private static HashSet<string> WpfAccessorKeys()
    {
        var csText = File.ReadAllText(CatalogPath());
        return Regex.Matches(csText, @"public static string \w+ => S\(""(\w+)""")
            .Select(m => m.Groups[1].Value)
            .ToHashSet();
    }

    [Fact]
    public void WpfAccessors_Match_Catalog_Keys()
    {
        var accessors = WpfAccessorKeys();
        var catalogKeys = LocalizationCatalog.Keys("Wpf").ToHashSet();
        Assert.Empty(accessors.Except(catalogKeys));
        Assert.Empty(catalogKeys.Except(accessors));
    }

    [Fact]
    public void NonCjk_Catalog_Values_Contain_No_Cjk_Characters()
    {
        foreach (var language in ConfiguredLanguages().Where(language =>
            !language.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
            && !language.StartsWith("ja", StringComparison.OrdinalIgnoreCase)))
        {
            var leaks = LocalizationCatalog.Keys("Wpf")
                .Select(key => (key, value: LocalizationCatalog.Get("Wpf", key, language) ?? ""))
                .Where(pair => Regex.IsMatch(pair.value, @"[\u4e00-\u9fff]"))
                .Select(pair => $"{pair.key}: {pair.value[..Math.Min(40, pair.value.Length)]}")
                .ToList();
            Assert.True(leaks.Count == 0,
                $"{language} catalog has {leaks.Count} CJK remnants: {string.Join(", ", leaks.Take(10))}");
        }
    }

    [Fact]
    public void StringsCs_Has_No_Duplicate_Keys()
    {
        var csText = File.ReadAllText(CatalogPath());
        var allKeys = Regex.Matches(csText, @"public static string \w+ => S\(""(\w+)"",")
            .Select(m => m.Groups[1].Value);

        var dups = allKeys.GroupBy(k => k).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.Empty(dups);
    }

    // ─── 测试 5：全部 key 在配置语言中占位符数量一致（防 #{0} 不匹配；审查修复 2026-08-13 由 F 系列扩展到全部 key——
    // 此前仅覆盖 F key，M148 en 缺失 {0} 的误译得以漏网）───
    [Fact]
    public void All_Keys_Have_Consistent_Placeholder_Count_Across_Languages()
    {
        var languages = ConfiguredLanguages().ToArray();
        var baselineLanguage = languages[0];
        int CountPlaceholders(string s) => Regex.Matches(s, @"\{\d+").Count;

        foreach (var resource in new[] { "Wpf", "Core" })
        {
            foreach (var key in LocalizationCatalog.Keys(resource))
            {
                var baseline = LocalizationCatalog.Get(resource, key, baselineLanguage) ?? "";
                var baselineCount = CountPlaceholders(baseline);
                foreach (var language in languages)
                {
                    var value = LocalizationCatalog.Get(resource, key, language);
                    Assert.False(value is null, $"{language} is missing {resource}/{key}");
                    Assert.Equal(baselineCount, CountPlaceholders(value!));
                }
            }
        }
    }

    // ─── 测试 6：WEB L.cs 所有 key 在 WPF Strings.cs 中有对应 ───
    [Fact]
    public void LanguageDisplayNames_HaveLocalizedNames_ForEveryConfiguredLanguage()
    {
        var missing = Kanban.Localization.LocalizationCatalog.LanguageCodes
            .Where(code => string.Equals(
                Kanban.Localization.LocalizationCatalog.GetLanguageDisplayName(code, "zh-CN"),
                code,
                StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.True(missing.Count == 0,
            $"Language display names missing Wpf Language_* keys: {string.Join(", ", missing)}");
    }

    [Fact]
    public void Web_LKeys_Have_Corresponding_Wpf_Keys()
    {
        var webPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "../../../../Kanban.Web", "Localization.cs");
        if (!File.Exists(webPath))
        {
            // WEB 项目不在 CI 中时显式跳过（审查修复 2026-08-13：原静默 return 假通过，跳过应可统计）
            Assert.Skip("Kanban.Web/Localization.cs 不存在（当前 runner 未带 WEB 目录）");
        }

        var webRoot = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "../../../../Kanban.Web");
        var webKeys = Directory.EnumerateFiles(webRoot, "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(path => Regex.Matches(File.ReadAllText(path), @"L\.T\(\s*""(\w+)""")
                .Select(match => match.Groups[1].Value))
            .ToHashSet();
        var wpfKeys = WpfAccessorKeys();

        var missing = new List<string>();
        foreach (var wk in webKeys)
        {
            if (wpfKeys.Contains($"Web_{wk}")) continue;
            if (wpfKeys.Contains(wk)) continue;
            missing.Add($"{wk} (no WPF counterpart)");
        }

        Assert.True(missing.Count == 0,
            $"WEB keys with no WPF counterpart: {string.Join(", ", missing)}");
    }

    // ─── 测试 10：WEB Localization.cs 不得包含模板占位符（防止生成器未运行）───
    [Fact]
    public void Web_Localization_Has_No_Template_Placeholders()
    {
        var webPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "../../../../Kanban.Web", "Localization.cs");
        if (!File.Exists(webPath))
        {
            // WEB 项目不在 CI 中时显式跳过（审查修复 2026-08-13：原静默 return 假通过）
            Assert.Skip("Kanban.Web/Localization.cs 不存在（当前 runner 未带 WEB 目录）");
        }

        var webText = File.ReadAllText(webPath);
        var placeholders = Regex.Matches(webText, @"\{(zh_val|en_val|ja_val)\}")
            .Select(m => m.Value)
            .ToList();

        Assert.True(placeholders.Count == 0,
            $"Kanban.Web/Localization.cs contains {placeholders.Count} template placeholders " +
            $"(run python ci/generate_localization.py --web): {string.Join(", ", placeholders.Take(5))}");
    }

    // ─── 测试 7：Core ConnectionStatusMessages 已由 Localization.Apply 驱动，不再硬编码 ───
    [Fact]
    public void ConnectionStatusMessages_Can_Be_Overridden_By_Wpf_Resx()
    {
        // 验证 Override 方法存在且可被调用（不抛异常）
        Kanban.Collector.Core.Localization.ConnectionStatusMessages.Override(
            connected: "Connected",
            disconnected: "Disconnected",
            connectionLost: "Connection Lost");

        Assert.Equal("Connected", Kanban.Collector.Core.Localization.ConnectionStatusMessages.Connected);
        Assert.Equal("Disconnected", Kanban.Collector.Core.Localization.ConnectionStatusMessages.Disconnected);

        // 还原默认中文（避免影响其他测试）
        Kanban.Collector.Core.Localization.ConnectionStatusMessages.Override();
    }

    // ─── 测试 8：ResourceManager 能正确加载 CSV 中配置的语言（卫星程序集完整）───
    [Fact]
    public void ResourceManager_Loads_All_Configured_Languages()
    {
        foreach (var language in ConfiguredLanguages())
        {
            var value = LocalizationCatalog.Get("Wpf", "Status_Running", language);
            Assert.False(string.IsNullOrWhiteSpace(value), $"目录未加载语言 {language}");
        }
    }

    [Fact]
    public void LocalizationCsv_IsTheGeneratedResourceSource()
    {
        var csvPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
            "../../../../MainAPP/Resources/Localization.csv");
        Assert.True(File.Exists(csvPath), $"Localization CSV not found: {csvPath}");

        var lines = File.ReadAllLines(csvPath);
        Assert.NotEmpty(lines);
        var header = lines[0].TrimStart('\ufeff').Split(',');
        Assert.Equal(["Resource", "Key"], header.Take(2));
        Assert.Equal(LocalizationCatalog.LanguageCodes, header.Skip(2));
        Assert.Contains(lines, line => line.StartsWith("Wpf,Nav_Home,"));
        Assert.Contains(lines, line => line.StartsWith("Core,PlcIpEmpty,"));
        Assert.Contains(lines, line => line.Contains(",Language_Portuguese,"));
    }

    // ─── 测试 9：全仓硬编码中文守卫（分层，2026-12-28 P2 扩展）───
    // 零容忍层：WPF XAML、Blazor Razor、已完全迁入 CSV 的 AssistantUiVocabulary.cs。
    // 存量基线层：MainAPP 其余 .cs、Kanban.Web .cs、Kanban.Collector(.Core) .cs、
    //             Kanban.Contracts .cs、Kanban.Client .cs；baseline 记录存量，新增即失败。
    // 排除：生成物、测试/基准/UIAutomation/PLC 模拟器/许可证工具、样本数据文件、
    //       注释、nameof、日志调用、throw new、测试特性、ServerText.Get/Format 的中文 fallback。
    // 规则须与 ci/scan_chinese_leaks.py 完全一致；改任一侧时都要同步另一侧。
    private static readonly HashSet<string> SkipTopDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "MainAPP.Tests", "MainAPP.E2E", "MainAPP.UIAutomation", "MainAPP.Benchmarks",
        "PlcSimulator.Tests", "PlcSimulator", "LicenseManager.App", "LicenseIssuer.Wpf",
        "Kanban.Localization", "oxyplot", ".git", "node_modules", ".workbuddy", "bin", "obj", "artifacts",
    };

    private static readonly HashSet<string> SkipFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "SampleDeviceBuilder.cs", "SampleDataSeeder.cs", "SampleWorkOrderBuilder.cs",
        "Localization.cs", "LocalizationCatalog.cs", "Strings.cs",
    };

    private static readonly HashSet<string> StrictFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "AssistantUiVocabulary.cs",
        "AssistantMonitoringVocabulary.cs",
        "AssistantShiftReportVocabulary.cs",
    };

    private static readonly string[] LogMarkers =
    [
        "_logger.Log", "Log.Warning", "Log.Error", "Log.Information",
        "Log.Debug", "Log.Fatal", "Serilog.Log.", "logger.Log", "_log.", "Logger.Log",
    ];

    private static readonly string[] TestAttrs =
        ["[Trait", "[Theory", "[InlineData", "[Fact", "[Collection"];

    private static string RepoRoot() =>
        Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", ".."));

    private static bool IsExcluded(string trimmed)
    {
        if (trimmed.StartsWith("//") || trimmed.StartsWith("*")) return true;
        if (trimmed.Contains("nameof(")) return true;
        if (LogMarkers.Any(m => trimmed.Contains(m))) return true;
        if (trimmed.Contains("throw new ")) return true;
        if (TestAttrs.Any(a => trimmed.StartsWith(a))) return true;
        return false;
    }

    private static string CleanLiteral(string literal)
    {
        var clean = literal.Trim().TrimStart('$').Trim('"').Trim();
        return clean.Length > 100 ? clean[..100] : clean;
    }

    // 汉字 + CJK 标点/全角符号（与 ci/scan_chinese_leaks.py 的 CJK 正则保持一致）。
    private static readonly Regex LeakMark = new(@"[\u4e00-\u9fff\u3000-\u303f\uff01-\uff5e]");

    private static IEnumerable<string> ScanCs(string relPath, string content)
    {
        foreach (var line in content.Split('\n'))
        {
            if (IsExcluded(line.TrimStart())) continue;
            var stripped = Regex.Replace(line,
                @"ServerText\.(?:Get|Format)\s*\(\s*""[^""]*""\s*,\s*@?\$?""[^""]*""",
                "ServerText.__FALLBACK__");
            foreach (Match m in Regex.Matches(stripped, "@?\\$?\"[^\"]*\""))
            {
                if (LeakMark.IsMatch(m.Value))
                    yield return CleanLiteral(m.Value);
            }
        }
    }

    private static IEnumerable<string> ScanXaml(string content)
    {
        var text = Regex.Replace(content, @"<!--.*?-->", "", RegexOptions.Singleline);
        foreach (Match m in Regex.Matches(text, @"([\w:]+)\s*=\s*""([^""]*)"""))
        {
            var key = m.Groups[1].Value;
            var val = m.Groups[2].Value;
            if (LeakMark.IsMatch(val) &&
                !key.StartsWith("x:") && !key.StartsWith("xmlns") && !key.StartsWith("mc:") &&
                !key.StartsWith("d:") && !key.StartsWith("Style") && !key.StartsWith("Binding"))
                yield return CleanLiteral(val);
        }
        foreach (var line in Regex.Replace(text, @"<[^>]*>", " ").Split('\n'))
        {
            if (LeakMark.IsMatch(line))
                yield return CleanLiteral(line);
        }
    }

    private static IEnumerable<string> ScanRazor(string content)
    {
        var text = Regex.Replace(content, @"@\*.*?\*@", "", RegexOptions.Singleline);
        text = Regex.Replace(text, @"<!--.*?-->", "", RegexOptions.Singleline);
        foreach (var line in text.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("@") || trimmed.StartsWith("//") || trimmed.StartsWith("*") ||
                LogMarkers.Any(m => trimmed.Contains(m)))
                continue;
            var body = line.Split("//")[0];
            if (LeakMark.IsMatch(body))
                yield return CleanLiteral(body);
        }
    }

    [Fact]
    public void Strict_Ui_Layers_Have_No_Hardcoded_Chinese()
    {
        var root = RepoRoot();
        var strict = new List<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            var parts = rel.Split('/');
            if (parts.Any(p => SkipTopDirs.Contains(p) || p == "bin" || p == "obj")) continue;
            var name = Path.GetFileName(file);
            if (SkipFiles.Contains(name)) continue;
            var ext = Path.GetExtension(file);
            IEnumerable<string> leaks;
            if (ext == ".xaml" && rel.StartsWith("MainAPP/"))
                leaks = ScanXaml(File.ReadAllText(file));
            else if (ext == ".razor" && rel.StartsWith("Kanban.Web/"))
                leaks = ScanRazor(File.ReadAllText(file));
            else if (ext == ".cs" && StrictFiles.Contains(name))
                leaks = ScanCs(rel, File.ReadAllText(file));
            else
                continue;
            strict.AddRange(leaks.Select(leak => $"{rel}\t{leak}"));
        }
        Assert.True(strict.Count == 0,
            $"零容忍界面层（XAML/Razor/AssistantUiVocabulary）发现 {strict.Count} 处硬编码中文：\n" +
            string.Join("\n", strict.Take(30)));
    }

    [Fact]
    public void No_New_Hardcoded_Chinese_DisplayStrings_In_Scanned_Dirs()
    {
        var root = RepoRoot();
        var baselinePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
            "LocalizationChineseLeakBaseline.txt");
        var baseline = File.Exists(baselinePath)
            ? new HashSet<string>(File.ReadAllLines(baselinePath))
            : new HashSet<string>();

        var actual = new HashSet<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            var parts = rel.Split('/');
            if (parts.Any(p => SkipTopDirs.Contains(p) || p == "bin" || p == "obj")) continue;
            var name = Path.GetFileName(file);
            if (SkipFiles.Contains(name) || StrictFiles.Contains(name)) continue;
            foreach (var leak in ScanCs(rel, File.ReadAllText(file)))
                actual.Add($"{rel}\t{leak}");
        }

        var newLeaks = actual.Except(baseline).ToList();
        Assert.True(newLeaks.Count == 0,
            $"Found {newLeaks.Count} NEW hardcoded Chinese display strings (not in baseline).\n" +
            $"Either migrate to CSV/resx (preferred) or add to baseline if intentional:\n" +
            string.Join("\n", newLeaks.Take(30)));
    }

    // ─── 测试 11：导出服务（PDF/CSV/日报）必须引用 resx 命名空间并调用 Strings.* ───
    // 架构守卫：防止未来重构时导出服务丢失 resx 依赖、回退到硬编码字符串。
    // 导出服务的列名/标题/对话框文本必须走 Strings.* 体系（由 P0-2 目录扫描守卫具体违规）。
    [Fact]
    public void Export_Services_Reference_Resx_Namespace_And_Strings()
    {
        var exportServices = new[]
        {
            "../../../../MainAPP/Services/ProductionReviewPdfService.cs",
            "../../../../MainAPP/Services/ProductionReviewCsvExportService.cs",
            "../../../../MainAPP/Services/AlarmCsvIOService.cs",
            "../../../../MainAPP/Services/DefectCsvIOService.cs",
            "../../../../MainAPP/Services/CounterAlarmCsvIOService.cs",
            "../../../../MainAPP/Services/RecipeJsonIOService.cs",
        };

        var missing = new List<string>();
        foreach (var relativePath in exportServices)
        {
            var fullPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, relativePath);
            if (!File.Exists(fullPath)) continue;

            var content = File.ReadAllText(fullPath);
            var fileName = Path.GetFileName(relativePath);

            // 必须引用 MainAPP.Resources 命名空间
            if (!content.Contains("using MainAPP.Resources;"))
                missing.Add($"{fileName}: missing 'using MainAPP.Resources;'");

            // 必须至少调用一次 Strings.* （确保 resx 真正被使用，而非仅 import 未用）
            if (!Regex.IsMatch(content, @"Strings\.\w+"))
                missing.Add($"{fileName}: no 'Strings.*' calls found");
        }

        Assert.True(missing.Count == 0,
            $"Export services must reference resx namespace and call Strings.*:\n{string.Join("\n", missing)}");
    }

    // ─── 测试 13：XAML 中 LocFormatConverter 的 ConverterParameter 必须是有效 Wpf 键 ───
    // 回归：575804d 迁移语义键后 42 个旧数字键（F244/K699 等）仍被 XAML 引用，
    // StringFormatConverter 找不到 key 时回退显示键名本身，界面出现 "F250" 字面量。
    [Fact]
    public void Xaml_LocFormatConverter_Keys_Exist_In_Catalog()
    {
        var root = RepoRoot();
        var missing = new List<string>();
        foreach (var file in Directory.EnumerateFiles(
                     Path.Combine(root, "MainAPP"), "*.xaml", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (rel.Contains("/bin/", StringComparison.Ordinal) || rel.Contains("/obj/", StringComparison.Ordinal))
                continue;

            var lineNumber = 0;
            foreach (var line in File.ReadLines(file))
            {
                lineNumber++;
                if (!line.Contains("LocFormatConverter", StringComparison.Ordinal) ||
                    !line.Contains("ConverterParameter=", StringComparison.Ordinal))
                    continue;

                var match = Regex.Match(line,
                    "ConverterParameter=(?:\"([A-Za-z_][A-Za-z0-9_]*)\"|([A-Za-z_][A-Za-z0-9_]*))");
                if (!match.Success) continue;

                var key = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
                if (!LocalizationCatalog.IsKnownKey("Wpf", key))
                    missing.Add($"{rel}:{lineNumber}: {key}");
            }
        }

        Assert.True(missing.Count == 0,
            $"XAML LocFormatConverter references missing Wpf keys:\n{string.Join("\n", missing)}");
    }

    // ─── 测试 14：ServerText / Core 直接引用的键必须存在于 Core 目录 ───
    [Fact]
    public void ServerText_Keys_Exist_In_Core_Catalog()
    {
        var root = RepoRoot();
        var dirs = new[] { "MainAPP", "Kanban.Collector", "Kanban.Collector.Core", "Kanban.Web", "Kanban.Client", "Kanban.Contracts" };
        var pattern = new Regex(@"ServerText\.(?:Get|Format)\(\s*""([A-Za-z_][A-Za-z0-9_]*)""");
        var missing = new List<string>();
        foreach (var dir in dirs)
        {
            var folder = Path.Combine(root, dir);
            if (!Directory.Exists(folder)) continue;
            foreach (var file in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/bin/", StringComparison.Ordinal) || rel.Contains("/obj/", StringComparison.Ordinal))
                    continue;
                foreach (Match match in pattern.Matches(File.ReadAllText(file)))
                {
                    var key = match.Groups[1].Value;
                    if (!LocalizationCatalog.IsKnownKey("Core", key))
                        missing.Add($"{rel}: {key}");
                }
            }
        }
        Assert.True(missing.Count == 0,
            $"ServerText references missing Core keys:\n{string.Join("\n", missing.Take(30))}");
    }

    // ─── 测试 15：RecipeValidationMessages 属性均有 Core 资源键 ───
    [Fact]
    public void RecipeValidationMessages_Properties_Have_Core_Catalog_Keys()
    {
        var properties = typeof(Kanban.Collector.Core.Localization.RecipeValidationMessages)
            .GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Where(property => property.PropertyType == typeof(string))
            .ToList();
        Assert.True(properties.Count >= 40, $"RecipeValidationMessages 属性数异常: {properties.Count}");

        var missing = properties
            .Where(property => string.IsNullOrWhiteSpace(LocalizationCatalog.Get("Core", property.Name, "zh-CN")))
            .Select(property => property.Name)
            .ToList();
        Assert.True(missing.Count == 0,
            $"RecipeValidationMessages properties missing Core keys: {string.Join(", ", missing)}");
    }

    // ─── 测试 16：Assistant 工具标题均有 Wpf 本地化键 ───
    [Fact]
    public void AssistantToolTitles_Have_Wpf_Catalog_Keys()
    {
        var missing = MainAPP.Services.AssistantToolCatalog.All
            .Where(tool => !LocalizationCatalog.IsKnownKey("Wpf", "AssistantToolTitle_" + tool.Name))
            .Select(tool => tool.Name)
            .ToList();
        Assert.True(missing.Count == 0,
            $"Assistant tool titles missing Wpf keys: {string.Join(", ", missing)}");
    }

    // ─── 测试 17：中文泄漏基线只允许下降（防止维护模式静默吸收新增泄漏）───
    [Fact]
    public void ChineseLeakBaseline_DoesNotGrow()
    {
        const int maxBaselineEntries = 2104;
        var path = Path.Combine(AppContext.BaseDirectory, "LocalizationChineseLeakBaseline.txt");
        Assert.True(File.Exists(path), $"基线文件不存在: {path}");
        var count = File.ReadAllLines(path).Count(line => !string.IsNullOrWhiteSpace(line));
        Assert.True(count <= maxBaselineEntries,
            $"中文泄漏基线增长到 {count} 条（上限 {maxBaselineEntries}）。" +
            "基线只允许下降：优先迁移到 CSV，确需保留的固定文案请评审后再下调本常量。");
    }

    // ─── 测试 12：Core 共享文案资源名与程序集约定一致（RootNamespace=Kanban.Collector.Core）───
    // 防止 RootNamespace 被改回 MainAPP 或资源被重命名时，ValidationMessages/ConnectionStatusMessages
    // 的 ResourceManager 字符串与资源名脱节——脱节时编译期零告警、运行时静默找不到资源（历史事故点）。
    // 同时反射遍历 ValidationMessages 全部属性，断言配置语言 resx 均有对应 key（防新增属性漏配资源）。
    [Fact]
    public void Core_Messages_ResourceName_Follows_Assembly_Convention()
    {
        var properties = typeof(Kanban.Collector.Core.Localization.ValidationMessages)
            .GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        Assert.True(properties.Length >= 20, $"ValidationMessages 属性数异常: {properties.Length}");

        foreach (var property in properties)
        {
            foreach (var language in ConfiguredLanguages())
                Assert.False(string.IsNullOrWhiteSpace(LocalizationCatalog.Get("Core", property.Name, language)),
                    $"Core 目录缺少 {language}/{property.Name}");
        }
    }

}
