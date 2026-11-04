using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "GameData/Item/Alchemy Recipe")]
public class AlchemyRecipeSO : ScriptableObject
{
    public int id;
    public bool isFreeAlchemy;
    [Range(0, 1)] public float minimumEffectMultiplier = 0.9f;
    [Range(1, 2)] public float maximumEffectMultiplier = 1.1f;
    public int[] toleranceByGrade = { 1, 2, 4, 6, 9, 13, 18 };
    public string recipeName;
    public ConsumableDefinitionSO result;
    public List<CraftingMaterialRequirement> ingredients = new();
    public AlchemyPropertyEffect requiredEffect = AlchemyPropertyEffect.Regeneration;
    public AlchemyPropertyEffect requiredSecondaryEffect;
    [Range(0, 1)] public float primaryRecoveryMultiplier = 1;
    [Min(0)] public int goldCost = 20;
    [Min(0)] public int minimumIntelligence;
    [Min(0.01f)] public float hpPerStrength = 2;
    [Min(0.01f)] public float staminaPerStrength = 0.25f;
    [Min(0.01f)] public float mentalityPerStrength = 0.25f;
    [Range(0, 1)] public float secondaryRecoveryMultiplier = 0.5f;
    [Min(1)] public float maximumRecoveryStrength = 64;
    [Range(0, 1)] public float boostPerStrength = 0.02f;
    [Range(0, 0.5f)] public float maxRecoveryModifier = 0.5f;
    [Min(0)] public float corrosionPerStrength = 0.5f;
    [Min(0)] public float poisonPerStrength = 0.25f;
    [Min(1)] public int minimumPoisonStrength = 4;
    [Range(1, 10)] public int poisonRounds = 3;
    [Min(0)] public float resourceLossPerStrength = 0.125f;
    [Min(1)] public int baseTolerance = 6;
    [Min(0)] public float tolerancePerRecoveryStrength = 0.25f;
    [Min(0)] public float tolerancePerPropertyStrength = 0.5f;
    [Min(1)] public int minimumTolerance = 2;
    [Min(1)] public int maximumTolerance = 30;
    [Range(0, 1)] public float maximumUpgradeChance = 0.2f;
}
