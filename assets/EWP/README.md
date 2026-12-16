# Arena encounter prototype

Incremental patch over YADM_Arena_Entrance_Patch_NoGuard.zip. Extract at the YADM project root, retain the already-added assembly_guiutils.dll reference, build, and deploy to all peers. Replace the host's active `BepInEx/config/expand_world/expand_prefabs_yadm_arena.yaml` with this version. Keep the obsolete probe YAML empty or remove it. Restart the game/server. Existing tagged Arena entrances are repaired when a player approaches the exterior (within 180 m, checked every five seconds). No new Arena generation is required if the existing interior is present at the previously generated transform. The pairing rule now passes a comma-delimited X,Z,Y vector; the generic EntranceTravel.cs is unchanged.

## Encounter

EWP owns generation, the `arena.dungeon` marker, the sign, state, spawn counts, native destruction notifications, and component removal/restoration. The marker is spawned 2 m below the interior entrance. The sign is spawned 2 m to the right of the overworld entrance; placement is provisional. Interact with the sign to choose difficulty or reset. All requests are server-routed and checked against the sign's proximity and an empty interior. Selecting a difficulty resets the dungeon. Levels 1, 2, and 3 are written to the creature's vanilla `level` field at spawn, corresponding to 0, 1, and 2 stars. CLLC interaction is not yet verified.

| Stage | Meaning |
| --- | --- |
| 0 | Ready; a player must move at least 20 m horizontally from the entrance. |
| 1 | Three Greylings; remaining=3, decremented by tagged destruction events. |
| 2 | First Troll pending; spawn near the next nearby living player. |
| 3 | First Troll active. |
| 4 | Collapse floor. |
| 5 | Wait at least 3 game seconds and until no tagged floor pieces remain, then spawn second Troll. |
| 6 | Second Troll active. |
| 7 | Remove tagged exit pieces. |
| 8 | Complete; no further spawns. |
| 9 | Reset/initialization pending; restore missing components and return to ready. |

Enemy offsets are about 3 m from the selected player. Enemy death routing uses the marker's actual world coordinates, wave number, and persisted run counter. Native destruction events are used for the prototype; an admin deleting a tagged enemy can also count as a defeat. Reset removes only tagged encounter enemies and restores absent tagged geometry; no permanent interior, entrances, gravestones, or ordinary creatures are deleted. It does not restore partial groups. Geometry membership is currently component tag plus a spatial scope (180 m horizontal, 200 m vertical), appropriate for the current one-Arena manifest. It is not a claim of overlapping-instance isolation. The empty-dungeon check uses the same bounds. The local YAML tests use the supplied EWP 1.70 DLL, not a runtime simulation.

## Calibrating the floor and exit

The supplied captures use different coordinate frames. Geometry is disabled by default so incorrect zero offsets never generate misplaced components. The encounter-only prototype can run without them, but stay on safe permanent geometry; the actual collapsible floor will be absent. Enable geometry only after measuring the transforms.

In the original unbaked development dungeon, where the floor and exit still exist:

1. Look at the upper interior DungeonEntrance (or the original 2x2 marble entrance placeholder). Run `yadm_offset origin` with devcommands enabled. The tool captures the exact marker reference frame, 2 m below the selected entrance, with its rotation.
2. For the floor, look at the `StartPlatform` that belongs to the floor capture (unique in ArenaDungeonFloor.blueprint, line 212), and run `yadm_offset floor 212`.
3. For the exit, look at a known corresponding original exit piece and use its physical blueprint line number. The original ArenaDungeonExit.blueprint has six iron walls on lines 14–19 and two vines on lines 20–21. The larger vine (scale 1.95) is line 20, and the smaller (1.45) is line 21. For example, hover the larger vine and run `yadm_offset exit 20`. Matching the exact original piece is important; prefab name alone cannot identify repeated pieces. Both commands compute the component pivot and yaw by removing the selected piece's captured local transform, then transforming into the marker frame. The printed values are in EWP X,Z,Y order. A pitch/roll warning indicates a possible wrong reference; do not treat a warned result as a verified yaw-only transform.
4. Alternatively, `yadm_offset floor here [yaw]` or `yadm_offset exit here [yaw]` prints an approximate component pivot at your current player position (relative yaw defaults to zero). This is useful for arbitrary placements, but not an exact capture reconstruction.
5. Copy the printed FloorX/Z/Y/Yaw and ExitX/Z/Y/Yaw values to `[YADMArena]` in `BepInEx/config/expand_world_prefabs.cfg`, set `Geometry = true`, and reload/restart. If editing the defaults in YAML instead, remember existing config values take precedence. Select Reset Arena at the exterior sign with the dungeon empty. A configured reset spawns the floor and exit if their tagged groups are absent. A second reset should not duplicate them.

The component tags are appended at private EWP blueprint read time to all resolved records, including Baker's root and retained dynamic objects. No original blueprint or Baker cache is modified, and no entrance preservation guard is reintroduced. The existing private blueprint loader, entrance interaction, health protection, Location Generator, and managed bake identities are otherwise unchanged.

## Source layout

- `src/Arena/ArenaEvents.cs`: server-side custom-event bridge, bounded nearby player checks, sign request RPC, occupancy check.
- `src/Arena/ArenaMenu.cs`: tagged-sign interaction and three-level IMGUI menu.
- `src/Arena/PlacementTool.cs`: admin-only coordinate calculator.
- `src/Arena/ComponentTags.cs`: preserve encoded ZDO data while adding component membership.
- `src/EwpBlueprints.cs`: calls component tagging only for the resolved floor and exit.

C# API signatures were inspected against the supplied decompiled Valheim 1.0.31 source and EWP 1.70 binary. The user runtime is 1.0.32; full target reference assemblies and a C# compiler are not available in this environment. Compilation, actual EWP execution, multiplayer, sign clearance, placement alignment, and CLLC behaviour remain unverified. This is a disposable-world prototype; do not apply to a production save without live verification.
