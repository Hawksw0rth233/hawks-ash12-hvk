using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

internal static class HvkGeometryBuild
{
    [Serializable]
    private sealed class Geometry
    {
        public float[] vertices, normals, uv;
        public int[] triangles;
    }

    [Serializable]
    private sealed class Fit
    {
        public float[] lower;
        public float railTopZ;
    }

    private const string Input = "Assets/Input/";
    private const string Output = "Assets/Hvk/";

    public static void Run()
    {
        Directory.CreateDirectory(Output);
        AssetDatabase.Refresh();
        var names = new[] { "handguard", "barrel" };
        var mesh = BuildMesh("hawks_ash12_hvk_geometry", names);

        var meshPath = Output + "geometry.asset";
        AssetDatabase.DeleteAsset(meshPath);
        AssetDatabase.CreateAsset(mesh, meshPath);
        var paths = new[] { meshPath, BuildMaterial("handguard"), BuildMaterial("barrel") };
        AssetDatabase.SaveAssets();
        var outDir = Path.GetFullPath("../bundle-payload");
        Directory.CreateDirectory(outDir);
        var bundle = new AssetBundleBuild { assetBundleName = "hawks_ash12_hvk_geometry.bundle", assetNames = paths };
        var options = BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.ForceRebuildAssetBundle;
        if (!BuildPipeline.BuildAssetBundles(outDir, new[] { bundle },
                options, BuildTarget.StandaloneWindows64))
            throw new InvalidOperationException("Failed to build HVK bundle");
        var loadedBundle = AssetBundle.LoadFromFile(Path.Combine(outDir, bundle.assetBundleName));
        if (loadedBundle == null)
            throw new InvalidOperationException("Unity rejected the HVK geometry bundle");
        try
        {
            var loadedMesh = loadedBundle.LoadAsset<Mesh>(meshPath);
            if (loadedMesh == null || loadedMesh.subMeshCount != 2 || loadedMesh.vertexCount != mesh.vertexCount)
                throw new InvalidOperationException("The built HVK mesh could not be read back");
            foreach (string path in paths.Skip(1))
            {
                var material = loadedBundle.LoadAsset<Material>(path);
                if (material == null || material.mainTexture == null || material.GetTexture("_MetallicGlossMap") == null)
                    throw new InvalidOperationException($"The built HVK material could not be read back: {path}");
            }
        }
        finally
        {
            loadedBundle.Unload(true);
        }
        Debug.Log($"HVK geometry built ({mesh.vertexCount} vertices, {mesh.subMeshCount} submeshes)");
    }

    public static void BuildExtendedMagazine()
    {
        Directory.CreateDirectory(Output);
        AssetDatabase.Refresh();
        const string name = "extended_magazine";
        var mesh = BuildMesh("hawks_ash12_magazine_30", new[] { name });
        string meshPath = Output + name + ".asset";
        AssetDatabase.DeleteAsset(meshPath);
        AssetDatabase.CreateAsset(mesh, meshPath);
        var paths = new[] { meshPath, BuildMaterial(name) };
        AssetDatabase.SaveAssets();
        string outDir = Path.GetFullPath("../magazine-payload");
        Directory.CreateDirectory(outDir);
        var plan = new AssetBundleBuild { assetBundleName = "hawks_ash12_magazine_30_geometry.bundle", assetNames = paths };
        if (BuildPipeline.BuildAssetBundles(outDir, new[] { plan }, BuildAssetBundleOptions.ChunkBasedCompression,
            BuildTarget.StandaloneWindows64) == null)
            throw new InvalidOperationException("Failed to build extended magazine geometry");
        Debug.Log($"HVK 30-round magazine payload built with {mesh.vertexCount} vertices");
    }

