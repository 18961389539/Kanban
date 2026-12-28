#!/usr/bin/env python3
"""Audit localization keys referenced in code but missing from Localization.csv.

Covers:
- Wpf keys referenced via Strings.* / x:Static resources:Strings.* / LocFormatConverter
  ConverterParameter / navigation catalog / CSV header aliases / LabelKey/ToolTipKey.
- Core keys referenced via ServerText.Get/Format, CoreText.Get and legacy GetString.
Exits non-zero when any referenced key is missing, so quality-gates can fail fast.
"""

from __future__ import annotations

import csv
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
CSV_PATH = ROOT / "MainAPP" / "Resources" / "Localization.csv"
WPF_SCAN_DIRS = (
    ROOT / "MainAPP",
    ROOT / "MainAPP.Tests",
    ROOT / "MainAPP.E2E",
    ROOT / "MainAPP.UIAutomation",
)
CORE_SCAN_DIRS = (
    ROOT / "MainAPP",
    ROOT / "Kanban.Collector",
    ROOT / "Kanban.Collector.Core",
    ROOT / "Kanban.Web",
    ROOT / "Kanban.Client",
    ROOT / "Kanban.Contracts",
)

WPF_PATTERNS = (
    re.compile(r"(?<![A-Za-z0-9_])Strings\.([A-Za-z_][A-Za-z0-9_]*)"),
    re.compile(r"ConverterParameter=([A-Za-z_][A-Za-z0-9_]*)"),
    re.compile(r'HeaderAliases\("([A-Za-z_][A-Za-z0-9_]*)"'),
    re.compile(r'"([A-Za-z_][A-Za-z0-9_]*)"\s*:\s*"Csv_'),
    re.compile(r'LabelKey\s*=\s*"([A-Za-z_][A-Za-z0-9_]*)"'),
    re.compile(r'ToolTipKey\s*=\s*"([A-Za-z_][A-Za-z0-9_]*)"'),
    re.compile(r'AccessibleNameKey\s*=\s*"([A-Za-z_][A-Za-z0-9_]*)"'),
    re.compile(r'x:Static resources:Strings\.([A-Za-z_][A-Za-z0-9_]*)'),
)

CORE_PATTERNS = (
    re.compile(r'ServerText\.(?:Get|Format)\(\s*"([A-Za-z_][A-Za-z0-9_]*)"'),
    re.compile(r'CoreText\.Get\(\s*"([A-Za-z_][A-Za-z0-9_]*)"'),
    re.compile(r'(?<![A-Za-z0-9_])GetString\("([^"]+)"'),
)

# Identifiers that appear after "Strings." or in ConverterParameter but are not resource keys.
NON_KEY_IDENTIFIERS = {
    "S", "IsKnownKey", "GetEmbeddedValue", "TryGetOverride", "CaptureCulture",
    "cs", "en", "ja", "pt", "resx", "F20x", "Status_",
    "Invert", "Text",
}

KEY_PATTERN = re.compile(r"^[A-Za-z_][A-Za-z0-9_]*$")


def load_keys(resource: str) -> set[str]:
    with CSV_PATH.open(encoding="utf-8-sig", newline="") as handle:
        return {row["Key"] for row in csv.DictReader(handle) if row.get("Resource") == resource}


def iter_source_files(folders: tuple[Path, ...], suffixes: set[str]):
    for folder in folders:
        if not folder.exists():
            continue
        for path in sorted(folder.rglob("*")):
            if not path.is_file() or path.suffix not in suffixes:
                continue
            rel = path.relative_to(ROOT)
            if any(part in {"bin", "obj", "node_modules", ".git"} for part in rel.parts):
                continue
            yield path


def collect_wpf_references() -> set[str]:
    refs: set[str] = set()
    for path in iter_source_files(WPF_SCAN_DIRS, {".cs", ".xaml"}):
        text = path.read_text(encoding="utf-8", errors="ignore")
        for pattern in WPF_PATTERNS:
            refs.update(pattern.findall(text))

    nav_path = ROOT / "MainAPP" / "Models" / "NavigationPageCatalog.cs"
    if nav_path.exists():
        nav_text = nav_path.read_text(encoding="utf-8")
        refs.update(re.findall(r'Page\("[^"]+",\s*\d+,\s*"([A-Za-z_][A-Za-z0-9_]*)"', nav_text))
        refs.update(re.findall(r'MaterialIconKind\.[^,]+,\s*"([A-Za-z_][A-Za-z0-9_]*)"', nav_text))
    return refs


def is_candidate_key(key: str) -> bool:
    return key not in NON_KEY_IDENTIFIERS and bool(KEY_PATTERN.fullmatch(key))


def collect_core_references() -> set[str]:
    refs: set[str] = set()
    for path in iter_source_files(CORE_SCAN_DIRS, {".cs"}):
        text = path.read_text(encoding="utf-8", errors="ignore")
        for pattern in CORE_PATTERNS:
            refs.update(pattern.findall(text))
    return {key for key in refs if KEY_PATTERN.fullmatch(key)}


def main() -> int:
    wpf_known = load_keys("Wpf")
    wpf_referenced = sorted(key for key in collect_wpf_references() if is_candidate_key(key))
    wpf_missing = [key for key in wpf_referenced if key not in wpf_known]

    core_known = load_keys("Core")
    core_referenced = sorted(collect_core_references())
    core_missing = [key for key in core_referenced if key not in core_known]

    print(f"Known keys: Wpf={len(wpf_known)} Core={len(core_known)}")
    print(f"Referenced keys: Wpf={len(wpf_referenced)} Core={len(core_referenced)}")
    print(f"Missing Wpf: {len(wpf_missing)}")
    for key in wpf_missing:
        print(f"  Wpf missing: {key}")
    print(f"Missing Core: {len(core_missing)}")
    for key in core_missing:
        print(f"  Core missing: {key}")
    return 1 if (wpf_missing or core_missing) else 0


if __name__ == "__main__":
    raise SystemExit(main())
