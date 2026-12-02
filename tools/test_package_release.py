"""python tools/test_package_release.py: the source package has every local script its scripts use (ENG-61). Makes no package."""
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


if __name__ == "__main__":
    unittest.main()
