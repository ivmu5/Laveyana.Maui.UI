#!/usr/bin/env bash
set -euo pipefail

output="${1:-artifacts/observable-package}"
mkdir -p "$output"
work=$(mktemp -d "$(cd "$output" && pwd)/run.XXXXXX")
consumer=tests/Laveyana.Maui.UI.ObservablePackage.Smoke/Laveyana.Maui.UI.ObservablePackage.Smoke.csproj
binary=Laveyana.Maui.UI.ObservablePackage.Smoke
version=0.0.0-observable-smoke
runtime=linux-x64

dotnet pack src/Laveyana.Maui.UI/Laveyana.Maui.UI.csproj -c Release -o "$work/feed" -p:PackageVersion="$version" -m:1
restore() {
    dotnet restore "$consumer" --packages "$work/packages" --source "$work/feed" --source https://api.nuget.org/v3/index.json \
        -p:ObservablePackageVersion="$version" -m:1 "$@"
}

restore
dotnet build "$consumer" -c Release --no-restore -p:ObservablePackageVersion="$version" -o "$work/managed" -m:1
dotnet "$work/managed/$binary.dll"

python3 - "$work" "$binary" <<'PY'
import json
from pathlib import Path
import sys
import zipfile

work = Path(sys.argv[1])
binary = sys.argv[2]
with zipfile.ZipFile(next((work / "feed").glob("*.nupkg"))) as package:
    analyzer = "analyzers/dotnet/cs/Laveyana.Maui.UI.Generators.dll"
    files = package.namelist()
    assert [name for name in files if name.startswith("analyzers/") and name.endswith(".dll")] == [analyzer]
    assert not any("Microsoft.CodeAnalysis" in name for name in files)
    metadata = package.read("Laveyana.Maui.UI.nuspec").decode()
    assert "Microsoft.CodeAnalysis" not in metadata and "Laveyana.Maui.UI.Generators" not in metadata

dependencies = json.loads((work / "managed" / f"{binary}.deps.json").read_text())["libraries"]
assert not any("Laveyana.Maui.UI.Generators" in name or "Microsoft.CodeAnalysis" in name for name in dependencies)
print("The package contains the generator under analyzers and has no Roslyn runtime dependency.")
PY

restore -r "$runtime" -p:PublishTrimmed=true
dotnet publish "$consumer" -c Release --no-restore -r "$runtime" --self-contained -p:PublishTrimmed=true \
    -p:ObservablePackageVersion="$version" -o "$work/trimmed" -m:1
"$work/trimmed/$binary"

restore -r "$runtime" -p:PublishAot=true
dotnet publish "$consumer" -c Release --no-restore -r "$runtime" -p:PublishAot=true \
    -p:ObservablePackageVersion="$version" -o "$work/native" -m:1
"$work/native/$binary"
