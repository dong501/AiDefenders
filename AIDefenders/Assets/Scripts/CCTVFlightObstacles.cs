using System;
using UnityEngine;
using UnityEngine.SceneManagement;

internal static class CCTVFlightObstacles
{
    // These scene groups contain static scenery. Some of their visible meshes were
    // authored without collision because ground units already follow fixed paths.
    const string CollisionName = "CCTV_Scenery_Collision";

    public static void AddMissing(Scene scene, Collider flightVolume, int solidMask)
    {
        int layer = LayerMask.NameToLayer("Ignore Raycast");
        if (layer < 0) return;

        var flightBounds = flightVolume != null ? flightVolume.bounds : new Bounds();
        flightBounds.Expand(12f);
        Transform batchedObstacles = null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (!IsSceneryGroup(root.name)) continue;
            var existing = root.GetComponentsInChildren<Collider>();
            foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>())
            {
                if (!renderer.enabled || renderer.bounds.size.y < .22f
                    || (flightVolume != null && !flightBounds.Intersects(renderer.bounds))
                    || !IsSolidScenery(root.name, renderer.transform)
                    || renderer.GetComponentInParent<Rigidbody>() != null
                    || HasCoverage(renderer, existing, solidMask))
                    continue;

                var shape = new GameObject(CollisionName) { layer = layer };
                Bounds bounds = renderer.localBounds;
                if (renderer.isPartOfStaticBatch)
                {
                    // A static batch's shared mesh contains multiple world objects.
                    // Use this renderer's world bounds and an unscaled parent.
                    if (batchedObstacles == null)
                    {
                        var group = new GameObject("CCTV Batched Scenery Collision");
                        SceneManager.MoveGameObjectToScene(group, scene);
                        batchedObstacles = group.transform;
                    }
                    shape.transform.SetParent(batchedObstacles, false);
                    bounds = renderer.bounds;
                    shape.transform.position = bounds.center;
                    bounds.center = Vector3.zero;
                }
                else
                {
                    shape.transform.SetParent(renderer.transform, false);
                }
                var box = shape.AddComponent<BoxCollider>();
                box.center = bounds.center;
                box.size = Vector3.Max(bounds.size, Vector3.one * .02f);
                // The drone's explicit sweep includes this layer. Keep contacts
                // with units, projectiles and other moving bodies disabled.
                box.excludeLayers = Physics.AllLayers;
            }
        }
    }

    static bool IsSceneryGroup(string name)
    {
        switch (name)
        {
            case "Grassland_Scenery_Upgrade":
            case "Environment_Asset_Expansion":
            case "Desert_Environment":
            case "Desert_Military_Base_Upgrade":
            case "Camp_Layout_Cleanup":
            case "City_Environment":
            case "City_Diverse_Skyline":
            case "City_Urban_Refinement":
            case "City_FourWay_Streetscape":
            case "City_Emergency_Shelter_Upgrade":
            case "City_Shelter_Living_Upgrade":
            case "Parked_City_Vehicles":
            case "DefenseBaseStreetLights":
            case "AtmosphereBaseLights":
                return true;
            default:
                return false;
        }
    }

    static bool IsSolidScenery(string group, Transform part)
    {
        switch (group)
        {
            case "Grassland_Scenery_Upgrade":
                return IsUnder(part, "Ranch_Workyard");
            case "Desert_Environment":
                return IsUnder(part, "Desert_Defense_Outpost", "Supply_Camp", "Desert_Ruins",
                    "Defense_Jeep", "Camp_Jeep") && !IsUnder(part, "Oasis_", "Outpost_Palm");
            case "City_Environment":
                return IsUnder(part, "City_Blocks", "Distant_Skyline", "Evacuation_Shelter",
                    "Bus_Stop", "Street_Kiosk", "Parked_Car", "Checkpoint_Jeep");
            case "Environment_Asset_Expansion":
                return IsUnder(part, "FarmToolShed", "Windmill", "GrasslandFeedTrough", "GrasslandHayBales",
                    "FarmBeehive", "GrasslandOrchardWagon", "FieldTent", "RuinGate", "BrokenColumn",
                    "FallenColumn", "BrokenRuinWall", "RuinObelisk", "DesertMarketStall",
                    "DesertWaterCistern", "RuinsCollapsedWarehouse", "ParkSlattedBench", "ParkPicnicTable",
                    "SupplyCrate", "DrumPallet");
            default:
                return true;
        }
    }

    static bool IsUnder(Transform part, params string[] prefixes)
    {
        for (var current = part; current != null; current = current.parent)
        foreach (string prefix in prefixes)
        {
            if (current.name.StartsWith(prefix, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    static bool HasCoverage(MeshRenderer renderer, Collider[] colliders, int solidMask)
    {
        Bounds rendered = renderer.bounds;
        foreach (Collider collider in colliders)
        {
            if (!collider.enabled || collider.isTrigger || (solidMask & (1 << collider.gameObject.layer)) == 0)
                continue;
            if (collider.transform == renderer.transform) return true;
            Bounds bounds = collider.bounds;
            bounds.Expand(.12f);
            if (bounds.Contains(rendered.min) && bounds.Contains(rendered.max)) return true;
        }
        return false;
    }
}
