using System;
using ValeriusYADM.Blueprints;
using ValeriusYADM.DungeonSystem;
using System.Reflection;
using BepInEx.Bootstrap;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using System.Xml.Linq;
using BepInEx;

namespace ValeriusYADM.EWP
{
    internal static class Integration
    {
        private static Action<string[]> trigger;

        internal static bool Trigger(params string[] args)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer()) return false;
            if (trigger == null)
            {
                if (!Chainloader.PluginInfos.TryGetValue("expand_world_prefabs", out var plugin) || plugin.Instance == null)
                    return false;
                var api = plugin.Instance.GetType().Assembly.GetType("ExpandWorld.Prefab.Api");
                var method = api?.GetMethod("TriggerCustom", BindingFlags.Public | BindingFlags.Static,
                    null, new[] { typeof(string[]) }, null);
                if (method == null || method.ReturnType != typeof(void)) return false;
                trigger = (Action<string[]>)Delegate.CreateDelegate(typeof(Action<string[]>), method);
            }
            trigger(args);
            return true;
        }

        private static Action<Vector3, string[]> positionedTrigger;

        internal static bool Trigger(Vector3 position, params string[] args)
        {
            if (ZNet.instance == null || !ZNet.instance.IsServer()) return false;
            if (positionedTrigger == null)
            {
                if (!Chainloader.PluginInfos.TryGetValue("expand_world_prefabs", out var plugin) || plugin.Instance == null)
                    return false;
                var api = plugin.Instance.GetType().Assembly.GetType("ExpandWorld.Prefab.Api");
                var method = api?.GetMethod("TriggerCustom", BindingFlags.Public | BindingFlags.Static,
                    null, new[] { typeof(Vector3), typeof(string[]) }, null);
                if (method == null || method.ReturnType != typeof(void)) return false;
                positionedTrigger = (Action<Vector3, string[]>)Delegate.CreateDelegate(typeof(Action<Vector3, string[]>), method);
            }
            positionedTrigger(position, args);
            return true;
        }

        internal static void Install(Harmony harmony)
        {
            InstallScripts();
            InstallBlueprints(harmony);
        }

        private const string Origin = "__YADM_InternalBlueprintOrigin";
        private static Dictionary<string, string> sources = new Dictionary<string, string>(StringComparer.Ordinal);
        private static HashSet<string> privatePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static FieldInfo blueprintName, objects, centerPiece;
        private static ConstructorInfo originConstructor;
        private static bool installed;
        internal static bool IsInstalled => installed;

        // EWP 1.70: Files() returns paths; GetBluePrint(string,bool) reads them;
        // BlueprintCache.TryGet(string,out Blueprint) calls Center("",false).
        private static void InstallBlueprints(Harmony harmony)
        {
            if (installed || !Chainloader.PluginInfos.TryGetValue("expand_world_prefabs", out var plugin) || plugin.Instance == null) return;
            var patched = new List<MethodBase>();
            try
            {
                sources = Locations.All.SelectMany(x => x.Blueprints.Values)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(Name, path => path, StringComparer.Ordinal);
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

                HarmonyMethod PatchMethod(string name) => new HarmonyMethod(typeof(Integration), name);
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
            var replacement = AccessTools.Method(typeof(Integration), nameof(ReadResolved));
            var code = instructions.ToList();
            var calls = code.Where(instruction => instruction.opcode == OpCodes.Call && Equals(instruction.operand, original)).ToArray();
            if (calls.Length != 1) throw new InvalidOperationException("Unexpected EWP blueprint read implementation.");
            calls[0].operand = replacement;
            return code;
        }

        private static string[] ReadResolved(string path)
        {
            if (!privatePaths.Contains(path)) return File.ReadAllLines(path);
            return Loader.Prepare(path, Loader.ReadLines(path));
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

        internal static void InstallScripts()
        {
            if (!Chainloader.PluginInfos.ContainsKey("expand_world_prefabs")) return;
            try
            {
                var assembly = typeof(Plugin).Assembly;
                const string prefix = "YADM/EWP/Scripts/";
                string destination = Path.Combine(Paths.ConfigPath, "expand_world");
                foreach (string resource in assembly.GetManifestResourceNames().OrderBy(x => x, StringComparer.Ordinal))
                {
                    string name = resource.Replace('\\', '/');
                    if (!name.StartsWith(prefix, StringComparison.Ordinal)) continue;
                    string file = name.Substring(prefix.Length);
                    if (file.Contains("/") || !file.StartsWith("expand_prefabs_yadm_", StringComparison.Ordinal) ||
                        !file.EndsWith(".yaml", StringComparison.Ordinal)) continue;
                    string path = Path.Combine(destination, file);
                    if (File.Exists(path)) continue;
                    using (var stream = assembly.GetManifestResourceStream(resource))
                    {
                        if (stream == null) throw new InvalidDataException("Missing embedded script: " + resource);
                        WriteIfMissing(path, stream);
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Cannot install dungeon scripts: " + ex.Message);
            }
        }

        private static void WriteIfMissing(string path, Stream source)
        {
            if (File.Exists(path)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var output = File.Create(temporary)) source.CopyTo(output);
                try { File.Move(temporary, path); }
                catch (IOException) when (File.Exists(path)) { }
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }
}
