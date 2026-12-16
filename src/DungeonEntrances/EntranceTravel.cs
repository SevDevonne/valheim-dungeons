using System.Globalization;
using HarmonyLib;
using Jotunn.Managers;
using UnityEngine;

namespace Valerius.DungeonEntrances
{
    // Standalone prefab behaviour. The producer supplies a destination in world X Z Y yaw order.
    internal static class EntranceTravel
    {
        private const int Prefab = -385593814; // DungeonEntrance
        private const int Destination = 932421979; // valeriusEntranceDestination

        private static ZDO GetEntrance(Teleport teleport)
        {
            ZDO zdo = teleport.GetComponentInParent<ZNetView>()?.GetZDO();
            return zdo != null && zdo.GetPrefab() == Prefab ? zdo : null;
        }

        private static bool TryDestination(ZDO zdo, out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            string[] parts = zdo.GetString(Destination, "").Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 4) return false;
            bool Read(int index, out float value) => float.TryParse(parts[index], NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                && !float.IsNaN(value) && !float.IsInfinity(value);
            if (!Read(0, out float x) || !Read(1, out float z) || !Read(2, out float y) || !Read(3, out float yaw)) return false;
            rotation = Quaternion.Euler(0f, yaw, 0f);
            // Arrival clearance relative to the entrance pivot, not a dungeon-specific coordinate.
            position = new Vector3(x, y, z) + rotation * (Vector3.forward * 1.5f) + Vector3.up * 0.5f;
            return true;
        }

        [HarmonyPatch(typeof(Teleport), "Interact", new[] { typeof(Humanoid), typeof(bool), typeof(bool) })]
        private static class Interaction
        {
            private static bool Prefix(Teleport __instance, Humanoid __0, bool __1, bool __2, ref bool __result)
            {
                ZDO zdo = GetEntrance(__instance);
                if (zdo == null) return true;
                __result = false;
                if (__1 || __2 || !(__0 is Player player) || player != Player.m_localPlayer) return false;
                if (!TryDestination(zdo, out Vector3 position, out Quaternion rotation))
                {
                    player.Message(MessageHud.MessageType.Center, "Dungeon entrance is not connected yet.");
                    return false;
                }
                __result = player.TeleportTo(position, rotation, true);
                return false;
            }
        }

        [HarmonyPatch(typeof(Teleport), "GetHoverText")]
        private static class Hover
        {
            private static bool Prefix(Teleport __instance, ref string __result)
            {
                ZDO zdo = GetEntrance(__instance);
                if (zdo == null) return true;
                __result = TryDestination(zdo, out _, out _)
                    ? "Dungeon Entrance\n[<color=yellow><b>" + LocalizationManager.Instance.TryTranslate("$KEY_Use") + "</b></color>] Enter"
                    : "Dungeon Entrance\nNot connected";
                return false;
            }
        }
    }
}
