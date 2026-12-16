using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using BepInEx.Bootstrap;
using HarmonyLib;
using UnityEngine;

namespace ValeriusYADM.Arena
{
    // Native player positions and sign requests enter EWP here; encounters stay in YAML.
    [HarmonyPatch(typeof(ZNet), "Update")]
    internal static class ArenaEvents
    {
        private static Action<Vector3, string[]> trigger;
        private static float nextTick, nextService;
        internal const float Radius = 180f;
        internal const float Height = 200f;
        internal const string RequestRpc = "YADM_ArenaRequest";
        internal const string ReplyRpc = "YADM_ArenaReply";

        internal static string Number(float value) => value.ToString("R", CultureInfo.InvariantCulture);
        internal static bool Inside(Vector3 a, Vector3 b, float radius = Radius, float height = Height)
        {
            float x = a.x - b.x, z = a.z - b.z;
            return x * x + z * z <= radius * radius && Mathf.Abs(a.y - b.y) <= height;
        }

        private static bool Trigger(Vector3 pos, params string[] args)
        {
            if (trigger == null)
            {
                if (!Chainloader.PluginInfos.TryGetValue("expand_world_prefabs", out var plugin) || plugin.Instance == null) return false;
                var api = plugin.Instance.GetType().Assembly.GetType("ExpandWorld.Prefab.Api");
                var method = api?.GetMethod("TriggerCustom", BindingFlags.Public | BindingFlags.Static, null,
                    new[] { typeof(Vector3), typeof(string[]) }, null);
                if (method == null) return false;
                trigger = (Action<Vector3, string[]>)Delegate.CreateDelegate(typeof(Action<Vector3, string[]>), method);
            }
            trigger(pos, args);
            return true;
        }

        private static void Postfix(ZNet __instance)
        {
            if (!__instance.IsServer() || ZNetScene.instance == null || !EwpBlueprints.IsInstalled) return;
            float now = Time.unscaledTime;
            if (now < nextTick) return;
            nextTick = now + 1f;
            bool service = now >= nextService;
            if (service) nextService = now + 5f;
            foreach (ZDO player in __instance.GetAllCharacterZDOS())
            {
                Vector3 pos = player.GetPosition();
                if (pos.y > 4000f && player.GetFloat("health", 100f) > 0f)
                    Trigger(pos, "yadm-arena-player", player.m_uid.ToString());
                else if (service && pos.y < 1000f)
                    Trigger(pos, "yadm-arena-service");
            }
        }

        [HarmonyPatch(typeof(ZNet), "Start")]
        private static class Network
        {
            private static void Postfix(ZNet __instance)
            {
                nextTick = nextService = 0f;
                if (__instance.IsServer()) ZRoutedRpc.instance.Register<ZDOID, int>(RequestRpc, Request);
                if (!Jotunn.Managers.GUIManager.IsHeadless())
                {
                    ZRoutedRpc.instance.Register<string>(ReplyRpc, (sender, text) =>
                        Player.m_localPlayer?.Message(MessageHud.MessageType.Center, text));
                    __instance.gameObject.AddComponent<ArenaMenu>();
                }
            }
        }

        private static void Request(long sender, ZDOID id, int level)
        {
            if (level < 0 || level > 3) return;
            ZDO sign = ZDOMan.instance.GetZDO(id);
            if (sign == null || !sign.GetBool("yadmArenaSign")) return;
            var players = ZNet.instance.GetAllCharacterZDOS();
            ZDO requester = players.FirstOrDefault(player => player.GetOwner() == sender);
            if (requester == null || Vector3.Distance(requester.GetPosition(), sign.GetPosition()) > 6f) return;
            Vector3 marker = new Vector3(sign.GetFloat("yadmArenaAnchorX"), sign.GetFloat("yadmArenaAnchorY"), sign.GetFloat("yadmArenaAnchorZ"));
            if (marker.y < 4000f) return;
            if (players.Any(player => Inside(player.GetPosition(), marker)))
            {
                Reply(sender, "Arena must be empty before resetting or changing difficulty.");
                return;
            }
            Vector3 pos = sign.GetPosition();
            if (Trigger(marker, "yadm-arena-reset", level.ToString(CultureInfo.InvariantCulture), Number(pos.x), Number(pos.z), Number(pos.y)))
                Reply(sender, "Arena reset requested.");
        }

        private static void Reply(long sender, string text) => ZRoutedRpc.instance.InvokeRoutedRPC(sender, ReplyRpc, text);
    }
}
