using System;
using System.IO;

namespace ValeriusYADM.Arena
{
    // Add a component tag to each resolved piece, including the baked root.
    // Original captures and Baker's cache remain unchanged.
    internal static class ComponentTags
    {
        internal static string[] ApplyEntranceRole(string[] lines, string blueprint)
        {
            string role = blueprint == "Arena" ? "ArenaExterior" : blueprint == "ArenaDungeon" ? "ArenaInterior" : null;
            if (role != null) Apply(lines, "yadmEntranceRole", role, "DungeonEntrance");
            return lines;
        }

        internal static void Apply(string[] lines, string component)
            => Apply(lines, "yadmArenaComponent", component, null);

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
                if (fields.Length < 10) throw new FormatException("Invalid Arena component record.");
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
    }
}
