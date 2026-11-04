using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

[Serializable]
public class MaterialPropertyData
{
    public int propertyId;
    public int strength;
}

[Serializable]
public class MaterialInstanceData
{
    public int version = 1;
    public int tier = 1;
    public EquipmentRarity rarity;
    public List<MaterialPropertyData> properties = new();

    public static MaterialInstanceData FromSlot(InventorySlotData slot, MaterialDefinitionSO definition)
    {
        if (slot?.material != null) return slot.material;
        var data = Create(definition);
        var legacy = definition?.legacyVariants?.Find(v => v != null && v.itemUid == slot?.itemUid);
        if (data != null && legacy != null) data.rarity = legacy.rarity;
        return data;
    }

    public static InventorySlotData NormalizeSlot(InventorySlotData slot)
    {
        if (slot == null || slot.IsGeneratedEquipment() || slot.IsMonsterEssence() || slot.IsSkillBook() || slot.potion != null ||
            GameDataRegistry.Instance?.GetItem(slot.itemUid) is not MaterialDefinitionSO definition) return slot;
        slot.material = FromSlot(slot, definition);
        if (slot.material.tier != definition.tier)
            definition = GameDataRegistry.Instance.items.Find(i => i is MaterialDefinitionSO m &&
                m.materialCategory == definition.materialCategory && m.tier == slot.material.tier) as MaterialDefinitionSO ?? definition;
        slot.itemUid = definition.uid;
        return slot;
    }

    public MaterialInstanceData Clone() => new MaterialInstanceData
    {
        version = version, tier = tier, rarity = rarity,
        properties = (properties ?? new List<MaterialPropertyData>()).Where(p => p != null)
            .Select(p => new MaterialPropertyData { propertyId = p.propertyId, strength = p.strength }).ToList()
    };

    public string StackKey() => $"{version}:{tier}:{(int)rarity}:" + string.Join(";",
        (properties ?? new List<MaterialPropertyData>()).Where(p => p != null)
        .OrderBy(p => p.propertyId).ThenBy(p => p.strength).Select(p => $"{p.propertyId}:{p.strength}"));

    public static MaterialInstanceData Create(MaterialDefinitionSO definition, IEnumerable<TraitRuntimeData> traits = null,
        bool externalReward = false, EquipmentRarity? rarity = null)
    {
        if (definition == null) return null;
        var result = new MaterialInstanceData { tier = definition.tier, rarity = rarity ?? definition.rarity };
        foreach (var entry in definition.defaultProperties)
            if (entry?.property != null && (entry.property.allowedCategories & definition.materialCategory) != 0)
                result.Add(entry.property.id, entry.strength);
        if (traits != null && GameDataRegistry.Instance != null)
            foreach (var runtime in traits)
            {
                var trait = runtime != null ? GameDataRegistry.Instance.GetTrait(runtime.traitId) : null;
                if (trait == null) continue;
                foreach (var entry in trait.materialInheritance)
                    if (entry?.property != null && (entry.categories & definition.materialCategory) != 0 &&
                        (entry.property.allowedCategories & definition.materialCategory) != 0)
                        result.Add(entry.property.id, trait.canGradeUp ? runtime.point : entry.fixedStrength);
            }
        if (definition.generateAlchemyProperties && externalReward && GameDataRegistry.Instance != null)
        {
            if (definition.materialCategory == MaterialCategory.Catalyst)
                result.properties.Clear();
            foreach (var property in result.properties)
            {
                var effect = GameDataRegistry.Instance.GetMaterialProperty(property.propertyId)?.alchemyEffect;
                if (effect == AlchemyPropertyEffect.Regeneration || effect == AlchemyPropertyEffect.Vitality || effect == AlchemyPropertyEffect.Awakening)
                    property.strength = Mathf.Clamp(property.strength + (1 << (int)result.rarity) - 1, 1, 64);
            }
            if (definition.materialCategory == MaterialCategory.Blood || definition.materialCategory == MaterialCategory.Herb)
            {
                var tolerance = GameDataRegistry.Instance.materialProperties.Find(p => p != null && p.alchemyEffect == AlchemyPropertyEffect.Tolerance);
                if (tolerance != null)
                {
                    int roll = UnityEngine.Random.Range(0, 100);
                    int grade = Mathf.Clamp(5 - definition.tier + (roll < 80 ? 0 : roll < 98 ? 1 : 2), 0, 6);
                    result.Add(tolerance.id, 1 << grade);
                }
            }
            var candidates = (definition.additionalAlchemyProperties ?? new List<MaterialPropertyDefinitionSO>())
                .Where(p => p != null && (p.allowedCategories & definition.materialCategory) != 0 &&
                    !result.properties.Exists(existing => existing.propertyId == p.id)).Distinct().ToList();
            int count = definition.materialCategory == MaterialCategory.Catalyst ? UnityEngine.Random.Range(1, 3) :
                (UnityEngine.Random.value < 0.35f ? 1 : 0);
            for (int i = 0; i < count && candidates.Count > 0; i++)
            {
                int index = UnityEngine.Random.Range(0, candidates.Count);
                int grade = Mathf.Clamp(definition.tier - 1 + (int)result.rarity, 0, 6);
                result.Add(candidates[index].id, 1 << UnityEngine.Random.Range(0, grade + 1));
                candidates.RemoveAt(index);
            }
        }
        if (definition.generateForgeProperties && externalReward && GameDataRegistry.Instance != null)
        {
            var candidates = (definition.additionalForgeProperties ?? new List<MaterialPropertyDefinitionSO>())
                .Where(p => p != null && (p.allowedCategories & definition.materialCategory) != 0 &&
                    !result.properties.Exists(existing => existing.propertyId == p.id)).Distinct().ToList();
            int existingCount = result.properties.Count(p => definition.additionalForgeProperties?.Exists(d => d != null && d.id == p.propertyId) == true);
            float chance = 0.2f + 0.15f * Mathf.Clamp((int)result.rarity, 0, 4);
            int count = UnityEngine.Random.value < chance ? (UnityEngine.Random.value < 0.2f ? 2 : 1) : 0;
            count = Mathf.Min(count, Mathf.Max(0, 2 - existingCount));
            for (int i = 0; i < count && candidates.Count > 0; i++)
            {
                int index = UnityEngine.Random.Range(0, candidates.Count);
                int maxGrade = Mathf.Clamp(definition.tier - 1 + (int)result.rarity, 0, 6);
                result.Add(candidates[index].id, 1 << UnityEngine.Random.Range(0, maxGrade + 1));
                candidates.RemoveAt(index);
            }
        }
        result.properties.Sort((a, b) => a.propertyId.CompareTo(b.propertyId));
        return result;
    }

