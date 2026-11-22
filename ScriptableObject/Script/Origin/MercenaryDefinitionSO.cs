using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "GameData/Mercenary Definition")]
public class MercenaryDefinitionSO : ScriptableObject
{
    public int id;
    public string templateName;

    public OriginDefinitionSO baseOrigin;

    [Header("Random Identity")]
    public MercenaryIdentityPoolData identityPool = new();

    [Header("Fixed Additions")]
    public List<int> fixedTraitIds = new();
    public List<int> fixedSkillUids = new();
    public List<EquipmentSpawnData> fixedEquipments = new();

    [Header("Trait Generation")]
    public TraitGenerationData traitGeneration = new();

    [Header("Random Skill")]
    public List<int> randomSkillPool = new();
    public int randomSkillCount;
    [Range(0, 100)] public int randomSkillChance = 100;
    [Range(0, 100)] public int additionalRandomSkillChance = 100;

    [Header("Random Equipment")]
    public List<EquipmentSpawnData> randomEquipmentPool = new();
    public int randomEquipmentCount;

    [Header("Level")]
    public int minLevelOffset;
    public int maxLevelOffset = 2;

    [Header("Initial Belonging")]
    [Range(0, 100)] public int minInitialBelonging;
    [Range(0, 100)] public int maxInitialBelonging = 30;
}
