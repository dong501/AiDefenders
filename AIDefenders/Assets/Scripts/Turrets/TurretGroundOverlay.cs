using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

internal sealed class TurretGroundOverlay
{
    const int MaxCellsPerAxis = 160;
    const float GroundLift = .12f;
    static readonly int PlacementMap = Shader.PropertyToID("_PlacementMap");
    static readonly int CityRoadMap = Shader.PropertyToID("_CityRoadMap");
    static readonly int CityRoadWorldToUv = Shader.PropertyToID("_CityRoadWorldToUv");

    readonly List<Mesh> meshes = new List<Mesh>();
    readonly List<Texture2D> maps = new List<Texture2D>();
    GameObject root;
    Material material;
    Coroutine build;

    public void SetVisible(TurretPlatformPlacer placer, bool visible)
    {
        if (root != null)
        {
            if (root.activeSelf != visible) root.SetActive(visible);
            return;
        }
        if (!visible) return;

        var shader = Resources.Load<Shader>("BuildGroundOverlay");
        if (shader == null) return;
        material = new Material(shader);
        root = new GameObject("BuildGroundOverlay");
        SceneManager.MoveGameObjectToScene(root, placer.gameObject.scene);
        build = placer.StartCoroutine(Build(placer));
    }

    public void Dispose(TurretPlatformPlacer placer)
    {
        if (build != null) placer.StopCoroutine(build);
        build = null;
        if (root != null) Object.Destroy(root);
        if (material != null) Object.Destroy(material);
        foreach (var mesh in meshes)
            Object.Destroy(mesh);
        foreach (var map in maps)
            Object.Destroy(map);
        root = null;
        material = null;
        meshes.Clear();
        maps.Clear();
    }

