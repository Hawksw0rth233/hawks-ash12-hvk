"""Place the source extended magazine on the native ASh-12 mounting and feed lips."""
from pathlib import Path
import json
import numpy as np
from PIL import Image
import trimesh

ROOT = Path(__file__).resolve().parents[1]
INPUT = ROOT / "work/Unity/Assets/Input"
SOURCE = ROOT / "work/delta-stock-mag-source/Mag_127-55-30R_Ash12Ext_056_UI.glb"


def main():
    scene = trimesh.load_scene(SOURCE, process=False)
    node, = scene.graph.nodes_geometry
    transform, key = scene.graph[node]
    mesh = scene.geometry[key].copy()
    mesh.apply_transform(transform)

    # The magazine mount uses the weapon axes. Match the feed end and seating height of the 20-round body.
    order = [0, 2, 1]
    signs = [-1, -1, 1]
    vertices = mesh.vertices[:, order] * signs
    normals = mesh.vertex_normals[:, order] * signs
    vertices[:, 1] += 0.0393
    vertices[:, 2] += 0.02328 - vertices[:, 2].max()
    data = {
        "vertices": vertices.ravel().tolist(),
        "normals": normals.ravel().tolist(),
        "uv": np.asarray(mesh.visual.uv).ravel().tolist(),
        "triangles": mesh.faces[:, [0, 2, 1]].ravel().tolist(),
    }
    name = "extended_magazine"
    (INPUT / f"{name}.json").write_text(json.dumps(data), encoding="utf-8")
    material = mesh.visual.material
    material.baseColorTexture.convert("RGB").save(INPUT / f"{name}_diffuse.png")
    pbr = np.asarray(material.metallicRoughnessTexture.convert("RGB"))
    metallic = pbr[:, :, 2]
    packed = np.stack((metallic, metallic, metallic, 255 - pbr[:, :, 1]), axis=-1)
    Image.fromarray(packed).save(INPUT / f"{name}_metallic.png")
    print("Mounted 30-round magazine bounds in mm:", np.round(np.array([vertices.min(0), vertices.max(0)]) * 1000, 2))


if __name__ == "__main__":
    main()
