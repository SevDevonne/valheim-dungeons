using BepInEx;
using ValeriusYADM.DungeonSystem;
using ValeriusYADM.EWP;
using HarmonyLib;
using Jotunn.Managers;
using Jotunn.Utils;

namespace ValeriusYADM
{
    [BepInPlugin(ModIdentity.Guid, ModIdentity.Name, ModIdentity.Version)]
    [BepInDependency(Jotunn.Main.ModGuid)]
    [BepInDependency("valerius.locationgenerator")]
    [BepInDependency("valerius.uicomponents")]
    [BepInDependency("expand_world_prefabs")]
    [NetworkCompatibility(CompatibilityLevel.EveryoneMustHaveMod, VersionStrictness.Patch)]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal static BepInEx.Logging.ManualLogSource Log { get; private set; }
        private Harmony harmony;

        private void Awake()
        {
            Log = Logger;
            try { Locations.Load(); }
            catch (System.Exception ex)
            {
                Log.LogError("Cannot load dungeon definitions: " + ex);
                return;
            }
            Integration.InstallScripts();

            harmony = new Harmony(ModIdentity.Guid);
            harmony.PatchAll();

            PrefabManager.OnVanillaPrefabsAvailable += RegisterBlueprints;
            ZoneManager.OnVanillaLocationsAvailable += RegisterLocations;
        }

        private void RegisterBlueprints()
        {
            Integration.Install(harmony);
            RegisterLocations();
        }

        private void RegisterLocations()
        {
            if (Integration.IsInstalled && ZNetScene.instance != null)
                Locations.Register();
        }

        private void OnDestroy()
        {
            PrefabManager.OnVanillaPrefabsAvailable -= RegisterBlueprints;
            ZoneManager.OnVanillaLocationsAvailable -= RegisterLocations;
            harmony?.UnpatchSelf();
        }
    }
}