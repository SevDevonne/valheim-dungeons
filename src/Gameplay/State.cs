using System;
using System.Collections.Generic;
using ValeriusYADM.EWP;
using System.Linq;
using HarmonyLib;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;
using System.Globalization;

namespace ValeriusYADM.DungeonSystem
{
    internal sealed class State : MonoBehaviour
    {
        private const string RequestRpc = "YADM_EntryRequest", ReplyRpc = "YADM_EntryReply";
        private static State instance;
        private Image blackout;
        private Menu.Session menu;
        private bool closing;
        internal static bool Active => instance != null && instance.player != null;
        private ZNetView entrance;
        private Player player;
        private bool waiting, travelling;
        private float deadline;
        private int sequence, stateSequence, currentLevel;
        private float nextStateQuery;
        private const string StateRequestRpc = "YADM_StateRequest", StateReplyRpc = "YADM_StateReply";

        [HarmonyPatch(typeof(ZNet), "Start")]
        private static class Network
        {
            private static void Postfix(ZNet __instance)
            {
                nextTick = nextService = 0f;
                if (__instance.IsServer())
                {
                    ZRoutedRpc.instance.Register<ZDOID, int>(RequestRpc, Request);
                    ZRoutedRpc.instance.Register<ZDOID, int>(ResetRequestRpc, ResetRequest);
                    ZRoutedRpc.instance.Register<ZDOID, int>(StateRequestRpc, StateRequest);
                }
                if (!GUIManager.IsHeadless())
                {
                    __instance.gameObject.AddComponent<State>();
                    __instance.gameObject.AddComponent<Menu>();
                    ZRoutedRpc.instance.Register<string>(ResetReplyRpc, (sender, text) =>
                        Player.m_localPlayer?.Message(MessageHud.MessageType.Center, text));
                    ZRoutedRpc.instance.Register<int, bool>(ReplyRpc, Reply);
                    ZRoutedRpc.instance.Register<int, int>(StateReplyRpc, StateReply);
                }
            }
        }

        private static void StateRequest(long sender, ZDOID id, int token)
        {
            ZDO entrance = ZDOMan.instance.GetZDO(id);
            ZDO requester = ZNet.instance.GetAllCharacterZDOS().FirstOrDefault(p => p.GetOwner() == sender);
            int level = 0;
            if (entrance != null && requester != null && requester.GetFloat("health", 0f) > 0f &&
                Vector3.Distance(requester.GetPosition(), entrance.GetPosition()) <= 6f &&
                TryResolve(entrance, out var definition, out var marker))
                level = marker.GetInt(definition.DifficultyKey, definition.MinimumDifficulty);
            ZRoutedRpc.instance.InvokeRoutedRPC(sender, StateReplyRpc, token, level);
        }

        private static void StateReply(long sender, int token, int level)
        {
            var self = instance;
            if (self == null || self.player == null || token != self.stateSequence) return;
            long server = ZNet.instance.IsServer() ? ZNet.GetUID() : ZNet.instance.GetServerPeer()?.m_uid ?? 0L;
            if (sender == server) self.currentLevel = level;
        }

        private void QueryState()
        {
            nextStateQuery = Time.unscaledTime + 2f;
            ZRoutedRpc.instance.InvokeRoutedRPC(StateRequestRpc, entrance.GetZDO().m_uid, ++stateSequence);
        }

        private static void Request(long sender, ZDOID id, int token)
        {
            ZDO zdo = ZDOMan.instance.GetZDO(id);
            ZDO requester = ZNet.instance.GetAllCharacterZDOS().FirstOrDefault(p => p.GetOwner() == sender);
            bool allowed = zdo != null && requester != null && zdo.GetPrefab() == Prefab &&
                TryResolve(zdo, out _, out _) &&
                Vector3.Distance(requester.GetPosition(), zdo.GetPosition()) <= 6f &&
                requester.GetFloat("health", 0f) > 0f &&
                TryDestination(zdo, out _, out _);
            ZRoutedRpc.instance.InvokeRoutedRPC(sender, ReplyRpc, token, allowed);
        }

        private static void Reply(long sender, int token, bool allowed)
        {
            if (instance == null || !instance.waiting || token != instance.sequence) return;
            long server = ZNet.instance.IsServer() ? ZNet.GetUID() : ZNet.instance.GetServerPeer()?.m_uid ?? 0L;
            if (sender != server) return;
            instance.waiting = false;
            if (!allowed || instance.entrance == null || !instance.entrance.IsValid() ||
                !TryDestination(instance.entrance.GetZDO(), out Vector3 pos, out Quaternion rot) ||
                instance.player == null || !instance.player.TeleportTo(pos, rot, true))
            {
                instance.player?.Message(MessageHud.MessageType.Center, "Dungeon entry failed. Try again.");
                instance.Close();
                return;
            }
            instance.travelling = true;
            Menu.Hide(instance.menu);
        }

