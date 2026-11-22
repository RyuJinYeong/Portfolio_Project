using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public static class ForgeCrafting
{
    public static bool TryLearnRecipe(PlayerData player, List<InventorySlotData> storage, InventorySlotData slot, out string message)
    {
        message = "레시피는 마을의 용병단 창고에서 습득할 수 있습니다.";
        if (player == null || storage == null || PlayerManager.Instance?.CanManageCompany != true ||
            !ReferenceEquals(player, PlayerManager.Instance.GetCurrentPlayerData()) ||
            !ReferenceEquals(storage, player.accountStorage) || slot == null || !storage.Contains(slot) ||
            slot.count <= 0 || slot.craftingLocked || MultiplayerSession.Instance?.IsFriendlyStakeLocked(slot) == true ||
            GameDataRegistry.Instance?.GetItem(slot.itemUid) is not ConsumableDefinitionSO item ||
            item.consumableType != ConsumableType.LearnEquipmentRecipe || item.recipeEquipment == null ||
            !item.recipeEquipment.canCraft || item.recipeEquipment.isUnique ||
            GameDataRegistry.Instance.GetItem(item.recipeEquipment.uid) != item.recipeEquipment) return false;
        player.learnedEquipmentRecipes ??= new List<int>();
        if (player.learnedEquipmentRecipes.Contains(item.recipeEquipment.uid))
        { message = "이미 습득한 레시피입니다. 레시피 아이템은 소비하지 않았습니다."; return false; }
        int previousIndex = storage.IndexOf(slot);
        player.learnedEquipmentRecipes.Add(item.recipeEquipment.uid);
        slot.count--;
        if (slot.count == 0) storage.Remove(slot);
        if (!PlayerManager.Instance.TrySavePlayerData())
        {
            player.learnedEquipmentRecipes.Remove(item.recipeEquipment.uid);
            slot.count++;
            if (!storage.Contains(slot)) storage.Insert(previousIndex, slot);
            message = "저장에 실패하여 제작법 습득과 아이템 소비를 취소했습니다.";
            return false;
        }
        SharedInventoryUtility.NotifyInventoryChanged();
        message = $"{item.recipeEquipment.itemName} 제작법을 습득했습니다.";
        return true;
    }

    public static bool Preview(PlayerData player, CharacterData crafter, EquipmentDefinitionSO equipment,
        IReadOnlyList<List<InventorySlotData>> selected, out string message)
    {
        message = "마을에서 제작할 장비와 제작자를 선택하세요.";
        if (player == null || player.accountStorage == null || PlayerManager.Instance?.CanManageCompany != true ||
            !ReferenceEquals(player, PlayerManager.Instance.GetCurrentPlayerData()) || equipment == null ||
            !equipment.canCraft || equipment.isUnique || GameDataRegistry.Instance?.GetItem(equipment.uid) != equipment ||
            crafter?.FinalStats == null || !DispatchSettings.IsAvailable(player, crafter) || !crafter.IsAlive || crafter.CurrentHp <= 0 ||
            player.characterIds?.Contains(crafter.ID) != true) return false;
        if (player.learnedEquipmentRecipes?.Contains(equipment.uid) != true)
        { message = "해당 장비의 레시피를 먼저 습득하세요."; return false; }
        if (equipment.craftingGoldCost < 0 || equipment.craftingMaterials == null || equipment.craftingMaterials.Count == 0 ||
            selected == null || selected.Count != equipment.craftingMaterials.Count)
        { message = "장비 SO의 제작 비용·재료 목록을 확인하세요."; return false; }
        var used = new Dictionary<InventorySlotData, int>();
        for (int i = 0; i < selected.Count; i++)
        {
            var requirement = equipment.craftingMaterials[i];
            if (requirement == null || requirement.count < 1 ||
                (requirement.material == null && requirement.allowedCategories == MaterialCategory.None))
            { message = $"재료 {i + 1}의 설정이 유효하지 않습니다."; return false; }
            if (selected[i] == null || selected[i].Count != requirement.count)
            { message = $"재료 {i + 1}을 {requirement.count}개 선택하세요. 서로 다른 묶음을 함께 사용할 수 있습니다."; return false; }
            foreach (var slot in selected[i])
            {
                if (slot == null || !player.accountStorage.Contains(slot) || slot.craftingLocked ||
                    MultiplayerSession.Instance?.IsFriendlyStakeLocked(slot) == true || !AlchemyCrafting.Matches(slot, requirement))
                { message = $"재료 {i + 1}의 본체·최소 티어·최소 등급·잠금을 확인하세요."; return false; }
                used.TryGetValue(slot, out int count);
                used[slot] = count + 1;
                if (used[slot] > slot.count)
                { message = "동일한 재료 묶음에 배정된 수량이 부족합니다."; return false; }
            }
        }
        if (player.gold < equipment.craftingGoldCost)
        { message = "제작 골드가 부족합니다."; return false; }
        int remainingSlots = player.accountStorage.Count(slot => slot != null && slot.count >
            (used.TryGetValue(slot, out int quantity) ? quantity : 0));
        if (remainingSlots >= player.CompanyStorageCapacity)
        { message = "재료 소비 후에도 완성 장비를 보관할 창고 공간이 부족합니다."; return false; }
        GetAffixChances(equipment, selected, out var prefixes, out var suffixes,
            out float prefixChance, out float suffixChance, out string properties);
        message = $"{equipment.itemName} · T{equipment.tier} · 1개\n제작 비용 {equipment.craftingGoldCost:N0} G\n" +
            $"Common {(1f - prefixChance) * 100f:0.0}% · Uncommon {prefixChance * (1f - suffixChance) * 100f:0.0}% · Rare {prefixChance * suffixChance * 100f:0.0}%\n" +
            "제작자의 기교·근력과 대장장이 특성이 높은 품질의 등장 확률을 높입니다.\n" + properties;
        var messageText = new System.Text.StringBuilder(message);
        void AppendChances(string title, Dictionary<EquipmentAffixDefinitionSO, float> weights, float chance)
        {
            if (weights.Count == 0 || chance <= 0f) return;
            float total = weights.Values.Sum();
            messageText.Append($"\n\n{title} · 제작 1회당 등장 확률");
            foreach (var entry in weights.OrderByDescending(e => e.Value).ThenBy(e => e.Key.id))
                messageText.Append($"\n{entry.Key.affixName} {chance * entry.Value / total * 100f:0.00}%");
        }
        AppendChances("접두사", prefixes, prefixChance);
        AppendChances("접미사", suffixes, prefixChance * suffixChance);
        message = messageText.ToString();
        return true;
    }

    public static bool TryCraft(PlayerData player, CharacterData crafter, EquipmentDefinitionSO equipment,
        IReadOnlyList<List<InventorySlotData>> selected, out string message)
    {
        if (!Preview(player, crafter, equipment, selected, out message)) return false;
        var previousRandom = Random.state;
        GetAffixChances(equipment, selected, out var prefixes, out var suffixes,
            out float prefixChance, out float suffixChance, out _);
        var prefix = Random.value < prefixChance ? RollAffix(prefixes) : null;
        var suffix = prefix != null && Random.value < suffixChance ? RollAffix(suffixes) : null;
        var generated = EquipmentGenerator.GenerateCrafted(equipment, GetQualityBias(crafter, equipment.tier), prefix, suffix);
        if (generated == null)
        {
            Random.state = previousRandom;
            message = "장비를 생성하지 못했습니다. 재료는 소비하지 않았습니다.";
            return false;
        }
        var previousStorage = player.accountStorage.ToArray();
        var previousCounts = previousStorage.Where(slot => slot != null).Distinct().ToDictionary(slot => slot, slot => slot.count);
        int previousGold = player.gold;
        foreach (var batch in selected)
            foreach (var slot in batch) slot.count--;
        player.accountStorage.RemoveAll(slot => slot == null || slot.count <= 0);
        player.generatedEquipments ??= new List<GeneratedEquipmentData>();
        player.generatedEquipments.Add(generated);
        var output = new InventorySlotData { itemUid = equipment.uid, count = 1, equipmentInstanceId = generated.instanceId };
        player.accountStorage.Add(output);
        player.gold -= equipment.craftingGoldCost;
        if (!PlayerManager.Instance.TrySavePlayerData())
        {
            player.gold = previousGold;
            player.generatedEquipments.Remove(generated);
            player.accountStorage.Clear();
            player.accountStorage.AddRange(previousStorage);
            foreach (var entry in previousCounts) entry.Key.count = entry.Value;
            Random.state = previousRandom;
            message = "저장에 실패하여 제작을 취소하고 재료와 골드를 복원했습니다.";
            return false;
        }
        SharedInventoryUtility.NotifyInventoryChanged();
        UIManager.Instance?.ShowItemPickup(output);
        message = $"{generated.generatedName} · 품질 {generated.qualityPercent}% 제작 완료 · 용병단 창고에 보관했습니다.";
        return true;
    }

    internal static void GetAffixChances(EquipmentDefinitionSO equipment,
        IReadOnlyList<List<InventorySlotData>> selected,
        out Dictionary<EquipmentAffixDefinitionSO, float> prefixes,
        out Dictionary<EquipmentAffixDefinitionSO, float> suffixes,
        out float prefixChance, out float suffixChance, out string description)
    {
        prefixes = new();
        suffixes = new();
        prefixChance = suffixChance = 0f;
        description = "반영할 장비 성질 없음";
        var registry = GameDataRegistry.Instance;
        if (equipment == null || !equipment.canGenerateAffix || equipment.isUnique || registry == null) return;
        var definitions = registry.materialProperties.Where(p => p != null).Distinct().ToList();
        var combinations = definitions.SelectMany(p => (p.forgeCombinations ?? new List<MaterialAffixCombination>())
            .Where(c => c?.otherProperty != null && c.otherProperty != p && definitions.Contains(c.otherProperty))
            .Select(c => (first: p, second: c.otherProperty, affixes: c.affixes ?? new List<EquipmentAffixDefinitionSO>()))).ToList();
        var conditional = combinations.SelectMany(c => c.affixes).Where(a => a != null).ToHashSet();
        var candidates = registry.GetAllEquipmentAffixes().Where(a => a != null && a.weight > 0 &&
            (a.affixType == EquipmentAffixType.Prefix && a.CanApplyTo(equipment, EquipmentRarity.Uncommon) ||
             a.affixType == EquipmentAffixType.Suffix && a.CanApplyTo(equipment, EquipmentRarity.Rare))).Distinct().OrderBy(a => a.id).ToList();
        var units = new List<Dictionary<MaterialPropertyDefinitionSO, float>>();
        foreach (var batch in selected ?? new List<List<InventorySlotData>>())
            foreach (var slot in batch ?? new List<InventorySlotData>())
            {
                var unit = new Dictionary<MaterialPropertyDefinitionSO, float>();
                units.Add(unit);
                if (slot == null || registry.GetItem(slot.itemUid) is not MaterialDefinitionSO material) continue;
                var data = MaterialInstanceData.FromSlot(slot, material);
                foreach (var entry in data?.properties ?? new List<MaterialPropertyData>())
                {
                    var property = entry != null ? registry.GetMaterialProperty(entry.propertyId) : null;
                    if (property == null || entry.strength <= 0 || (property.allowedCategories & material.materialCategory) == 0) continue;
                    float contribution = PropertyContribution(entry.strength);
                    unit[property] = unit.TryGetValue(property, out float previous) ? Mathf.Max(previous, contribution) : contribution;
                }
            }
        var present = units.SelectMany(u => u.Keys).ToHashSet();
        var activeCombinations = combinations.Where(c => present.Contains(c.first) && present.Contains(c.second) &&
            c.affixes.Any(a => candidates.Contains(a))).ToList();
        var relevant = definitions.Where(p => (p.favoredAffixes ?? new List<EquipmentAffixDefinitionSO>())
            .Any(a => candidates.Contains(a) && !conditional.Contains(a))).ToHashSet();
        foreach (var combination in activeCombinations)
        {
            relevant.Add(combination.first);
            relevant.Add(combination.second);
        }
        var scores = new Dictionary<MaterialPropertyDefinitionSO, float>();
        foreach (var unit in units)
        {
            var usable = unit.Where(p => relevant.Contains(p.Key)).ToList();
            if (usable.Count == 0) continue;
            float budget = usable.Max(p => p.Value);
            float total = usable.Sum(p => p.Value);
            foreach (var entry in usable)
            {
                scores.TryGetValue(entry.Key, out float previous);
                scores[entry.Key] = previous + budget * entry.Value / total / units.Count;
            }
        }
        float quality = Mathf.Clamp01(scores.Values.Sum());
        Dictionary<EquipmentAffixDefinitionSO, float> Weights(EquipmentAffixType type)
        {
            var result = candidates.Where(a => a.affixType == type && !conditional.Contains(a)).ToDictionary(a => a, a => (float)a.weight);
            var boosts = new Dictionary<EquipmentAffixDefinitionSO, float>();
            void Add(IEnumerable<EquipmentAffixDefinitionSO> affixes, float value)
            {
                var targets = affixes.Where(a => candidates.Contains(a) && a.affixType == type).Distinct().ToList();
                foreach (var target in targets)
                {
                    boosts.TryGetValue(target, out float previous);
                    boosts[target] = previous + value / targets.Count;
                }
            }
            foreach (var entry in scores)
                Add((entry.Key.favoredAffixes ?? new List<EquipmentAffixDefinitionSO>()).Where(a => !conditional.Contains(a)), entry.Value);
            foreach (var combination in activeCombinations)
                Add(combination.affixes, 6f * Mathf.Min(scores[combination.first], scores[combination.second]));
            float total = boosts.Values.Sum();
            float scale = total > 0f ? Mathf.Min(1f, quality / total) : 0f;
            foreach (var entry in boosts)
            {
                result.TryGetValue(entry.Key, out float baseline);
                result[entry.Key] = baseline + 1800f * scale * entry.Value;
            }
            return result;
        }
        prefixes = Weights(EquipmentAffixType.Prefix);
        suffixes = Weights(EquipmentAffixType.Suffix);
        prefixChance = prefixes.Count > 0 ? 0.1f + 0.7f * quality : 0f;
        suffixChance = prefixes.Count > 0 && suffixes.Count > 0 ? 0.1f + 0.6f * quality : 0f;
        if (scores.Count > 0)
            description = "성질 반영: " + string.Join(" · ", scores.Keys.OrderBy(p => p.id).Select(p => p.propertyName));
        foreach (var combination in activeCombinations)
            description += $"\n{combination.first.propertyName} + {combination.second.propertyName} → " +
                string.Join(" · ", combination.affixes.Where(a => candidates.Contains(a)).Distinct().Select(a => a.affixName));
    }

    private static float PropertyContribution(int strength)
    {
        strength = Mathf.Clamp(strength, 1, 64);
        int grade = Mathf.Clamp(Mathf.FloorToInt(Mathf.Log(strength, 2f)), 0, 6);
        float lower = grade == 0 ? 0.15f : 0.1f + 0.15f * grade;
        if (grade == 6) return 1f;
        float upper = 0.1f + 0.15f * (grade + 1);
        return Mathf.Lerp(lower, upper, (strength - (1 << grade)) / (float)(1 << grade));
    }

    private static EquipmentAffixDefinitionSO RollAffix(Dictionary<EquipmentAffixDefinitionSO, float> weights)
    {
        float roll = Random.value * weights.Values.Sum();
        foreach (var entry in weights)
        {
            roll -= entry.Value;
            if (roll < 0f) return entry.Key;
        }
        return weights.Count > 0 ? weights.Last().Key : null;
    }

    internal static float GetQualityBias(CharacterData crafter, int tier)
    {
        if (crafter == null) return 0f;
        float dexterity = crafter.OriginBaseStats?.Dexterity ?? 0;
        float strength = crafter.OriginBaseStats?.Strength ?? 0;
        float dexterityPercent = 0f, strengthPercent = 0f;
        bool blacksmith = false;
        foreach (var runtime in crafter.Traits ?? new List<TraitRuntimeData>())
        {
            var definition = runtime != null ? GameDataRegistry.Instance?.GetTrait(runtime.traitId) : null;
            if (definition == null) continue;
            blacksmith |= definition.specialFlags?.Contains(TraitSpecialFlag.Blacksmith) == true;
            var stats = definition.statDelta?.ShiftOperator(TraitGradeUtility.GetGradeShift(runtime, definition));
            if (stats == null) continue;
            if (definition.isPercentage)
            {
                dexterityPercent += stats.Dexterity;
                strengthPercent += stats.Strength;
            }
            else
            {
                dexterity += stats.Dexterity;
                strength += stats.Strength;
            }
        }
        dexterity = Mathf.Max(0f, dexterity + Mathf.RoundToInt(dexterity * dexterityPercent / 100f));
        strength = Mathf.Max(0f, strength + Mathf.RoundToInt(strength * strengthPercent / 100f));
        float ability = dexterity * 0.7f + strength * 0.3f;
        return Mathf.Clamp(0.7f * ability / (ability + 10f * Mathf.Max(1, tier)) + (blacksmith ? 0.2f : 0f), 0f, 0.85f);
    }
}
