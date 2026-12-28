#!/usr/bin/env python3
"""多语言硬编码中文守卫：扫描全仓生产代码的中文/全角标点显示串，维护/校验 baseline。

（CJK 正则同时覆盖汉字与 CJK 标点/全角符号：仅含「（）：、；，」等全角标点的文案同样算漏译。）

分两层（2026-12-28 P2 扩展，覆盖此前只扫 ViewModels/Services/Converters 的盲区）：

1. 零容忍层（STRICT）：WPF XAML、Blazor Razor、已完全迁入 CSV 的 AssistantUiVocabulary.cs。
   这些界面层已清零，出现任何中文显示文案即失败，不使用 baseline 放行。
2. 存量基线层（BASELINE）：MainAPP 其余 .cs（含 Models/Controls/Views/Resources）、
   Kanban.Web .cs、Kanban.Collector(.Core) .cs、Kanban.Contracts .cs、Kanban.Client .cs。
   存量记录在 LocalizationChineseLeakBaseline.txt，新增即失败。

豁免（语义正确，非放宽）：
- 生成物：Kanban.Localization/LocalizationCatalog.cs、Kanban.Web/Localization.cs、
  MainAPP/Resources/Strings.cs 等；
- 测试/基准/UI 自动化/PLC 模拟器/许可证工具项目与样本数据文件；
- 注释行、nameof()、日志调用（_logger.Log*/Log.*/Logger.Log*/_log.*）、
  throw new 异常诊断、测试特性；
- ServerText.Get/Format 的第二参数（本地化托管的中文 fallback，非中文语言取目录译文）；
- XAML 的 x:/xmlns/mc:/d:/Style/Binding 属性、Razor 的 @ 代码块与行内 // 注释。

用法：
  python ci/scan_chinese_leaks.py          # 维护模式：打印违规 + 重写 baseline
  python ci/scan_chinese_leaks.py --check  # CI 模式：只读，有新增严格层命中或基线层违规时退出码 1

⚠ 本脚本的扫描与豁免规则必须与 MainAPP.Tests/Unit/LocalizationGuardTests.cs 的
  FindChineseDisplayStrings / ScanXaml / ScanRazor 保持一致，否则 --check 与单测结果矛盾。
"""
import re
import sys
from pathlib import Path

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
if hasattr(sys.stderr, "reconfigure"):
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

ROOT = Path(__file__).resolve().parent.parent
BASELINE_PATH = ROOT / "MainAPP.Tests" / "Unit" / "LocalizationChineseLeakBaseline.txt"

# 汉字 + CJK 标点/全角符号：只含「（）：、；，」等全角标点的文案同样属于漏译，一并扫描。
CJK = re.compile(r"[\u4e00-\u9fff\u3000-\u303f\uff01-\uff5e]")
STRING_LIT = re.compile(r'@?\$?"[^"]*"')
SERVER_TEXT_FALLBACK = re.compile(
    r'ServerText\.(?:Get|Format)\s*\(\s*"[^"]*"\s*,\s*@?\$?"[^"]*"'
)

SKIP_TOP_DIRS = {
    "MainAPP.Tests", "MainAPP.E2E", "MainAPP.UIAutomation", "MainAPP.Benchmarks",
    "PlcSimulator.Tests", "PlcSimulator", "LicenseManager.App", "LicenseIssuer.Wpf",
    "Kanban.Localization", "oxyplot", ".git", "node_modules", ".workbuddy",
    "bin", "obj", "artifacts",
}
SKIP_FILES = {
    "SampleDeviceBuilder.cs", "SampleDataSeeder.cs", "SampleWorkOrderBuilder.cs",
    "Localization.cs", "LocalizationCatalog.cs", "Strings.cs",
}
STRICT_FILES = {
    "AssistantUiVocabulary.cs",
    "AssistantMonitoringVocabulary.cs",
    "AssistantShiftReportVocabulary.cs",
    "AssistantLossAnalysisVocabulary.cs",
}
LOG_MARKERS = [
    "_logger.Log", "Log.Warning", "Log.Error", "Log.Information",
    "Log.Debug", "Log.Fatal", "Serilog.Log.", "logger.Log", "_log.", "Logger.Log",
]
TEST_ATTRS = ["[Trait", "[Theory", "[InlineData", "[Fact", "[Collection"]


def is_excluded(trimmed):
    if trimmed.startswith("//") or trimmed.startswith("*"):
        return True
    if "nameof(" in trimmed:
        return True
    if any(m in trimmed for m in LOG_MARKERS):
        return True
    if "throw new " in trimmed:
        return True
    if any(trimmed.startswith(a) for a in TEST_ATTRS):
        return True
    return False


def clean_literal(literal):
    return literal.strip().lstrip("$").strip('"').strip()[:100]


def iter_source_files():
    """产出 (相对路径, 后缀)，已过滤生成物/测试/样本目录。"""
    for path in sorted(ROOT.rglob("*")):
        if not path.is_file() or path.suffix not in (".cs", ".xaml", ".razor"):
            continue
        rel = path.relative_to(ROOT)
        if any(p in SKIP_TOP_DIRS for p in rel.parts):
            continue
        if path.name in SKIP_FILES:
            continue
        yield rel.as_posix(), path.suffix


