"""Apply the authored geometry to the native ASh-12 handguard prefab."""

import copy
import json
import uuid
from pathlib import Path

import UnityPy
from scipy.spatial.transform import Rotation


ROOT = Path(__file__).resolve().parents[1]
GAME = Path("E:/SPT 4.1.6/EscapeFromTarkov_Data/StreamingAssets/Windows")
DONOR = "assets/content/items/mods/handguards/handguard_ash12_ckib_ash12_std.bundle"
WEAPON = "assets/content/weapons/ash12/weapon_ckib_ash_12_127x55_container.bundle"
KIT = "hawks_ash12_hvk.bundle"
GEOMETRY = "hawks_ash12_hvk_geometry.bundle"
LOWER_CHAMBER = "patron_in_weapon_001"
# Underside of the original handguard rail tooth at the foregrip mounting station.
STOCK_FOREGRIP_RAIL_Z = 0.01924725
PACKAGE = ROOT / "Package/SPT_Runtime/user/mods/Hawks-Ash12Hvk"
OUTPUT = PACKAGE / "bundles"
# ContainerCollectionView.SlotView.InsertItem applies this rotation to the handguard root.
ATTACH_ROTATION = Rotation.from_euler("x", 90, degrees=True)


def serialised_bundle(path):
    environment = UnityPy.load(str(path))
    bundle, = environment.files.values()
    cab, = (name for name, file in bundle.files.items() if hasattr(file, "objects"))
    return environment, bundle, cab


def reference(file, asset):
    return {"m_FileID": file, "m_PathID": asset}


def add_anchor(serialized, guide, transform_guide, name, path_id, position, rotation, parent):
    guide_data = guide.read_typetree()
    transform_data = transform_guide.read_typetree()
    anchor, transform = copy.copy(guide), copy.copy(transform_guide)
    anchor.path_id, transform.path_id = path_id, path_id + 1
    assert not ({anchor.path_id, transform.path_id} & serialized.objects.keys())
    anchor_ref, transform_ref = reference(0, anchor.path_id), reference(0, transform.path_id)
    guide_data["m_Name"] = name
    guide_data["m_Component"] = [{"component": transform_ref}]
    anchor.save_typetree(guide_data)
    transform_data["m_GameObject"] = anchor_ref
    transform_data["m_Father"] = reference(0, parent.path_id)
    transform_data["m_LocalPosition"] = dict(zip("xyz", position))
    transform_data["m_LocalRotation"] = dict(zip("xyzw", rotation))
    assert not transform_data["m_Children"]
    transform.save_typetree(transform_data)
    serialized.objects[anchor.path_id] = anchor
    serialized.objects[transform.path_id] = transform
    return [anchor_ref, transform_ref]


def add_children(parent, children):
    # UnityPy reads the original typetree after save_typetree. Link siblings in one write.
    data = parent.read_typetree()
    data["m_Children"].extend(children)
    parent.save_typetree(data)


def validate_transform_hierarchy(serialized):
    transforms = {
        obj.path_id: obj.read_typetree()
        for obj in serialized.objects.values()
        if obj.type.name == "Transform"
    }
    names = {
        path_id: serialized.objects[data["m_GameObject"]["m_PathID"]].peek_name()
        for path_id, data in transforms.items()
    }
    children = {
        path_id: [ref["m_PathID"] for ref in data["m_Children"]]
        for path_id, data in transforms.items()
    }
    for path_id, data in transforms.items():
        parent = data["m_Father"]["m_PathID"]
        if parent and children.get(parent, []).count(path_id) != 1:
            raise ValueError(f"{names[path_id]} must occur once in its parent's child list")
        for child in children[path_id]:
            if child not in transforms or transforms[child]["m_Father"] != reference(0, path_id):
                raise ValueError(f"{names[path_id]} has an invalid child reference: {child}")
        game_object = serialized.objects[data["m_GameObject"]["m_PathID"]].read_typetree()
        if game_object["m_Component"].count({"component": reference(0, path_id)}) != 1:
            raise ValueError(f"{names[path_id]} has an invalid Transform component reference")

    pending = [path_id for path_id, data in transforms.items() if not data["m_Father"]["m_PathID"]]
    visited = set()
    while pending:
        path_id = pending.pop()
        if path_id in visited:
            raise ValueError(f"Repeated Transform in prefab hierarchy: {names[path_id]}")
        visited.add(path_id)
        pending.extend(children[path_id])
    if visited != transforms.keys():
        raise ValueError("The prefab contains a disconnected Transform")


def write_manifest(entries):
    path = PACKAGE / "bundles.json"
    manifest = json.loads(path.read_text(encoding="utf-8")) if path.exists() else {"manifest": []}
    by_key = {entry["key"]: entry for entry in manifest["manifest"]}
    by_key.update((entry["key"], entry) for entry in entries)
    manifest["manifest"] = list(by_key.values())
    path.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")


