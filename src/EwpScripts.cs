using System;
using System.IO;
using BepInEx;
using BepInEx.Bootstrap;

namespace ValeriusYADM
{
    internal static class EwpScripts
    {
        internal static void Install()
        {
            if (!Chainloader.PluginInfos.ContainsKey("expand_world_prefabs")) return;
            try
            {
                string source = Path.Combine(Locations.AssetsRoot, "EWP");
                string destination = Path.Combine(Paths.ConfigPath, "expand_world");
                foreach (string file in Directory.EnumerateFiles(source, "expand_prefabs_yadm_*.yaml"))
                {
                    string name = Path.GetFileName(file);
                    string text = File.ReadAllText(file);
                    WriteIfChanged(Path.Combine(destination, name), text);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError("Cannot install dungeon scripts: " + ex.Message);
            }
        }

        private static void WriteIfChanged(string path, string text)
        {
            if (File.Exists(path) && File.ReadAllText(path) == text) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + ".tmp";
            try
            {
                File.WriteAllText(temporary, text);
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }
}
