using BepInEx;
using BepInEx.Logging;
using System;
using UnityEngine;
using System.Security.Permissions;
using System.Security;
using Mono.Cecil.Cil;
using MonoMod.Cil;
using MonoMod.RuntimeDetour;
using System.Runtime.CompilerServices;
using IL.MoreSlugcats;
using MoreSlugcats;
using System.Collections.Generic;
using Watcher;
using static MonoMod.InlineRT.MonoModRule;
using static Watcher.BigSandGrubGraphics;
using System.Numerics;
using RWCustom;
using HUD;
using System.Threading;
using System.ComponentModel;
using Menu;

#pragma warning disable CS0618 // Type or member is obsolete
[assembly: SecurityPermission(SecurityAction.RequestMinimum, SkipVerification = true)]
[module: UnverifiableCode]
#pragma warning restore CS0618 // Type or member is obsolete

namespace rotpercentseer
{
    [BepInPlugin(AUTHOR + "." + MOD_ID, MOD_NAME, VERSION)]

    internal class Plugin : BaseUnityPlugin
    {
        public static new ManualLogSource Logger { get; private set; } = null!;

        public const string VERSION = "1.0.5";
        public const string MOD_NAME = "Region Rot Progress";
        public const string MOD_ID = "regionrotprog";
        public const string AUTHOR = "nyapaw";

        private static bool isInit = false;

        private static void RainWorld_OnModsInit(On.RainWorld.orig_OnModsInit orig, RainWorld self)
        {
            orig(self);
            if (isInit) return;
            isInit = true;


            MachineConnector.SetRegisteredOI(AUTHOR + "." + MOD_ID, Options.instance);
            Logger.LogDebug("[nyapaw] rotpercentseer finished setting up remix menu");

            try
            {
                On.Menu.SleepAndDeathScreen.UpdateInfoText += UpdateInfoTextHookSADS;
                On.Menu.FastTravelScreen.UpdateInfoText += UpdateInfoTextHookFTS;
                On.OverWorld.LoadWorld_string_Name_Timeline_bool += ResetHook;

                Logger.LogMessage("rotpercentseer is running!");
            }
            catch (Exception ex)
            {
                Logger.LogError(ex);
            }
        }

        public static Dictionary<string, float> rotPercentMemo = new Dictionary<string, float>();
        public static SaveState? currentSaveState = null;

        public static void ResetHook(On.OverWorld.orig_LoadWorld_string_Name_Timeline_bool orig, OverWorld self, string worldName, SlugcatStats.Name playerCharacterNumber, SlugcatStats.Timeline time, bool singleRoomWorld)
        {
            rotPercentMemo.Clear();
            orig(self, worldName, playerCharacterNumber, time, singleRoomWorld);
        }

        public static Action<float[], RegionState, HashSet<AbstractRoom>, AbstractRoom>? countRoomNeighbors = 
        (totalInfectableRoomCounter, regionState, visited, startingRoom) =>
        {
            World? world = regionState.world;
            if (world == null)
            {
                Logger.LogError("World does not exist here in the regionState for some reason.");
                return;
            }

            for (int j = 0; j<startingRoom.connections.Length; j++)
            {
                if (startingRoom.connections[j] >= 0)
                {
                    AbstractRoom? foundAbstractRoom = world.GetAbstractRoom(startingRoom.connections[j]);
                    if (foundAbstractRoom != null && !visited.Contains(foundAbstractRoom))
                    {
                        visited.Add(foundAbstractRoom);
                        totalInfectableRoomCounter[0] += 1.0f;

                        if (countRoomNeighbors != null)
                            countRoomNeighbors(totalInfectableRoomCounter, regionState, visited, foundAbstractRoom);
                        else
                            Logger.LogError("countRoomNeighbors does not exist here for some reason.");
                    }
}
            }
        };

