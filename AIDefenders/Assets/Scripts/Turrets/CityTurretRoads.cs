using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

internal sealed class CityTurretRoads
{
    // Half the asphalt width of the city's main roads.
    const float RoadHalfWidth = 9f;
    const float RoadHeightClearance = 1.5f;
    const float OverlayCellSize = .5f;
    const int MaxOverlayCells = 600;

    readonly List<RoadSection> sections = new List<RoadSection>();

    public CityTurretRoads(Scene scene)
    {
        if (!scene.name.StartsWith("City_", StringComparison.Ordinal))
            return;

        foreach (var root in scene.GetRootGameObjects())
        foreach (var spawner in root.GetComponentsInChildren<EnemySpawner>())
        {
            if (spawner.paths == null) continue;
            foreach (var path in spawner.paths)
            {
                if (path == null) continue;
                Vector3[] points = path.GetWorldPoints();
                if (points.Length == 0) continue;

                Vector3 spawn = spawner.transform.position;
                Vector3 approach = points[0] - spawn;
                approach.y = 0f;
                float halfWidth = Mathf.Max(RoadHalfWidth, path.waypointRadius, spawner.destinationRadius);
                AddSection(spawn - approach.normalized * spawner.spawnRange, points[0], halfWidth);
                for (int i = 1; i < points.Length; i++)
                    AddSection(points[i - 1], points[i], halfWidth);
                if (spawner.destination != null)
                    AddSection(points[points.Length - 1], spawner.destination.position, halfWidth);
            }
        }
    }

    public bool Contains(Vector3 ground)
    {
        var center = new Vector2(ground.x, ground.z);
        foreach (var section in sections)
        {
            if (ground.y <= section.MaxGroundHeight && section.Contains(center))
                return true;
        }
        return false;
    }

    internal Texture2D CreateOverlay(out Vector4 worldToUv)
    {
        worldToUv = Vector4.zero;
        if (sections.Count == 0) return null;

        Vector2 min = sections[0].Bounds.min;
        Vector2 max = sections[0].Bounds.max;
        foreach (var section in sections)
        {
            min = Vector2.Min(min, section.Bounds.min);
            max = Vector2.Max(max, section.Bounds.max);
        }
        // Leave a clear border so clamp sampling stays clear outside the road area.
        min -= Vector2.one * 2f;
        max += Vector2.one * 2f;
        Vector2 size = max - min;
        int width = Mathf.Clamp(Mathf.CeilToInt(size.x / OverlayCellSize), 1, MaxOverlayCells);
        int height = Mathf.Clamp(Mathf.CeilToInt(size.y / OverlayCellSize), 1, MaxOverlayCells);
        var pixels = new Color32[width * height];
        var blocked = new Color32(255, 0, 0, 255);
        float dx = size.x / width;
        float dz = size.y / height;

        foreach (var section in sections)
        {
            Rect bounds = section.Bounds;
            int firstX = Mathf.FloorToInt((bounds.xMin - min.x) / dx);
            int lastX = Mathf.Min(width - 1, Mathf.CeilToInt((bounds.xMax - min.x) / dx));
            int firstZ = Mathf.FloorToInt((bounds.yMin - min.y) / dz);
            int lastZ = Mathf.Min(height - 1, Mathf.CeilToInt((bounds.yMax - min.y) / dz));
            for (int z = firstZ; z <= lastZ; z++)
            for (int x = firstX; x <= lastX; x++)
            {
                var point = new Vector2(min.x + (x + .5f) * dx, min.y + (z + .5f) * dz);
                if (section.Contains(point)) pixels[z * width + x] = blocked;
            }
        }

        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, true)
        {
            name = "City road placement",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        worldToUv = new Vector4(1f / size.x, 1f / size.y, -min.x / size.x, -min.y / size.y);
        return texture;
    }

    void AddSection(Vector3 start, Vector3 end, float halfWidth)
    {
        var from = new Vector2(start.x, start.z);
        var to = new Vector2(end.x, end.z);
        Vector2 direction = to - from;
        float length = direction.magnitude;
        if (length < .01f) return;

        sections.Add(new RoadSection((from + to) * .5f, direction / length, length * .5f, halfWidth,
            Mathf.Max(start.y, end.y) + RoadHeightClearance));
    }

    readonly struct RoadSection
    {
        public readonly Vector2 Center;
        public readonly Vector2 Forward;
        public readonly float HalfLength;
        public readonly float HalfWidth;
        public readonly float MaxGroundHeight;
        public readonly Rect Bounds;

        public RoadSection(Vector2 center, Vector2 forward, float halfLength, float halfWidth, float maxGroundHeight)
        {
            Center = center;
            Forward = forward;
            HalfLength = halfLength;
            HalfWidth = halfWidth;
            MaxGroundHeight = maxGroundHeight;
            var axis = new Vector2(Mathf.Abs(forward.x), Mathf.Abs(forward.y));
            Vector2 extents = axis * halfLength + new Vector2(axis.y, axis.x) * halfWidth;
            Bounds = Rect.MinMaxRect(center.x - extents.x, center.y - extents.y, center.x + extents.x, center.y + extents.y);
        }

        public bool Contains(Vector2 point)
        {
            Vector2 offset = point - Center;
            return Mathf.Abs(Vector2.Dot(offset, Forward)) <= HalfLength
                && Mathf.Abs(Forward.x * offset.y - Forward.y * offset.x) <= HalfWidth;
        }
    }
}
