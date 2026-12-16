using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Bootstrap;
using HarmonyLib;
using UnityEngine;

namespace ValeriusYADM
{
    internal static class EwpBlueprints
    {
        private const string Origin = "__YADM_InternalBlueprintOrigin";
        private static Dictionary<string, string> sources = new Dictionary<string, string>(StringComparer.Ordinal);
        private static HashSet<string> privatePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static FieldInfo blueprintName, objects, centerPiece;
        private static ConstructorInfo originConstructor;
        private static bool installed;
        internal static bool IsInstalled => installed;

        // EWP 1.70: Files() returns paths; GetBluePrint(string,bool) reads them;
        // BlueprintCache.TryGet(string,out Blueprint) calls Center("",false).
        internal static void Install(Harmony harmony)
        {
            if (installed || !Chainloader.PluginInfos.TryGetValue("expand_world_prefabs", out var plugin) || plugin.Instance == null) return;
            var patched = new List<MethodBase>();
            try
            {
                sources = Baking.Sources.ToDictionary(Name, path => path, StringComparer.Ordinal);
                privatePaths = new HashSet<string>(sources.Values, StringComparer.OrdinalIgnoreCase);
                if (sources.Count == 0) return;
                var assembly = plugin.Instance.GetType().Assembly;
                var loader = assembly.GetType("Data.Blueprints", true);
                var cache = assembly.GetType("Data.BlueprintCache", true);
                var blueprint = assembly.GetType("Data.Blueprint", true);
                var item = assembly.GetType("Data.BlueprintObject", true);
                var data = assembly.GetType("Data.DataEntry", true);
                var files = AccessTools.Method(loader, "Files", Type.EmptyTypes);
                var get = AccessTools.Method(loader, "GetBluePrint", new[] { typeof(string), typeof(bool) });
                var center = AccessTools.Method(blueprint, "Center", new[] { typeof(string), typeof(bool) });
                var remove = AccessTools.Method(cache, "Remove", new[] { typeof(string) });
                blueprintName = AccessTools.Field(blueprint, "Name");
                objects = AccessTools.Field(blueprint, "Objects");
                centerPiece = AccessTools.Field(blueprint, "CenterPiece");
                originConstructor = AccessTools.Constructor(item, new[] { typeof(string), typeof(Vector3), typeof(Quaternion), typeof(Vector3), data, typeof(float), typeof(bool) });
                if (files == null || files.ReturnType != typeof(IEnumerable<string>) || get == null || get.ReturnType != blueprint ||
                    center == null || center.ReturnType != typeof(Vector3) || remove == null ||
                    blueprintName == null || objects == null || centerPiece == null || originConstructor == null)
                    throw new MissingMethodException("Unsupported EWP blueprint loader signatures.");

                HarmonyMethod PatchMethod(string name) => new HarmonyMethod(typeof(EwpBlueprints), name);
                patched.Add(files);
                harmony.Patch(files, postfix: PatchMethod(nameof(Discover)));
                patched.Add(get);
                harmony.Patch(get, transpiler: PatchMethod(nameof(RedirectRead)));
                patched.Add(center);
                harmony.Patch(center, prefix: PatchMethod(nameof(BeforeCenter)), postfix: PatchMethod(nameof(AfterCenter)));

                // Discard any earlier lookups (including cached misses) for our names only.
                foreach (string name in sources.Keys) remove.Invoke(null, new object[] { name });
                installed = true;
                Plugin.Log.LogInfo("EWP private blueprints registered: " + string.Join(", ", sources.Keys));
            }
            catch (Exception ex)
            {
                foreach (var method in patched) harmony.Unpatch(method, HarmonyPatchType.All, harmony.Id);
                sources.Clear();
                privatePaths.Clear();
                Plugin.Log.LogError("EWP private blueprint integration unavailable: " + ex);
            }
        }

        private static string Name(string path) => Path.GetFileNameWithoutExtension(path).Replace(' ', '_');

        private static void Discover(ref IEnumerable<string> __result)
        {
            // Keep the original basename for EWP's lookup. Our own names take priority in EWP only.
            __result = sources.Values.Concat(__result.Where(path => !sources.ContainsKey(Name(path))));
        }

        private static IEnumerable<CodeInstruction> RedirectRead(IEnumerable<CodeInstruction> instructions)
        {
            var original = AccessTools.Method(typeof(File), nameof(File.ReadAllLines), new[] { typeof(string) });
            var replacement = AccessTools.Method(typeof(EwpBlueprints), nameof(ReadResolved));
            var code = instructions.ToList();
            var calls = code.Where(instruction => instruction.opcode == OpCodes.Call && Equals(instruction.operand, original)).ToArray();
            if (calls.Length != 1) throw new InvalidOperationException("Unexpected EWP blueprint read implementation.");
            calls[0].operand = replacement;
            return code;
        }

        private static string[] ReadResolved(string path)
        {
            if (!privatePaths.Contains(path)) return File.ReadAllLines(path);
            string[] lines = File.ReadAllLines(Baking.Resolve(path));
            string name = Name(path);
            Arena.ComponentTags.ApplyEntranceRole(lines, name);
            if (name == "ArenaDungeonFloor" || name == "ArenaDungeonExit")
                Arena.ComponentTags.Apply(lines, name == "ArenaDungeonFloor" ? "floor" : "exit");
            return lines;
        }

        private static void BeforeCenter(object __instance, ref string __0, out object __state)
        {
            __state = null;
            if (!sources.ContainsKey((string)blueprintName.GetValue(__instance))) return;
            // YADM uses blueprint-local transforms directly. Give EWP a temporary zero-origin
            // marker instead of its default bounds center or Baker's real baked root.
            var marker = originConstructor.Invoke(new object[] { Origin, Vector3.zero, Quaternion.identity, Vector3.one, null, 0f, false });
            ((IList)objects.GetValue(__instance)).Add(marker);
            __0 = Origin;
            __state = marker;
        }

        private static void AfterCenter(object __instance, object __state)
        {
            if (__state == null) return;
            // The marker is never part of the spawn plan, even if chance handling changes.
            ((IList)objects.GetValue(__instance)).Remove(__state);
            centerPiece.SetValue(__instance, string.Empty);
        }
    }
}
