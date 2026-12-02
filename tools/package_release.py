"""Builds the TESL: Everlasting release downloads from an explicit list of files, then privacy-scans them.

  python tools/package_release.py --out <folder> [--names "private,words"]

Makes, in <folder>:
  TESL-Everlasting-<version>.zip               plugin, data and docs (for game folders that already have BepInEx 5)
  TESL-Everlasting-<version>-with-BepInEx.zip  the same plus official BepInEx 5.4.23 (x86) from this game folder
  TESL-Everlasting-<version>-source.zip        the public source (for the GitHub repository): code, data, docs, scripts
  SHA256SUMS.txt
Each zip unpacks into the game folder. Nothing is uploaded or published. Run Build.ps1 first (the DLLs come from build/).
--names: extra private words to search for (the owner's account/real names); they are never written into any file.
"""
from __future__ import annotations

import argparse
import hashlib
import re
import sys
import zipfile
from pathlib import Path

ENGINE = Path(__file__).resolve().parent.parent
GAME = Path((ENGINE / "local-game-root.txt").read_text(encoding="utf-8-sig").strip()) if (ENGINE / "local-game-root.txt").is_file() else ENGINE.parent.parent
PLUGIN = "BepInEx/plugins/TESLOffline"
PATCHER = "BepInEx/patchers/TESLOffline"
PLAYER_DOCS = ["README.md", "CHANGELOG.md", "LICENSE", "NOTICE.md", "DISCLAIMER.md", "CREDITS.md"]
PLAYER_GUIDES = ["getting-started.md", "f10-menu.md", "faq.md", "troubleshooting.md", "LICENSING.md", "building.md"]
BEPINEX_VERSION = "5.4.23"
LAUNCHER = ("@echo off\r\n"
            "rem TESL: Everlasting - start The Elder Scrolls: Legends offline (against the in-game AI).\r\n"
            "start \"\" \"%~dp0The Elder Scrolls Legends.exe\" --tesl-offline-native\r\n")
# Public source: code and the files needed to build and test it. Internal notes, evidence and binaries stay out.
SOURCE_GLOBS = ["*.cs", "Build.ps1", "Paths.ps1", "BuildRecord.ps1", "Publicize-Reference.ps1", "Enable-Offline.ps1", "Disable-Offline.ps1", "Launch-Offline.ps1", "Run-Audit.ps1",
                "Stop-Diagnostic.ps1", "Save-DiagnosticEvidence.ps1", "Run-NativeDiagnostic.ps1", "Run-VisibleDiagnostic.ps1",
                "data/**/*", "fixtures/**/*", "tools/*.py", "tools/*.sh", "tools/*.md", "tools/*.json", "licenses/*",
                "docs/**/*"] + PLAYER_DOCS
SOURCE_SKIP = re.compile(r"(^|/)(__pycache__|archive)(/|$)|\.pyc$|docs/PUBLIC-RELEASE-LAYOUT\.md$")


def version() -> str:
    m = re.search(r'BepInPlugin\("local\.tesl\.offline", "TESL: Everlasting", "([0-9.]+)"\)', (ENGINE / "OfflineBootstrapPlugin.cs").read_text(encoding="utf-8"))
    if not m:
        raise SystemExit("version not found in OfflineBootstrapPlugin.cs")
    return m.group(1)


def add(z: zipfile.ZipFile, src: Path, arc: str) -> None:
    if not src.is_file():
        raise SystemExit(f"missing: {src}")
    z.write(src, arc)


def player_files(z: zipfile.ZipFile) -> None:
    add(z, ENGINE / "build" / "TESL.Offline.Engine.dll", f"{PLUGIN}/TESL.Offline.Engine.dll")
    add(z, ENGINE / "build" / "TESL.Offline.Access.dll", f"{PATCHER}/TESL.Offline.Access.dll")
    for p in sorted((ENGINE / "data").rglob("*")):
        if p.is_file():
            z.write(p, f"{PLUGIN}/data/{p.relative_to(ENGINE / 'data').as_posix()}")
    for name in PLAYER_DOCS:
        add(z, ENGINE / name, f"{PLUGIN}/{name}")
    for name in PLAYER_GUIDES:
        if (ENGINE / "docs" / name).is_file():
            z.write(ENGINE / "docs" / name, f"{PLUGIN}/docs/{name}")
    for p in sorted((ENGINE / "docs" / "screenshots").glob("*")):   # the README's pictures, so it reads well offline
        if p.is_file():
            z.write(p, f"{PLUGIN}/docs/screenshots/{p.name}")
    for p in sorted((ENGINE / "licenses").glob("*")):
        z.write(p, f"{PLUGIN}/licenses/{p.name}")
    z.writestr("Play TESL Everlasting.cmd", LAUNCHER)


