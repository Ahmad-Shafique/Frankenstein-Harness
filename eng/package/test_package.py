from __future__ import annotations

import hashlib
import importlib.util
import os
from pathlib import Path
import tempfile
import unittest
import zipfile


PACKAGE_MODULE = Path(__file__).with_name("package.py")
SPEC = importlib.util.spec_from_file_location("deterministic_package", PACKAGE_MODULE)
assert SPEC is not None and SPEC.loader is not None
package = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(package)


class DeterministicPackageTests(unittest.TestCase):
    def setUp(self) -> None:
        self.temporary = tempfile.TemporaryDirectory(prefix="fh-package-determinism-")
        self.root = Path(self.temporary.name)

    def tearDown(self) -> None:
        self.temporary.cleanup()

    def build_fixture(self, name: str, order: list[str], mtime: int, changed: bool = False) -> tuple[Path, Path]:
        stage = self.root / name / "stage"
        archive = self.root / name / "candidate.zip"
        values = {
            "alpha.txt": b"alpha bytes",
            "nested/bravo.bin": b"bravo bytes" if not changed else b"changed bravo bytes",
            "zeta.dat": b"zeta bytes",
        }
        for relative in order:
            target = stage / relative
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(values[relative])
            os.utime(target, (mtime, mtime))
        package.write_package(stage, archive, "0.1.0-test", "f" * 40, dirty=True)
        return stage, archive

    def test_create_order_and_timestamps_do_not_change_manifest_or_zip(self) -> None:
        stage_a, archive_a = self.build_fixture(
            "first", ["zeta.dat", "nested/bravo.bin", "alpha.txt"], 1_600_000_000,
        )
        stage_b, archive_b = self.build_fixture(
            "second", ["alpha.txt", "nested/bravo.bin", "zeta.dat"], 1_800_000_000,
        )
        manifest_a = (stage_a / "package.json").read_bytes()
        manifest_b = (stage_b / "package.json").read_bytes()
        self.assertEqual(manifest_a, manifest_b)
        self.assertEqual(hashlib.sha256(archive_a.read_bytes()).digest(), hashlib.sha256(archive_b.read_bytes()).digest())
        with zipfile.ZipFile(archive_a) as bundle:
            entries = bundle.infolist()
            self.assertEqual([entry.filename for entry in entries], sorted(entry.filename for entry in entries))
            self.assertEqual(len(entries), len({entry.filename for entry in entries}))
            for entry in entries:
                self.assertEqual(entry.date_time, package.ZIP_TIME)
                self.assertEqual(entry.compress_type, zipfile.ZIP_STORED)
                self.assertEqual(entry.create_system, 3)
                self.assertEqual(entry.external_attr, package.ZIP_MODE << 16)
                self.assertEqual(entry.internal_attr, 0)
                self.assertEqual(entry.extra, b"")
                self.assertEqual(entry.comment, b"")
            self.assertEqual(bundle.read("package.json"), manifest_a)

    def test_changed_payload_byte_changes_manifest_and_archive(self) -> None:
        stage_a, archive_a = self.build_fixture(
            "original", ["zeta.dat", "nested/bravo.bin", "alpha.txt"], 1_600_000_000,
        )
        stage_b, archive_b = self.build_fixture(
            "changed", ["alpha.txt", "zeta.dat", "nested/bravo.bin"], 1_800_000_000, changed=True,
        )
        self.assertNotEqual((stage_a / "package.json").read_bytes(), (stage_b / "package.json").read_bytes())
        self.assertNotEqual(hashlib.sha256(archive_a.read_bytes()).digest(), hashlib.sha256(archive_b.read_bytes()).digest())

    def test_ui_import_closure_normalizes_parent_imports_and_rejects_escape(self) -> None:
        source_ui = self.root / "desktop-ui"
        main = source_ui / "js/accessibility/web/main.js"
        main.parent.mkdir(parents=True, exist_ok=True)
        main.write_text(
            'import { value } from "../core/strings.js";\n'
            'import { outside } from "../../../../outside.js";\n'
            'import "./missing.js";\n',
            encoding="utf-8",
        )
        (source_ui / "index.html").write_text(
            '<script type="module" src="js/accessibility/web/main.js"></script>', encoding="utf-8",
        )
        (source_ui / "js/accessibility/core").mkdir(parents=True, exist_ok=True)
        (source_ui / "js/accessibility/core/strings.js").write_text("export const value = 1;", encoding="utf-8")
        # A resolvable file outside the source root must still be rejected.
        (self.root / "outside.js").write_text("export const outside = 1;", encoding="utf-8")

        closure, failures = package.ui_import_closure(source_ui)

        self.assertIn("js/accessibility/core/strings.js", closure)
        self.assertNotIn("js/accessibility/web/../core/strings.js", closure)
        self.assertTrue(any("escapes desktop-ui/" in failure for failure in failures), failures)
        self.assertTrue(any("missing.js" in failure for failure in failures), failures)


if __name__ == "__main__":
    unittest.main(verbosity=2)