    private void Add(int id, int strength)
    {
        var existing = properties.Find(p => p.propertyId == id);
        strength = Mathf.Clamp(strength, 1, 64);
        if (existing == null) properties.Add(new MaterialPropertyData { propertyId = id, strength = strength });
        else existing.strength = Mathf.Max(existing.strength, strength);
    }
}

[Serializable]
public class GeneratedPotionData
{
    public int version = 1;
    public int recipeId;
    public TraitGrade grade;
    public string generatedName;
    public bool hasQuality;
    public int qualityPercent;
    public int poisonCure;
    public string QualityText => hasQuality ? $"품질 {qualityPercent}%" : "품질 미산정";
    public string EffectName => (hpRecovery > 0 ? 1 : 0) + (staminaRecovery > 0 ? 1 : 0) +
        (mentalityRecovery > 0 ? 1 : 0) + (poisonCure > 0 ? 1 : 0) > 1
        ? poisonCure > 0 ? "해독 복합제" : "복합 회복제"
        : hpRecovery > 0 ? "생명력 회복제" : staminaRecovery > 0 ? "활력 회복제" : mentalityRecovery > 0 ? "정신력 회복제" : "해독제";
    public int hpRecovery, staminaRecovery, mentalityRecovery;
    public int hpLoss, staminaLoss, mentalityLoss;
    public int poisonDamage, poisonRounds;
    public int poisonStacks;
    public int toleranceGain;
    public List<MaterialPropertyData> residualProperties = new();
    public GeneratedPotionData Clone()
    {
        var copy = (GeneratedPotionData)MemberwiseClone();
        copy.residualProperties = (residualProperties ?? new List<MaterialPropertyData>()).Where(p => p != null)
            .Select(p => new MaterialPropertyData { propertyId = p.propertyId, strength = p.strength }).ToList();
        return copy;
    }
    public string StackKey() => JsonUtility.ToJson(this);
}

[Serializable]
public class PotionPoisonData
{
    public int damage;
    public int rounds;
    public int stack;
    public string sourceCharacterId;
    public PotionPoisonData Clone() => (PotionPoisonData)MemberwiseClone();
}
