using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using BepInEx.Bootstrap;

namespace ValeriusYADM
{
    internal static class Baking
    {
        private static readonly Dictionary<string, string> Resolved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        internal static IReadOnlyList<string> Sources { get; private set; } = Array.Empty<string>();

        internal static string Resolve(string source) => Resolved.TryGetValue(Path.GetFullPath(source), out string path) ? path : source;

        internal static void Prepare(Action ready)
        {
            Dictionary<string, XElement> locations;
            ILookup<string, KeyValuePair<string, XElement>> directories;
            try
            {
                locations = Locations.ReadManifest().Elements("Location")
                    .Where(entry => (bool?)entry.Attribute("enabled") ?? true)
                    .ToDictionary(Locations.BlueprintPath, entry => entry, StringComparer.OrdinalIgnoreCase);
                directories = locations.ToLookup(entry => Path.GetDirectoryName(entry.Key), StringComparer.OrdinalIgnoreCase);
                Sources = directories
                    .SelectMany(directory => Directory.EnumerateFiles(directory.Key, "*.blueprint"))
                    .Select(Path.GetFullPath)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(path => path, StringComparer.Ordinal).ToArray();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Cannot discover dungeon blueprints: " + ex.Message);
                ready();
                return;
            }

            if (!Chainloader.PluginInfos.TryGetValue("PrefabBaker", out var plugin) || plugin.Instance == null)
            {
                Plugin.Log.LogInfo("Prefab Baker unavailable; using original blueprints.");
                ready();
                return;
            }

            // Public Prefab Baker 1.11.0 API; no hard assembly reference.
            var assembly = plugin.Instance.GetType().Assembly;
            Type api = assembly.GetType("ValeriusPrefabBaker.Baker");
            Type rulesType = assembly.GetType("ValeriusPrefabBaker.ManagedBakeRules");
            MethodInfo method = rulesType == null ? null : api?.GetMethod("Optimize", BindingFlags.Public | BindingFlags.Static, null,
                new[] { typeof(string), typeof(string), typeof(string), rulesType }, null);
            MethodInfo startup = rulesType == null ? null : api?.GetMethod("OptimizeBeforeWorld", BindingFlags.Public | BindingFlags.Static, null,
                new[] { typeof(string), typeof(string), typeof(string), rulesType, typeof(Action<string>) }, null);
            if (startup?.ReturnType != typeof(void)) startup = null;
            if (startup == null && (method == null || method.ReturnType != typeof(string)))
            {
                Plugin.Log.LogWarning("Prefab Baker Optimize API unavailable; using original blueprints.");
                ready();
                return;
            }
            if (startup == null)
                Plugin.Log.LogWarning("Prefab Baker main-menu API unavailable. Update Prefab Baker to bake before entering a world.");
            else Plugin.Log.LogInfo("Preparing managed blueprints before world entry.");
            string[] unresolved = Sources.Where(source => !Resolved.ContainsKey(source)).ToArray();
            int remaining = unresolved.Length;
            if (remaining == 0) { ready(); return; }
            foreach (string source in unresolved)
            {
                // Preserve the managed bake identity established by earlier YADM builds.
                string name = Path.ChangeExtension(source.Substring(Locations.AssetsRoot.Length + 1), null)
                    .Replace(Path.DirectorySeparatorChar, '.').Replace(Path.AltDirectorySeparatorChar, '.');
                bool resolved = false;
                void ResolvePath(string path)
                {
                    if (resolved) return;
                    resolved = true;
                    try
                    {
                        if (string.IsNullOrEmpty(path) || !File.Exists(path))
                            throw new IOException("Prefab Baker returned an invalid blueprint path.");
                        Resolved[source] = Path.GetFullPath(path);
                        Plugin.Log.LogInfo($"{name}: {CountPieces(source)} -> {CountPieces(path)} blueprint pieces " +
                            $"({(string.Equals(source, path, StringComparison.OrdinalIgnoreCase) ? "original" : "optimized")}).");
                    }
                    catch (Exception ex)
                    {
                        Resolved[source] = source;
                        Plugin.Log.LogWarning($"Cannot use baked blueprint for {name}; using original: {ex.Message}");
                    }
                    finally
                    {
                        if (--remaining == 0) ready();
                    }
                }

                try
                {
                    if (!locations.TryGetValue(source, out XElement entry))
                    {
                        var owners = directories[Path.GetDirectoryName(source)];
                        if (owners.Count() != 1)
                            throw new InvalidDataException("Use a dedicated blueprint folder for each dungeon with additional components.");
                        entry = owners.Single().Value;
                    }
                    object rules = ReadRules(rulesType, entry.Element("Baking"));
                    if (startup != null)
                        startup.Invoke(null, new object[] { ModIdentity.Guid, name, source, rules, (Action<string>)ResolvePath });
                    else ResolvePath((string)method.Invoke(null, new object[] { ModIdentity.Guid, name, source, rules }));
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning($"Cannot optimize {name}; using original blueprint: {(ex is TargetInvocationException ? ex.InnerException ?? ex : ex).Message}");
                    ResolvePath(source);
                }
            }
        }

        private static object ReadRules(Type type, XElement element)
        {
            object rules = Activator.CreateInstance(type);
            if (element == null) return rules;
            foreach (XAttribute attribute in element.Attributes())
            {
                PropertyInfo property = type.GetProperty(attribute.Name.LocalName,
                    BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                if (property == null || !property.CanWrite ||
                    (property.PropertyType != typeof(bool) && property.PropertyType != typeof(string)))
                    throw new FormatException($"Unsupported baking setting: {attribute.Name}.");
                object value = property.PropertyType == typeof(bool) ? (object)(bool)attribute : attribute.Value;
                property.SetValue(rules, value);
            }
            return rules;
        }

        private static int CountPieces(string path)
        {
            bool inside = false;
            int count = 0;
            foreach (string raw in File.ReadLines(path))
            {
                string line = raw.Trim();
                if (line.StartsWith("#")) inside = line.Equals("#Pieces", StringComparison.OrdinalIgnoreCase);
                else if (inside && line.Length > 0) count++;
            }
            return count;
        }
    }
}
