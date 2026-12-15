"""Restore pinned x64 runtime assemblies from NuGet, without installing packages globally."""
from concurrent.futures import ThreadPoolExecutor
from hashlib import sha256
from io import BytesIO
from pathlib import Path
from urllib.request import urlopen
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
CACHE = ROOT / ".packages"


def restore(entry):
    package, version, framework, digest = entry.split()
    dll = package + ".dll"
    target = CACHE / dll
    if target.is_file() and sha256(target.read_bytes()).hexdigest() == digest:
        return

    key = package.lower()
    url = f"https://api.nuget.org/v3-flatcontainer/{key}/{version}/{key}.{version}.nupkg"
    with urlopen(url, timeout=30) as response, ZipFile(BytesIO(response.read())) as archive:
        data = archive.read(f"{framework}/{dll}")
    if sha256(data).hexdigest() != digest:
        raise ValueError(f"SHA-256 mismatch for {dll}")
    target.write_bytes(data)
    print(f"Restored {package} {version}")


if __name__ == "__main__":
    CACHE.mkdir(exist_ok=True)
    lines = (ROOT / "scripts" / "dependencies.lock").read_text(encoding="utf-8").splitlines()
    entries = [line for line in lines if line and not line.startswith("#")]
    expected = {entry.split()[0] + ".dll" for entry in entries}
    unexpected = {path.name for path in CACHE.glob("*.dll")} - expected
    if unexpected:
        raise RuntimeError(f"Unexpected assemblies in {CACHE}: {sorted(unexpected)}")
    with ThreadPoolExecutor(max_workers=4) as pool:
        list(pool.map(restore, entries))
