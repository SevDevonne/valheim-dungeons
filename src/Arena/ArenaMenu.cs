using System;
using HarmonyLib;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;
using UI = ValeriusUI.UI;
using Window = ValeriusUI.NativeUI.Window;
using static ValeriusUI.NativeUI;

namespace ValeriusYADM.Arena
{
    public sealed class ArenaMenu : MonoBehaviour
    {
        private static ArenaMenu instance;
        private static readonly Vector2 Size = new Vector2(440f, 310f);
        private readonly Window window = new Window(440f, 310f, 0f);
        private readonly Button[] levels = new Button[3];
        private static readonly string[] Labels = { "Level 1 | No stars", "Level 2 | 1 star", "Level 3 | 2 stars" };
        private ZNetView sign;
        private IDisposable input;
        private int selected = -1;

        private void Awake()
        {
            instance = this;
            input = UI.RegisterWindowInput(() => window.Visible, () => window.Visible, Close);
        }

        private void Open(ZNetView view)
        {
            if (view == null || !view.IsValid() || GUIManager.Instance == null || GUIManager.CustomGUIFront == null) return;
            sign = view;
            window.Show(true, "YADM_Arena", Size);
            window.SetSize(Size, true);
            if (window.Page == null) Build(window.MountPage());
            selected = -1;
            Refresh();
            window.Fit(1f, new Vector2(40f, 60f));
        }

        private void Build(Transform body)
        {
            CreateText(body, "Arena Difficulty", new Rect(20f, 12f, 400f, 38f), 26,
                NativeHeadingFont(), UI.NativeHeadingColor, TextAnchor.MiddleCenter);
            CreateText(body, "Dungeon must be empty. Selecting a difficulty resets the run.",
                new Rect(24f, 52f, 392f, 46f), 16, alignment: TextAnchor.MiddleCenter);
            for (int i = 0; i < levels.Length; i++)
            {
                int level = i + 1;
                levels[i] = CreateButton(body, () => Request(level), Labels[i],
                    new Rect(24f, 106f + i * 42f, 392f, 36f));
            }
            CreateButton(body, () => Request(0), "Reset Arena", new Rect(24f, 244f, 190f, 38f));
            CreateButton(body, Close, "Close", new Rect(226f, 244f, 190f, 38f));
        }

        private void Refresh()
        {
            int current = sign.GetZDO().GetInt("yadmArenaDifficulty", 1);
            if (selected == current) return;
            selected = current;
            for (int i = 0; i < levels.Length; i++)
                UI.SetButtonText(levels[i], Labels[i] + (i + 1 == current ? " (selected)" : ""));
        }

        private void Request(int level)
        {
            if (sign != null && sign.IsValid() && ZRoutedRpc.instance != null)
                ZRoutedRpc.instance.InvokeRoutedRPC(ArenaEvents.RequestRpc, sign.GetZDO().m_uid, level);
            Close();
        }

        private void Close()
        {
            sign = null;
            window.Show(false, "YADM_Arena", Size);
        }

        private void Update()
        {
            if (!window.Visible) { sign = null; return; }
            Player player = Player.m_localPlayer;
            if (sign == null || !sign.IsValid() || player == null || player.IsDead() ||
                Vector3.Distance(player.transform.position, sign.transform.position) > 6f)
            {
                Close();
                return;
            }
            window.Fit(1f, new Vector2(40f, 60f));
            Refresh();
        }

        private void OnDestroy()
        {
            input?.Dispose();
            window.Reset();
            if (instance == this) instance = null;
        }

        [HarmonyPatch(typeof(Sign), "Interact")]
        private static class InteractPatch
        {
            private static bool Prefix(Sign __instance, Humanoid __0, bool __1, bool __2, ref bool __result)
            {
                ZNetView view = __instance.GetComponent<ZNetView>();
                if (view == null || !view.IsValid() || !view.GetZDO().GetBool("yadmArenaSign")) return true;
                __result = false;
                if (__1 || __2 || __0 != Player.m_localPlayer || instance == null || GUIManager.Instance == null || GUIManager.CustomGUIFront == null) return false;
                instance.Open(view);
                __result = true;
                return false;
            }
        }

        [HarmonyPatch(typeof(Sign), "GetHoverText")]
        private static class HoverPatch
        {
            private static bool Prefix(Sign __instance, ref string __result)
            {
                ZNetView view = __instance.GetComponent<ZNetView>();
                if (view == null || !view.IsValid() || !view.GetZDO().GetBool("yadmArenaSign")) return true;
                __result = "Arena\n[<color=yellow><b>" + LocalizationManager.Instance.TryTranslate("$KEY_Use") + "</b></color>] Difficulty / Reset";
                return false;
            }
        }
    }
}