    IEnumerator Build(TurretPlatformPlacer placer)
    {
        // Let the menu transition finish its frame before sampling the ground.
        yield return null;
        var scene = placer.gameObject.scene;
        var rules = TurretPlacementRules.FindForScene(scene);
        int mask = placer.GetGroundMask();
        float visibleFloor = FindRoadHeight(scene);
        var limit = Object.FindFirstObjectByType<CCTVMoveLimit>()?.Volume;
        if (placer.CityRoads != null)
        {
            var roadMap = placer.CityRoads.CreateOverlay(out var worldToUv);
            if (roadMap != null)
            {
                maps.Add(roadMap);
                material.EnableKeyword("CITY_ROAD_OVERLAY");
                material.SetTexture(CityRoadMap, roadMap);
                material.SetVector(CityRoadWorldToUv, worldToUv);
            }
        }
        foreach (Terrain terrain in Terrain.activeTerrains)
        {
            if (terrain.gameObject.scene != scene || terrain.terrainData == null) continue;
            Vector3 origin = terrain.transform.position;
            Vector3 max = origin + terrain.terrainData.size;
            float xMin = origin.x, zMin = origin.z, xMax = max.x, zMax = max.z;
            if (limit != null && limit.gameObject.scene == scene)
            {
                Bounds bounds = limit.bounds;
                xMin = Mathf.Max(xMin, bounds.min.x);
                zMin = Mathf.Max(zMin, bounds.min.z);
                xMax = Mathf.Min(xMax, bounds.max.x);
                zMax = Mathf.Min(zMax, bounds.max.z);
            }
            if (xMax <= xMin || zMax <= zMin) continue;

            int columns = Mathf.Clamp(Mathf.CeilToInt((xMax - xMin) / 3f), 1, MaxCellsPerAxis);
            int rows = Mathf.Clamp(Mathf.CeilToInt((zMax - zMin) / 3f), 1, MaxCellsPerAxis);
            float dx = (xMax - xMin) / columns;
            float dz = (zMax - zMin) / rows;
            var pixels = new Color32[columns * rows];
            bool hasGround = false;
            for (int z = 0; z < rows; z++)
            {
                for (int x = 0; x < columns; x++)
                {
                    if (!TryGround(terrain, xMin + (x + .5f) * dx, zMin + (z + .5f) * dz, mask, out var hit))
                        continue;
                    bool allowed = placer.AllowsPlatformTerrain(hit, rules);
                    pixels[z * columns + x] = new Color32(allowed ? (byte)255 : (byte)0, 0, 0, 255);
                    hasGround = true;
                }
                if (z % 8 == 7) yield return null;
            }
            if (!hasGround) continue;
            var map = new Texture2D(columns, rows, TextureFormat.RGBA32, false, true)
            {
                name = "Build ground placement",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            map.SetPixels32(pixels);
            map.Apply(false, true);
            maps.Add(map);

            var mesh = new Mesh { name = "Build ground" };
            meshes.Add(mesh);
            yield return BuildSurface(mesh, terrain, new Rect(xMin, zMin, xMax - xMin, zMax - zMin), visibleFloor);
            var layer = new GameObject(terrain.name + " Build Ground");
            int overlayLayer = LayerMask.NameToLayer("BuildOverlay");
            if (overlayLayer >= 0) layer.layer = overlayLayer;
            layer.transform.SetParent(root.transform, false);
            layer.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = layer.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            var properties = new MaterialPropertyBlock();
            properties.SetTexture(PlacementMap, map);
            renderer.SetPropertyBlock(properties);
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }
    }

    static IEnumerator BuildSurface(Mesh mesh, Terrain terrain, Rect area, float visibleFloor)
    {
        // Align to the terrain's own height samples so small ridges don't cut through the overlay.
        Vector3 origin = terrain.transform.position;
        Vector3 sample = terrain.terrainData.heightmapScale;
        int xStart = Mathf.FloorToInt((area.xMin - origin.x) / sample.x) + 1;
        int zStart = Mathf.FloorToInt((area.yMin - origin.z) / sample.z) + 1;
        int xEnd = Mathf.CeilToInt((area.xMax - origin.x) / sample.x);
        int zEnd = Mathf.CeilToInt((area.yMax - origin.z) / sample.z);
        int columns = Mathf.Max(1, xEnd - xStart + 1);
        int rows = Mathf.Max(1, zEnd - zStart + 1);
        if (visibleFloor > origin.y && IsBelowFloor(terrain.terrainData, visibleFloor - origin.y))
            columns = rows = 1;
        int stride = columns + 1;
        var points = new Vector3[stride * (rows + 1)];
        var uv = new Vector2[points.Length];
        var indices = new int[columns * rows * 6];
        int index = 0;
        for (int z = 0; z <= rows; z++)
        {
            float worldZ = z == 0 ? area.yMin : z == rows ? area.yMax : origin.z + (zStart + z - 1) * sample.z;
            for (int x = 0; x <= columns; x++)
            {
                float worldX = x == 0 ? area.xMin : x == columns ? area.xMax : origin.x + (xStart + x - 1) * sample.x;
                int i = z * stride + x;
                var point = new Vector3(worldX, 0f, worldZ);
                point.y = Mathf.Max(terrain.SampleHeight(point) + origin.y, visibleFloor) + GroundLift;
                points[i] = point;
                uv[i] = new Vector2((worldX - area.xMin) / area.width, (worldZ - area.yMin) / area.height);
                if (x == columns || z == rows) continue;
                indices[index++] = i;
                indices[index++] = i + stride;
                indices[index++] = i + 1;
                indices[index++] = i + 1;
                indices[index++] = i + stride;
                indices[index++] = i + stride + 1;
            }
            if (z % 16 == 15) yield return null;
        }
        mesh.indexFormat = points.Length > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        mesh.vertices = points;
        mesh.uv = uv;
        mesh.triangles = indices;
        mesh.UploadMeshData(true);
    }

    static bool IsBelowFloor(TerrainData data, float localFloorHeight)
    {
        int resolution = data.heightmapResolution;
        float maxHeight = localFloorHeight / data.size.y;
        foreach (float height in data.GetHeights(0, 0, resolution, resolution))
        {
            if (height > maxHeight) return false;
        }
        return true;
    }

    static float FindRoadHeight(Scene scene)
    {
        // The city road mesh sits slightly above the terrain collider used for placement.
        float height = float.NegativeInfinity;
        foreach (var root in scene.GetRootGameObjects())
        foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>())
        {
            if (renderer.name == "City_Street_Grid" || renderer.name == "City_Continuous_Outer_Streets")
                height = Mathf.Max(height, renderer.bounds.max.y);
        }
        return height;
    }

    static bool TryGround(Terrain terrain, float x, float z, int mask, out RaycastHit hit)
    {
        var point = new Vector3(x, 0f, z);
        point.y = terrain.SampleHeight(point) + terrain.transform.position.y + 2f;
        return Physics.Raycast(point, Vector3.down, out hit, 4f, mask, QueryTriggerInteraction.Ignore);
    }
}
