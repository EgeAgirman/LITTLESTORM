using UnityEngine;

namespace LittleStorm.Data
{
    [CreateAssetMenu(fileName = "Station_", menuName = "LittleStorm/Data/Station Definition")]
    public class StationDefinition : ScriptableObject
    {
        [Header("Identity")]
        public string stationId;
        public string displayName;
        public StationKind kind = StationKind.AutoHarvester;

        [Header("Production / Conversion")]
        public ResourceDefinition inputResource;
        [Min(0)] public int inputCostPerCycle = 1;
        public ResourceDefinition outputResource;
        [Min(1)] public int outputAmountPerCycle = 1;
        [Min(0.5f)] public float cycleDuration = 4f;

        [Header("Storage Limits (Diegetic Feedback)")]
        [Min(1)] public int maxInputBuffer = 10;
        [Min(1)] public int maxOutputBuffer = 12;
        public bool requiresSafeEnergyZone;
    }
}
