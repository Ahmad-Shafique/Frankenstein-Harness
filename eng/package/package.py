#!/usr/bin/env python3
"""Deterministic writer and audit for portable Frankenstein Harness ZIPs."""

from __future__ import annotations

import argparse
from contextlib import redirect_stdout
import gzip
import hashlib
import io
import json
import os
import posixpath
from pathlib import Path, PurePosixPath
import re
import shutil
import stat
import sys
import tarfile
import tempfile
import xml.etree.ElementTree as ET
import zipfile

RUNTIME = ".NET 9 Windows Desktop Runtime"
LINUX_RUNTIME = ".NET 9 Runtime (linux-x64) + Electron"
ZIP_TIME = (2020, 1, 1, 0, 0, 0)
ZIP_MODE = 0o100644
LINUX_MTIME = 1577836800
UI_PREFIX = "desktop/integrations/t3/desktop-ui/"
RELATIVE_ES_IMPORT = re.compile(
    rb"(?:\bfrom\s*|\bimport\s*(?:\(\s*)?)[\"']((?:\.\.?/)[^\"']+)[\"']"
)


def sha256(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest().upper()


def canonical_json(value: object) -> bytes:
    return (json.dumps(value, ensure_ascii=False, indent=2) + "\n").encode("utf-8")


def staged_files(stage: Path) -> list[tuple[str, bytes]]:
    stage = stage.resolve(strict=True)
    result: list[tuple[str, bytes]] = []
    for path in stage.rglob("*"):
        if path.is_symlink():
            raise ValueError(f"package stage contains a symbolic link: {path}")
        if not path.is_file():
            continue
        relative = path.relative_to(stage).as_posix()
        if relative == "package.json":
            continue
        normalized = PurePosixPath(relative)
        if normalized.is_absolute() or ".." in normalized.parts or "\\" in relative:
            raise ValueError(f"package path is not a normalized relative path: {relative}")
        result.append((relative, path.read_bytes()))
    result.sort(key=lambda item: item[0])
    return result


def write_package(stage: Path, archive: Path, version: str, source: str, dirty: bool) -> dict:
    if not version.strip() or not source.strip():
        raise ValueError("version and source SHA must be nonempty")
    stage.mkdir(parents=True, exist_ok=True)
    archive.parent.mkdir(parents=True, exist_ok=True)
    entries = staged_files(stage)
    manifest = {
        "version": version,
        "source": source,
        "runtime": RUNTIME,
        "files": [{"path": name, "sha256": sha256(data)} for name, data in entries],
    }
    if dirty:
        manifest["dirty"] = True
    manifest_bytes = canonical_json(manifest)
    (stage / "package.json").write_bytes(manifest_bytes)
    entries.append(("package.json", manifest_bytes))
    entries.sort(key=lambda item: item[0])

    with zipfile.ZipFile(archive, "w", compression=zipfile.ZIP_STORED, strict_timestamps=True) as bundle:
        bundle.comment = b""
        for name, data in entries:
            info = zipfile.ZipInfo(name, date_time=ZIP_TIME)
            info.compress_type = zipfile.ZIP_STORED
            info.create_system = 3
            info.create_version = 20
            info.extract_version = 20
            info.flag_bits = 0
            info.internal_attr = 0
            info.external_attr = ZIP_MODE << 16
            info.extra = b""
            info.comment = b""
            bundle.writestr(info, data, compress_type=zipfile.ZIP_STORED)
    return manifest


def source_ui_files(source_ui: Path) -> set[str]:
    source_ui = source_ui.resolve(strict=True)
    expected: set[str] = set()
    index = source_ui / "index.html"
    if not index.is_file():
        raise ValueError(f"desktop UI source is missing index.html: {source_ui}")
    expected.add(UI_PREFIX + "index.html")
    for directory in ("styles", "js", "fixtures"):
        source_dir = source_ui / directory
        if not source_dir.is_dir():
            raise ValueError(f"desktop UI source is missing {directory}/: {source_ui}")
        for path in source_dir.rglob("*"):
            if path.is_symlink():
                raise ValueError(f"desktop UI source contains a symbolic link: {path}")
            if path.is_file():
                expected.add(UI_PREFIX + path.relative_to(source_ui).as_posix())
    return expected


def verify_ui_directory(directory: Path, source_ui: Path) -> list[str]:
    failures: list[str] = []
    source_ui = source_ui.resolve(strict=True)
    directory = directory.resolve(strict=True)
    try:
        expected = {name[len(UI_PREFIX):] for name in source_ui_files(source_ui)}
    except (OSError, ValueError) as error:
        return [str(error)]
    actual: set[str] = set()
    for path in directory.rglob("*"):
        if path.is_symlink():
            failures.append(f"publish output contains a symbolic link: {path}")
        elif path.is_file():
            actual.add(path.relative_to(directory).as_posix())
    if actual != expected:
        failures.append(f"Desktop build asset inventory differs: missing={sorted(expected - actual)[:5]} extra={sorted(actual - expected)[:5]}")
    for relative in expected & actual:
        if (source_ui / relative).read_bytes() != (directory / relative).read_bytes():
            failures.append(f"Desktop build asset bytes differ from source: {relative}")
    print(f"PASS Desktop build asset inventory and bytes ({len(expected)} files)" if not failures else "SUMMARY Desktop build asset audit FAIL")
    for failure in failures:
        print("FAIL " + failure)
    return failures


def verify_archive(archive: Path, source_ui: Path | None = None) -> list[str]:
    notes: list[str] = []
    failures: list[str] = []
    with zipfile.ZipFile(archive, "r") as bundle:
        infos = bundle.infolist()
        names = [entry.filename for entry in infos]
        if len(names) != len(set(names)):
            failures.append("ZIP contains duplicate entry paths")
        if names != sorted(names):
            failures.append("ZIP entries are not in global ordinal path order")
        data: dict[str, bytes] = {}
        for entry in infos:
            name = entry.filename
            if entry.is_dir():
                failures.append(f"ZIP contains an unnecessary directory entry: {name}")
                continue
            if "\\" in name or name.startswith("/") or ".." in PurePosixPath(name).parts:
                failures.append(f"ZIP path is not a normalized relative path: {name}")
            expected_flags = 0x800 if any(ord(char) > 127 for char in name) else 0
            if (entry.date_time != ZIP_TIME or entry.compress_type != zipfile.ZIP_STORED or
                    entry.create_system != 3 or entry.external_attr != ZIP_MODE << 16 or
                    entry.internal_attr != 0 or entry.flag_bits != expected_flags or
                    entry.extra != b"" or entry.comment != b""):
                failures.append(f"ZIP metadata is not normalized for {name}")
            data[name] = bundle.read(entry)
        if bundle.comment:
            failures.append("ZIP archive comment is not empty")

    manifest_bytes = data.get("package.json")
    manifest = None
    if manifest_bytes is None:
        failures.append("missing package.json manifest")
    else:
        try:
            manifest = json.loads(manifest_bytes.decode("utf-8"))
            if canonical_json(manifest) != manifest_bytes:
                failures.append("package.json is not canonical UTF-8/LF JSON")
        except (UnicodeDecodeError, json.JSONDecodeError) as error:
            failures.append(f"package.json is invalid UTF-8 JSON: {error}")

    if manifest is not None:
        expected_manifest_keys = {"version", "source", "runtime", "files"}
        if manifest.get("dirty") is True:
            expected_manifest_keys.add("dirty")
        if set(manifest) != expected_manifest_keys:
            failures.append(f"package.json fields differ from contract: {sorted(manifest)}")
        if manifest.get("runtime") != RUNTIME:
            failures.append("package.json runtime does not identify .NET 9 Windows Desktop Runtime")
        if not isinstance(manifest.get("source"), str) or not re.fullmatch(r"[0-9a-f]{40,64}", manifest["source"], re.I):
            failures.append("package.json source is not a Git object ID")
        listed = manifest.get("files")
        if not isinstance(listed, list):
            failures.append("package.json files is not an array")
            listed = []
        listed_names = [item.get("path") for item in listed if isinstance(item, dict)]
        if len(listed_names) != len(listed) or len(listed_names) != len(set(listed_names)):
            failures.append("package.json files contains malformed or duplicate rows")
        if listed_names != sorted(listed_names):
            failures.append("package.json files are not in ordinal path order")
        expected_names = set(data) - {"package.json"}
        if set(listed_names) != expected_names:
            failures.append("package.json inventory does not match the ZIP payload")
        for row in listed:
            if not isinstance(row, dict) or not isinstance(row.get("path"), str):
                continue
            payload = data.get(row["path"])
            if payload is not None and row.get("sha256") != sha256(payload):
                failures.append(f"manifest hash mismatch for {row['path']}")

    for required in ("coordinator/Coordinator.exe", "desktop/Desktop.exe"):
        if required not in data:
            failures.append(f"missing executable {required}")
        elif len(data[required]) < 1024:
            failures.append(f"{required} is implausibly small ({len(data[required])} bytes)")
        else:
            notes.append(f"PASS {required} present ({len(data[required]) // 1024} KiB)")

    if "package.json" in data:
        notes.append(f"PASS manifest and normalized ZIP metadata ({len(data) - 1} payload files)")

    ui_names = {name for name in data if name.startswith(UI_PREFIX)}
    if source_ui is not None:
        try:
            expected_ui = source_ui_files(source_ui)
            if ui_names != expected_ui:
                failures.append(
                    "packaged desktop UI file set differs from source: "
                    f"missing={sorted(expected_ui - ui_names)[:5]} extra={sorted(ui_names - expected_ui)[:5]}"
                )
            else:
                notes.append(f"PASS exact desktop UI source inventory ({len(expected_ui)} files)")
        except (OSError, ValueError) as error:
            failures.append(str(error))

    _check_ui_closure(data, failures, notes)

    launcher = data.get("Start-Harness.ps1")
    if launcher is None:
        failures.append("missing Start-Harness.ps1")
    elif b"--m4-desktop" not in launcher:
        failures.append("Start-Harness.ps1 does not select --m4-desktop")
    else:
        notes.append("PASS portable launcher selects --m4-desktop")

    for note in notes:
        print(note)
    for failure in failures:
        print("FAIL " + failure)
    print("SUMMARY package contents PASS" if not failures else "SUMMARY package contents FAIL")
    return failures


def _resolve_ui_reference(parent: str, reference: str) -> tuple[str | None, str | None]:
    if "\\" in reference or posixpath.isabs(reference):
        return None, f"UI reference is not relative to desktop-ui/: {reference} from {parent}"
    normalized = posixpath.normpath(posixpath.join(posixpath.dirname(parent), reference))
    if normalized == ".." or normalized.startswith("../") or posixpath.isabs(normalized):
        return None, f"UI reference escapes desktop-ui/: {reference} from {parent}"
    return normalized, None


def _html_ui_references(body: bytes) -> list[str]:
    return [value.decode("utf-8") for value in re.findall(rb'(?:src|href)=["\']([^"\']+)["\']', body)
            if not re.match(rb"(?:https?:|#|data:|//)", value)]


def _relative_es_imports(body: bytes) -> list[str]:
    return [value.decode("utf-8") for value in RELATIVE_ES_IMPORT.findall(body)]


def ui_import_closure(source_ui: Path) -> tuple[set[str], list[str]]:
    failures: list[str] = []
    source_root = source_ui.resolve(strict=True)
    index = source_root / "index.html"
    if not index.is_file():
        return set(), ["source desktop UI is missing index.html"]
    queue: list[str] = []
    for reference in _html_ui_references(index.read_bytes()):
        normalized, error = _resolve_ui_reference("index.html", reference)
        if error:
            failures.append(error)
        elif normalized is not None:
            queue.append(normalized)
    seen: set[str] = set()
    while queue:
        reference = queue.pop(0)
        if reference in seen:
            continue
        seen.add(reference)
        path = source_root.joinpath(*reference.split("/"))
        resolved_path = path.resolve(strict=False)
        if not resolved_path.is_relative_to(source_root):
            failures.append(f"UI reference escapes desktop-ui/: {reference}")
            continue
        if not resolved_path.is_file() or resolved_path.stat().st_size == 0:
            failures.append(f"UI loads {reference} but the source has no non-empty file")
            continue
        if reference.endswith((".js", ".mjs")):
            for imported in _relative_es_imports(resolved_path.read_bytes()):
                normalized, error = _resolve_ui_reference(reference, imported)
                if error:
                    failures.append(error)
                elif normalized is not None:
                    queue.append(normalized)
    return seen, failures


def audit_source(root: Path) -> list[str]:
    root = root.resolve(strict=True)
    failures: list[str] = []
    notes: list[str] = []
    csproj_path = root / "src/Desktop/Desktop.csproj"
    try:
        project = ET.parse(csproj_path).getroot()
    except (OSError, ET.ParseError) as error:
        return [f"cannot read Desktop.csproj: {error}"]

    groups = {
        "index.html": (r"..\..\integrations\t3\desktop-ui\index.html", "integrations/t3/desktop-ui/index.html"),
        "styles": (r"..\..\integrations\t3\desktop-ui\styles\**\*", "integrations/t3/desktop-ui/styles/%(RecursiveDir)%(Filename)%(Extension)"),
        "js": (r"..\..\integrations\t3\desktop-ui\js\**\*", "integrations/t3/desktop-ui/js/%(RecursiveDir)%(Filename)%(Extension)"),
        "fixtures": (r"..\..\integrations\t3\desktop-ui\fixtures\**\*", "integrations/t3/desktop-ui/fixtures/%(RecursiveDir)%(Filename)%(Extension)"),
    }
    content_items = [item for item in project.iter("Content")]
    normalized_items = {
        (item.get("Include", "").replace("/", "\\").lower(), item.get("Link", "").replace("\\", "/")): item
        for item in content_items
    }
    for group, (include, link) in groups.items():
        item = normalized_items.get((include.lower(), link))
        if item is None:
            failures.append(f"Desktop.csproj does not link the {group} source group to its publish layout")
            continue
        if item.get("CopyToOutputDirectory") != "PreserveNewest" or item.get("CopyToPublishDirectory") != "PreserveNewest":
            failures.append(f"Desktop.csproj {group} items must copy to build and publish output")
    for item in content_items:
        target = (item.get("Include", "") + " " + item.get("Link", "")).lower()
        if any(value in target for value in ("tests", "scripts", "captures", "artifacts")):
            failures.append("Desktop.csproj content includes tests, scripts, captures or generated output")

    ui = root / "integrations/t3/desktop-ui"
    try:
        expected = source_ui_files(ui)
        actual_runtime_files = {
            UI_PREFIX + "index.html",
            *(UI_PREFIX + path.relative_to(ui).as_posix()
              for group in ("styles", "js", "fixtures")
              for path in (ui / group).rglob("*") if path.is_file()),
        }
        if actual_runtime_files != expected:
            failures.append("desktop UI source inventory contains a symlink or an unexpected file")
    except (OSError, ValueError) as error:
        expected = set()
        failures.append(str(error))

    closure, closure_failures = ui_import_closure(ui)
    failures.extend(closure_failures)
    if UI_PREFIX + "js/announce.js" not in expected:
        failures.append("source desktop UI is missing js/announce.js")
    else:
        notes.append(f"PASS Desktop.csproj links the full source UI inventory ({len(expected)} files)")
    if closure:
        notes.append(f"PASS UI source import closure is present ({len(closure)} files)")

    package_linux = root / "eng/package-linux.sh"
    package_windows = root / "eng/package.ps1"
    test_package = root / "eng/test-package.ps1"
    launcher = root / "eng/start-package.ps1"
    program = root / "src/Desktop/Program.cs"
    for path in (package_linux, package_windows, test_package, launcher, program):
        if not path.is_file():
            failures.append(f"missing source audit input: {path.relative_to(root)}")
    if package_linux.exists():
        text = package_linux.read_text(encoding="utf-8")
        if "Desktop.csproj" not in text and "src/$name" not in text:
            failures.append("Linux packager no longer publishes Desktop through its project")
        if re.search(r"cp\s+-a\s+.*desktop-ui|UI_SOURCE=.*desktop-ui", text):
            failures.append("Linux packager still has a manual desktop UI copy list")
    if package_windows.exists():
        text = package_windows.read_text(encoding="utf-8")
        if "package/package.py" not in text or "--no-restore" not in text:
            failures.append("Windows packager must use the shared ZIP writer and publish --no-restore")
        if re.search(r"Copy-Item.*desktop-ui|\$uiSource", text, re.I):
            failures.append("Windows packager still has a manual desktop UI copy list")
    if test_package.exists() and "package/package.py" not in test_package.read_text(encoding="utf-8"):
        failures.append("Windows package test does not run the shared archive contract audit")
    if launcher.exists() and "'--m4-desktop'" not in launcher.read_text(encoding="utf-8"):
        failures.append("portable launcher does not select --m4-desktop")
    if program.exists():
        text = program.read_text(encoding="utf-8")
        if "M4DesktopWindow" not in text or "new M4HostWindow" in text:
            failures.append("desktop entrypoint still lacks the single M4 shell or exposes the retired A0 spike")

    for note in notes:
        print(note)
    for failure in failures:
        print("FAIL " + failure)
    print("SUMMARY desktop source audit PASS" if not failures else "SUMMARY desktop source audit FAIL")
    return failures


def source_audit_self_test() -> list[str]:
    failures: list[str] = []

    def observe(root: Path) -> list[str]:
        with redirect_stdout(io.StringIO()):
            return audit_source(root)

    with tempfile.TemporaryDirectory(prefix="fh-desktop-source-audit-") as temporary:
        root = Path(temporary)
        fixture_ui = root / "integrations/t3/desktop-ui"
        for directory in ("styles", "js/accessibility", "fixtures/review"):
            (fixture_ui / directory).mkdir(parents=True, exist_ok=True)
        (fixture_ui / "index.html").write_text('<link href="styles/app.css"><script type="module" src="js/main.js"></script>', encoding="utf-8")
        (fixture_ui / "styles/app.css").write_text("body{}", encoding="utf-8")
        (fixture_ui / "js/main.js").write_text('import "./announce.js";', encoding="utf-8")
        (fixture_ui / "js/announce.js").write_text("export const ready=true;", encoding="utf-8")
        (fixture_ui / "fixtures/review/active.json").write_text("{}", encoding="utf-8")
        (root / "src/Desktop").mkdir(parents=True)
        items = [
            (r"..\..\integrations\t3\desktop-ui\index.html", "integrations/t3/desktop-ui/index.html"),
            (r"..\..\integrations\t3\desktop-ui\styles\**\*", "integrations/t3/desktop-ui/styles/%(RecursiveDir)%(Filename)%(Extension)"),
            (r"..\..\integrations\t3\desktop-ui\js\**\*", "integrations/t3/desktop-ui/js/%(RecursiveDir)%(Filename)%(Extension)"),
            (r"..\..\integrations\t3\desktop-ui\fixtures\**\*", "integrations/t3/desktop-ui/fixtures/%(RecursiveDir)%(Filename)%(Extension)"),
        ]
        content = "".join(
            f'<Content Include="{include}" Link="{link}" CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="PreserveNewest" />'
            for include, link in items
        )
        (root / "src/Desktop/Desktop.csproj").write_text(f"<Project><ItemGroup>{content}</ItemGroup></Project>", encoding="utf-8")
        for directory in ("eng", "src/Desktop"):
            (root / directory).mkdir(parents=True, exist_ok=True)
        (root / "eng/package-linux.sh").write_text('dotnet publish src/$name\n', encoding="utf-8")
        (root / "eng/package.ps1").write_text('package/package.py --no-restore\n', encoding="utf-8")
        (root / "eng/test-package.ps1").write_text('package/package.py verify\n', encoding="utf-8")
        (root / "eng/start-package.ps1").write_text("Start-Process -ArgumentList @('--m4-desktop')\n", encoding="utf-8")
        (root / "src/Desktop/Program.cs").write_text("new M4DesktopWindow(pipe, false);", encoding="utf-8")

        if observe(root):
            failures.append("consistent fixture was rejected")
        else:
            print("PASS SELF-TEST complete content and launcher fixture accepted")

        without_js = [(include, link) for include, link in items if not include.lower().endswith(r"\js\**\*")]
        content_without_js = "".join(
            f'<Content Include="{include}" Link="{link}" CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="PreserveNewest" />'
            for include, link in without_js
        )
        (root / "src/Desktop/Desktop.csproj").write_text(
            f"<Project><ItemGroup>{content_without_js}</ItemGroup></Project>",
            encoding="utf-8",
        )
        if not observe(root):
            failures.append("dropped js content group was accepted")
        else:
            print("PASS SELF-TEST dropped module group rejected")

        (root / "src/Desktop/Desktop.csproj").write_text(f"<Project><ItemGroup>{content}</ItemGroup></Project>", encoding="utf-8")
        (fixture_ui / "js/announce.js").unlink()
        if not observe(root):
            failures.append("missing imported module was accepted")
        else:
            print("PASS SELF-TEST missing imported module rejected")
        (fixture_ui / "js/announce.js").write_text("export const ready=true;", encoding="utf-8")

        (root / "eng/start-package.ps1").write_text("Start-Process -ArgumentList @('--legacy-wpf')\n", encoding="utf-8")
        if not observe(root):
            failures.append("wrong launcher route was accepted")
        else:
            print("PASS SELF-TEST wrong launch route rejected")

    print("SUMMARY desktop source audit self-test PASS" if not failures else "SUMMARY desktop source audit self-test FAIL")
    return failures


def staged_linux_files(stage: Path) -> list[tuple[str, bytes, int]]:
    stage = stage.resolve(strict=True)
    result: list[tuple[str, bytes, int]] = []
    for path in stage.rglob("*"):
        if path.is_symlink():
            raise ValueError(f"package stage contains a symbolic link: {path}")
        if not path.is_file():
            continue
        relative = path.relative_to(stage).as_posix()
        if relative == "package.json":
            continue
        normalized = PurePosixPath(relative)
        if normalized.is_absolute() or ".." in normalized.parts or "\\" in relative:
            raise ValueError(f"package path is not a normalized relative path: {relative}")
        mode = 0o755 if (path.stat().st_mode & 0o111) else 0o644
        result.append((relative, path.read_bytes(), mode))
    result.sort(key=lambda item: item[0])
    return result


def write_linux_package(
    stage: Path,
    archive: Path,
    version: str,
    source: str,
    dirty: bool,
    runtime: str = LINUX_RUNTIME,
) -> dict:
    if not version.strip() or not source.strip():
        raise ValueError("version and source SHA must be nonempty")
    stage.mkdir(parents=True, exist_ok=True)
    archive.parent.mkdir(parents=True, exist_ok=True)
    entries = staged_linux_files(stage)
    manifest = {
        "version": version,
        "source": source,
        "runtime": runtime,
        "files": [{"path": name, "sha256": sha256(data)} for name, data, _ in entries],
    }
    if dirty:
        manifest["dirty"] = True
    manifest_bytes = canonical_json(manifest)
    (stage / "package.json").write_bytes(manifest_bytes)
    entries.append(("package.json", manifest_bytes, 0o644))
    entries.sort(key=lambda item: item[0])

    with open(archive, "wb") as raw_out:
        with gzip.GzipFile(fileobj=raw_out, mode="wb", compresslevel=6, mtime=0) as gz:
            with tarfile.open(fileobj=gz, mode="w", format=tarfile.PAX_FORMAT) as bundle:
                for name, data, mode in entries:
                    info = tarfile.TarInfo(name=name)
                    info.size = len(data)
                    info.mtime = LINUX_MTIME
                    info.mode = mode
                    info.type = tarfile.REGTYPE
                    info.uid = 0
                    info.gid = 0
                    info.uname = ""
                    info.gname = ""
                    bundle.addfile(info, io.BytesIO(data))
    return manifest


def _check_ui_closure(data: dict[str, bytes], failures: list[str], notes: list[str]) -> None:
    index = data.get(UI_PREFIX + "index.html")
    if index is None:
        failures.append("missing packaged desktop UI index.html")
        return
    queue: list[str] = []
    for reference in _html_ui_references(index):
        normalized, error = _resolve_ui_reference("index.html", reference)
        if error:
            failures.append(error)
        elif normalized is not None:
            queue.append(normalized)
    seen: set[str] = set()
    while queue:
        reference = queue.pop(0)
        if reference in seen:
            continue
        seen.add(reference)
        body = data.get(UI_PREFIX + reference)
        if body is None:
            failures.append(f"packaged UI loads {reference} but the archive does not contain it")
            continue
        if reference.endswith((".js", ".mjs")):
            for imported in _relative_es_imports(body):
                normalized, error = _resolve_ui_reference(reference, imported)
                if error:
                    failures.append(error)
                elif normalized is not None:
                    queue.append(normalized)
    notes.append(f"PASS packaged UI HTML/ES import closure ({len(seen)} referenced files)")
    if UI_PREFIX + "js/announce.js" not in data:
        failures.append("packaged UI is missing js/announce.js")


def _validate_manifest_common(
    data: dict[str, bytes],
    expected_runtime: str,
    failures: list[str],
    notes: list[str],
) -> None:
    manifest_bytes = data.get("package.json")
    manifest = None
    if manifest_bytes is None:
        failures.append("missing package.json manifest")
    else:
        try:
            manifest = json.loads(manifest_bytes.decode("utf-8"))
            if canonical_json(manifest) != manifest_bytes:
                failures.append("package.json is not canonical UTF-8/LF JSON")
        except (UnicodeDecodeError, json.JSONDecodeError) as error:
            failures.append(f"package.json is invalid UTF-8 JSON: {error}")

    if manifest is not None:
        expected_manifest_keys = {"version", "source", "runtime", "files"}
        if manifest.get("dirty") is True:
            expected_manifest_keys.add("dirty")
        if set(manifest) != expected_manifest_keys:
            failures.append(f"package.json fields differ from contract: {sorted(manifest)}")
        if manifest.get("runtime") != expected_runtime:
            failures.append(f"package.json runtime does not identify {expected_runtime}")
        if not isinstance(manifest.get("source"), str) or not re.fullmatch(r"[0-9a-f]{40,64}", manifest["source"], re.I):
            failures.append("package.json source is not a Git object ID")
        listed = manifest.get("files")
        if not isinstance(listed, list):
            failures.append("package.json files is not an array")
            listed = []
        listed_names = [item.get("path") for item in listed if isinstance(item, dict)]
        if len(listed_names) != len(listed) or len(listed_names) != len(set(listed_names)):
            failures.append("package.json files contains malformed or duplicate rows")
        if listed_names != sorted(listed_names):
            failures.append("package.json files are not in ordinal path order")
        expected_names = set(data) - {"package.json"}
        if set(listed_names) != expected_names:
            failures.append("package.json inventory does not match the archive payload")
        for row in listed:
            if not isinstance(row, dict) or not isinstance(row.get("path"), str):
                continue
            payload = data.get(row["path"])
            if payload is not None and row.get("sha256") != sha256(payload):
                failures.append(f"manifest hash mismatch for {row['path']}")


def verify_linux_archive(
    archive: Path,
    source_ui: Path | None = None,
    expected_runtime: str = LINUX_RUNTIME,
) -> list[str]:
    notes: list[str] = []
    failures: list[str] = []
    data: dict[str, bytes] = {}
    modes: dict[str, int] = {}

    with tarfile.open(archive, "r:gz") as bundle:
        members = bundle.getmembers()
        names = [member.name for member in members]
        if len(names) != len(set(names)):
            failures.append("tar.gz contains duplicate entry paths")
        if names != sorted(names):
            failures.append("tar.gz entries are not in global ordinal path order")
        for member in members:
            name = member.name
            if member.isdir():
                failures.append(f"tar.gz contains an unnecessary directory entry: {name}")
                continue
            if not member.isreg():
                failures.append(f"tar.gz contains non-regular file entry: {name}")
                continue
            if "\\" in name or name.startswith("/") or ".." in PurePosixPath(name).parts:
                failures.append(f"tar.gz path is not a normalized relative path: {name}")
            mode = stat.S_IMODE(member.mode)
            if (member.mtime != LINUX_MTIME or member.uid != 0 or member.gid != 0 or
                    member.uname != "" or member.gname != "" or mode not in (0o644, 0o755)):
                failures.append(f"tar.gz metadata is not normalized for {name}")
            extracted = bundle.extractfile(member)
            if extracted is None:
                failures.append(f"cannot read tar.gz entry: {name}")
                continue
            data[name] = extracted.read()
            modes[name] = mode

    _validate_manifest_common(data, expected_runtime, failures, notes)

    for required in ("coordinator/Coordinator", "linux-host/LinuxHost", "desktop/frankenstein-harness"):
        if required not in data:
            failures.append(f"missing executable {required}")
        elif len(data[required]) < 1024:
            failures.append(f"{required} is implausibly small ({len(data[required])} bytes)")
        elif modes.get(required) != 0o755:
            failures.append(f"{required} is missing 0755 executable mode (got {oct(modes.get(required, 0))})")
        else:
            notes.append(f"PASS {required} present ({len(data[required]) // 1024} KiB, 0755)")

    if "package.json" in data:
        notes.append(f"PASS manifest and normalized tar.gz metadata ({len(data) - 1} payload files)")

    ui_names = {name for name in data if name.startswith(UI_PREFIX)}
    if source_ui is not None:
        try:
            expected_ui = source_ui_files(source_ui)
            if ui_names != expected_ui:
                failures.append(
                    "packaged desktop UI file set differs from source: "
                    f"missing={sorted(expected_ui - ui_names)[:5]} extra={sorted(ui_names - expected_ui)[:5]}"
                )
            else:
                notes.append(f"PASS exact desktop UI source inventory ({len(expected_ui)} files)")
        except (OSError, ValueError) as error:
            failures.append(str(error))

    _check_ui_closure(data, failures, notes)

    launcher = data.get("start-harness.sh")
    if launcher is None:
        failures.append("missing start-harness.sh")
    elif modes.get("start-harness.sh") != 0o755:
        failures.append("start-harness.sh is missing 0755 executable mode")
    elif b"--m4-desktop" not in launcher:
        failures.append("start-harness.sh does not select --m4-desktop")
    else:
        notes.append("PASS portable Linux launcher selects --m4-desktop (0755)")

    if failures:
        for failure in failures:
            print("FAIL " + failure)
        print("SUMMARY linux package contents FAIL")
    else:
        for note in notes:
            print(note)
        print("SUMMARY linux package contents PASS")
    return failures


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description=__doc__)
    subparsers = parser.add_subparsers(dest="command", required=True)
    create = subparsers.add_parser("create", help="write package.json and deterministic ZIP")
    create.add_argument("--stage", required=True, type=Path)
    create.add_argument("--archive", required=True, type=Path)
    create.add_argument("--version", required=True)
    create.add_argument("--source", required=True)
    create.add_argument("--dirty", action="store_true")
    verify = subparsers.add_parser("verify", help="verify ZIP inventory, hashes, metadata and UI closure")
    verify.add_argument("--archive", required=True, type=Path)
    verify.add_argument("--source-ui", type=Path)
    create_linux = subparsers.add_parser("create-linux", help="write package.json and deterministic Linux tar.gz")
    create_linux.add_argument("--stage", required=True, type=Path)
    create_linux.add_argument("--archive", required=True, type=Path)
    create_linux.add_argument("--version", required=True)
    create_linux.add_argument("--source", required=True)
    create_linux.add_argument("--dirty", action="store_true")
    create_linux.add_argument("--runtime", default=LINUX_RUNTIME)
    verify_linux = subparsers.add_parser("verify-linux", help="verify Linux tar.gz inventory, hashes, metadata and UI closure")
    verify_linux.add_argument("--archive", required=True, type=Path)
    verify_linux.add_argument("--source-ui", type=Path)
    verify_linux.add_argument("--runtime", default=LINUX_RUNTIME)
    source_audit = subparsers.add_parser("audit-source", help="audit project shipping items, source closure and launch dispatch")
    source_audit.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[2])
    source_audit.add_argument("--self-test", action="store_true")
    verify_ui = subparsers.add_parser("verify-ui", help="verify the built Desktop output contains the exact UI source tree")
    verify_ui.add_argument("--directory", required=True, type=Path)
    verify_ui.add_argument("--source-ui", type=Path, default=Path(__file__).resolve().parents[2] / "integrations/t3/desktop-ui")
    return parser.parse_args()


def main() -> int:
    args = parse_args()
    try:
        if args.command == "create":
            manifest = write_package(args.stage, args.archive, args.version, args.source, args.dirty)
            print(f"manifest: {len(manifest['files'])} payload files")
            print(f"archive: {args.archive}")
            return 0
        if args.command == "create-linux":
            manifest = write_linux_package(
                args.stage, args.archive, args.version, args.source, args.dirty, runtime=args.runtime
            )
            print(f"manifest: {len(manifest['files'])} payload files")
            print(f"archive: {args.archive}")
            return 0
        if args.command == "verify-linux":
            return 0 if not verify_linux_archive(args.archive, args.source_ui, expected_runtime=args.runtime) else 1
        if args.command == "audit-source":
            failed = source_audit_self_test() if args.self_test else []
            failed.extend(audit_source(args.root))
            return 0 if not failed else 1
        if args.command == "verify-ui":
            return 0 if not verify_ui_directory(args.directory, args.source_ui) else 1
        return 0 if not verify_archive(args.archive, args.source_ui) else 1
    except (OSError, ValueError, zipfile.BadZipFile, tarfile.TarError) as error:
        print(f"FAIL package archive: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
