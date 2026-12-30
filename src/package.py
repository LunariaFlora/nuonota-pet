"""Build a portable archive. Python is needed only for packaging, not for running the pet."""
from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED

root = Path(__file__).resolve().parent.parent
destination = root / "exports" / "NuonotaPet-portable-v0.7.1.zip"
destination.parent.mkdir(exist_ok=True)
files = [root / "app" / "NuonotaPet.exe", root / "app" / "Nuonota.Render.dll",
         root / "使用说明.txt", root / "README.md", root / "LICENSE",
         root / "assets" / "original-spritesheet.png",
         root / "assets" / "moon-spirit" / "idle-v2.png"]
for folder in ("assets/model", "docs"):
    files.extend(path for path in (root / folder).rglob("*") if path.is_file())
files.extend(path for path in (root / "src").iterdir()
             if path.is_file() and (path.suffix in {'.cs','.csproj','.ps1','.manifest','.py'} or path.name in {'global.json','.gitignore'}))
files.extend(path for path in (root / "src/native").iterdir() if path.suffix in {'.cpp','.hlsl','.ps1'})
with ZipFile(destination, "w", ZIP_DEFLATED, compresslevel=6) as archive:
    for path in files:
        archive.write(path, Path("NuonotaPet") / path.relative_to(root))
with ZipFile(destination) as archive:
    assert archive.testzip() is None
    assert "NuonotaPet/app/NuonotaPet.exe" in archive.namelist()
    assert "NuonotaPet/app/Nuonota.Render.dll" in archive.namelist()
    assert "NuonotaPet/assets/model/rig-lit.json" in archive.namelist()
    assert "NuonotaPet/assets/original-spritesheet.png" in archive.namelist()
    assert "NuonotaPet/src/native/Moon.hlsl" in archive.namelist()
    assert not any(n.startswith(('NuonotaPet/data/', 'NuonotaPet/assets/references/')) for n in archive.namelist())
print(destination)
print(f"Verified: {destination.stat().st_size / 1024 / 1024:.1f} MB; {len(files)} files")