def bepinex_files(z: zipfile.ZipFile) -> None:
    core = GAME / "BepInEx" / "core"
    probe = (core / "BepInEx.dll").read_bytes()
    if b"5.4.23" not in probe and BEPINEX_VERSION.encode("utf-16-le") not in probe:
        print("warning: could not confirm BepInEx 5.4.23 in BepInEx.dll; check the version before publishing")
    for name in ("winhttp.dll", "doorstop_config.ini"):
        add(z, GAME / name, name)
    for p in sorted(core.glob("*")):
        if p.is_file():
            z.write(p, f"BepInEx/core/{p.name}")


def source_list(root: Path = ENGINE) -> list[str]:
    """The public source's files, as paths relative to the checkout."""
    seen: list[str] = []
    for g in SOURCE_GLOBS:
        for p in sorted(root.glob(g)):
            rel = p.relative_to(root).as_posix()
            if p.is_file() and rel not in seen and not SOURCE_SKIP.search(rel):
                seen.append(rel)
    return seen


SCRIPT_NAME = re.compile(r"[A-Za-z0-9_.\\/-]*[A-Za-z0-9_-]+\.(?:ps1|psm1|sh|py|cmd|bat)\b")
PYTHON_IMPORT = re.compile(r"^\s*(?:from\s+([A-Za-z_]\w*)(?:\.\w+)*\s+import\b|import\s+(.+))")


def scripts_named(rel: str, text: str) -> set[str]:
    """Script names in a script's code (comments don't count), and the modules a Python script imports."""
    names: set[str] = set()
    suffix = rel.rsplit(".", 1)[-1].lower()
    in_block = False
    for line in text.splitlines():
        if suffix in ("ps1", "psm1"):
            if in_block or "<#" in line:
                in_block = "#>" not in line
                continue
        if suffix in ("ps1", "psm1", "py", "sh"):
            line = re.sub(r"(^|\s)#.*$", r"\1", line)
        elif re.match(r"\s*(rem\b|::)", line, re.I):
            continue
        names.update(m.group(0).replace("\\", "/").replace("PSScriptRoot/", "").lstrip("./") for m in SCRIPT_NAME.finditer(line))
        m = PYTHON_IMPORT.match(line) if suffix == "py" else None
        if m:
            modules = [m.group(1)] if m.group(1) else [x.split(" as ")[0].strip().split(".")[0] for x in m.group(2).split(",")]
            names.update(x + ".py" for x in modules)
    return names


def missing_scripts(included: list[str], root: Path = ENGINE) -> list[str]:
    """Local scripts that an included script names but the package lacks. Every included script is checked, so once those
    scripts are added, the scripts they name are checked too. A name counts if this checkout has that script (beside the
    script, or in its root), or if a PowerShell script builds the path from $PSScriptRoot."""
    have, problems = {x.lower() for x in included}, set()
    for rel in included:
        if not rel.lower().endswith((".ps1", ".psm1", ".sh", ".py", ".cmd", ".bat")):
            continue
        text = (root / rel).read_text(encoding="utf-8-sig", errors="replace")
        folder = rel.rsplit("/", 1)[0] + "/" if "/" in rel else ""
        for name in scripts_named(rel, text):
            places = [folder + name, name]
            here = [x for x in places if (root / x).is_file()]
            if any(x.lower() in have for x in places):
                continue
            if here:
                problems.add(f"{rel} uses {here[0]}, which is not in the source package")
            elif rel.lower().endswith((".ps1", ".psm1")) and re.search(r"\$PSScriptRoot['\"]?\)?[\s\\/]*['\"]?" + re.escape(name).replace("/", r"[\\/]"), text):
                problems.add(f"{rel} uses {name}, which does not exist")
    return sorted(problems)


def source_files(z: zipfile.ZipFile) -> int:
    files = source_list()
    for rel in files:
        z.write(ENGINE / rel, f"tesl-everlasting/{rel}")
    return len(files)


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", required=True)
    ap.add_argument("--names", default="", help="extra private words for the privacy scan (not stored)")
    a = ap.parse_args()
    missing = missing_scripts(source_list())   # before any zip is made
    if missing:
        raise SystemExit("The source package would not work:\n  " + "\n  ".join(missing))
    v = version()
    out = Path(a.out) / f"TESL-Everlasting-{v}"
    out.mkdir(parents=True, exist_ok=True)
    made = []
    for suffix, extra in (("", None), ("-with-BepInEx", bepinex_files)):
        target = out / f"TESL-Everlasting-{v}{suffix}.zip"
        with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED) as z:
            player_files(z)
            if extra:
                extra(z)
        made.append(target)
    target = out / f"TESL-Everlasting-{v}-source.zip"
    with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED) as z:
        count = source_files(z)
    made.append(target)
    sums = [f"{hashlib.sha256(p.read_bytes()).hexdigest()}  {p.name}" for p in made]
    (out / "SHA256SUMS.txt").write_text("\n".join(sums) + "\n", encoding="utf-8")
    for p in made:
        print(f"{p.name}: {p.stat().st_size // 1024} KB")
    print(f"source files: {count}")
    sys.path.insert(0, str(Path(__file__).parent))
    import privacy_scan
    args = [str(p) for p in made] + (["--names", a.names] if a.names else [])
    return privacy_scan.main(args)


if __name__ == "__main__":
    sys.exit(main())
