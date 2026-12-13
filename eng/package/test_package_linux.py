from __future__ import annotations

from contextlib import redirect_stdout
import hashlib
import importlib.util
import io
import os
from pathlib import Path
import stat
import tarfile
import tempfile
import unittest


PACKAGE_MODULE = Path(__file__).with_name("package.py")
SPEC = importlib.util.spec_from_file_location("deterministic_package", PACKAGE_MODULE)
assert SPEC is not None and SPEC.loader is not None
package = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(package)


class DeterministicLinuxPackageTests(unittest.TestCase):
    def setUp(self) -> None:
        self.temporary = tempfile.TemporaryDirectory(prefix="fh-linux-package-determinism-")
        self.root = Path(self.temporary.name)

    def tearDown(self) -> None:
        self.temporary.cleanup()

    def build_fixture(
        self,
        name: str,
        order: list[str],
        mtime: int,
        changed: bool = False,
        omit_announce: bool = False,
        drop_exec: bool = False,
    ) -> tuple[Path, Path, Path]:
        stage = self.root / name / "stage"
        archive = self.root / name / "candidate.tar.gz"
        source_ui = self.root / name / "source-ui"

        ui_files = {
            "index.html": b'<link href="styles/app.css"><script type="module" src="js/main.js"></script>',
            "styles/app.css": b"body{}",
            "js/main.js": b'import "./announce.js";',
            "js/announce.js": b"export const ready=true;" if not changed else b"export const ready=false;",
            "fixtures/review/active.json": b"{}",
        }
        for rel, body in ui_files.items():
            src_target = source_ui / rel
            src_target.parent.mkdir(parents=True, exist_ok=True)
            src_target.write_bytes(body)

        payloads = {
            "coordinator/Coordinator": (b"\x7fELF" + b"C" * 2048, 0o644 if drop_exec else 0o755),
            "linux-host/LinuxHost": (b"\x7fELF" + b"H" * 2048, 0o755),
            "desktop/frankenstein-harness": (b"\x7fELF" + b"E" * 2048, 0o755),
            "start-harness.sh": (b"#!/usr/bin/env bash\nexec --m4-desktop\n", 0o755),
            "README.md": (b"# Portable Linux\n", 0o644),
        }
        for rel, body in ui_files.items():
            if omit_announce and rel == "js/announce.js":
                continue
            payloads[f"desktop/integrations/t3/desktop-ui/{rel}"] = (body, 0o644)

        for relative in order:
            if relative not in payloads:
                continue
            data, mode = payloads[relative]
            target = stage / relative
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(data)
            os.chmod(target, mode)
            os.utime(target, (mtime, mtime))

        package.write_linux_package(stage, archive, "0.1.0-test", "a" * 40, dirty=True)
        return stage, archive, source_ui

    def test_create_order_and_timestamps_do_not_change_manifest_or_tar_gz(self) -> None:
        all_paths = [
            "README.md",
            "coordinator/Coordinator",
            "linux-host/LinuxHost",
            "desktop/frankenstein-harness",
            "start-harness.sh",
            "desktop/integrations/t3/desktop-ui/index.html",
            "desktop/integrations/t3/desktop-ui/styles/app.css",
            "desktop/integrations/t3/desktop-ui/js/main.js",
            "desktop/integrations/t3/desktop-ui/js/announce.js",
            "desktop/integrations/t3/desktop-ui/fixtures/review/active.json",
        ]
        stage_a, archive_a, source_ui = self.build_fixture("first", list(reversed(all_paths)), 1_600_000_000)
        stage_b, archive_b, _ = self.build_fixture("second", all_paths, 1_800_000_000)

        manifest_a = (stage_a / "package.json").read_bytes()
        manifest_b = (stage_b / "package.json").read_bytes()
        self.assertEqual(manifest_a, manifest_b)
        self.assertEqual(
            hashlib.sha256(archive_a.read_bytes()).hexdigest(),
            hashlib.sha256(archive_b.read_bytes()).hexdigest(),
        )

        with tarfile.open(archive_a, "r:gz") as bundle:
            members = bundle.getmembers()
            names = [m.name for m in members]
            self.assertEqual(names, sorted(names))
            self.assertEqual(len(names), len(set(names)))
            for m in members:
                self.assertEqual(m.mtime, package.LINUX_MTIME)
                self.assertEqual(m.uid, 0)
                self.assertEqual(m.gid, 0)
                self.assertEqual(m.uname, "")
                self.assertEqual(m.gname, "")
                expected_mode = 0o755 if m.name in {
                    "coordinator/Coordinator",
                    "linux-host/LinuxHost",
                    "desktop/frankenstein-harness",
                    "start-harness.sh",
                } else 0o644
                self.assertEqual(stat.S_IMODE(m.mode), expected_mode)

        with redirect_stdout(io.StringIO()):
            failures = package.verify_linux_archive(archive_a, source_ui=source_ui)
        self.assertEqual(failures, [])

    def test_changed_byte_changes_digest_and_tamper_fails_verify(self) -> None:
        all_paths = [
            "README.md",
            "coordinator/Coordinator",
            "linux-host/LinuxHost",
            "desktop/frankenstein-harness",
            "start-harness.sh",
            "desktop/integrations/t3/desktop-ui/index.html",
            "desktop/integrations/t3/desktop-ui/styles/app.css",
            "desktop/integrations/t3/desktop-ui/js/main.js",
            "desktop/integrations/t3/desktop-ui/js/announce.js",
            "desktop/integrations/t3/desktop-ui/fixtures/review/active.json",
        ]
        stage_a, archive_a, source_ui = self.build_fixture("orig", all_paths, 1_600_000_000)
        stage_b, archive_b, _ = self.build_fixture("changed", all_paths, 1_600_000_000, changed=True)
        self.assertNotEqual((stage_a / "package.json").read_bytes(), (stage_b / "package.json").read_bytes())
        self.assertNotEqual(
            hashlib.sha256(archive_a.read_bytes()).hexdigest(),
            hashlib.sha256(archive_b.read_bytes()).hexdigest(),
        )

        # Negative control 1: missing js/announce.js fails verify_linux_archive
        _, archive_missing, source_ui_missing = self.build_fixture("missing", all_paths, 1_600_000_000, omit_announce=True)
        with redirect_stdout(io.StringIO()):
            failures = package.verify_linux_archive(archive_missing, source_ui=source_ui_missing)
        self.assertTrue(failures)

        # Negative control 2: missing 0755 on Coordinator fails verify_linux_archive
        _, archive_noexec, source_ui_noexec = self.build_fixture("noexec", all_paths, 1_600_000_000, drop_exec=True)
        with redirect_stdout(io.StringIO()):
            failures = package.verify_linux_archive(archive_noexec, source_ui=source_ui_noexec)
        self.assertTrue(failures)

    def test_linux_closure_normalizes_parent_imports_and_rejects_escape(self) -> None:
        paths = [
            "README.md",
            "coordinator/Coordinator",
            "linux-host/LinuxHost",
            "desktop/frankenstein-harness",
            "start-harness.sh",
            "desktop/integrations/t3/desktop-ui/index.html",
            "desktop/integrations/t3/desktop-ui/styles/app.css",
            "desktop/integrations/t3/desktop-ui/js/main.js",
            "desktop/integrations/t3/desktop-ui/js/announce.js",
            "desktop/integrations/t3/desktop-ui/fixtures/review/active.json",
        ]
        stage, archive, source_ui = self.build_fixture("parent-import", paths, 1_600_000_000)
        (source_ui / "styles/shared.js").write_text("export const shared = true;", encoding="utf-8")
        (stage / "desktop/integrations/t3/desktop-ui/styles/shared.js").write_text(
            "export const shared = true;", encoding="utf-8",
        )
        (source_ui / "js/main.js").write_text('import { shared } from "../styles/shared.js";', encoding="utf-8")
        (stage / "desktop/integrations/t3/desktop-ui/js/main.js").write_text(
            'import { shared } from "../styles/shared.js";', encoding="utf-8",
        )
        package.write_linux_package(stage, archive, "0.1.0-test", "a" * 40, dirty=True)
        with redirect_stdout(io.StringIO()):
            failures = package.verify_linux_archive(archive, source_ui=source_ui)
        self.assertEqual(failures, [])

        (source_ui / "js/main.js").write_text('import { outside } from "../../outside.js";', encoding="utf-8")
        (self.root / "outside.js").write_text("export const outside = true;", encoding="utf-8")
        (stage / "desktop/integrations/t3/desktop-ui/js/main.js").write_text(
            'import { outside } from "../../outside.js";', encoding="utf-8",
        )
        (stage / "desktop/integrations/t3/outside.js").parent.mkdir(parents=True, exist_ok=True)
        (stage / "desktop/integrations/t3/outside.js").write_text(
            "export const outside = true;", encoding="utf-8",
        )
        package.write_linux_package(stage, archive, "0.1.0-test", "a" * 40, dirty=True)
        with redirect_stdout(io.StringIO()):
            failures = package.verify_linux_archive(archive, source_ui=source_ui)
        self.assertTrue(any("escapes desktop-ui/" in failure for failure in failures), failures)


if __name__ == "__main__":
    unittest.main(verbosity=2)
