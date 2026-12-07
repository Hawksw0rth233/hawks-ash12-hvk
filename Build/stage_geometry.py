"""Prepare the two local HVK models in the stock ASh-12 handguard attachment frame."""

import json
from pathlib import Path

import numpy as np
from PIL import Image
import trimesh


ROOT = Path(__file__).resolve().parents[1]
SOURCE = Path("D:/ChatGPT/My PC/Delta Force - ASh-12 HVK")
INPUT = ROOT / "work/Unity/Assets/Input"

# These positions were measured on the native upper receiver and fireport,
# relative to mod_handguard in the mounted mesh's coordinate system.
RECEIVER_RAIL_FRONT_Y = -0.07932
RECEIVER_RAIL_TOP_Z = -0.07170986
STOCK_UPPER_BORE_Z = -0.03170
MUZZLE_FACE_Y = -0.16124571115493774
BARREL_HEIGHT_TRIM = 0.001
MOUNT_REAR_SHIFT = 0.001
# Source GLB section at the front of the lower barrel's semicircular seat.
LOWER_SEAT_FRONT_Z = 0.285785


def read_mesh(name):
    scene = trimesh.load_scene(SOURCE / f"ash12-hvk-{name}.glb", process=False)
    node, = scene.graph.nodes_geometry
    transform, key = scene.graph[node]
    mesh = scene.geometry[key].copy()
    mesh.apply_transform(transform)
    return mesh


def to_mounted_axes(coordinates):
    return coordinates[..., [0, 2, 1]] * [1, -1, -1]


def stage_mesh(name, mesh, translation):
    vertices = to_mounted_axes(mesh.vertices) + translation
    normals = to_mounted_axes(mesh.vertex_normals)
    uv = np.asarray(mesh.visual.uv, dtype=float)
    assert np.isfinite(vertices).all() and np.isfinite(normals).all() and np.isfinite(uv).all()
    geometry = {
        "vertices": vertices.ravel().tolist(),
        "normals": normals.ravel().tolist(),
        "uv": uv.ravel().tolist(),
        "triangles": mesh.faces[:, [0, 2, 1]].ravel().tolist(),
    }
    (INPUT / f"{name}.json").write_text(json.dumps(geometry), encoding="utf-8")
    material = mesh.visual.material
    material.baseColorTexture.convert("RGB").save(INPUT / f"{name}_diffuse.png")
    pbr = np.asarray(material.metallicRoughnessTexture.convert("RGB"))
    metallic = pbr[:, :, 2]
    smoothness = 255 - pbr[:, :, 1]
    packed = np.stack((metallic, metallic, metallic, smoothness), axis=-1)
    Image.fromarray(packed).save(INPUT / f"{name}_metallic.png")


def lower_seat_height(guard):
    vertices = guard.vertices
    front = vertices[np.abs(vertices[:, 2] - LOWER_SEAT_FRONT_Z) < 0.00002]
    arc = front[(np.abs(front[:, 0]) < 0.01035) & (front[:, 1] < 0.0042)]
    points = np.unique(np.round(arc[:, :2], 7), axis=0)
    x, y = points.T
    # The seat is symmetric across x=0. Fit its centre and radius from the lip vertices.
    height_twice, intercept = np.linalg.lstsq(
        np.column_stack((y, np.ones_like(y))), x * x + y * y, rcond=None
    )[0]
    height = height_twice / 2
    radius = np.sqrt(intercept + height * height)
    assert len(points) >= 16 and 0.0102 < radius < 0.0106
    assert np.max(np.abs(np.hypot(x, y - height) - radius)) < 0.00006
    return height


def muzzle_centre(rim):
    centre = (rim.min(axis=0) + rim.max(axis=0)) / 2
    centre[2] = rim[:, 2].max()
    return centre


def main():
    INPUT.mkdir(parents=True, exist_ok=True)
    parts = {name: read_mesh(name) for name in ("handguard", "barrel")}
    guard = parts["handguard"]
    guard_vertices = guard.vertices
    bridge = guard_vertices[guard_vertices[:, 1] > guard.bounds[1, 1] - 0.010]
    bridge_rear = bridge[:, 2].min()
    barrel = parts["barrel"]
    muzzle_front = barrel.bounds[1, 2]
    rims = barrel.vertices[barrel.vertices[:, 2] > muzzle_front - 0.0005]
    y_split = (rims[:, 1].min() + rims[:, 1].max()) / 2
    upper = rims[rims[:, 1] > y_split]
    lower = rims[rims[:, 1] < y_split]
    rim_centres = np.asarray([muzzle_centre(upper), muzzle_centre(lower)])
    guard_height = RECEIVER_RAIL_TOP_Z + guard.bounds[1, 1]
    guard_offset = [0, RECEIVER_RAIL_FRONT_Y + bridge_rear + MOUNT_REAR_SHIFT, guard_height]
    # Keep the bore reference fixed to the receiver when the guard rail is re-aligned.
    stock_aligned_offset = STOCK_UPPER_BORE_Z + rim_centres[0, 1]
    seat_lift = lower_seat_height(guard) - rim_centres[1, 1]
    barrel_height = stock_aligned_offset - seat_lift - BARREL_HEIGHT_TRIM
    barrel_offset = [0, MUZZLE_FACE_Y + muzzle_front + MOUNT_REAR_SHIFT, barrel_height]
    stage_mesh("handguard", guard, guard_offset)
    stage_mesh("barrel", barrel, barrel_offset)

    upper_muzzle, lower_muzzle = to_mounted_axes(rim_centres) + barrel_offset
    assert 0.020 < lower_muzzle[2] - upper_muzzle[2] < 0.024
    print("Upper bore", upper_muzzle.tolist())
    print("Lower bore", lower_muzzle.tolist())
    print("Bridge rear after the mounting correction", RECEIVER_RAIL_FRONT_Y + MOUNT_REAR_SHIFT)
    print("Rail tooth tops align at", RECEIVER_RAIL_TOP_Z)
    print("Barrel height trim, mm", BARREL_HEIGHT_TRIM * 1000)
    fit = {
        "upper": upper_muzzle.tolist(),
        "lower": lower_muzzle.tolist(),
        "railTopZ": RECEIVER_RAIL_TOP_Z,
        "lowerRailZ": float(guard_height - guard.bounds[0, 1]),
        "mountRearShift": MOUNT_REAR_SHIFT,
        "stockUpperBoreZ": STOCK_UPPER_BORE_Z,
    }
    (ROOT / "work/fit.json").write_text(json.dumps(fit, indent=2), encoding="utf-8")


if __name__ == "__main__":
    main()
