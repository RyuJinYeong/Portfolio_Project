using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "GameData/Monster Role")]
public class MonsterRoleSO : ScriptableObject
{
    public int id;
    public string roleName;

    public MonsterBaseSO baseMonster;

    [Header("Visual Override")]
    [Tooltip("비워두면 Base Monster의 Model Prefab을 사용합니다.")]
    public GameObject modelPrefabOverride;

    public CharacterType characterType = CharacterType.Normal;
    public Personality personality = Personality.Aggressive;
    [Range(1, 5)] public int minGreedTier = 1;
    [Range(1, 5)] public int maxGreedTier = 5;

    [Header("Combat AI")]
    [Range(1, 3)] public int maxQueuedSkills = 1;
    [Range(0f, 1f)] public float concealPreference;
    [Range(0f, 0.5f)] public float resourceReserveRatio = 0.2f;

    public CharacterStats roleStatBonus = new CharacterStats();
    public CharacterSpecialStats roleSpecialStatBonus = new CharacterSpecialStats();
    [Min(1f)] public float healthMultiplier = 1f;
    [Min(1f)] public float attackMultiplier = 1f;

    [Header("Level Growth Weight Override")]
    [Tooltip("비워두면 Base Monster의 가중치를 사용합니다.")]
    public List<StatGrowthWeightData> levelUpStatWeights = new();

    [Header("Usable Physical Attack Attributes")]
    [Tooltip("장비 데이터가 없는 몬스터가 외형상 사용하는 무기에 맞춘 물리 공격 속성입니다.")]
    public List<SkillAttribute> availableAttackAttributes = new();

    public List<int> skillUids = new();

    [Header("Default Counter Skill Pool")]
    public List<int> defaultCounterSkillUids = new() { 3000, 3001, 3002 };

    [Header("Fixed Traits")]
    public List<int> traitIds = new();

    [Header("Traits By Tier")]
    public List<TraitGenerationData> traitsByTier = new();

    [Header("Fixed Equipment")]
    public List<EquipmentSpawnData> equipments = new();

    [Header("Random Equipment Pool")]
    public List<EquipmentSpawnData> randomEquipmentPool = new();
    [Min(0)]
    public int minRandomEquipmentCount;
    [Min(0)]
    public int maxRandomEquipmentCount = 1;

    [Header("Defeat Drop")]
    [Tooltip("소환 몬스터처럼 경험치를 주지 않는 역할에 체크합니다.")]
    public bool suppressExperience;
    [Range(0, 100)]
    public int traitCaptureChance;
    [Range(0, 100)]
    public int equippedItemDropChance;

    public List<MaterialDrop> materialDrops = new();

    public int levelBonus;

    [System.Serializable]
    public class MaterialDrop
    {
        public MaterialCategory category;
        [Range(0, 100)] public int chance;
        [Min(1)] public int minCount = 1;
        [Min(1)] public int maxCount = 1;
        public List<EquipmentRarityWeightData> rarityWeights = new();
    }
}