        private void Awake()
        {
            instance = this;

        }

        internal static bool Open(ZNetView view)
        {
            if (instance == null || instance.player != null || view == null || !view.IsValid() ||
                Player.m_localPlayer == null || GUIManager.Instance == null || GUIManager.CustomGUIFront == null) return false;
            var self = instance;
            self.entrance = view;
            self.player = Player.m_localPlayer;
            self.deadline = Time.unscaledTime + 120f;
            var definition = ResolveDefinition(view.GetZDO());
            if (definition == null)
            { self.player = null; self.entrance = null; return false; }
            self.currentLevel = 0;
            self.QueryState();
            int Current() => self.currentLevel;
            bool Valid() => self.player != null && !self.player.IsDead() && view != null && view.IsValid() &&
                Vector3.Distance(self.player.transform.position, view.transform.position) <= 6f;
            self.menu = new Menu.Session
            {
                Name = definition.Name,
                Minimum = definition.MinimumDifficulty,
                Maximum = definition.MaximumDifficulty,
                Current = Current,
                Valid = Valid,
                CanEnter = level => Current() > 0 && level == Current(),
                CanReset = level => Current() > 0 && level >= definition.MinimumDifficulty && level <= definition.MaximumDifficulty,
                Status = level => Current() <= 0 ? "Dungeon state unavailable" : "Current level: " + Current() + ". Dungeon must be empty to reset.",
                Enter = Enter,
                Reset = level => { if (Valid() && ZRoutedRpc.instance != null) ZRoutedRpc.instance.InvokeRoutedRPC(ResetRequestRpc, view.GetZDO().m_uid, level == Current() ? 0 : level); },
                Closed = Cancel,
                Mounted = AttachBlackout
            };
            if (!Menu.Open(self.menu)) { self.menu = null; self.player = null; self.entrance = null; return false; }
            self.closing = false;
            SetProtection(self.player, true);
            return true;
        }