    private static Mesh BuildMesh(string name, string[] sections)
    {
        var geometry = sections.Select(section => JsonUtility.FromJson<Geometry>(
            File.ReadAllText(Input + section + ".json"))).ToArray();
        var mesh = new Mesh { name = name };
        mesh.vertices = geometry.SelectMany(item => Vectors(item.vertices)).ToArray();
        mesh.normals = geometry.SelectMany(item => Vectors(item.normals)).ToArray();
        mesh.uv = geometry.SelectMany(item => Enumerable.Range(0, item.uv.Length / 2)
            .Select(i => new Vector2(item.uv[i * 2], item.uv[i * 2 + 1]))).ToArray();
        mesh.subMeshCount = geometry.Length;
        int baseVertex = 0;
        for (int i = 0; i < geometry.Length; i++)
        {
            mesh.SetTriangles(geometry[i].triangles, i, true, baseVertex);
            baseVertex += geometry[i].vertices.Length / 3;
        }
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        return mesh;
    }

    public static void VerifyPackagedKit()
    {
        const string game = "E:/SPT 4.1.6/EscapeFromTarkov_Data/StreamingAssets/Windows";
        string package = Path.GetFullPath("../../Package/SPT_Runtime/user/mods/Hawks-Ash12Hvk/bundles");
        var dependencies = new[]
        {
            Path.Combine(game, "shaders"),
            Path.Combine(game, "cubemaps"),
            Path.Combine(game, "assets/commonassets/physics/physicsmaterials.bundle"),
            Path.Combine(package, "hawks_ash12_hvk_geometry.bundle"),
        };
        foreach (string path in dependencies)
        {
            if (AssetBundle.LoadFromFile(path) == null)
                throw new InvalidOperationException($"Unity rejected dependency {path}");
        }
        var kit = AssetBundle.LoadFromFile(Path.Combine(package, "hawks_ash12_hvk.bundle"));
        if (kit == null)
            throw new InvalidOperationException("Unity rejected the packaged HVK handguard");
        var prefab = kit.LoadAllAssets<GameObject>().Single();
        var meshes = prefab.GetComponentsInChildren<MeshFilter>(true)
            .Where(filter => filter.name.StartsWith("hawks_ash12_hvk_LOD", StringComparison.Ordinal)).ToArray();
        if (prefab.transform.Find("patron_in_weapon_001") == null || meshes.Length != 2 ||
            meshes.Any(filter => filter.sharedMesh == null || filter.sharedMesh.subMeshCount != 2))
            throw new InvalidOperationException("The packaged handguard lost a mesh or the chamber anchor");
        foreach (var filter in meshes)
        {
            var materials = filter.GetComponent<MeshRenderer>().sharedMaterials;
            if (materials.Length != 2 || materials.Any(material => material == null || material.mainTexture == null))
                throw new InvalidOperationException("The packaged handguard has an unresolved material or texture");
            // The game applies +90 degrees X when the attachment root has no ModPlacer.
            Vector3 direction = Quaternion.Euler(90f, 0f, 0f) * (filter.transform.localRotation * Vector3.down);
            if (Vector3.Dot(direction, Vector3.down) < 0.9999f)
                throw new InvalidOperationException("The mounted HVK barrel axis does not match the ASh-12 barrel axis");
        }
        var near = meshes.Single(filter => filter.name.EndsWith("LOD0", StringComparison.Ordinal));
        var vertices = near.sharedMesh.vertices;
        var barrelVertices = near.sharedMesh.GetIndices(1).Distinct().Select(index => vertices[index]).ToArray();
        float barrelFace = barrelVertices.Min(vertex => vertex.y);
        var guardVertices = near.sharedMesh.GetIndices(0).Distinct().Select(index => vertices[index]).ToArray();
        float guardFace = guardVertices.Min(vertex => vertex.y);
        float railTop = guardVertices.Min(vertex => vertex.z);
        var rim = barrelVertices.Where(vertex => Mathf.Abs(vertex.y - barrelFace) < 0.0001f).ToArray();
        float split = (rim.Min(vertex => vertex.z) + rim.Max(vertex => vertex.z)) * 0.5f;
        var lowerRim = rim.Where(vertex => vertex.z > split).ToArray();
        float lowerBore = (lowerRim.Min(vertex => vertex.z) + lowerRim.Max(vertex => vertex.z)) * 0.5f;
        var fit = JsonUtility.FromJson<Fit>(File.ReadAllText("../fit.json"));
        var upper = near.transform.Find("hvk_upper_port");
        var lower = near.transform.Find("hvk_lower_port");
        if (upper == null || lower == null ||
            Mathf.Abs(upper.localPosition.y - barrelFace) > 0.0001f ||
            Mathf.Abs(lower.localPosition.y - barrelFace) > 0.0001f ||
            lower.localPosition.z - upper.localPosition.z < 0.020f ||
            barrelFace - guardFace < 0.002f || barrelFace - guardFace > 0.008f ||
            Mathf.Abs(fit.railTopZ - railTop) > 0.0001f ||
            Mathf.Abs(fit.lower[2] - lowerBore) > 0.0001f ||
            Mathf.Abs(lower.localPosition.z - lowerBore) > 0.0001f)
            throw new InvalidOperationException("The HVK rail height, barrel or muzzle anchors do not match the fitted positions");
        Debug.Log("HVK PREFAB VERIFIED: native mount, both LODs, materials, rail height, and both muzzle anchors");
    }

