using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using System.Collections.Generic;
using Jotunn.Managers;
using UnityEngine;
using ValeriusLocationGenerator;

namespace ValeriusYADM
{
    internal static class Locations
    {
        internal static readonly string AssetsRoot = Path.Combine(Path.GetDirectoryName(typeof(Plugin).Assembly.Location), "assets");

        private static readonly HashSet<string> Registered = new HashSet<string>(StringComparer.Ordinal);

        internal static XElement ReadManifest() => XDocument.Load(Path.Combine(AssetsRoot, "Locations", "Locations.xml")).Root;

        internal static string BlueprintPath(XElement entry)
        {
            string file = (string)entry.Attribute("blueprint");
            if (string.IsNullOrWhiteSpace(file) || Path.IsPathRooted(file) || !file.EndsWith(".blueprint", StringComparison.OrdinalIgnoreCase))
                throw new FormatException("Expected a relative blueprint path in assets.");
            string path = Path.GetFullPath(Path.Combine(AssetsRoot, file));
            if (!path.StartsWith(AssetsRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new FormatException("Blueprint path must remain inside assets.");
            return path;
        }

        internal static void Register()
        {
            XElement root;
            try { root = ReadManifest(); }
            catch (Exception ex) { Plugin.Log.LogError("Cannot load Locations.xml: " + ex.Message); return; }

            foreach (XElement entry in root.Elements("Location"))
            {
                string name = (string)entry.Attribute("name");
                try
                {
                    if (!((bool?)entry.Attribute("enabled") ?? true)) continue;
                    if (string.IsNullOrWhiteSpace(name)) throw new FormatException("Location name is required.");
                    if (Registered.Contains(name)) continue;
                    string source = BlueprintPath(entry);
                    string blueprint = Baking.Resolve(source);
                    if (name == "YADM_Arena")
                    {
                        if (!EwpBlueprints.IsInstalled)
                            throw new InvalidOperationException("Arena requires private EWP blueprint integration.");
                        var entrances = Blueprints.Parse(blueprint).Where(piece => piece.Prefab == "DungeonEntrance").ToArray();
                        GameObject entrance = PrefabManager.Instance.GetPrefab("DungeonEntrance");
                        ZNetView view = entrance != null ? entrance.GetComponent<ZNetView>() : null;
                        if (entrances.Length != 1 || view == null || entrance.GetComponentInChildren<Teleport>(true) == null)
                            throw new InvalidDataException("Arena requires one networked DungeonEntrance with a Teleport component.");
                        // The EWP-created interior entrance also needs to persist across unloading.
                        view.m_persistent = true;
                        string interior = Baking.Resolve(Path.Combine(AssetsRoot, "Arena", "ArenaDungeon.blueprint"));
                        if (Blueprints.Parse(interior).Count(piece => piece.Prefab == "DungeonEntrance") != 1)
                            throw new InvalidDataException("ArenaDungeon must contain one independent DungeonEntrance.");
                    }
                    var g = entry.Element("Generation");
                    var t = entry.Element("Terrain");
                    var config = new LocationOptions
                    {
                        Biome = (Heightmap.Biome)Enum.Parse(typeof(Heightmap.Biome), (string)g.Attribute("biome"), true),
                        Quantity = (int)g.Attribute("quantity"),
                        Priotized = true,
                        MinDistance = (float)g.Attribute("minDistance"),
                        MaxDistance = (float)g.Attribute("maxDistance"),
                        MinDistanceFromSimilar = (float)g.Attribute("minSpacing"),
                        Group = "YADM_Dungeons",
                        MaxTerrainDelta = (float)g.Attribute("maxTerrainDelta"),
                        MinAltitude = (float)g.Attribute("minAltitude"),
                        RandomRotation = (bool)g.Attribute("randomRotation"),
                        IconPlaced = (bool)g.Attribute("iconPlaced"),
                        IconAlways = false,
                        ExteriorRadius = (float)t.Attribute("exteriorRadius"),
                        PlatformRadius = (float)t.Attribute("platformRadius"),
                        ProtectionRadius = (float)t.Attribute("protectionRadius"),
                        VegetationRadius = (float)t.Attribute("vegetationRadius"),
                        ClutterRadius = (float?)t.Attribute("clutterRadius") ?? 0f,
                        SmoothTerrain = (bool)t.Attribute("smoothTerrain"),
                        TerrainHeight = (bool?)t.Attribute("terrainHeight") ?? false,
                        TerrainPaint = (bool?)t.Attribute("terrainPaint") ?? false,
                        ProtectPieces = (bool?)t.Attribute("protectPieces") ?? false,
                        BlueprintPath = source,
                        VerticalOffset = (float?)entry.Attribute("verticalOffset") ?? 0f
                    };
                    // Preserve the source capture and Baker cache. Location Generator accepts a file,
                    // so supply a tagged copy only when the dungeon entrance needs its role injected.
                    string basename = Path.GetFileNameWithoutExtension(source);
                    string tagged = null;
                    try
                    {
                        if (basename == "Arena" || basename == "ArenaDungeon")
                        {
                            tagged = Path.GetTempFileName();
                            File.WriteAllLines(tagged, Arena.ComponentTags.ApplyEntranceRole(File.ReadAllLines(blueprint), basename));
                        }
                        if (!Generator.Register(name, tagged ?? blueprint, config)) continue;
                        Registered.Add(name);
                        Plugin.Log.LogInfo($"Registered {name}.");
                    }
                    finally
                    {
                        if (tagged != null) File.Delete(tagged);
                    }
                }
                catch (Exception ex) { Plugin.Log.LogError($"Skipping location {name}: {ex.Message}"); }
            }
        }
    }
}