        internal static void AttachBlackout(Transform page)
        {
            var self = instance;
            if (self == null || page == null) return;
            Transform parent = GUIManager.CustomGUIFront.transform;
            Transform root = page;
            while (root.parent != null && root.parent != parent) root = root.parent;
            if (root.parent != parent) return;
            if (self.blackout == null)
            {
                var obj = new GameObject("YADM_Blackout", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                obj.transform.SetParent(parent, false);
                self.blackout = obj.GetComponent<Image>();
                self.blackout.raycastTarget = true;
                var rect = self.blackout.rectTransform;
                rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
                self.blackout.color = Color.clear;
            }
            self.blackout.transform.SetAsLastSibling();
            root.SetAsLastSibling();
            self.blackout.gameObject.SetActive(true);
        }

        internal static void Enter()
        {
            var self = instance;
            if (self == null || self.waiting || self.travelling || self.entrance == null || !self.entrance.IsValid() || ZRoutedRpc.instance == null) return;
            self.waiting = true;
            self.deadline = Time.unscaledTime + 15f;
            ZRoutedRpc.instance.InvokeRoutedRPC(RequestRpc, self.entrance.GetZDO().m_uid, ++self.sequence);
        }

        internal static void Cancel() => instance?.Close();

        private void Update()
        {
            if (blackout != null && blackout.gameObject.activeSelf)
            {
                float alpha = Mathf.MoveTowards(blackout.color.a, closing ? 0f : 1f, Time.unscaledDeltaTime * 5f);
                blackout.color = new Color(0f, 0f, 0f, alpha);
                if (closing && alpha <= 0f) blackout.gameObject.SetActive(false);
            }
            if (player == null) return;
            if (player != Player.m_localPlayer || player.IsDead()) { Close(true); return; }
            if (travelling) { if (!player.IsTeleporting()) Close(true); return; }
            if (entrance == null || !entrance.IsValid() || Time.unscaledTime > deadline ||
                Vector3.Distance(player.transform.position, entrance.transform.position) > 6f) { Close(); return; }
            if (!waiting && Time.unscaledTime >= nextStateQuery) QueryState();
        }

        private void Close() => Close(false);
        private void Close(bool force)
        {
            if (travelling && !force) return;
            SetProtection(player, false);
            player = null;
            entrance = null;
            waiting = travelling = false;
            currentLevel = 0;
            stateSequence++;
            closing = true;
            Menu.Hide(menu);
            menu = null;
        }

        private void OnDestroy()
        {
            Close(true);
            if (blackout != null) Destroy(blackout.gameObject);
            if (instance == this) instance = null;
        }
        internal const int Prefab = -385593814; // DungeonEntrance
        private const int Destination = 932421979; // valeriusEntranceDestination

        internal static ZDO GetEntrance(Teleport teleport)
        {
            ZDO zdo = teleport.GetComponentInParent<ZNetView>()?.GetZDO();
            return zdo != null && zdo.GetPrefab() == Prefab ? zdo : null;
        }

        internal static bool TryDestination(ZDO zdo, out Vector3 position, out Quaternion rotation)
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

        private const string Key = "yadmEntryProtected";
        private static Player local;
        internal static void SetProtection(Player player, bool active)
        {
            if (player == null) { if (!active) local = null; return; }
            var view = player.GetComponent<ZNetView>();
            if (view != null && view.IsValid() && view.IsOwner()) view.GetZDO().Set(Key, active);
            local = active ? player : null;
            if (active) { player.m_autoRun = false; player.SetMoveDir(Vector3.zero); }
        }
        private static bool IsProtected(Character character)
        {
            if (!(character is Player player)) return false;
            if (player == Player.m_localPlayer) return local == player;
            var view = player.GetComponent<ZNetView>();
            return view != null && view.IsValid() && view.GetZDO().GetBool(Key);
        }
        [HarmonyPatch(typeof(Character), "SetVisible")]
        private static class Visibility { private static void Prefix(Character __instance, ref bool visible) { if (IsProtected(__instance)) visible = false; } }
        [HarmonyPatch(typeof(Player), "InGhostMode")]
        private static class Targeting { private static void Postfix(Player __instance, ref bool __result) { if (IsProtected(__instance)) __result = true; } }
        [HarmonyPatch(typeof(Character), "RPC_Damage")]
        private static class DamageRpc { private static bool Prefix(Character __instance) => !IsProtected(__instance); }
        [HarmonyPatch(typeof(Character), "ApplyDamage")]
        private static class Damage { private static bool Prefix(Character __instance) => !IsProtected(__instance); }
        [HarmonyPatch(typeof(Player), "SetControls")]
        private static class Controls
        {
            private static bool Prefix(Player __instance)
            {
                if (!IsProtected(__instance)) return true;
                __instance.m_autoRun = false;
                __instance.SetMoveDir(Vector3.zero);
                return false;
            }
        }
        [HarmonyPatch(typeof(Player), "PlayerAttackInput")]
        private static class AttackInput { private static bool Prefix(Player __instance) => !IsProtected(__instance); }
        [HarmonyPatch(typeof(Humanoid), "StartAttack")]
        private static class Attack { private static bool Prefix(Humanoid __instance) => !IsProtected(__instance); }
        [HarmonyPatch(typeof(Player), "Interact")]
        private static class ProtectedInteract { private static bool Prefix(Player __instance) => !IsProtected(__instance); }
    

        internal const string MarkerPrefab = "ValeriusDungeonMarker";
        internal const float MarkerOffsetY = -2f;
        internal const int MinimumDifficulty = 1, MaximumDifficulty = 3;
        // Existing EWP encounter scripts use these minimum safety boundaries.
        internal const float ScriptRadius = 180f, ScriptHeight = 200f;

        private static float nextTick, nextService;
        internal const string ResetRequestRpc = "YADM_DungeonRequest";
        internal const string ResetReplyRpc = "YADM_DungeonReply";

        internal static bool Inside(Vector3 a, Vector3 b, float radius, float height)
        {
            float x = a.x - b.x, z = a.z - b.z;
            return x * x + z * z <= radius * radius && Mathf.Abs(a.y - b.y) <= height;
        }

        private static IEnumerable<ZDO> Markers(Locations.Definition definition)
        {
            if (ZDOMan.instance == null) yield break;
            foreach (var id in ZDOExtraData.GetAllZDOIDsWithHash(ZDOExtraData.Type.Int, definition.MarkerKey.GetStableHashCode()))
            {
                ZDO marker = ZDOMan.instance.GetZDO(id);
                if (marker != null && marker.GetPrefab() == definition.MarkerPrefab.GetStableHashCode() && marker.GetBool(definition.MarkerKey)) yield return marker;
            }
        }

        [HarmonyPatch(typeof(ZNet), "Update")]
        private static class ServerTick
        {
            private static void Postfix(ZNet __instance)
            {
                if (!__instance.IsServer() || ZNetScene.instance == null || !Integration.IsInstalled || ZDOMan.instance == null) return;
                float now = Time.unscaledTime;
                if (now < nextTick) return;
                nextTick = now + 1f;
                bool service = now >= nextService;
                if (service) nextService = now + 5f;
                var players = __instance.GetAllCharacterZDOS().ToArray();
                foreach (var definition in Locations.All)
                {
                    if (!definition.BoundsReady) continue;
                    var exteriors = service ? ZDOExtraData.GetAllZDOIDsWithHash(ZDOExtraData.Type.String, "yadmEntranceRole".GetStableHashCode())
                        .Select(id => ZDOMan.instance.GetZDO(id))
                        .Where(z => z != null && z.GetPrefab() == Prefab && z.GetString("yadmEntranceRole") == definition.EntranceRole)
                        .Select(z => z.GetPosition()).ToArray() : new Vector3[0];
                    var anchors = Markers(definition).Select(marker => marker.GetPosition()).ToArray();
                    foreach (ZDO player in players)
                    {
                        Vector3 pos = player.GetPosition();
                        bool inside = anchors.Any(anchor => Inside(pos, anchor, definition.Radius, definition.Height));
                        if (inside && player.GetFloat("health", 100f) > 0f)
                            Integration.Trigger(pos, definition.PlayerEvent, player.m_uid.ToString());
                        else if (service && !inside && exteriors.Any(anchor => Inside(pos, anchor, ScriptRadius, ScriptHeight)))
                            Integration.Trigger(pos, definition.ServiceEvent);
                    }
                }
            }
        }

        internal static Locations.Definition ResolveDefinition(ZDO interaction)
        {
            if (interaction == null || interaction.GetPrefab() != Prefab) return null;
            return Locations.All.FirstOrDefault(d => d.EntranceRole == interaction.GetString("yadmEntranceRole"));
        }

        internal static bool TryResolve(ZDO interaction, out Locations.Definition definition, out ZDO marker)
        {
            definition = ResolveDefinition(interaction);
            marker = null;
            if (definition == null || !TryDestination(interaction, out Vector3 destination, out Quaternion rotation)) return false;
            Vector3 expected = destination - rotation * (Vector3.forward * 1.5f) + Vector3.up * (definition.MarkerOffsetY - 0.5f);
            marker = Markers(definition).Where(z => Inside(expected, z.GetPosition(), 1f, 1f))
                .OrderBy(z => Vector3.SqrMagnitude(expected - z.GetPosition())).FirstOrDefault();
            return marker != null;
        }

        private static void ResetRequest(long sender, ZDOID id, int level)
        {
            if (ZDOMan.instance == null || ZNet.instance == null) return;
            ZDO interaction = ZDOMan.instance.GetZDO(id);
            if (!TryResolve(interaction, out var definition, out var state)) return;
            if (!definition.BoundsReady) { ResetReply(sender, "Dungeon bounds unavailable."); return; }
            if (level != 0 && (level < definition.MinimumDifficulty || level > definition.MaximumDifficulty)) return;
            var players = ZNet.instance.GetAllCharacterZDOS().ToArray();
            ZDO requester = players.FirstOrDefault(player => player.GetOwner() == sender);
            if (requester == null || requester.GetFloat("health", 100f) <= 0f ||
                Vector3.Distance(requester.GetPosition(), interaction.GetPosition()) > 6f) return;
            Vector3 marker = state.GetPosition();
            if (float.IsNaN(marker.x) || float.IsNaN(marker.y) || float.IsNaN(marker.z) ||
                float.IsInfinity(marker.x) || float.IsInfinity(marker.y) || float.IsInfinity(marker.z)) return;
            if (players.Any(player => Inside(player.GetPosition(), marker, definition.Radius, definition.Height)))
            {
                ResetReply(sender, "Dungeon must be empty before resetting or changing difficulty.");
                return;
            }
            if (Integration.Trigger(marker, definition.ResetEvent, level.ToString(CultureInfo.InvariantCulture)))
                ResetReply(sender, "Dungeon reset requested.");
            else ResetReply(sender, "Dungeon event service unavailable.");
        }

        private static void ResetReply(long sender, string text) => ZRoutedRpc.instance.InvokeRoutedRPC(sender, ResetReplyRpc, text);
    }
}
