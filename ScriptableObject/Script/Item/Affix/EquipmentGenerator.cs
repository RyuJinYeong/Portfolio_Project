using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public static class EquipmentGenerator
{
    public const int CurrentGenerationVersion = 1;

    public static GeneratedEquipmentData Generate(EquipmentDefinitionSO baseEquipment, EquipmentRarity rarity)
        => Generate(baseEquipment, rarity, 0f);

    public static GeneratedEquipmentData Generate(EquipmentDefinitionSO baseEquipment, EquipmentRarity rarity, float qualityBias)
        => Generate(baseEquipment, rarity, qualityBias, false, null, null);

    internal static GeneratedEquipmentData GenerateWithQualityRolls(EquipmentDefinitionSO definition, EquipmentRarity rarity, int rolls)
    {
        var first = Generate(definition, rarity);
        var best = first;
        for (int i = 1; i < Mathf.Clamp(rolls, 1, 3); i++)
        {
            var candidate = Generate(definition, rarity, 0f, false, null, null, first);
            if (candidate.qualityPercent > best.qualityPercent) best = candidate;
        }
        return best;
    }

    internal static GeneratedEquipmentData GenerateCrafted(EquipmentDefinitionSO baseEquipment, float qualityBias,
        EquipmentAffixDefinitionSO prefix, EquipmentAffixDefinitionSO suffix)
    {
        if (baseEquipment == null) return null;
        if (!baseEquipment.canGenerateAffix || baseEquipment.isUnique) prefix = suffix = null;
        if (prefix == null || prefix.affixType != EquipmentAffixType.Prefix ||
            !prefix.CanApplyTo(baseEquipment, EquipmentRarity.Uncommon)) prefix = suffix = null;
        if (suffix != null && (suffix.affixType != EquipmentAffixType.Suffix ||
            !suffix.CanApplyTo(baseEquipment, EquipmentRarity.Rare))) suffix = null;
        var rarity = prefix == null ? EquipmentRarity.Common : suffix == null ? EquipmentRarity.Uncommon : EquipmentRarity.Rare;
        return Generate(baseEquipment, rarity, qualityBias, true, prefix, suffix);
    }

    private static GeneratedEquipmentData Generate(EquipmentDefinitionSO baseEquipment, EquipmentRarity rarity,
        float qualityBias, bool crafting, EquipmentAffixDefinitionSO craftedPrefix, EquipmentAffixDefinitionSO craftedSuffix, GeneratedEquipmentData affixTemplate = null)
    {
        if (baseEquipment == null)
            return null;

        GeneratedEquipmentData generated = CreateBaseGeneratedEquipment(baseEquipment, rarity);

        // Legendary는 수동 설계 장비로 간주하고 랜덤 생성 없이 그대로 사용
        // Affix 랜덤 생성 없이 SO에 입력된 이름/스탯/Trait 그대로 사용한다.
        if (rarity == EquipmentRarity.Legendary)
            return generated;

        bool randomBase = baseEquipment.useRandomBaseStats && !baseEquipment.isUnique;
        if (randomBase)
        {
            generated.statModifiers = EquipmentStatRoller.RollStats(baseEquipment.minBaseStatModifiers,
                baseEquipment.maxBaseStatModifiers, qualityBias);
            generated.specialStatModifiers = EquipmentStatRoller.RollSpecialStats(baseEquipment.minBaseSpecialStatModifiers,
                baseEquipment.maxBaseSpecialStatModifiers, qualityBias);
        }
        ApplyRarityBaseBonus(generated, rarity);
        int baseMultiplier = EquipmentRarityUtility.GetBaseStatBonusPercent(rarity);
        float baseQuality = randomBase ? EquipmentStatRoller.GetQuality(generated.statModifiers,
            EquipmentStatRoller.ScaleStats(baseEquipment.minBaseStatModifiers, baseMultiplier),
            EquipmentStatRoller.ScaleStats(baseEquipment.maxBaseStatModifiers, baseMultiplier),
            generated.specialStatModifiers, baseEquipment.minBaseSpecialStatModifiers,
            baseEquipment.maxBaseSpecialStatModifiers) : -1f;
        generated.qualityPercent = CalculateQuality(generated, baseQuality);
        generated.hasQuality = generated.qualityPercent >= 0;

        if (!baseEquipment.canGenerateAffix || baseEquipment.isUnique)
            return generated;

        if (rarity == EquipmentRarity.Common)
            return generated;

        List<string> nameParts = new List<string>();

        if (EquipmentRarityUtility.HasPrefix(rarity))
        {
            EquipmentAffixDefinitionSO prefix = affixTemplate != null ? GameDataRegistry.Instance.GetEquipmentAffix(affixTemplate.appliedAffixes.Find(a => a.affixType == EquipmentAffixType.Prefix)?.affixId ?? 0) : crafting ? craftedPrefix : RollAffix(baseEquipment, rarity, EquipmentAffixType.Prefix);
            ApplyAffix(generated, prefix, baseEquipment.tier, qualityBias);
            AddNamePart(nameParts, prefix);
        }

        if (EquipmentRarityUtility.HasSuffix(rarity))
        {
            EquipmentAffixDefinitionSO suffix = affixTemplate != null ? GameDataRegistry.Instance.GetEquipmentAffix(affixTemplate.appliedAffixes.Find(a => a.affixType == EquipmentAffixType.Suffix)?.affixId ?? 0) : crafting ? craftedSuffix : RollAffix(baseEquipment, rarity, EquipmentAffixType.Suffix);
            ApplyAffix(generated, suffix, baseEquipment.tier, qualityBias);
            AddNamePart(nameParts, suffix);
        }

        if (!crafting && (affixTemplate != null ? affixTemplate.appliedAffixes.Exists(a => a.affixType == EquipmentAffixType.Special) : ShouldRollSpecial(rarity)))
        {
            EquipmentAffixDefinitionSO special = affixTemplate != null ? GameDataRegistry.Instance.GetEquipmentAffix(affixTemplate.appliedAffixes.Find(a => a.affixType == EquipmentAffixType.Special)?.affixId ?? 0) : RollAffix(baseEquipment, rarity, EquipmentAffixType.Special);
            ApplyAffix(generated, special, baseEquipment.tier, qualityBias);
            AddNamePart(nameParts, special);
        }

        nameParts.Add(baseEquipment.itemName);
        generated.generatedName = string.Join(" ", nameParts);
        generated.qualityPercent = CalculateQuality(generated, baseQuality);
        generated.hasQuality = generated.qualityPercent >= 0;

        return generated;
    }

    private static GeneratedEquipmentData CreateBaseGeneratedEquipment(
        EquipmentDefinitionSO baseEquipment,
        EquipmentRarity rarity)
    {
        GeneratedEquipmentData generated = new GeneratedEquipmentData
        {
            generationVersion = CurrentGenerationVersion,
            instanceId = System.Guid.NewGuid().ToString(),
            definitionUid = baseEquipment.uid,
            tier = baseEquipment.tier,
            rarity = rarity,
            hasQuality = true,
            qualityPercent = 100,
            generatedName = baseEquipment.itemName,

            statModifiers = baseEquipment.statModifiers != null
                ? baseEquipment.statModifiers.Copy()
                : new CharacterStats(),

            specialStatModifiers = baseEquipment.specialStatModifiers != null
                ? baseEquipment.specialStatModifiers.Copy()
                : new CharacterSpecialStats(),

            grantedTraitIds = baseEquipment.grantedTraitIds != null
                ? new List<int>(baseEquipment.grantedTraitIds)
                : new List<int>(),

            appliedAffixes = new List<EquipmentAffixRollData>(),

            visualKey = baseEquipment.GetVisualKey(rarity)
        };

        return generated;
    }

    private static void ApplyRarityBaseBonus(GeneratedEquipmentData generated, EquipmentRarity rarity)
    {
        if (generated == null)
            return;

        int percent = EquipmentRarityUtility.GetBaseStatBonusPercent(rarity);

        generated.statModifiers = EquipmentStatRoller.ScaleStats(generated.statModifiers, percent);
    }

    private static bool ShouldRollSpecial(EquipmentRarity rarity)
    {
        if (EquipmentRarityUtility.HasGuaranteedSpecial(rarity))
            return true;

        if (rarity == EquipmentRarity.Rare)
            return Random.Range(0, 100) < EquipmentRarityUtility.GetRareSpecialChancePercent();

        return false;
    }

    internal static int GetQualityPercent(EquipmentDefinitionSO definition, GeneratedEquipmentData generated)
    {
        if (generated == null) return 100;
        if (generated.hasQuality) return Mathf.Clamp(generated.qualityPercent, 0, 100);
        if (generated.qualityPercent < 0) return -1;
        int quality = definition.isUnique || generated.rarity == EquipmentRarity.Legendary
            ? 100 : CalculateQuality(generated, -1f);
        if (quality >= 0)
        {
            generated.qualityPercent = quality;
            generated.hasQuality = true;
        }
        return quality;
    }

    private static int CalculateQuality(GeneratedEquipmentData generated, float baseQuality)
    {
        if (baseQuality < -1f) return -1;
        float affixSum = 0f;
        int affixCount = 0;
        foreach (var roll in generated.appliedAffixes ?? new List<EquipmentAffixRollData>())
        {
            if (roll == null) return -1;
            if (roll.affixType == EquipmentAffixType.Special) continue;
            var definition = GameDataRegistry.Instance?.GetEquipmentAffix(roll.affixId);
            if (definition == null) return -1;
            int multiplier = EquipmentTierUtility.GetAffixTierMultiplierPercent(generated.tier);
            var min = EquipmentStatRoller.ScaleStats(definition.minStatModifiers, multiplier);
            var max = EquipmentStatRoller.ScaleStats(definition.maxStatModifiers, multiplier);
            if (!definition.scaleResourceRecoveryWithTier)
            {
                min.StaminaRecovery = definition.minStatModifiers.StaminaRecovery;
                max.StaminaRecovery = definition.maxStatModifiers.StaminaRecovery;
                min.MentalityRecovery = definition.minStatModifiers.MentalityRecovery;
                max.MentalityRecovery = definition.maxStatModifiers.MentalityRecovery;
            }
            float quality = EquipmentStatRoller.GetQuality(roll.rolledStatModifiers, min, max,
                roll.rolledSpecialStatModifiers,
                EquipmentStatRoller.ScaleSpecialStats(definition.minSpecialStatModifiers, multiplier),
                EquipmentStatRoller.ScaleSpecialStats(definition.maxSpecialStatModifiers, multiplier));
            if (quality < -1f) return -1;
            if (quality < 0f) continue;
            affixSum += quality;
            affixCount++;
        }
        float result = baseQuality;
        if (affixCount > 0)
            result = baseQuality >= 0f ? baseQuality * 0.6f + affixSum / affixCount * 0.4f : affixSum / affixCount;
        return result < 0f ? 100 : Mathf.Clamp(Mathf.RoundToInt(result * 100f), 0, 100);
    }

    private static EquipmentAffixDefinitionSO RollAffix(
        EquipmentDefinitionSO equipment,
        EquipmentRarity rarity,
        EquipmentAffixType affixType)
    {
        List<EquipmentAffixDefinitionSO> candidates = GameDataRegistry.Instance
            .GetAllEquipmentAffixes()
            .Where(a =>
                a != null &&
                a.affixType == affixType &&
                a.CanApplyTo(equipment, rarity) &&
                a.weight > 0)
            .ToList();

        if (candidates.Count == 0)
            return null;

        int totalWeight = 0;

        foreach (EquipmentAffixDefinitionSO affix in candidates)
            totalWeight += affix.weight;

        int roll = Random.Range(0, totalWeight);
        int current = 0;

        foreach (EquipmentAffixDefinitionSO affix in candidates)
        {
            current += affix.weight;

            if (roll < current)
                return affix;
        }

        return candidates[0];
    }

    private static void ApplyAffix(
        GeneratedEquipmentData generated,
        EquipmentAffixDefinitionSO affix,
        int equipmentTier,
        float qualityBias)
    {
        if (generated == null || affix == null)
            return;

        EquipmentAffixRollData rollData = new EquipmentAffixRollData
        {
            affixId = affix.id,
            affixType = affix.affixType,
            affixName = affix.affixName,
            rolledStatModifiers = new CharacterStats(),
            rolledSpecialStatModifiers = new CharacterSpecialStats(),
            grantedTraitIds = affix.grantedTraitIds != null
                ? new List<int>(affix.grantedTraitIds)
                : new List<int>()
        };

        if (affix.affixType == EquipmentAffixType.Special)
        {
            ApplySpecialAffix(generated, rollData);
            generated.appliedAffixes.Add(rollData);
            return;
        }

        CharacterStats rolledStats = EquipmentStatRoller.RollStats(
            affix.minStatModifiers,
            affix.maxStatModifiers, qualityBias);

        CharacterSpecialStats rolledSpecialStats = EquipmentStatRoller.RollSpecialStats(
            affix.minSpecialStatModifiers,
            affix.maxSpecialStatModifiers, qualityBias);

        int multiplier = EquipmentTierUtility.GetAffixTierMultiplierPercent(equipmentTier);

        int staminaRecovery = rolledStats.StaminaRecovery;
        int mentalityRecovery = rolledStats.MentalityRecovery;

        rolledStats = EquipmentStatRoller.ScaleStats(rolledStats, multiplier);
        rolledSpecialStats = EquipmentStatRoller.ScaleSpecialStats(rolledSpecialStats, multiplier);

        if (!affix.scaleResourceRecoveryWithTier)
        {
            rolledStats.StaminaRecovery = staminaRecovery;
            rolledStats.MentalityRecovery = mentalityRecovery;
        }

        generated.statModifiers += rolledStats;
        generated.specialStatModifiers += rolledSpecialStats;

        rollData.rolledStatModifiers = rolledStats;
        rollData.rolledSpecialStatModifiers = rolledSpecialStats;

        generated.appliedAffixes.Add(rollData);
    }

    private static void ApplySpecialAffix(
        GeneratedEquipmentData generated,
        EquipmentAffixRollData rollData)
    {
        if (generated == null || rollData == null || rollData.grantedTraitIds == null)
            return;

        foreach (int traitId in rollData.grantedTraitIds)
        {
            if (!generated.grantedTraitIds.Contains(traitId))
                generated.grantedTraitIds.Add(traitId);
        }
    }

    private static void AddNamePart(List<string> nameParts, EquipmentAffixDefinitionSO affix)
    {
        if (nameParts == null || affix == null)
            return;

        if (string.IsNullOrEmpty(affix.affixName))
            return;

        nameParts.Add(affix.affixName);
    }
}
