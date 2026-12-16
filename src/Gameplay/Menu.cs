using System;
using HarmonyLib;
using ValeriusYADM.EWP;
using Jotunn.Managers;
using UnityEngine;
using UnityEngine.UI;
using SharedUI = ValeriusUI.UI;
using Window = ValeriusUI.NativeUI.Window;
using static ValeriusUI.NativeUI;

namespace ValeriusYADM.DungeonSystem
{
    public sealed class Menu : MonoBehaviour
    {
        private static Menu instance;
        private static readonly Vector2 Size = new Vector2(440f, 450f);
        private readonly Window window = new Window(440f, 450f, 0f);
        private SharedUI.SliderControl difficulty;
        private Text levelLabel, statusLabel;
        private Button resetButton;
        private int current = -1;
        private Session session;
        private Text title, minLabel, maxLabel;
        private Transform rewards;
        private Action<float> resizeRewards;
        private int renderedLevel = -1;
        internal sealed class Session
        {
            internal string Name;
            internal int Minimum, Maximum;
            internal Func<int> Current;
            internal Func<bool> Valid;
            internal Func<int, bool> CanEnter, CanReset;
            internal Func<int, string> Status;
            internal Func<int, Reward[]> Rewards;
            internal Action Enter, Closed;
            internal Action<int> Reset;
            internal Action<Transform> Mounted;
        }
        internal sealed class Reward
        {
            internal string Prefab, Name, Quantity;
        }
        private Button enterButton;
        private IDisposable input;
        private int selected = -1;

        private void Awake()
        {
            instance = this;
            input = SharedUI.RegisterWindowInput(() => window.Visible, () => window.Visible, Close);
        }

        internal static bool Open(Session data)
        {
            if (instance == null || data == null || !data.Valid() || GUIManager.Instance == null || GUIManager.CustomGUIFront == null) return false;
            var self = instance;
            self.Close();
            self.session = data;
            self.window.Show(true, "YADM_Dungeon", Size);
            self.window.SetSize(Size, true);
            if (self.window.Page == null) self.Build(self.window.MountPage());
            self.title.text = data.Name + " Difficulty";
            self.minLabel.text = data.Minimum.ToString();
            self.maxLabel.text = data.Maximum.ToString();
            self.enterButton.gameObject.SetActive(data.Enter != null);
            self.selected = -1;
            self.renderedLevel = -1;
            self.Refresh();
            self.window.Fit(1f, new Vector2(40f, 60f));
            data.Mounted?.Invoke(self.window.Page.transform);
            return self.window.Visible;
        }

        internal static void Hide(Session data)
        {
            if (instance != null && data != null && instance.session == data) instance.Close(false);
        }

        private void Build(Transform body)
        {
            title = CreateText(body, "Dungeon Difficulty", new Rect(20f, 12f, 400f, 38f), 26,
                NativeHeadingFont(), SharedUI.NativeHeadingColor, TextAnchor.MiddleCenter);
            levelLabel = CreateText(body, "Level 1", new Rect(24f, 54f, 392f, 30f), 20,
                alignment: TextAnchor.MiddleCenter);
            difficulty = SharedUI.CreateSlider(body, value =>
            {
                selected = value;
                UpdateSelection();
            }, 1, 1, 6, new Rect(34f, 84f, 372f, 30f));
            minLabel = CreateText(body, "1", new Rect(24f, 112f, 32f, 22f), 16, alignment: TextAnchor.MiddleLeft);
            maxLabel = CreateText(body, "6", new Rect(384f, 112f, 32f, 22f), 16, alignment: TextAnchor.MiddleRight);
            var panel = SharedUI.CreateOutlinedPanel(body, new Rect(24f, 140f, 392f, 126f));
            CreateText(panel.transform, "Dungeon Rewards", new Rect(12f, 8f, 368f, 30f), 20,
                NativeHeadingFont(), SharedUI.NativeHeadingColor, TextAnchor.MiddleCenter);
            var scroll = SharedUI.CreateScrollView(panel.transform, new Rect(8f, 40f, 376f, 78f), 78f, false);
            rewards = scroll.content;
            resizeRewards = height => scroll.SetContentHeight(height);
            statusLabel = CreateText(body, "", new Rect(24f, 270f, 392f, 44f), 16, alignment: TextAnchor.MiddleCenter);
            enterButton = CreateButton(body, () => session?.Enter?.Invoke(), "Enter Dungeon", new Rect(24f, 318f, 392f, 36f));
            resetButton = CreateButton(body, Request, "Reset Dungeon", new Rect(24f, 360f, 392f, 36f));
            CreateButton(body, Close, "Close", new Rect(24f, 402f, 392f, 36f));
        }

