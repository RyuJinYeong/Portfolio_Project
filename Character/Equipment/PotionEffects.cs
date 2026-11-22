using System.Collections.Generic;
using System.Text;
using UnityEngine;

public static class PotionEffects
{
    internal static string SlotKey(InventorySlotData slot) => $"{slot.itemUid}:{slot.ownerId}:{slot.potion?.StackKey()}";
    public const int MaximumTolerance = 100;
    public const int ToleranceDivisor = 100;

    public static GeneratedPotionData Resolve(InventorySlotData slot, ConsumableDefinitionSO definition)
    {
        if (definition == null) return null;
        if (definition.consumableType == ConsumableType.Potion) return slot?.potion;
        if (!definition.isRecoveryPotion) return null;
        return new GeneratedPotionData
        {
            hpRecovery = definition.consumableType == ConsumableType.HealHp ? Mathf.Max(0, definition.hpAmount) : 0,
            staminaRecovery = definition.consumableType == ConsumableType.RecoverStamina ? Mathf.Max(0, definition.staminaAmount) : 0,
            mentalityRecovery = definition.consumableType == ConsumableType.RecoverMentality ? Mathf.Max(0, definition.mentalityAmount) : 0,
            toleranceGain = Mathf.Max(0, definition.potionToleranceGain), hasQuality = true, qualityPercent = 100
        };
    }

    public static Vector3Int ResourceChange(CharacterData character, GeneratedPotionData potion)
    {
        int percent = 100 - Mathf.Clamp(character.PotionTolerance, 0, MaximumTolerance);
        return new Vector3Int((int)((long)Mathf.Max(0, potion.hpRecovery) * percent * StatusEffectProcessor.ExpeditionRecoveryPercent(character, true, true) / 10000) - Mathf.Max(0, potion.hpLoss),
            (int)((long)Mathf.Max(0, potion.staminaRecovery) * percent * StatusEffectProcessor.ExpeditionRecoveryPercent(character, true, false) / 10000) - Mathf.Max(0, potion.staminaLoss),
            (int)((long)Mathf.Max(0, potion.mentalityRecovery) * percent * StatusEffectProcessor.ExpeditionRecoveryPercent(character, true, false) / 10000) - Mathf.Max(0, potion.mentalityLoss));
    }

    public static bool CanUse(CharacterData character, GeneratedPotionData potion)
    {
        if (character?.FinalStats == null || !character.IsAlive || character.CurrentHp <= 0 || potion == null) return false;
        var delta = ResourceChange(character, potion);
        return (delta.x > 0 && character.CurrentHp < character.FinalStats.MaxHp) ||
            (delta.y > 0 && character.CurrentStamina < character.FinalStats.MaxStamina) ||
            (delta.z > 0 && character.CurrentMentality < character.FinalStats.MaxMentality) ||
            ((long)potion.poisonCure * (100 - Mathf.Clamp(character.PotionTolerance, 0, 100)) * StatusEffectProcessor.ExpeditionRecoveryPercent(character, true, false) / 10000 > 0 &&
                character.PotionPoisons?.Exists(p => p != null && (p.stack > 0 || (p.damage > 0 && p.rounds > 0))) == true);
    }

    public static void Apply(CharacterData character, GeneratedPotionData potion)
    {
        var delta = ResourceChange(character, potion);
        int cure = (int)((long)Mathf.Max(0, potion.poisonCure) * (100 - Mathf.Clamp(character.PotionTolerance, 0, 100)) * StatusEffectProcessor.ExpeditionRecoveryPercent(character, true, false) / 10000);
        foreach (var poison in character.PotionPoisons ?? new List<PotionPoisonData>())
        {
            if (poison == null || cure <= 0) continue;
            if (poison.stack > 0) { int amount = Mathf.Min(cure, poison.stack); poison.stack -= amount; cure -= amount; }
            else if (poison.damage > 0 && poison.rounds > 0) { poison.damage = poison.rounds = 0; cure--; }
        }
        StatusEffectProcessor.SyncPoisonStatus(character);
        if (delta.x < 0) delta.x = -character.LimitFatalDamage(-delta.x);
        character.CurrentHp = Mathf.Clamp(character.CurrentHp + delta.x, 0, character.FinalStats.MaxHp);
        character.CurrentStamina = Mathf.Clamp(character.CurrentStamina + delta.y, 0, character.FinalStats.MaxStamina);
        character.CurrentMentality = Mathf.Clamp(character.CurrentMentality + delta.z, 0, character.FinalStats.MaxMentality);
        if (character.CurrentHp <= 0) character.IsAlive = false;
        if (potion.poisonStacks > 0 || (potion.poisonDamage > 0 && potion.poisonRounds > 0))
        {
            character.PotionPoisons ??= new List<PotionPoisonData>();
            character.PotionPoisons.Add(potion.poisonStacks > 0
                ? new PotionPoisonData { stack = potion.poisonStacks }
                : new PotionPoisonData { damage = potion.poisonDamage, rounds = potion.poisonRounds });
            StatusEffectProcessor.SyncPoisonStatus(character);
        }
        character.PotionTolerance = (int)System.Math.Min(MaximumTolerance, (long)Mathf.Clamp(character.PotionTolerance, 0, MaximumTolerance) + Mathf.Max(0, potion.toleranceGain));
    }

