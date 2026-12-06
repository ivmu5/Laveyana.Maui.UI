"""Inspect the three local NuGet candidates. Never publishes or accesses the network."""
from pathlib import Path
import argparse
import sys
import zipfile
from xml.etree import ElementTree as ET
from check_version import validate, nuget_normalized

CORE = "Laveyana.Maui.UI"
IDS = (CORE, CORE + ".Windows", CORE + ".Android")
GENERATOR = "analyzers/dotnet/cs/Laveyana.Maui.UI.Generators.dll"


def check(directory: Path, version: str) -> None:
    normalized = nuget_normalized(version)
    packages = sorted(directory.rglob("*.nupkg"))
    if len(packages) != len(IDS):
        raise ValueError(f"Expected three candidate packages, found {len(packages)}")
    seen = set()
    for path in packages:
        with zipfile.ZipFile(path) as package:
            names = package.namelist()
            if len(names) != len(set(names)):
                raise ValueError(f"{path.name}: duplicate archive entries")
            nuspec = [name for name in names if "/" not in name and name.endswith(".nuspec")]
            if len(nuspec) != 1:
                raise ValueError(f"{path.name}: expected one root nuspec")
            metadata = ET.fromstring(package.read(nuspec[0])).find("{*}metadata")
            if metadata is None:
                raise ValueError(f"{path.name}: missing metadata")
            name = metadata.findtext("{*}id")
            if name not in IDS or name in seen:
                raise ValueError(f"{path.name}: unexpected or duplicate package ID {name}")
            seen.add(name)
            if metadata.findtext("{*}version") != normalized or path.name != f"{name}.{normalized}.nupkg":
                raise ValueError(f"{path.name}: candidate version mismatch")
            if metadata.findtext("{*}license") != "MIT":
                raise ValueError(f"{name}: expected MIT license expression")
            readme = metadata.findtext("{*}readme")
            if readme != "README.md" or readme not in names:
                raise ValueError(f"{name}: missing packaged README")
            assemblies = [entry for entry in names if entry.startswith("lib/") and entry.endswith(f"/{name}.dll")]
            if not assemblies:
                raise ValueError(f"{name}: missing library assembly")
            dependencies = metadata.findall(".//{*}dependency")
            if any("Microsoft.CodeAnalysis" in (dep.get("id") or "") or "Laveyana.Maui.UI.Generators" == dep.get("id") for dep in dependencies):
                raise ValueError(f"{name}: unexpected generator/runtime dependency")
            if any("Microsoft.CodeAnalysis" in entry for entry in names):
                raise ValueError(f"{name}: Roslyn assembly included")
            analyzers = [entry for entry in names if entry.startswith("analyzers/") and entry.endswith(".dll")]
            if name == CORE:
                if analyzers != [GENERATOR]:
                    raise ValueError(f"{name}: incorrect generator packaging")
            else:
                if analyzers:
                    raise ValueError(f"{name}: duplicated analyzer in platform package")
                links = [dep for dep in dependencies if dep.get("id") == CORE]
                # NuGet may express the lower bound as a bare version or a range.
                if not links or any((dep.get("version") or "").lstrip("[").split(",")[0].rstrip("]") != normalized for dep in links):
                    raise ValueError(f"{name}: incompatible core package dependency")
            print(f"Candidate OK: {name} {normalized}")
    if seen != set(IDS):
        raise ValueError("Incomplete package set")


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    parser.add_argument("--props", type=Path, default=Path("Directory.Build.props"))
    args = parser.parse_args()
    try:
        check(args.directory, validate(args.props))
    except (OSError, ValueError, zipfile.BadZipFile, ET.ParseError) as error:
        print(f"Invalid candidate: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