        private void Refresh()
        {
            if (session == null) return;
            current = session.Current();
            if (selected < 0)
            {
                selected = Mathf.Clamp(current, session.Minimum, session.Maximum);
                difficulty.SetRange(selected, session.Minimum, session.Maximum, session.Maximum, false);
            }
            UpdateSelection();
        }

        private void UpdateSelection()
        {
            if (session == null) return;
            levelLabel.text = "Level " + selected;
            if (renderedLevel != selected)
            {
                renderedLevel = selected;
                foreach (Transform child in rewards) { child.gameObject.SetActive(false); Destroy(child.gameObject); }
                var rows = session.Rewards?.Invoke(selected);
                resizeRewards(Mathf.Max(78f, (rows?.Length ?? 0) * 32f));
                if (rows == null || rows.Length == 0)
                    CreateText(rewards, "Rewards not configured", new Rect(0f, 0f, 350f, 70f), 16, alignment: TextAnchor.MiddleCenter);
                else for (int i = 0; i < rows.Length; i++)
                    SharedUI.CreateItemRow(rewards, rows[i].Prefab, rows[i].Name, rows[i].Quantity, new Rect(0f, i * 32f, 350f, 32f));
            }
            statusLabel.text = session.Status(selected);
            SharedUI.SetButtonEnabled(resetButton, session.CanReset(selected));
            SharedUI.SetButtonEnabled(enterButton, session.Enter != null && session.CanEnter(selected));
            SharedUI.SetButtonText(enterButton, "Enter " + session.Name);
            SharedUI.SetButtonText(resetButton, selected == current ? "Reset " + session.Name : "Apply Difficulty / Reset");
        }

        private void Request()
        {
            var data = session;
            if (data == null || !data.Valid() || !data.CanReset(selected)) return;
            data.Reset(selected);
            Close();
        }

        private void Close() => Close(true);
        private void Close(bool notify)
        {
            var data = session;
            session = null;
            if (window.Visible) window.Show(false, "YADM_Dungeon", Size);
            if (notify) data?.Closed?.Invoke();
        }

        private void Update()
        {
            if (session == null) return;
            if (!window.Visible || !session.Valid()) { Close(); return; }
            window.Fit(1f, new Vector2(40f, 60f));
            Refresh();
        }

        private void OnDestroy()
        {
            Close();
            input?.Dispose();
            window.Reset();
            if (instance == this) instance = null;
        }

        [HarmonyPatch(typeof(Teleport), "Interact", new[] { typeof(Humanoid), typeof(bool), typeof(bool) })]
        private static class Interaction
        {
            private static bool Prefix(Teleport __instance, Humanoid __0, bool __1, bool __2, ref bool __result)
            {
                ZDO zdo = State.GetEntrance(__instance);
                if (zdo == null) return true;
                __result = false;
                if (__1 || __2 || !(__0 is Player player) || player != Player.m_localPlayer) return false;
                if (!State.TryDestination(zdo, out Vector3 position, out Quaternion rotation))
                {
                    player.Message(MessageHud.MessageType.Center, "Dungeon entrance is not connected yet.");
                    return false;
                }
                __result = (State.ResolveDefinition(zdo) != null || zdo.GetString("yadmEntranceRole").EndsWith("Exterior", StringComparison.Ordinal))
                    ? State.Open(__instance.GetComponentInParent<ZNetView>())
                    : player.TeleportTo(position, rotation, true);
                return false;
            }
        }

        [HarmonyPatch(typeof(Teleport), "GetHoverText")]
        private static class Hover
        {
            private static bool Prefix(Teleport __instance, ref string __result)
            {
                ZDO zdo = State.GetEntrance(__instance);
                if (zdo == null) return true;
                __result = State.TryDestination(zdo, out _, out _)
                    ? "Dungeon Entrance\n[<color=yellow><b>" + LocalizationManager.Instance.TryTranslate("$KEY_Use") + "</b></color>] Enter"
                    : "Dungeon Entrance\nNot connected";
                return false;
            }
        }
    }
}
