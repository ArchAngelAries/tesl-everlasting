"""python tools/test_package_release.py: the source package has every local script its scripts use (ENG-61), and the privacy
scan finds hidden names and prints no setup-file text (1.0.8). Makes no package."""
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
import package_release as pr


class SourcePackage(unittest.TestCase):
    def test_the_real_list_is_complete(self):
        files = pr.source_list()
        self.assertIn("Build.ps1", files)
        self.assertEqual(pr.missing_scripts(files), [])

    def test_the_1_0_6_list_is_refused(self):
        files = [f for f in pr.source_list() if f not in ("Paths.ps1", "BuildRecord.ps1")]
        found = "\n".join(pr.missing_scripts(files))
        self.assertIn("Build.ps1 uses Paths.ps1", found)
        self.assertIn("Run-Audit.ps1 uses BuildRecord.ps1", found)

    def check(self, files, included):
        with tempfile.TemporaryDirectory() as d:
            root = Path(d)
            for name, text in files.items():
                (root / name).parent.mkdir(parents=True, exist_ok=True)
                (root / name).write_text(text, encoding="utf-8")
            return pr.missing_scripts(included, root)

    def test_a_script_loaded_by_a_loaded_script(self):
        files = {"A.ps1": ". (Join-Path $PSScriptRoot 'B.ps1')", "B.ps1": "& \"$PSScriptRoot\\C.ps1\"", "C.ps1": ""}
        self.assertEqual(self.check(files, ["A.ps1"]), ["A.ps1 uses B.ps1, which is not in the source package"])
        self.assertEqual(self.check(files, ["A.ps1", "B.ps1"]), ["B.ps1 uses C.ps1, which is not in the source package"])
        self.assertEqual(self.check(files, ["A.ps1", "B.ps1", "C.ps1"]), [])

    def test_a_script_that_does_not_exist(self):
        self.assertEqual(self.check({"A.ps1": ". (Join-Path $PSScriptRoot 'Gone.ps1')"}, ["A.ps1"]), ["A.ps1 uses Gone.ps1, which does not exist"])

    def test_comments_and_other_programs_do_not_count(self):
        files = {"A.ps1": "# see B.ps1\n<# or\n B.ps1 #>\nWrite-Output 'x' # B.ps1\n& other.ps1", "B.ps1": ""}
        self.assertEqual(self.check(files, ["A.ps1"]), [])

    def test_python_and_shell(self):
        files = {"tools/a.py": "import os, helper as h\nfrom other import x\nimport json", "tools/helper.py": "", "tools/other.py": "",
                 "tools/run.sh": "bash tools/next.sh", "tools/next.sh": ""}
        self.assertEqual(self.check(files, ["tools/a.py", "tools/run.sh"]), [
            "tools/a.py uses tools/helper.py, which is not in the source package",
            "tools/a.py uses tools/other.py, which is not in the source package",
            "tools/run.sh uses tools/next.sh, which is not in the source package"])


class PrivacyScan(unittest.TestCase):
    """The scan finds hidden words by hash, and never prints text from the setup files (1.0.8 package scan)."""
    import hashlib
    WORD = b"zqxlantern"
    HIDDEN = {hashlib.sha256(WORD).hexdigest(): len(WORD)}
    MAIL = "someone" + "@" + "mailhost.net"   # joined here, so the released file has no whole address for the scan to find
    ROW = b"secret-row-text\tnotes: a second Zqxlantern check, mail me at " + MAIL.encode() + b"\n"

    def scan(self, name, data):
        import privacy_scan
        return privacy_scan.scan_bytes(name, data, [b"rowword"], self.HIDDEN)

    def test_the_stored_words_are_hashes_only(self):
        import privacy_scan
        self.assertTrue(privacy_scan.HIDDEN_WORDS)
        for digest, size in privacy_scan.HIDDEN_WORDS.items():
            self.assertRegex(digest, "^[0-9a-f]{64}$")
            self.assertGreater(size, 3)

    def test_a_hidden_word_anywhere_in_letters_any_case(self):
        found = self.scan("readme.md", b"ZQXLANTERN, myzqxlanterndecks and zqxlantern.task\n")
        self.assertEqual(found, ["readme.md: unreleased project name: 3 time(s), text not shown"])
        self.assertEqual(self.scan("readme.md", b"zqxlanter n, lantern\n"), [])

    def test_utf16_text_is_searched(self):
        found = self.scan("a.txt", "x Zqxlantern y".encode("utf-16-le"))
        self.assertEqual(found, ["a.txt: unreleased project name: 1 time(s), text not shown"])

    def test_setup_files_give_counts_only(self):
        for setup in ("puzzle-setups.tsv", "story-setups.tsv", "story-reward-bundles.tsv", "scenario-start-boards.tsv"):
            found = self.scan("p.zip!x/data/" + setup, self.ROW + b"rowword\n")
            self.assertEqual(sorted(found), sorted([
                f"p.zip!x/data/{setup}: e-mail address: 1 finding(s), text not shown",
                f"p.zip!x/data/{setup}: private word: 1 finding(s), text not shown",
                f"p.zip!x/data/{setup}: unreleased project name: 1 time(s), text not shown"]))
            joined = "\n".join(found)
            for text in ("secret", "notes", "check", "someone", "mailhost", "lantern"):
                self.assertNotIn(text, joined.lower())

    def test_other_files_still_show_the_text(self):
        found = self.scan("notes.md", self.ROW)
        self.assertIn("notes.md: e-mail address: " + self.MAIL, found)

    def test_a_zip_with_a_setup_file(self):
        import io
        import zipfile
        import privacy_scan
        with tempfile.TemporaryDirectory() as d:
            target = Path(d) / "t.zip"
            with zipfile.ZipFile(target, "w") as z:
                z.writestr("pkg/data/puzzle-setups.tsv", self.ROW)
                z.writestr("pkg/README.md", b"clean\n")
            old = dict(privacy_scan.HIDDEN_WORDS)
            privacy_scan.HIDDEN_WORDS.clear()
            privacy_scan.HIDDEN_WORDS.update(self.HIDDEN)
            try:
                out = io.StringIO()
                stdout, sys.stdout = sys.stdout, out
                try:
                    code = privacy_scan.main([str(target)])
                finally:
                    sys.stdout = stdout
            finally:
                privacy_scan.HIDDEN_WORDS.clear()
                privacy_scan.HIDDEN_WORDS.update(old)
        self.assertEqual(code, 1)
        printed = out.getvalue()
        self.assertIn("t.zip!pkg/data/puzzle-setups.tsv: unreleased project name: 1 time(s), text not shown", printed)
        for text in ("secret", "notes", "someone", "lantern"):
            self.assertNotIn(text, printed.lower())


if __name__ == "__main__":
    unittest.main()
