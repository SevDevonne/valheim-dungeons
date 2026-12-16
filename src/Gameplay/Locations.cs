using System;
using ValeriusYADM.EWP;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using System.Collections.Generic;
using Jotunn.Managers;
using UnityEngine;
using ValeriusLocationGenerator;
using ValeriusYADM.Blueprints;

namespace ValeriusYADM.DungeonSystem
{
    internal static class Locations
    {
        internal sealed class Definition
        {
            internal string Id, Name, MarkerKey, MarkerPrefab;
            internal string DifficultyKey, EntranceRole, PlayerEvent, ServiceEvent, ResetEvent;
            internal int MinimumDifficulty, MaximumDifficulty;
            internal float Radius, Height, MarkerOffsetY;
            internal bool BoundsReady;
            internal float ExteriorRadius;
            internal XElement Location;
            internal Dictionary<string, string> Blueprints;
        }

        internal static IReadOnlyList<Definition> All { get; private set; } = new Definition[0];
        internal static void Load()
        {
            var list = new List<Definition>();
            XElement root;
            using (var stream = typeof(Plugin).Assembly.GetManifestResourceStream("YADM/Dungeons.xml"))
            {
                if (stream == null) throw new InvalidDataException("Missing embedded Dungeons.xml.");
                root = XDocument.Load(stream).Root;
            }
            if (root == null || root.Name != "Dungeons") throw new FormatException("Expected Dungeons root.");
            foreach (var entry in root.Elements("Dungeon").Where(e => (bool?)e.Attribute("enabled") ?? true))
            {
                string id = (string)entry.Attribute("id");
                if (string.IsNullOrWhiteSpace(id) || list.Any(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase)))
                    throw new FormatException("Invalid or duplicate dungeon ID: " + id);
                var merged = new XElement(entry);
                foreach (string section in new[] { "Generation", "Terrain" })
                {
                    var combined = new XElement(section);
                    foreach (var source in new[] { root.Element("Shared")?.Element(section), entry.Element(section) })
                        if (source != null)
                            foreach (var attribute in source.Attributes()) combined.SetAttributeValue(attribute.Name, attribute.Value);
                    merged.Element(section)?.Remove();
                    merged.Add(combined);
                }
                string eventPrefix = "yadm-" + id.ToLowerInvariant() + "-";
                var def = new Definition
                {
                    Id = id, Name = System.Text.RegularExpressions.Regex.Replace(id, "([a-z0-9])([A-Z])", "$1 $2"), Location = merged,
                    MarkerKey = "yadm" + id + "Managed", MarkerPrefab = State.MarkerPrefab, MarkerOffsetY = State.MarkerOffsetY,
                    DifficultyKey = "yadm" + id + "Difficulty", EntranceRole = id + "Exterior",
                    PlayerEvent = eventPrefix + "player", ServiceEvent = eventPrefix + "service", ResetEvent = eventPrefix + "reset",
                    MinimumDifficulty = State.MinimumDifficulty, MaximumDifficulty = State.MaximumDifficulty
                };
                def.Blueprints = Loader.Discover(def.Id);
                list.Add(def);
            }
            All = list.AsReadOnly();
        }
        private static readonly HashSet<string> Registered = new HashSet<string>(StringComparer.Ordinal);

        internal static void Register()
        {
            foreach (var definition in Locations.All)
            {
                XElement entry = definition.Location;
                string name = "YADM_" + definition.Id;
                try
                {
                    if (!((bool?)entry.Attribute("enabled") ?? true)) continue;
                    if (string.IsNullOrWhiteSpace(name)) throw new FormatException("Location name is required.");
                    if (Registered.Contains(name)) continue;
                    string source = definition.Blueprints["Exterior"];
                    if (!Integration.IsInstalled) throw new InvalidOperationException("EWP integration unavailable.");
                    GameObject entrance = PrefabManager.Instance.GetPrefab("DungeonEntrance");
                    ZNetView view = entrance != null ? entrance.GetComponent<ZNetView>() : null;
                    if (view == null || entrance.GetComponentInChildren<Teleport>(true) == null)
                        throw new InvalidDataException("Networked DungeonEntrance required.");
                    view.m_persistent = true;
                    foreach (string role in new[] { "Exterior", "Interior" })
                        if (Loader.Read(definition.Blueprints[role]).Count(piece => piece.Prefab != null && piece.Prefab.name == "DungeonEntrance") != 1)
                            throw new InvalidDataException("Expected one DungeonEntrance in " + definition.Blueprints[role]);
                    var g = entry.Element("Generation");
                    var t = entry.Element("Terrain");
                    Loader.PrepareBounds(definition);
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
                        ExteriorRadius = definition.ExteriorRadius,
                        PlatformRadius = (float)t.Attribute("platformRadius"),
                        ProtectionRadius = (float)t.Attribute("protectionRadius"),
                        VegetationRadius = (float)t.Attribute("vegetationRadius"),
                        ClutterRadius = (float?)t.Attribute("clutterRadius") ?? 0f,
                        SmoothTerrain = (bool)t.Attribute("smoothTerrain"),
                        TerrainHeight = (bool?)t.Attribute("terrainHeight") ?? false,
                        TerrainPaint = (bool?)t.Attribute("terrainPaint") ?? false,
                        ProtectPieces = (bool?)t.Attribute("protectPieces") ?? false,
                        VerticalOffset = (float?)g.Attribute("verticalOffset") ?? 0f
                    };
                    string[] blueprint = Loader.Prepare(source, Loader.ReadLines(source));
                    if (!Generator.Register(name, blueprint, config)) continue;
                    Registered.Add(name);
                    Plugin.Log.LogInfo($"Registered {name}.");
                }
                catch (Exception ex) { Plugin.Log.LogError($"Skipping location {name}: {ex.Message}"); }
            }
        }
    }
}