    public static void VerifyPackagedMagazine()
    {
        const string game = "E:/SPT 4.1.6/EscapeFromTarkov_Data/StreamingAssets/Windows";
        string package = Path.GetFullPath("../../Package/SPT_Runtime/user/mods/Hawks-Ash12Hvk/bundles");
        var dependencies = new[]
        {
            Path.Combine(game, "shaders"),
            Path.Combine(game, "cubemaps"),
            Path.Combine(game, "assets/commonassets/physics/physicsmaterials.bundle"),
            Path.Combine(package, "hawks_ash12_magazine_30_geometry.bundle"),
        };
        foreach (string path in dependencies)
        {
            if (AssetBundle.LoadFromFile(path) == null)
                throw new InvalidOperationException($"Unity rejected dependency {path}");
        }

        var bundle = AssetBundle.LoadFromFile(Path.Combine(package, "hawks_ash12_magazine_30.bundle"));
        if (bundle == null)
            throw new InvalidOperationException("Unity rejected the 30-round magazine bundle");
        var prefab = bundle.LoadAllAssets<GameObject>().Single();
        var meshes = prefab.GetComponentsInChildren<MeshFilter>(true);
        if (meshes.Length != 2 || meshes.Any(filter => filter.sharedMesh == null ||
            filter.sharedMesh.vertexCount == 0 || filter.sharedMesh.subMeshCount != 1))
            throw new InvalidOperationException("The packaged 30-round magazine lost a mesh");
        foreach (var filter in meshes)
        {
            var material = filter.GetComponent<MeshRenderer>().sharedMaterial;
            if (material == null || material.mainTexture == null || material.GetTexture("_MetallicGlossMap") == null)
                throw new InvalidOperationException("Unresolved magazine material");
            var mounted = Quaternion.Euler(90f, 0f, 0f) * filter.transform.localRotation;
            if (Quaternion.Angle(mounted, Quaternion.identity) > 0.01f)
                throw new InvalidOperationException("Incorrect magazine attachment frame");
        }
        foreach (int round in new[] { 1, 2, 3, 4, 20 })
        {
            if (prefab.transform.Find($"patron_{round:000}") == null)
                throw new InvalidOperationException($"The magazine lost cartridge display anchor {round}");
        }
        Debug.Log("ASH-12 30-ROUND MAGAZINE VERIFIED: both LODs, material, mount and cartridge anchors");
    }

    private static string BuildMaterial(string name)
    {
        var material = new Material(Shader.Find("Standard")) { name = "hawks_ash12_hvk_" + name };
        material.mainTexture = Import(name + "_diffuse", true);
        material.SetTexture("_MetallicGlossMap", Import(name + "_metallic", false));
        material.EnableKeyword("_METALLICGLOSSMAP");
        material.SetFloat("_GlossMapScale", 0.68f);
        string path = Output + name + ".mat";
        AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(material, path);
        return path;
    }

    private static Texture2D Import(string name, bool srgb)
    {
        var path = Input + name + ".png";
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.sRGBTexture = srgb;
        importer.textureCompression = TextureImporterCompression.CompressedHQ;
        importer.mipmapEnabled = true;
        importer.alphaIsTransparency = false;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    private static Vector3[] Vectors(float[] data) =>
        Enumerable.Range(0, data.Length / 3).Select(i =>
            new Vector3(data[3 * i], data[3 * i + 1], data[3 * i + 2])).ToArray();
}
