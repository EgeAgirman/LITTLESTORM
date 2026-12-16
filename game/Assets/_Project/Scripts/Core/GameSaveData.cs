using System;
using System.Collections.Generic;
using LittleStorm.Data;
using UnityEngine;

namespace LittleStorm.Core
{
    [Serializable]
    public class GameSaveData
    {
        public string islandId = "Island_01";
        public Vector3 safeRespawnPosition;
        public bool hasSafeRespawn;

        public bool hasPlayerPosition;
        public Vector3 playerPosition;
        public float playerYaw;

        public List<ResourceAmountEntry> carriedResources = new();
        public List<ZoneSaveEntry> zones = new();
        public List<StationSaveEntry> stations = new();
        public List<UpgradeSaveEntry> upgrades = new();
        public List<string> activeLightTowerIds = new();

        public int islandCoreStage;
        public bool islandCoreAwakened;

        public List<int> repairedBiomeIndices = new();
        public List<int> rescuedMasterIndices = new();

        public List<StringResourceAmountEntry> dynamicResources = new();
        public int axeLevel = 1;
        public int pickaxeLevel = 1;
        public int highestUnlockedBiomeIndex = 0;
        public int highestSpawnedOrderIndex = -1;

        public int runicHealthLevel;
        public int runicAttackLevel;
        public List<string> completedRunicAltarIds = new();
        public string activeRunicAltarId;
        public int activeRunicQuestType;
        public int activeRunicQuestProgress;
        public int activeRunicQuestTarget;
    }

    [Serializable]
    public struct StringResourceAmountEntry
    {
        public string resourceId;
        public int amount;
    }

    [Serializable]
    public struct ResourceAmountEntry
    {
        public ResourceType resourceType;
        public int amount;
    }

    [Serializable]
    public class ZoneSaveEntry
    {
        public string zoneId;
        public bool isUnlocked;
        public List<ResourceAmountEntry> deliveredResources = new();
    }

    [Serializable]
    public class StationSaveEntry
    {
        public string stationId;
        public bool isBuilt;
        public int inputBuffer;
        public int outputBuffer;
    }

    [Serializable]
    public struct UpgradeSaveEntry
    {
        public string upgradeId;
        public int level;
    }
}
