using UnityEngine;

namespace LittleStorm.Data
{
    [CreateAssetMenu(fileName = "Resource_", menuName = "LittleStorm/Data/Resource Definition")]
    public class ResourceDefinition : ScriptableObject
    {
        [Header("Identity")]
        public ResourceType type;
        public string displayName;
        public HarvestToolType requiredTool = HarvestToolType.Axe;
        public Color accentColor = Color.white;
        public Sprite icon;

        [Header("Visual Stack")]
        public GameObject stackItemPrefab;
        public Vector3 stackItemScale = new Vector3(0.42f, 0.18f, 0.42f);
        public float stackHeightOffset = 0.20f;

        [Header("Balance")]
        [Min(1)] public int carryWeight = 1;
        public bool isHighRiskResource;
    }
}
