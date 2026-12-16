using System;
using HarmonyLib;

namespace ValeriusYADM
{
    [HarmonyPatch(typeof(WearNTear), "Awake")]
    internal static class ProtectedHealth
    {
        // Stable Valheim ZDO hashes, verified against the original Arena capture.
        private const int MaxHealth = -1362169683; // WearNTear.m_health
        private const int Health = -883022132; // health
        private static readonly AccessTools.FieldRef<WearNTear, float> HealthPercentage =
            AccessTools.FieldRefAccess<WearNTear, float>("m_healthPercentage");
        private static readonly AccessTools.FieldRef<WearNTear, ZNetView> View =
            AccessTools.FieldRefAccess<WearNTear, ZNetView>("m_nview");
        private static readonly Action<WearNTear, float, bool> SetHealthVisual =
            (Action<WearNTear, float, bool>)Delegate.CreateDelegate(typeof(Action<WearNTear, float, bool>),
                AccessTools.Method(typeof(WearNTear), "SetHealthVisual", new[] { typeof(float), typeof(bool) }));

        [HarmonyPostfix, HarmonyPriority(Priority.Last)]
        private static void Postfix(WearNTear __instance)
        {
            Restore(__instance, __instance.GetComponent<ZNetView>()?.GetZDO());
        }

        // Location Generator applies captured data in its ZNetView.Awake postfix.
        // EWP-created pieces may also contain the same explicit Infinity Hammer health fields.
        [HarmonyPatch(typeof(ZNetView), "Awake")]
        private static class CapturedHealth
        {
            [HarmonyPostfix, HarmonyPriority(Priority.Last)]
            [HarmonyAfter("valerius.locationgenerator")]
            private static void Postfix(ZNetView __instance)
            {
                Restore(__instance.GetComponent<WearNTear>(), __instance.GetZDO());
            }
        }

        internal static bool IsProtected(ZDO zdo) => zdo != null && zdo.GetFloat(Health, 0f) == -1f && zdo.GetFloat(MaxHealth, 0f) == -1f;

        internal static void Restore(WearNTear wear, ZDO zdo)
        {
            // Respect the explicit Infinity Hammer capture, not arbitrary dungeon pieces.
            if (wear == null || !IsProtected(zdo)) return;
            wear.m_health = -1f;
            HealthPercentage(wear) = 1f;
            // ZNetView.Awake may run before WearNTear.Awake. The latter also restores the visuals.
            if (View(wear) != null) SetHealthVisual(wear, 1f, false);
        }
    }
}