    public static string Describe(GeneratedPotionData potion)
    {
        if (potion == null) return "제조 결과 없음";
        var text = new StringBuilder();
        if (potion.hpRecovery > 0) text.AppendLine($"체력 회복 {potion.hpRecovery}");
        if (potion.staminaRecovery > 0) text.AppendLine($"지구력 회복 {potion.staminaRecovery}");
        if (potion.mentalityRecovery > 0) text.AppendLine($"정신력 회복 {potion.mentalityRecovery}");
        if (potion.poisonCure > 0) text.AppendLine($"중독 해소 {potion.poisonCure}");
        if (potion.hpLoss > 0) text.AppendLine($"산성: 복용 즉시 체력 손실 {potion.hpLoss} (1회)");
        if (potion.staminaLoss > 0) text.AppendLine($"탈진: 지구력 손실 {potion.staminaLoss}");
        if (potion.mentalityLoss > 0) text.AppendLine($"혼탁: 정신력 손실 {potion.mentalityLoss}");
        if (potion.poisonStacks > 0) text.AppendLine($"중독 +{potion.poisonStacks}: 턴 종료 시 수치당 현재 체력의 2% 피해, 피해 후 1 감소");
        else if (potion.poisonDamage > 0) text.AppendLine($"기존 포션 중독: 자신의 턴 종료 시 체력 {potion.poisonDamage} 손실 · {potion.poisonRounds}회");
        text.Append($"복용 시 포션 내성 +{potion.toleranceGain}");
        return text.ToString();
    }

    public static string DescribeUse(CharacterData character, GeneratedPotionData potion)
    {
        if (character?.FinalStats == null || potion == null) return "";
        var change = ResourceChange(character, potion);
        change.x = Mathf.Clamp(character.CurrentHp + change.x, 0, character.FinalStats.MaxHp) - character.CurrentHp;
        change.y = Mathf.Clamp(character.CurrentStamina + change.y, 0, character.FinalStats.MaxStamina) - character.CurrentStamina;
        change.z = Mathf.Clamp(character.CurrentMentality + change.z, 0, character.FinalStats.MaxMentality) - character.CurrentMentality;
        int cure = (int)((long)Mathf.Max(0, potion.poisonCure) * (100 - Mathf.Clamp(character.PotionTolerance, 0, 100)) * StatusEffectProcessor.ExpeditionRecoveryPercent(character, true, false) / 10000);
        return $"내성 {character.PotionTolerance} → {System.Math.Min(MaximumTolerance, (long)character.PotionTolerance + potion.toleranceGain)} · " +
            $"체력 {change.x:+0;-0;0} / 지구력 {change.y:+0;-0;0} / 정신력 {change.z:+0;-0;0}" +
            (cure > 0 ? $"\n중독 해소 최대 {cure}" : "") +
            (potion.poisonStacks > 0 ? $"\n중독 {StatusEffectProcessor.GetPoisonStack(character)} → {(long)Mathf.Max(0, StatusEffectProcessor.GetPoisonStack(character) - cure) + potion.poisonStacks}" :
                potion.poisonDamage > 0 ? $"\n기존 포션 중독 {potion.poisonDamage} × {potion.poisonRounds}회" : "") +
            (character.CurrentHp + change.x <= 0 ? "\n복용 시 사망 위험" : "");
    }
}
