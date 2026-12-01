import importlib.util
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
import zipfile

MODULE = Path(__file__).resolve().parents[2] / "scripts/desktop_release.py"
spec = importlib.util.spec_from_file_location("desktop_release", MODULE)
release = importlib.util.module_from_spec(spec)
spec.loader.exec_module(release)
SHA = "a" * 40


class DesktopReleaseTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.root = Path(self.temporary.name)
        self.addCleanup(self.temporary.cleanup)

    def platform(self, name, commit=SHA, version="1.0.4"):
        directory = self.root / "incoming" / name
        directory.mkdir(parents=True)
        file = directory / ("HisabPro-Setup-x64.exe" if name == "windows" else "HisabPro-1.0.4-mac-arm64.zip")
        if name == "windows":
            file.write_bytes(b"MZ" + b"synthetic installer test bytes")
        else:
            with zipfile.ZipFile(file, "w") as archive:
                for name_in_zip in ("Info.plist", "MacOS/HisabPro.Desktop", "MacOS/HisabPro.UI.dll", "MacOS/libonnxruntime.dylib"):
                    archive.writestr("HisabPro.app/Contents/" + name_in_zip, "synthetic package fixture")
        item = {"platform": name, "runtime": release.PLATFORMS[name], "version": version,
                "sourceCommit": commit, "sourceDirty": False, "file": file.name,
                "sha256": release.sha256(file), "bytes": file.stat().st_size}
        (directory / "platform-manifest.json").write_text(json.dumps(item))
        return file

    def pair(self):
        self.platform("windows"); self.platform("macos")
        output = self.root / "artifacts/releases/latest"
        release.combine(self.root / "incoming", output, SHA)
        return output

    def test_pair_requires_both_platforms_same_commit_and_untampered_content(self):
        self.platform("windows")
        latest = self.root / "artifacts/releases/latest"
        latest.mkdir(parents=True); (latest / "previous.txt").write_text("keep previous build")
        with self.assertRaises(ValueError): release.combine(self.root / "incoming", latest, SHA)
        self.assertTrue((latest / "previous.txt").exists())
        mac = self.platform("macos", "b" * 40)
        with self.assertRaises(ValueError): release.combine(self.root / "incoming", latest, SHA)
        manifest = mac.parent / "platform-manifest.json"
        item = json.loads(manifest.read_text()); item["sourceCommit"] = SHA; manifest.write_text(json.dumps(item))
        mac.write_bytes(b"tampered bytes")
        with self.assertRaises(ValueError): release.combine(self.root / "incoming", latest, SHA)
        self.assertTrue((latest / "previous.txt").exists())

    def test_complete_pair_is_verified_and_old_latest_replaced_only_on_success(self):
        output = self.pair()
        manifest = release.verify(output, SHA)
        self.assertEqual({"windows", "macos"}, {p["platform"] for p in manifest["packages"]})
        self.assertEqual(SHA, manifest["sourceCommit"])
        self.assertTrue((output / "SHA256SUMS").is_file())
        with self.assertRaises(ValueError): release.verify(output, "b" * 40)
        self.assertFalse(output.with_name("latest.previous").exists())

    def test_dirty_or_mismatched_version_never_replaces_working_pair(self):
        output = self.pair()
        before = (output / "release-manifest.json").read_bytes()
        file = self.root / "incoming/windows/platform-manifest.json"
        item = json.loads(file.read_text()); item["sourceDirty"] = True; file.write_text(json.dumps(item))
        with self.assertRaises(ValueError): release.combine(self.root / "incoming", output, SHA)
        item["sourceDirty"] = False; item["version"] = "9.9.9"; file.write_text(json.dumps(item))
        with self.assertRaises(ValueError): release.combine(self.root / "incoming", output, SHA)
        self.assertEqual(before, (output / "release-manifest.json").read_bytes())

    def test_promotion_failure_restores_previous_directory(self):
        previous, staged = self.root / "latest", self.root / "new"
        previous.mkdir(); (previous / "keep.txt").write_text("previous")
        staged.mkdir(); (staged / "new.txt").write_text("new")
        rename = Path.rename
        def interrupted(path, target):
            if path == staged: raise OSError("simulated promotion failure")
            return rename(path, target)
        with patch.object(Path, "rename", interrupted):
            with self.assertRaises(OSError): release.atomic_directory(staged, previous)
        self.assertTrue((previous / "keep.txt").is_file())

    def test_artifact_zip_paths_are_rejected_without_touching_latest(self):
        output = self.pair(); before = (output / "release-manifest.json").read_bytes()
        archive = self.root / "bad.zip"
        with zipfile.ZipFile(archive, "w") as file: file.writestr("../outside.txt", "invalid")
        with self.assertRaises(ValueError): release.install(archive, SHA, self.root)
        self.assertFalse((self.root / "outside.txt").exists())
        self.assertEqual(before, (output / "release-manifest.json").read_bytes())

    def test_cleanup_removes_only_generated_data_after_verified_pair_exists(self):
        output = self.pair()
        for name in ["src/Test/bin", "src/Test/obj", "artifacts/ui-preview", "artifacts/windows/old", "artifacts/activation/latest", "artifacts/android/signing"]:
            (self.root / name).mkdir(parents=True)
        (self.root / "src/Test/Test.csproj").write_text("<Project />")
        (self.root / "src/Test/bin/generated.dll").write_bytes(b"build")
        (self.root / "src/Test/obj/generated.cache").write_bytes(b"cache")
        (self.root / "artifacts/ui-preview/test.png").write_bytes(b"preview")
        (self.root / "artifacts/activation/latest/activation-ledger.json").write_text("preserve")
        (self.root / "artifacts/android/signing/debug.keystore").write_bytes(b"preserve")
        (self.root / "artifacts/windows/old/customer.db").write_bytes(b"preserve")
        with patch.object(release.subprocess, "run") as run:
            run.return_value.returncode = 0; run.return_value.stdout = ""
            dry = release.cleanup(self.root, False)
            self.assertTrue((self.root / "src/Test/bin").exists())
            actual = release.cleanup(self.root, True)
        self.assertGreater(actual["bytes"], 0)
        self.assertFalse((self.root / "src/Test/bin").exists())
        self.assertFalse((self.root / "artifacts/ui-preview").exists())
        self.assertTrue((self.root / "artifacts/windows/old/customer.db").exists())
        self.assertTrue((self.root / "artifacts/activation/latest/activation-ledger.json").exists())
        self.assertTrue((self.root / "artifacts/android/signing/debug.keystore").exists())
        release.verify(output, SHA)

    def test_cleanup_refuses_to_run_before_a_complete_pair_exists(self):
        directory = self.root / "artifacts/macos"; directory.mkdir(parents=True)
        (directory / "previous.app").write_text("keep")
        with self.assertRaises(FileNotFoundError): release.cleanup(self.root, True)
        self.assertTrue((directory / "previous.app").exists())


if __name__ == "__main__": unittest.main()