def add_lower_chamber(serialized, guide, transform_guide, fit):
    weapon = UnityPy.load(str(GAME / WEAPON))
    names = {obj.path_id: obj.peek_name() for obj in weapon.objects if obj.type.name == "GameObject"}
    positions = {}
    for obj in weapon.objects:
        if obj.type.name != "Transform":
            continue
        data = obj.read_typetree()
        name = names[data["m_GameObject"]["m_PathID"]]
        if name in ("patron_in_weapon", "mod_handguard"):
            same_bone = (data["m_LocalPosition"], data["m_LocalRotation"])
            assert positions.setdefault(name, same_bone) == same_bone, name

    mount_pos, mount_rot = positions["mod_handguard"]
    round_pos, round_rot = positions["patron_in_weapon"]
    mount_rotation = Rotation.from_quat([mount_rot[key] for key in "xyzw"])
    inverse_mount = (mount_rotation * ATTACH_ROTATION).inv()
    position = inverse_mount.apply([round_pos[key] - mount_pos[key] for key in "xyz"])
    position += ATTACH_ROTATION.inv().apply([
        0, fit["mountRearShift"], fit["lower"][2] - fit["stockUpperBoreZ"],
    ])
    rotation = inverse_mount * Rotation.from_quat([round_rot[key] for key in "xyzw"])
    parent = serialized.objects[transform_guide.read_typetree()["m_Father"]["m_PathID"]]
    pointers = add_anchor(serialized, guide, transform_guide, LOWER_CHAMBER, 7954642988401892591,
                          position.tolist(), rotation.as_quat().tolist(), parent)
    add_children(parent, [pointers[1]])
    return pointers