        public static string Map_Rot_Append(HUD.HUD hud, string region_string, string map_name, Watcher.WarpMap map) {
            SaveState saveState = map.GetSaveState();
            if (currentSaveState != saveState) {
                rotPercentMemo.Clear();
            }
            currentSaveState = saveState;

            float value = 0.0f;
            if (rotPercentMemo.TryGetValue(region_string, out value))
            {
                if (value == -1f)
                {
                    return map_name + " (rot immune)";
                }
                else if (value == -2f)
                {
                    return map_name + " (100% rotted)";
                }

                return map_name + $" ({value.ToString("0.00")}% rotted)";
            }

            Region region = map.FindRegion(region_string);
            Map.MapData mapData = map.mapData;

            if (saveState != null && region != null && mapData != null && region.numberOfRooms > 0)
            {
                float rotTotal = 0.0f;

                bool rot_resistant = Region.HasSentientRotResistance(region_string.ToLowerInvariant());
                if (rot_resistant && Region.IsSentientRotRegion(region_string.ToLowerInvariant())) {
                    rotPercentMemo.Add(region_string, -2f);
                    return map_name + $" (100% rotted)";
                }
                else if (rot_resistant)
                {
                    rotPercentMemo.Add(region_string, -1f);
                    return map_name + $" (rot immune)";
                }

                RegionState? regionState = saveState.regionStates[region.regionNumber];
                Logger.LogDebug($"Attempting to load regionState for {region_string}");

                Action loadWorld = () =>
                {
                    WorldLoader worldLoader = new WorldLoader(null, hud.rainWorld.progression.PlayingAsSlugcat, SlugcatStats.SlugcatToTimeline(hud.rainWorld.progression.PlayingAsSlugcat), singleRoomWorld: false, region.name, region, hud.rainWorld.setup, WorldLoader.LoadingContext.FASTTRAVEL);
                    worldLoader.NextActivity();
                    while (!worldLoader.Finished)
                    {
                        worldLoader.Update();
                        Thread.Sleep(1);
                    }

                    Logger.LogDebug($"RegionState loaded for {region_string}");
                    regionState = new RegionState(saveState, worldLoader.ReturnWorld());
                    saveState.regionStates[region.regionNumber] = regionState;
                };

                if (regionState == null)
                {
                    loadWorld();
                } else if (regionState.world == null)
                {
                    if (hud.rainWorld.processManager.currentMainLoop is RainWorldGame rainWorldGame)
                    {
                        World _world = rainWorldGame.overWorld.activeWorld;
                        regionState.world = _world;
                    }

                    if (regionState.world == null)
                    {
                        loadWorld();
                    }
                }

                float[] totalInfectableRoomCounter = [0.0f];
                Dictionary<string, RegionState.SentientRotState> rottedRoomsDict = regionState.sentientRotProgression;
                HashSet<AbstractRoom> visited = new HashSet<AbstractRoom>();

                World? world = regionState.world;
                if (world == null)
                {
                    Logger.LogError("World does not exist here in the regionState for some reason.");
                    rotPercentMemo.Add(region_string, -2147483648);
                    return map_name;
                }

                Logger.LogDebug($"Starting to find room for {region_string}.");

                foreach (KeyValuePair<string, RegionState.SentientRotState> item in rottedRoomsDict)
                {
                    AbstractRoom? foundAbstractRoom = world.GetAbstractRoom(item.Key);
                    if (foundAbstractRoom == null)
                        continue;

                    totalInfectableRoomCounter[0] = 1.0f;
                    visited.Add(foundAbstractRoom);

                    Logger.LogDebug($"Room {item.Key} found. Proceeding to count contiguous rooms");

                    if (countRoomNeighbors != null)
                        countRoomNeighbors(totalInfectableRoomCounter, regionState, visited, foundAbstractRoom);
                    else
                        Logger.LogError("countRoomNeighbors does not exist here for some reason. (2)");

                    break;
                }
                float totalInfectableRooms = totalInfectableRoomCounter[0];

                Logger.LogDebug($"totalInfectableRooms value for {region_string} is {totalInfectableRooms}");

                foreach (KeyValuePair<string, RegionState.SentientRotState> roomRotData in rottedRoomsDict)
                {
                    if (roomRotData.Value != null)
                    {
                        float rotAmount = roomRotData.Value.rotIntensity;
                        rotTotal += rotAmount;
                    }
                }

                value = totalInfectableRooms == 0.0f ? 0 : rotTotal / totalInfectableRooms * 100;
                rotPercentMemo.Add(region_string, value);
                Logger.LogDebug($"[nyapaw] rotpercentseer: The region {region_string} rot percent is {value}");

                return map_name + $" ({value.ToString("0.00")}% rotted)";
            }

            return map_name;
        }

        public static string UpdateInfoTextHookSADS(On.Menu.SleepAndDeathScreen.orig_UpdateInfoText orig, Menu.SleepAndDeathScreen self) {
            string map_name = orig(self);

            if (!self.RevealMap)
                return map_name;
            Watcher.WarpMap map = self.hud.warpMap;
            if (map is null)
                return map_name;

            if (!ModManager.Watcher || !Options.isEnabled.Value || self.mapData.type != HUD.Map.MapType.WarpLinks)
            {
                return map_name;
            }

            for (int i = 0; i < map.warpRegionIcons.Count; i++)
            {
                if (map.warpRegionIcons[i].Selected)
                {
                    if (!map.warpRegionIcons[i].visited)
                    {
                        return map_name;
                    }
                    return Map_Rot_Append(self.hud, map.warpRegionIcons[i].region, map_name, map);
                }
            }

            return map_name;
        }

        public static string UpdateInfoTextHookFTS(On.Menu.FastTravelScreen.orig_UpdateInfoText orig, Menu.FastTravelScreen self)
        {
            string map_name = orig(self);

            if (!self.RevealMap)
                return map_name;
            Watcher.WarpMap map = self.hud.warpMap;
            if (map is null)
                return map_name;

            if (!ModManager.Watcher || !Options.isEnabled.Value || self.mapData.type != HUD.Map.MapType.WarpLinks)
            {
                return map_name;
            }

            for (int i = 0; i < map.warpRegionIcons.Count; i++)
            {
                if (map.warpRegionIcons[i].Selected)
                {
                    if (!map.warpRegionIcons[i].visited)
                    {
                        return map_name;
                    }
                    return Map_Rot_Append(self.hud, map.warpRegionIcons[i].region, map_name, map);
                }
            }

            return map_name;
        }

        public void OnEnable()
        {
            Logger = base.Logger;
            Logger.LogDebug("[nyapaw] rotpercentseer has started.");

            On.RainWorld.OnModsInit += RainWorld_OnModsInit;
        }
    }
}
