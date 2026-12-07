"""Package the 30-round magazine with the original magazine's mount and cartridge display."""
import copy
import json
import math
import uuid
from pathlib import Path

import UnityPy

from package_bundle import GAME, OUTPUT, PACKAGE, ROOT, reference, serialised_bundle, validate_transform_hierarchy

DONOR = "assets/content/items/mods/magazines/mag_ash12_ckib_ash12_std_127x55_20.bundle"
MODEL = "hawks_ash12_magazine_30.bundle"
GEOMETRY = "hawks_ash12_magazine_30_geometry.bundle"

# Magazine-root coordinates in millimeters and local X rotation in degrees.
# None preserves the donor coordinate. The four feed rounds keep their original height.
CARTRIDGE_ANCHORS = {
    "patron_001": ((-4.65, None, -70.5), -90),
    "patron_002": ((4.65, None, -70.0), -90),
    "patron_003": ((-4.65, None, -70.0), -90),
    "patron_004": ((4.65, None, -69.8), -90),
    "patron_020": ((0.0, -145.0, -55.0), -100),
}


def main():
    geometry_path = ROOT / "work/magazine-payload" / GEOMETRY
    geometry, _, geometry_cab = serialised_bundle(geometry_path)
    mesh, = (obj for obj in geometry.objects if obj.type.name == "Mesh")
    material, = (obj for obj in geometry.objects if obj.type.name == "Material")
    donor, bundle, source_cab = serialised_bundle(GAME / DONOR)
    target_cab = "CAB-" + uuid.uuid5(uuid.NAMESPACE_URL, MODEL).hex
    cab = bundle.files[source_cab]
    external = copy.copy(cab.externals[0])
    external.path = f"archive:/{geometry_cab}/{geometry_cab}"
    external.guid = bytes(16)
    cab.externals.append(external)
    file_id = len(cab.externals)
    mesh_ref = reference(file_id, mesh.path_id)
    material_ref = reference(file_id, material.path_id)
    donor_name = Path(DONOR).stem
    base_name = Path(MODEL).stem
    lods = {
        obj.path_id for obj in donor.objects
        if obj.type.name == "GameObject" and obj.peek_name().startswith(donor_name + "_LOD")
    }
    assert len(lods) == 2
    cartridge_ids = {
        obj.path_id: CARTRIDGE_ANCHORS[obj.peek_name()]
        for obj in donor.objects
        if obj.type.name == "GameObject" and obj.peek_name() in CARTRIDGE_ANCHORS
    }
    assert len(cartridge_ids) == len(CARTRIDGE_ANCHORS)
    fitted_cartridges = set()

    for obj in donor.objects:
        kind = obj.type.name
        if kind == "GameObject" and obj.peek_name().startswith(donor_name):
            data = obj.read_typetree()
            data["m_Name"] = data["m_Name"].replace(donor_name, base_name)
            obj.save_typetree(data)
        elif kind == "Transform":
            data = obj.read_typetree()
            game_object_id = data["m_GameObject"]["m_PathID"]
            if game_object_id in cartridge_ids:
                position_mm, pitch_degrees = cartridge_ids[game_object_id]
                half_pitch = math.radians(pitch_degrees) / 2
                for axis, value in zip("xyz", position_mm):
                    if value is not None:
                        data["m_LocalPosition"][axis] = value / 1000
                data["m_LocalRotation"] = {"x": math.sin(half_pitch), "y": 0, "z": 0, "w": math.cos(half_pitch)}
                obj.save_typetree(data)
                fitted_cartridges.add(game_object_id)
        elif kind in ("MeshFilter", "MeshRenderer"):
            data = obj.read_typetree()
            if data["m_GameObject"]["m_PathID"] in lods:
                if kind == "MeshFilter":
                    data["m_Mesh"] = mesh_ref
                else:
                    data["m_Materials"] = [material_ref]
                obj.save_typetree(data)
        elif kind in ("Mesh", "Texture2D"):
            data = obj.read_typetree()
            stream = data.get("m_StreamData")
            if stream and source_cab in stream["path"]:
                stream["path"] = stream["path"].replace(source_cab, target_cab)
                obj.save_typetree(data)
        elif kind == "AssetBundle":
            data = obj.read_typetree()
            data["m_Name"] = data["m_AssetBundleName"] = MODEL
            data["m_Dependencies"].append(geometry_cab.lower())
            table = data["m_PreloadTable"]
            container = []
            for name, entry in data["m_Container"]:
                index, count = entry["preloadIndex"], entry["preloadSize"]
                entry["preloadIndex"] = len(table)
                entry["preloadSize"] += 2
                table.extend(table[index:index + count] + [mesh_ref, material_ref])
                container.append((name.replace(donor_name, base_name), entry))
            data["m_Container"] = container
            obj.save_typetree(data)

    assert fitted_cartridges == cartridge_ids.keys()
    bundle.files = {name.replace(source_cab, target_cab): data for name, data in bundle.files.items()}
    model_bytes = bundle.save(packer="lz4")
    packaged = UnityPy.load(model_bytes)
    serialized = next(obj.assets_file for obj in packaged.objects if obj.type.name == "AssetBundle")
    validate_transform_hierarchy(serialized)
    filters = [obj.read_typetree()["m_Mesh"] for obj in packaged.objects if obj.type.name == "MeshFilter"]
    assert filters.count(mesh_ref) == 2
    cartridges = {obj.peek_name() for obj in packaged.objects if obj.type.name == "GameObject"}
    assert CARTRIDGE_ANCHORS.keys() <= cartridges
    (OUTPUT / MODEL).write_bytes(model_bytes)
    (OUTPUT / GEOMETRY).write_bytes(geometry_path.read_bytes())

    catalog = json.loads((GAME / "Windows.json").read_text(encoding="utf-8-sig"))
    manifest_path = PACKAGE / "bundles.json"
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    manifest["manifest"] = [entry for entry in manifest["manifest"] if entry["key"] not in (MODEL, GEOMETRY)]
    manifest["manifest"].extend([
        {"key": GEOMETRY, "dependencyKeys": []},
        {"key": MODEL, "dependencyKeys": [*catalog[DONOR]["Dependencies"], GEOMETRY]},
    ])
    manifest_path.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print("30-round magazine packaged with fitted cartridge anchors, two LODs and the native mount.")


if __name__ == "__main__":
    main()
