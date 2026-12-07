"""Package Release-mode assemblies with the matching ASh-12 HVK game assets."""
import argparse
import json
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile

ROOT = Path(__file__).resolve().parents[1]
CLIENT = Path("BepInEx/plugins/Hawks-Ash12Hvk")
SERVER = Path("SPT_Runtime/user/mods/Hawks-Ash12Hvk")


def package(asset_root, output, build_root=ROOT):
    files = {SERVER / "bundles.json": ROOT / "bundles.json"}
    manifest = json.loads((ROOT / "bundles.json").read_text(encoding="utf-8"))
    for entry in manifest["manifest"]:
        path = SERVER / "bundles" / entry["key"]
        files[path] = asset_root / path
    audio = CLIENT / "hawks_ash12_fire_audio.bundle"
    files[audio] = asset_root / audio
    for kind, framework, folder in (("Client", "net472", CLIENT), ("Server", "net10.0", SERVER)):
        name = f"Hawks.Ash12Hvk.{kind}.dll"
        files[folder / name] = build_root / kind / "bin" / "Release" / framework / name
    for source in files.values():
        if not source.is_file():
            raise FileNotFoundError(source)

    output.parent.mkdir(parents=True, exist_ok=True)
    with ZipFile(output, "w", compression=ZIP_DEFLATED, compresslevel=6) as archive:
        for path, source in sorted(files.items()):
            archive.write(source, path.as_posix())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("asset_root", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    package(args.asset_root, args.output)
