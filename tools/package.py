"""Makes the zip people download: python tools/package.py <published folder> <x64 or arm64> <zip>
Adds the readme, notices and licenses, refuses what does not belong in it, and prints what is in it. Uploads nothing."""
import hashlib, json, os, pathlib, re, shutil, struct, subprocess, sys, time, zipfile

folder, chip, target = pathlib.Path(sys.argv[1]).resolve(), sys.argv[2], pathlib.Path(sys.argv[3]).resolve()
root = pathlib.Path(__file__).resolve().parent.parent
packages = pathlib.Path(os.environ.get("NUGET_PACKAGES") or pathlib.Path.home() / ".nuget" / "packages")
wrong = []

def add(source, name):
    if not source.is_file(): wrong.append(f"{name}: {source.name} is not there"); return
    (folder / name).parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(source, folder / name)

add(root / "README.md", "README.md")
add(root / "NOTICES.md", "NOTICES.md")
if (root / "docs/TROUBLESHOOTING.md").is_file(): add(root / "docs/TROUBLESHOOTING.md", "docs/TROUBLESHOOTING.md")
for f in (root / "licenses").iterdir(): add(f, f"licenses/{f.name}")
(folder / "licenses/NOTICES.md").unlink(missing_ok=True)

# Every library in the package is named in NOTICES.md. The texts for .NET change with its version, so they come from .NET itself.
libraries = json.loads((folder / "Murmur.deps.json").read_text("utf-8"))["libraries"]
notices = (root / "NOTICES.md").read_text("utf-8")
for name in libraries:
    name, version = name.split("/")
    if name.startswith("Murmur"): continue
    plain = re.sub(r"\.win-(x64|arm64)$", "", name.removeprefix("runtimepack."))
    if plain not in notices: wrong.append(f"NOTICES.md does not name {plain}")
    if name.startswith("runtimepack.Microsoft.NETCore.App.Runtime"):
        for f in ("LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT"): add(packages / name.removeprefix("runtimepack.").lower() / version / f, f"licenses/dotnet-{f}")

def machine(data):
    """The processor a program or library is for. None when it is neither, "any" for .NET code without a processor."""
    if data[:2] != b"MZ": return None
    pe = struct.unpack_from("<I", data, 60)[0]
    kind, optional = struct.unpack_from("<H", data, pe + 4)[0], pe + 24
    if kind != 0x14C: return {0x8664: "x64", 0xAA64: "arm64"}.get(kind, hex(kind))
    net = struct.unpack_from("<I", data, optional + 96 + 14 * 8)[0] != 0
    return "any" if net else "x86"

files = sorted((f for f in folder.rglob("*") if f.is_file()), key=lambda f: f.relative_to(folder).as_posix())
names = {f.relative_to(folder).as_posix() for f in files}
for must in ("Murmur.exe", "Murmur.dll", "Murmur.Core.dll", "coreclr.dll", "PresentationFramework.dll", "sherpa-onnx-c-api.dll", "onnxruntime.dll"):
    if must not in names: wrong.append(f"{must} is missing")
# The folders of the PC that built it, as text and as Windows text.
places = {p + end for p in (str(root), str(pathlib.Path.home())) for p, end in ((p, os.sep), (p.replace("\\", "/"), "/"))}
places = [p.lower().encode(how) for p in places for how in ("utf-8", "utf-16-le")]
total, inside, contents = 0, hashlib.sha256(), {}
for f in files:
    name = f.relative_to(folder).as_posix()
    data = contents[name] = f.read_bytes()
    total += len(data)
    inside.update(f"{hashlib.sha256(data).hexdigest()}  {name}\n".encode())
    if f.suffix.lower() in (".pdb", ".xml", ".log"): wrong.append(f"{name}: a debug or help file")
    if "/" in name and name.split("/")[0] not in ("licenses", "docs"): wrong.append(f"{name}: a folder that is not expected")
    if machine(data) not in (None, "any", chip): wrong.append(f"{name}: for {machine(data)}")
    if any(p in data.lower() for p in places): wrong.append(f"{name}: names a folder of the PC that built it")

# The same files give the same zip: sorted, and dated by the commit.
date = int(subprocess.run(["git", "-C", str(root), "log", "-1", "--format=%ct"], capture_output=True, text=True, check=True).stdout)
target.parent.mkdir(parents=True, exist_ok=True)
with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
    for name, data in contents.items():
        i = zipfile.ZipInfo(name, time.gmtime(date)[:6])
        i.compress_type, i.create_system = zipfile.ZIP_DEFLATED, 0
        z.writestr(i, data)

print(f"{target.name}: {target.stat().st_size / 1e6:.1f} MB, unpacked {total / 1e6:.1f} MB, {len(files)} files")
print(f"SHA-256 of the zip:      {hashlib.sha256(target.read_bytes()).hexdigest()}")
print(f"SHA-256 of what is in it: {inside.hexdigest()}")
print("Libraries: " + ", ".join(n for n in libraries if not n.startswith("Murmur")))
print("Largest: " + ", ".join(f"{n} {len(contents[n]) / 1e6:.1f} MB" for n in sorted(contents, key=lambda n: -len(contents[n]))[:12]))
print("Not a library: " + ", ".join(n for n in sorted(names) if not n.endswith(".dll")))
for w in wrong: print("WRONG  " + w)
sys.exit(1 if wrong else 0)
