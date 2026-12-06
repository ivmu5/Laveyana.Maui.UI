from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
import zipfile

from check_candidate_packages import check, CORE, IDS, GENERATOR


class CandidatePackageTests(unittest.TestCase):
    def make(self, root, *, version="1.27.1.1", dependency="1.27.1.1", analyzer=True, readme=True):
        for name in IDS:
            deps = "" if name == CORE else f'<dependencies><dependency id="{CORE}" version="{dependency}"/></dependencies>'
            metadata = f'<package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd"><metadata><id>{name}</id><version>{version}</version><license type="expression">MIT</license><readme>README.md</readme>{deps}</metadata></package>'
            with zipfile.ZipFile(root / f"{name}.{version}.nupkg", "w") as archive:
                archive.writestr(f"{name}.nuspec", metadata)
                archive.writestr(f"lib/net10.0/{name}.dll", b"fixture")
                if readme:
                    archive.writestr("README.md", "fixture")
                if name == CORE and analyzer:
                    archive.writestr(GENERATOR, b"fixture")

    def test_normalized_candidate_set(self):
        with TemporaryDirectory() as temp:
            root = Path(temp)
            self.make(root)
            check(root, "1.27.01.1")

    def test_incomplete_set(self):
        with TemporaryDirectory() as temp:
            root = Path(temp)
            self.make(root)
            next(root.glob("*.Android.*")).unlink()
            with self.assertRaisesRegex(ValueError, "Expected three"):
                check(root, "1.27.01.1")

    def test_wrong_version(self):
        with TemporaryDirectory() as temp:
            root = Path(temp)
            self.make(root)
            with self.assertRaisesRegex(ValueError, "version mismatch"):
                check(root, "1.27.01.2")

    def test_wrong_core_dependency(self):
        with TemporaryDirectory() as temp:
            root = Path(temp)
            self.make(root, dependency="1.27.1.2")
            with self.assertRaisesRegex(ValueError, "incompatible core"):
                check(root, "1.27.01.1")

    def test_missing_analyzer(self):
        with TemporaryDirectory() as temp:
            root = Path(temp)
            self.make(root, analyzer=False)
            with self.assertRaisesRegex(ValueError, "generator packaging"):
                check(root, "1.27.01.1")

    def test_missing_readme(self):
        with TemporaryDirectory() as temp:
            root = Path(temp)
            self.make(root, readme=False)
            with self.assertRaisesRegex(ValueError, "README"):
                check(root, "1.27.01.1")


if __name__ == "__main__":
    unittest.main()
