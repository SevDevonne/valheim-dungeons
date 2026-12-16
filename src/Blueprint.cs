using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using HarmonyLib;
using Jotunn.Managers;
using UnityEngine;

namespace ValeriusYADM
{
    internal static class Blueprint
    {
        internal sealed class Piece
        {
            internal GameObject Prefab;
            internal Vector3 Position;
            internal Quaternion Rotation;
            internal Vector3 Scale;
            internal BlueprintData Data;
            internal string EncodedData;
        }

        internal static List<Piece> Read(string path)
        {
            var pieces = new List<Piece>();
            var missing = new HashSet<string>();
            bool inPieces = false;
            int lineNumber = 0;
            foreach (string raw in Arena.ComponentTags.ApplyEntranceRole(File.ReadAllLines(Baking.Resolve(path)), Path.GetFileNameWithoutExtension(path)))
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
                var data = BlueprintData.Read(parts.Length >= 14 ? parts[13] : null);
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
    }

    // Attached only to location templates, not the globally registered prefab.
    public sealed class InitialBlueprintData : MonoBehaviour
    {
        public string EncodedData;
    }

    [HarmonyPatch(typeof(ZNetView), "Awake")]
    internal static class InitialBlueprintDataPatch
    {
        private static void Postfix(ZNetView __instance)
        {
            string encoded = __instance.GetComponent<InitialBlueprintData>()?.EncodedData;
            ZDO zdo = __instance.GetZDO();
            if (zdo == null) return;
            if (!string.IsNullOrEmpty(encoded) && zdo.IsOwner()) BlueprintData.Read(encoded).Apply(zdo);
            if (ProtectedHealth.IsProtected(zdo)) ProtectedHealth.Restore(__instance.GetComponent<WearNTear>(), zdo);
        }
    }
}
