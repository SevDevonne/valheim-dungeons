using System;
using ValeriusYADM.DungeonSystem;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using HarmonyLib;
using Jotunn.Managers;
using UnityEngine;

namespace ValeriusYADM.Blueprints
{
    internal static class Loader
    {
        private static readonly Dictionary<string, string> Resources = typeof(Plugin).Assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith("YADM/Blueprints/", StringComparison.Ordinal))
            .ToDictionary(name => name.Replace('\\', '/'), name => name, StringComparer.Ordinal);

        internal static Dictionary<string, string> Discover(string id)
        {
            if (string.IsNullOrWhiteSpace(id) || !id.All(c => char.IsLetterOrDigit(c) || c == '_'))
                throw new FormatException("Invalid dungeon ID: " + id);

            string resourcePrefix = "YADM/Blueprints/" + id + "/";
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in Resources.Keys.OrderBy(x => x, StringComparer.Ordinal))
            {
                if (!name.StartsWith(resourcePrefix, StringComparison.Ordinal) ||
                    !name.EndsWith(".blueprint", StringComparison.Ordinal)) continue;
                string file = name.Substring(resourcePrefix.Length);
                if (file.Contains("/")) continue;
                string stem = Path.GetFileNameWithoutExtension(file);
                string prefix = id + "_";
                if (!stem.StartsWith(prefix, StringComparison.Ordinal) || stem.Length == prefix.Length)
                    throw new FormatException("Expected " + prefix + "<Role>.blueprint: " + name);
                string role = stem.Substring(prefix.Length);
                if (!role.All(c => char.IsLetterOrDigit(c) || c == '_'))
                    throw new FormatException("Invalid blueprint role: " + role);

                result.Add(role, name);
            }
            if (!result.ContainsKey("Exterior") || !result.ContainsKey("Interior"))
                throw new FormatException("Missing embedded Exterior or Interior blueprint for " + id);
            return result;
        }

        internal static string[] ReadLines(string resource)
        {
            if (!Resources.TryGetValue(resource, out string name))
                throw new InvalidDataException("Unknown embedded blueprint: " + resource);
            using (var stream = typeof(Plugin).Assembly.GetManifestResourceStream(name))
            {
                if (stream == null) throw new InvalidDataException("Missing embedded blueprint: " + name);
                using (var reader = new StreamReader(stream))
                {
                    var lines = new List<string>();
                    string line;
                    while ((line = reader.ReadLine()) != null) lines.Add(line);
                    return lines.ToArray();
                }
            }
        }

        internal static string[] Prepare(string path, string[] lines)
        {
            foreach (var dungeon in Locations.All)
                foreach (var blueprint in dungeon.Blueprints)
                {
                    if (!string.Equals(blueprint.Value, path, StringComparison.OrdinalIgnoreCase)) continue;
                    if (blueprint.Key.Equals("Exterior", StringComparison.OrdinalIgnoreCase))
                        ApplyEntranceRole(lines, dungeon.EntranceRole);
                    else if (blueprint.Key.Equals("Interior", StringComparison.OrdinalIgnoreCase))
                        ApplyEntranceRole(lines, dungeon.Id + "Interior");
                    else
                        ApplyComponentTag(lines, "yadm" + dungeon.Id + "Component", blueprint.Key.ToLowerInvariant());
                    return lines;
                }
            return lines;
        }

        // Cache prefab-local mesh bounds once, then transform their corners per piece.
        internal static void PrepareBounds(Locations.Definition definition)
        {
            if (definition.BoundsReady) return;
            var cache = new Dictionary<GameObject, Bounds>();
            Bounds LocalBounds(GameObject prefab)
            {
                if (cache.TryGetValue(prefab, out var result)) return result;
                result = new Bounds(Vector3.zero, Vector3.zero);
                foreach (var mesh in prefab.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mesh.sharedMesh == null) continue;
                    var transform = prefab.transform.worldToLocalMatrix * mesh.transform.localToWorldMatrix;
                    foreach (var corner in Corners(mesh.sharedMesh.bounds)) result.Encapsulate(transform.MultiplyPoint3x4(corner));
                }
                cache.Add(prefab, result);
                return result;
            }
            void Measure(IEnumerable<Piece> pieces, Vector3 origin, out float radius, out float height)
            {
                radius = height = 0f;
                foreach (var piece in pieces)
                    foreach (var corner in Corners(LocalBounds(piece.Prefab)))
                    {
                        Vector3 point = piece.Position + piece.Rotation * Vector3.Scale(corner, piece.Scale) - origin;
                        radius = Mathf.Max(radius, Mathf.Sqrt(point.x * point.x + point.z * point.z));
                        height = Mathf.Max(height, Mathf.Abs(point.y));
                    }
            }
            var exterior = Read(definition.Blueprints["Exterior"]);
            Measure(exterior, Vector3.zero, out float exteriorRadius, out _);
            var interior = Read(definition.Blueprints["Interior"]);
            var entrance = interior.Single(piece => piece.Prefab.name == "DungeonEntrance");
            Measure(interior, entrance.Position + Vector3.up * definition.MarkerOffsetY, out float radius, out float height);
            // Never shrink the existing encounter safety envelope. Dynamic EWP component
            // placement is not represented by blueprint-local coordinates alone.
            definition.Radius = Mathf.Max(ValeriusYADM.DungeonSystem.State.ScriptRadius, radius + 2f);
            definition.Height = Mathf.Max(ValeriusYADM.DungeonSystem.State.ScriptHeight, height + 2f);
            var terrain = definition.Location.Element("Terrain");
            definition.ExteriorRadius = Mathf.Max(exteriorRadius + 2f, new[] { "platformRadius", "protectionRadius", "vegetationRadius", "clutterRadius" }.Max(key => (float?)terrain.Attribute(key) ?? 0f));
            definition.BoundsReady = true;
            Plugin.Log.LogInfo($"{definition.Id} bounds: exterior {definition.ExteriorRadius:F1}m, interior {definition.Radius:F1}m / {definition.Height:F1}m.");
        }

        private static IEnumerable<Vector3> Corners(Bounds bounds)
        {
            for (int i = 0; i < 8; i++)
                yield return new Vector3((i & 1) == 0 ? bounds.min.x : bounds.max.x,
                    (i & 2) == 0 ? bounds.min.y : bounds.max.y,
                    (i & 4) == 0 ? bounds.min.z : bounds.max.z);
        }

        internal sealed class Piece
        {
            internal GameObject Prefab;
            internal Vector3 Position;
            internal Quaternion Rotation;
            internal Vector3 Scale;
            internal Loader.Data Data;
            internal string EncodedData;
        }

        internal static List<Piece> Read(string path, string entranceRole = null)
        {
            var pieces = new List<Piece>();
            var missing = new HashSet<string>();
            bool inPieces = false;
            int lineNumber = 0;
            foreach (string raw in ApplyEntranceRole(ReadLines(path), entranceRole))
            {
                lineNumber++;
                string line = raw.Trim();
                if (line.StartsWith("#")) { inPieces = line.Equals("#Pieces", StringComparison.OrdinalIgnoreCase); continue; }
                if (!inPieces || line.Length == 0) continue;
                string[] parts = line.Split(';');
                if (parts.Length < 10) throw new FormatException($"Invalid piece record at line {lineNumber}.");
                string name = parts[0].Trim();
                GameObject prefab = PrefabManager.Instance.GetPrefab(name);
                if (prefab == null) { missing.Add(name); continue; }
                float Read(int i) => float.Parse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture);
                var data = Data.Read(parts.Length >= 14 ? parts[13] : null);
                if (data.HasFields && prefab.GetComponent<ZNetView>() == null)
                    throw new FormatException($"{name} has ZDO data but no root ZNetView (line {lineNumber}).");
                pieces.Add(new Piece
                {
                    Prefab = prefab,
                    Position = new Vector3(Read(2), Read(3), Read(4)),
                    Rotation = new Quaternion(Read(5), Read(6), Read(7), Read(8)),
                    Scale = parts.Length >= 13 && parts[10].Length > 0 ? new Vector3(Read(10), Read(11), Read(12)) : Vector3.one,
                    Data = data,
                    EncodedData = parts.Length >= 14 ? parts[13] : null
                });
            }
            if (missing.Count > 0) throw new InvalidDataException("Missing prefabs: " + string.Join(", ", missing.OrderBy(n => n)));
            if (pieces.Count == 0) throw new InvalidDataException("Blueprint contains no pieces.");
            return pieces;
        }


        // Infinity Hammer stores typed ZDO values in its extended blueprint field.
        internal sealed class Data
        {
            private readonly List<KeyValuePair<int, object>> _fields = new List<KeyValuePair<int, object>>();

            internal bool HasFields => _fields.Count > 0;

            internal static Data Read(string encoded)
            {
                var data = new Data();
                if (string.IsNullOrWhiteSpace(encoded))
                {
                    return data;
                }

                using (var stream = new MemoryStream(Convert.FromBase64String(encoded)))
                using (var reader = new BinaryReader(stream))
                {
                    int flags = reader.ReadInt32();
                    if ((flags & ~0xDF) != 0)
                    {

                        throw new System.FormatException(string.Format("Unsupported blueprint ZDO flags: {0}", flags));
                    }

                    void Group(int flag, Func<object> read)
                    {
                        if ((flags & flag) == 0)
                        {
                            return;
                        }

                        int count = reader.ReadByte();
                        for (int i = 0; i < count; i++)
                        {
                            int hash = reader.ReadInt32();
                            data._fields.Add(new KeyValuePair<int, object>(hash, read()));
                        }
                    }
                    Group(1, () => reader.ReadSingle());
                    Group(2, () => new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()));
                    Group(4, () => new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()));
                    Group(8, () => reader.ReadInt32());
                    Group(64, () => reader.ReadInt64());
                    Group(16, () => reader.ReadString());
                    Group(128, () =>
                    {
                        int length = reader.ReadInt32();
                        if (length < 0 || length > stream.Length - stream.Position)
                        {

                            throw new System.FormatException("Invalid blueprint byte array length");
                        }

                        return reader.ReadBytes(length);
                    });
                    if (stream.Position != stream.Length)
                    {

                        throw new System.FormatException("Unexpected trailing blueprint ZDO data");
                    }
                }
                return data;
            }

            internal void Apply(ZDO zdo)
            {
                foreach (var field in _fields)
                {
                    int key = field.Key;
                    switch (field.Value)
                    {
                        case float f:
                            zdo.Set(key, f);
                            break;
                        case Vector3 v:
                            zdo.Set(key, v);
                            break;
                        case Quaternion q:
                            zdo.Set(key, q);
                            break;
                        case int i:
                            zdo.Set(key, i);
                            break;
                        case long l:
                            zdo.Set(key, l);
                            break;
                        case string s:
                            zdo.Set(key, s);
                            break;
                        case byte[] b:
                            zdo.Set(key, b);
                            break;
                    }
                }
            }
        }

        internal static string[] ApplyEntranceRole(string[] lines, string role)
        {
            if (role != null) Apply(lines, "yadmEntranceRole", role, "DungeonEntrance");
            return lines;
        }

        internal static void ApplyComponentTag(string[] lines, string key, string component)
            => Apply(lines, key, component, null);

        private static void Apply(string[] lines, string key, string value, string prefab)
        {
            bool pieces = false;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.StartsWith("#")) { pieces = line.Equals("#Pieces", StringComparison.OrdinalIgnoreCase); continue; }
                if (!pieces || line.Length == 0) continue;
                string[] fields = line.Split(';');
                if (prefab != null && fields[0].Trim() != prefab) continue;
                if (fields.Length < 10) throw new FormatException("Invalid component record.");
                if (fields.Length < 14) Array.Resize(ref fields, 14);
                // Older short records have implicit unit scale.
                if (string.IsNullOrEmpty(fields[10])) fields[10] = fields[11] = fields[12] = "1";
                fields[13] = WithString(fields[13], key, value);
                lines[i] = string.Join(";", fields);
            }
        }

        private static string WithString(string encoded, string field, string value)
        {
            byte[] bytes = string.IsNullOrEmpty(encoded) ? new byte[4] : Convert.FromBase64String(encoded);
            using (var input = new MemoryStream(bytes))
            using (var reader = new BinaryReader(input))
            using (var output = new MemoryStream())
            using (var writer = new BinaryWriter(output))
            {
                int flags = reader.ReadInt32();
                if ((flags & ~0xDF) != 0) throw new FormatException("Unsupported component ZDO flags.");
                writer.Write(flags | 16);
                foreach (int flag in new[] { 1, 2, 4, 8, 64 })
                {
                    if ((flags & flag) == 0) continue;
                    byte count = reader.ReadByte();
                    int size = flag == 2 ? 16 : flag == 4 ? 20 : flag == 64 ? 12 : 8;
                    if (flag == 8 && field == "yadmEntranceRole")
                    {
                        // A recaptured entrance must not inherit the previous world's generation request.
                        var numbers = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<int, int>>();
                        int requested = StableHash("yadmArenaRequested");
                        for (int i = 0; i < count; i++)
                        {
                            int hash = reader.ReadInt32(), number = reader.ReadInt32();
                            if (hash != requested) numbers.Add(new System.Collections.Generic.KeyValuePair<int, int>(hash, number));
                        }
                        writer.Write((byte)numbers.Count);
                        foreach (var entry in numbers) { writer.Write(entry.Key); writer.Write(entry.Value); }
                    }
                    else
                    {
                        writer.Write(count);
                        writer.Write(reader.ReadBytes(count * size));
                    }
                }
                int key = StableHash(field);
                int strings = (flags & 16) != 0 ? reader.ReadByte() : 0;
                var entries = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<int, string>>();
                for (int i = 0; i < strings; i++)
                {
                    int hash = reader.ReadInt32();
                    string text = reader.ReadString();
                    if (hash != key && (field != "yadmEntranceRole" || hash != StableHash("valeriusEntranceDestination"))) entries.Add(new System.Collections.Generic.KeyValuePair<int, string>(hash, text));
                }
                if (entries.Count == byte.MaxValue) throw new FormatException("Too many component ZDO strings.");
                writer.Write((byte)(entries.Count + 1));
                foreach (var entry in entries) { writer.Write(entry.Key); writer.Write(entry.Value); }
                writer.Write(key);
                writer.Write(value);
                // Preserve the final byte-array group verbatim.
                writer.Write(reader.ReadBytes((int)(input.Length - input.Position)));
                writer.Flush();
                return Convert.ToBase64String(output.ToArray());
            }
        }

        private static int StableHash(string text)
        {
            unchecked
            {
                int a = 5381, b = 5381;
                for (int i = 0; i < text.Length; i += 2)
                {
                    a = ((a << 5) + a) ^ text[i];
                    if (i + 1 < text.Length) b = ((b << 5) + b) ^ text[i + 1];
                }
                return a + b * 1566083941;
            }
        }

        // Converts an original component piece or an intended pivot to marker-local X,Z,Y + yaw.
        [HarmonyPatch(typeof(Terminal), "InitTerminal")]
        internal static class PlacementCommands
        {
            private static Vector3 origin;
            private static Quaternion rotation;
            private static bool captured;

            private static void Postfix()
            {
                new Terminal.ConsoleCommand("yadm_offset", "origin | floor/exit here [yaw] | floor/exit <blueprint line>", Run, isCheat: true);
            }

            private static ZNetView Hovered(Player player) => player.GetHoverObject()?.GetComponentInParent<ZNetView>();

            private static bool Named(ZNetView view, string name) =>
                view.gameObject.name == name || view.gameObject.name == name + "(Clone)";

            private static void Run(Terminal.ConsoleEventArgs args)
            {
                Player player = Player.m_localPlayer;
                if (player == null || !ZNet.instance.LocalPlayerIsAdminOrHost()) return;
                if (args.Length == 2 && args[1] == "origin")
                {
                    var view = Hovered(player);
                    if (view == null || (!Named(view, "DungeonEntrance") && !Named(view, "blackmarble_tile_floor_2x2")))
                    { args.Context.AddString("Look at the interior DungeonEntrance or original entrance placeholder."); return; }
                    origin = view.transform.position - Vector3.up * 2f;
                    rotation = view.transform.rotation;
                    captured = true;
                    args.Context.AddString("Blueprint marker frame captured.");
                    return;
                }
                if (!captured || (args.Length != 3 && args.Length != 4) || (args[1] != "floor" && args[1] != "exit"))
                {
                    args.Context.AddString("yadm_offset origin | yadm_offset floor/exit here | yadm_offset floor/exit <blueprint line>");
                    return;
                }
                Vector3 pivot;
                Quaternion yaw;
                if (args[2] == "here")
                {
                    pivot = player.transform.position;
                    float localYaw = 0f;
                    if (args.Length == 4 && !float.TryParse(args[3], NumberStyles.Float, CultureInfo.InvariantCulture, out localYaw)) return;
                    yaw = rotation * Quaternion.Euler(0f, localYaw, 0f);
                }
                else
                {
                    if (args.Length != 3) return;
                    var view = Hovered(player);
                    if (view == null || !int.TryParse(args[2], out int line) || line < 1) return;
                    var arena = Locations.All.FirstOrDefault(d => d.Id == "Arena");
                    if (arena == null || !arena.Blueprints.TryGetValue(args[1], out string path)) return;
                    string[] lines = ReadLines(path);
                    if (line > lines.Length) return;
                    string[] fields = lines[line - 1].Split(';');
                    if (fields.Length < 9 || view.GetZDO() == null || !view.GetZDO().IsValid() ||
                        !Named(view, fields[0]))
                    { args.Context.AddString("Hover a matching original component piece; use its exact blueprint line number."); return; }
                    float Read(int i) => float.Parse(fields[i], CultureInfo.InvariantCulture);
                    var local = new Vector3(Read(2), Read(3), Read(4));
                    var localRotation = new Quaternion(Read(5), Read(6), Read(7), Read(8));
                    yaw = view.transform.rotation * Quaternion.Inverse(localRotation);
                    pivot = view.transform.position - yaw * local;
                }
                Vector3 offset = Quaternion.Inverse(rotation) * (pivot - origin);
                Vector3 angles = (Quaternion.Inverse(rotation) * yaw).eulerAngles;
                string prefix = args[1] == "floor" ? "Floor" : "Exit";
                string N(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);
                args.Context.AddString($"{prefix}X = {N(offset.x)}\n{prefix}Z = {N(offset.z)}\n{prefix}Y = {N(offset.y)}\n{prefix}Yaw = {N(angles.y)}");
                args.Context.AddString($"EWP pos: {N(offset.x)}, {N(offset.z)}, {N(offset.y)}; rot: {N(angles.y)}, {N(angles.x)}, {N(angles.z)}");
                if (Mathf.Abs(Mathf.DeltaAngle(angles.x, 0f)) > 0.5f || Mathf.Abs(Mathf.DeltaAngle(angles.z, 0f)) > 0.5f)
                    args.Context.AddString("Warning: pitch/roll differ; confirm the matching piece and capture rotation.");
            }
        }
    }
}
