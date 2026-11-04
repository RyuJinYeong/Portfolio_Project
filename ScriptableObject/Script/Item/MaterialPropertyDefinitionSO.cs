using System;
using System.Collections.Generic;
using UnityEngine;

[Flags]
public enum MaterialCategory
{
    None = 0, Metal = 1, Wood = 2, Hide = 4, Fiber = 8, Tendon = 16,
    Crystal = 32, Blood = 64, Herb = 128, Catalyst = 256, Stone = 512, Solvent = 1024
}

public enum AlchemyPropertyEffect
{
    None, Regeneration, Acid, Neutralization, EffectBoost, Awakening, Poison,
    Detoxification, Tolerance, Purification, Exhaustion, Confusion, AbsorptionPenalty, Vitality,
    RegenerationSuppression
}

[Serializable]
public class MaterialPropertyAmount
{
    public MaterialPropertyDefinitionSO property;
    [Range(1, 64)] public int strength = 1;
}

[Serializable]
public class MaterialTraitInheritance
{
    public MaterialCategory categories;
    public MaterialPropertyDefinitionSO property;
    [Range(1, 64)] public int fixedStrength = 1;
}

[CreateAssetMenu(menuName = "GameData/Item/Material Property")]
public class MaterialPropertyDefinitionSO : ScriptableObject
{
    public int id;
    public string propertyName;
    [TextArea] public string description;
    public MaterialCategory allowedCategories;
    public AlchemyPropertyEffect alchemyEffect;
    public List<EquipmentAffixDefinitionSO> favoredAffixes = new();
    public List<MaterialAffixCombination> forgeCombinations = new();
}

[Serializable]
public class MaterialAffixCombination
{
    public MaterialPropertyDefinitionSO otherProperty;
    public List<EquipmentAffixDefinitionSO> affixes = new();
}
