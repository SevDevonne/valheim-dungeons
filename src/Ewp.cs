using System;
using System.Reflection;
using BepInEx.Bootstrap;

namespace ValeriusYADM
{
    internal static class Ewp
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
    }
}
