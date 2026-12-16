using BepInEx;
using HarmonyLib;
using Jotunn.Managers;
using Jotunn.Utils;

namespace ValeriusYADM
{
    [BepInPlugin(ModIdentity.Guid, ModIdentity.Name, ModIdentity.Version)]
    [BepInDependency(Jotunn.Main.ModGuid)]
    [BepInDependency("valerius.locationgenerator")]
    [BepInDependency("valerius.uicomponents")]
    [BepInDependency("PrefabBaker", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("expand_world_prefabs", BepInDependency.DependencyFlags.SoftDependency)]
    [NetworkCompatibility(CompatibilityLevel.EveryoneMustHaveMod, VersionStrictness.Patch)]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal static BepInEx.Logging.ManualLogSource Log { get; private set; }
        private Harmony harmony;
        private bool preparing, blueprintsReady;

        private void Awake()
        {
            Log = Logger;
            EwpScripts.Install();
            harmony = new Harmony(ModIdentity.Guid);
            harmony.PatchAll();
            PrefabManager.OnVanillaPrefabsAvailable += PrepareBlueprints;
            ZoneManager.OnVanillaLocationsAvailable += RegisterLocations;
        }

        private void PrepareBlueprints()
        {
            if (preparing || blueprintsReady) return;
            preparing = true;
            Baking.Prepare(() =>
            {
                if (this == null) return;
                EwpBlueprints.Install(harmony);
                blueprintsReady = true;
                preparing = false;
                RegisterLocations();
            });
        }

        private void RegisterLocations()
        {
            // The new blueprint API validates networked prefabs against ZNetScene.
            if (blueprintsReady && ZNetScene.instance != null) Locations.Register();
        }

        private void OnDestroy()
        {
            PrefabManager.OnVanillaPrefabsAvailable -= PrepareBlueprints;
            ZoneManager.OnVanillaLocationsAvailable -= RegisterLocations;
            harmony?.UnpatchSelf();
        }
    }
}
