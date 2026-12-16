using System;
using System.Globalization;
using System.IO;
using HarmonyLib;
using UnityEngine;

namespace ValeriusYADM.Arena
{
    // Converts an original component piece or an intended pivot to marker-local X,Z,Y + yaw.
    [HarmonyPatch(typeof(Terminal), "InitTerminal")]
    internal static class PlacementTool
    {
        private static Vector3 origin;
        private static Quaternion rotation;
        private static bool captured;

        private static void Postfix()
        {
            new Terminal.ConsoleCommand("yadm_offset", "origin | floor/exit here [yaw] | floor/exit <blueprint line>", Run, isCheat: true);
        }

        private static ZNetView Hovered(Player player) => player.GetHoverObject()?.GetComponentInParent<ZNetView>();

        private static bool Named(ZNetView view, string name) =>
            view.gameObject.name == name || view.gameObject.name == name + "(Clone)";

        private static void Run(Terminal.ConsoleEventArgs args)
        {
            Player player = Player.m_localPlayer;
            if (player == null || !ZNet.instance.LocalPlayerIsAdminOrHost()) return;
            if (args.Length == 2 && args[1] == "origin")
            {
                var view = Hovered(player);
                if (view == null || (!Named(view, "DungeonEntrance") && !Named(view, "blackmarble_tile_floor_2x2")))
                { args.Context.AddString("Look at the interior DungeonEntrance or original entrance placeholder."); return; }
                origin = view.transform.position - Vector3.up * 2f;
                rotation = view.transform.rotation;
                captured = true;
                args.Context.AddString("Arena marker frame captured.");
                return;
            }
            if (!captured || (args.Length != 3 && args.Length != 4) || (args[1] != "floor" && args[1] != "exit"))
            {
                args.Context.AddString("yadm_offset origin | yadm_offset floor/exit here | yadm_offset floor/exit <blueprint line>");
                return;
            }
            Vector3 pivot;
            Quaternion yaw;
            if (args[2] == "here")
            {
                pivot = player.transform.position;
                float localYaw = 0f;
                if (args.Length == 4 && !float.TryParse(args[3], NumberStyles.Float, CultureInfo.InvariantCulture, out localYaw)) return;
                yaw = rotation * Quaternion.Euler(0f, localYaw, 0f);
            }
            else
            {
                if (args.Length != 3) return;
                var view = Hovered(player);
                if (view == null || !int.TryParse(args[2], out int line) || line < 1) return;
                string path = Path.Combine(Locations.AssetsRoot, "Arena", args[1] == "floor" ? "ArenaDungeonFloor.blueprint" : "ArenaDungeonExit.blueprint");
                string[] lines = File.ReadAllLines(path);
                if (line > lines.Length) return;
                string[] fields = lines[line - 1].Split(';');
                if (fields.Length < 9 || view.GetZDO() == null || !view.GetZDO().IsValid() ||
                    !Named(view, fields[0]))
                { args.Context.AddString("Hover a matching original component piece; use its exact blueprint line number."); return; }
                float Read(int i) => float.Parse(fields[i], CultureInfo.InvariantCulture);
                var local = new Vector3(Read(2), Read(3), Read(4));
                var localRotation = new Quaternion(Read(5), Read(6), Read(7), Read(8));
                yaw = view.transform.rotation * Quaternion.Inverse(localRotation);
                pivot = view.transform.position - yaw * local;
            }
            Vector3 offset = Quaternion.Inverse(rotation) * (pivot - origin);
            Vector3 angles = (Quaternion.Inverse(rotation) * yaw).eulerAngles;
            string prefix = args[1] == "floor" ? "Floor" : "Exit";
            string N(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);
            args.Context.AddString($"{prefix}X = {N(offset.x)}\n{prefix}Z = {N(offset.z)}\n{prefix}Y = {N(offset.y)}\n{prefix}Yaw = {N(angles.y)}");
            args.Context.AddString($"EWP pos: {N(offset.x)}, {N(offset.z)}, {N(offset.y)}; rot: {N(angles.y)}, {N(angles.x)}, {N(angles.z)}");
            if (Mathf.Abs(Mathf.DeltaAngle(angles.x, 0f)) > 0.5f || Mathf.Abs(Mathf.DeltaAngle(angles.z, 0f)) > 0.5f)
                args.Context.AddString("Warning: pitch/roll differ; confirm the matching piece and capture rotation.");
        }
    }
}