def scan_cs(rel, path):
    for i, line in enumerate(path.read_text(encoding="utf-8-sig", errors="ignore").split("\n"), 1):
        if is_excluded(line.strip()):
            continue
        stripped = SERVER_TEXT_FALLBACK.sub("ServerText.__FALLBACK__", line)
        for m in STRING_LIT.finditer(stripped):
            if CJK.search(m.group()):
                yield rel, i, clean_literal(m.group())


def scan_xaml(rel, path):
    if not rel.startswith("MainAPP/"):
        return
    text = re.sub(r"<!--.*?-->", "", path.read_text(encoding="utf-8-sig", errors="ignore"), flags=re.S)
    for m in re.finditer(r"([\w:]+)\s*=\s*\"([^\"]*)\"", text):
        if CJK.search(m.group(2)) and not m.group(1).startswith(("x:", "xmlns", "mc:", "d:", "Style", "Binding")):
            yield rel, 0, clean_literal(m.group(2))
    for line in re.sub(r"<[^>]*>", " ", text).splitlines():
        if CJK.search(line):
            yield rel, 0, clean_literal(line)


def scan_razor(rel, path):
    if not rel.startswith("Kanban.Web/"):
        return
    text = path.read_text(encoding="utf-8-sig", errors="ignore")
    text = re.sub(r"@\*.*?\*@", "", text, flags=re.S)
    text = re.sub(r"<!--.*?-->", "", text, flags=re.S)
    for i, line in enumerate(text.splitlines(), 1):
        s = line.strip()
        if s.startswith(("@", "//", "*")) or any(m in s for m in LOG_MARKERS):
            continue
        body = line.split("//")[0]
        if CJK.search(body):
            yield rel, i, clean_literal(body)


def scan():
    """返回 (strict_hits, baseline_hits)，元素为 (相对路径, 行号, 清理后字面量)。"""
    strict, baseline = [], []
    for rel, suffix in iter_source_files():
        path = ROOT / rel
        if suffix == ".cs":
            hits = list(scan_cs(rel, path))
        elif suffix == ".xaml":
            hits = list(scan_xaml(rel, path))
        else:
            hits = list(scan_razor(rel, path))
        target = strict if (suffix in (".xaml", ".razor") or Path(rel).name in STRICT_FILES) else baseline
        target.extend(hits)
    return strict, baseline


def to_entry(rel, literal):
    """转成 baseline 条目，规则须与 C# 侧完全一致。"""
    return f"{rel}\t{literal}"


def read_baseline():
    if not BASELINE_PATH.exists():
        print(f"ERROR: baseline 不存在：{BASELINE_PATH}", file=sys.stderr)
        print("       先运行 `python ci/scan_chinese_leaks.py` 生成。", file=sys.stderr)
        return None
    try:
        return {line for line in BASELINE_PATH.read_text(encoding="utf-8").splitlines() if line.strip()}
    except OSError as error:
        print(f"ERROR: 无法读取 baseline：{error}", file=sys.stderr)
        return None


def main():
    check_only = "--check" in sys.argv[1:]
    unknown = [a for a in sys.argv[1:] if a != "--check"]
    if unknown:
        print(f"ERROR: 未知参数 {unknown}", file=sys.stderr)
        return 2

    strict, baseline = scan()
    for rel, line_no, literal in strict:
        print(f"[STRICT] {rel}:{line_no}:{literal}")
    for rel, line_no, literal in baseline:
        print(f"{rel}:{line_no}:{literal}")
    print(f"\nTotal: {len(strict)} strict hits, {len(baseline)} baseline hits")

    strict_entries = {to_entry(rel, lit) for rel, _, lit in strict}
    entries = {to_entry(rel, lit) for rel, _, lit in baseline}

    if check_only:
        baseline_set = read_baseline()
        if baseline_set is None:
            return 1
        problems = sorted(strict_entries)
        new_leaks = sorted(entries - baseline_set)
        if problems or new_leaks:
            if problems:
                print(f"\n零容忍界面层发现 {len(problems)} 处硬编码中文：", file=sys.stderr)
                for item in problems:
                    print(f"  {item}", file=sys.stderr)
            if new_leaks:
                print(f"\n发现 {len(new_leaks)} 处 baseline 之外的新增硬编码中文：", file=sys.stderr)
                for item in new_leaks:
                    print(f"  {item}", file=sys.stderr)
            print("\n处理：优先迁移到 CSV/resx；确属有意的再不带 --check 重跑以更新 baseline。",
                  file=sys.stderr)
            return 1
        removed = len(baseline_set - entries)
        print(f"\nOK: 无新增硬编码中文（严格层 0 项，baseline 内 {len(entries)} 项"
              + (f"，其中 {removed} 项已修复、可清理 baseline" if removed else "") + "）")
        return 0

    if strict_entries:
        print(f"\nERROR: 零容忍界面层存在 {len(strict_entries)} 处中文，无法更新 baseline；"
              "请先迁移到 CSV/resx。", file=sys.stderr)
        return 1

    BASELINE_PATH.write_text(
        "".join(line + "\n" for line in sorted(entries)), encoding="utf-8")
    print(f"\nBaseline written to {BASELINE_PATH} ({len(entries)} unique entries)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