def main():
    geometry_path = ROOT / "work/bundle-payload" / GEOMETRY
    geometry, _, geometry_cab = serialised_bundle(geometry_path)
    bundle_info, = (obj for obj in geometry.objects if obj.type.name == "AssetBundle")
    assert len(bundle_info.read_typetree()["m_Container"]) == 3
    mesh, = (obj for obj in geometry.objects if obj.type.name == "Mesh")
    materials = {obj.peek_name(): obj for obj in geometry.objects if obj.type.name == "Material"}

    donor, bundle, source_cab = serialised_bundle(GAME / DONOR)
    target_cab = "CAB-" + uuid.uuid5(uuid.NAMESPACE_URL, KIT).hex
    serialized = bundle.files[source_cab]
    fit = json.loads((ROOT / "work/fit.json").read_text(encoding="utf-8"))
    guide, = (obj for obj in serialized.objects.values()
              if obj.type.name == "GameObject" and obj.peek_name() == "mod_foregrip")
    guide_component = guide.read_typetree()["m_Component"][0]["component"]
    transform_guide = serialized.objects[guide_component["m_PathID"]]
    chamber_pointers = add_lower_chamber(serialized, guide, transform_guide, fit)
    external = copy.copy(serialized.externals[0])
    external.path = f"archive:/{geometry_cab}/{geometry_cab}"
    external.guid = bytes(16)
    serialized.externals.append(external)
    file_id = len(serialized.externals)
    pointers = [reference(file_id, mesh.path_id)] + [
        reference(file_id, materials[part].path_id)
        for part in ("handguard", "barrel")
    ]
    objects = list(donor.objects)
    lod_nodes = {}
    lod_rotation = None
    preview_pivot = None
    for obj in objects:
        if obj.type.name != "GameObject":
            continue
        data = obj.read_typetree()
        old = data["m_Name"]
        if old.startswith("handguard_ash12_ckib_ash12_std_LOD"):
            new = old.replace("handguard_ash12_ckib_ash12_std", "hawks_ash12_hvk")
            lod_nodes[obj.path_id] = new
            data["m_Name"] = new
            obj.save_typetree(data)

    assert set(lod_nodes.values()) == {"hawks_ash12_hvk_LOD0", "hawks_ash12_hvk_LOD1"}
    lod0, = (obj for obj in objects if obj.type.name == "Transform" and
             lod_nodes.get(obj.read_typetree()["m_GameObject"]["m_PathID"]) == "hawks_ash12_hvk_LOD0")
    muzzle_pointers = []
    for index, part in enumerate(("upper", "lower")):
        muzzle_pointers.extend(add_anchor(serialized, guide, transform_guide, f"hvk_{part}_port",
                                          7954642988401892593 + index * 2, fit[part], [0, 0, 0, 1], lod0))
    add_children(lod0, muzzle_pointers[1::2])

    foregrip_data = transform_guide.read_typetree()
    foregrip_offset = ATTACH_ROTATION.inv().apply([
        0, fit["mountRearShift"], fit["lowerRailZ"] - STOCK_FOREGRIP_RAIL_Z,
    ])
    foregrip_position = [value + offset for value, offset in
                         zip(foregrip_data["m_LocalPosition"].values(), foregrip_offset)]
    foregrip_data["m_LocalPosition"] = dict(zip("xyz", foregrip_position))
    transform_guide.save_typetree(foregrip_data)

    for obj in objects:
        kind = obj.type.name
        if kind in ("MeshFilter", "MeshRenderer", "Transform"):
            data = obj.read_typetree()
            if data["m_GameObject"]["m_PathID"] not in lod_nodes:
                continue
            if kind == "MeshFilter":
                data["m_Mesh"] = pointers[0]
            elif kind == "MeshRenderer":
                data["m_Materials"] = pointers[1:]
            else:
                assert all(abs(v) < 1e-6 for v in data["m_LocalPosition"].values())
                # The native render child cancels the +90° applied above at attachment.
                rotation = Rotation.from_quat([data["m_LocalRotation"][axis] for axis in "xyzw"])
                forward = (ATTACH_ROTATION * rotation).apply([0, -1, 0])
                assert max(abs(forward[0]), abs(forward[1] + 1), abs(forward[2])) < 1e-5
                if lod_nodes[data["m_GameObject"]["m_PathID"]].endswith("LOD0"):
                    lod_rotation = rotation
                continue
            obj.save_typetree(data)
        elif kind == "AssetBundle":
            data = obj.read_typetree()
            data["m_Name"] = data["m_AssetBundleName"] = KIT
            data["m_Dependencies"].append(geometry_cab.lower())
            table = data["m_PreloadTable"]
            renamed = []
            for name, entry in data["m_Container"]:
                index, length = entry["preloadIndex"], entry["preloadSize"]
                entry["preloadIndex"] = len(table)
                extra = pointers + chamber_pointers + muzzle_pointers
                entry["preloadSize"] += len(extra)
                table.extend(table[index:index + length] + extra)
                renamed.append((name.replace(Path(DONOR).stem, Path(KIT).stem), entry))
            data["m_Container"] = renamed
            obj.save_typetree(data)
        elif kind in ("Mesh", "Texture2D"):
            data = obj.read_typetree()
            stream = data.get("m_StreamData")
            if stream and source_cab in stream["path"]:
                stream["path"] = stream["path"].replace(source_cab, target_cab)
                obj.save_typetree(data)
        elif kind == "MonoBehaviour":
            try:
                data = obj.read_typetree()
            except (ValueError, AttributeError):
                continue
            if "pivotPosition" in data and "Icon" in data:
                preview_pivot = (obj, data)

    assert lod_rotation is not None and preview_pivot is not None
    pivot, pivot_data = preview_pivot
    centre = mesh.read_typetree()["m_LocalAABB"]["m_Center"]
    pivot_data["pivotPosition"] = dict(zip("xyz", lod_rotation.apply([centre[axis] for axis in "xyz"]).tolist()))
    pivot.save_typetree(pivot_data)

    bundle.files = {name.replace(source_cab, target_cab): data for name, data in bundle.files.items()}
    kit_bytes = bundle.save(packer="lz4")

    catalog = json.loads((GAME / "Windows.json").read_text(encoding="utf-8-sig"))
    packaged = UnityPy.load(kit_bytes)
    actual = [obj.read_typetree()["m_Mesh"] for obj in packaged.objects if obj.type.name == "MeshFilter"]
    assert actual.count(pointers[0]) == 2
    serialized_check = next(obj for obj in packaged.objects if obj.type.name == "AssetBundle").assets_file
    validate_transform_hierarchy(serialized_check)
    foregrip = serialized_check.objects[transform_guide.path_id].read_typetree()["m_LocalPosition"]
    assert max(abs(foregrip[axis] - value) for axis, value in zip("xyz", foregrip_position)) < 1e-6
    bone = serialized_check.objects[chamber_pointers[0]["m_PathID"]]
    node = serialized_check.objects[chamber_pointers[1]["m_PathID"]].read_typetree()
    parent = serialized_check.objects[node["m_Father"]["m_PathID"]].read_typetree()
    assert bone.peek_name() == LOWER_CHAMBER and chamber_pointers[1] in parent["m_Children"]
    for index, part in enumerate(("upper", "lower")):
        marker = serialized_check.objects[muzzle_pointers[2 * index]["m_PathID"]]
        marker_tf = serialized_check.objects[muzzle_pointers[2 * index + 1]["m_PathID"]].read_typetree()
        assert marker.peek_name() == f"hvk_{part}_port"
        assert marker_tf["m_Father"]["m_PathID"] == lod0.path_id
        assert max(abs(a - b) for a, b in zip(marker_tf["m_LocalPosition"].values(), fit[part])) < 1e-6
    OUTPUT.mkdir(parents=True, exist_ok=True)
    (OUTPUT / KIT).write_bytes(kit_bytes)
    (OUTPUT / GEOMETRY).write_bytes(geometry_path.read_bytes())
    write_manifest([
        {"key": GEOMETRY, "dependencyKeys": []},
        {"key": KIT, "dependencyKeys": [*catalog[DONOR]["Dependencies"], GEOMETRY]},
    ])
    print("Verified prefab hierarchy, mounted LOD axes, geometry, materials, lower chamber, and both muzzle anchors.")


if __name__ == "__main__":
    main()
