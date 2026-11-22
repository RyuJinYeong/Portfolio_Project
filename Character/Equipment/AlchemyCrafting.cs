using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

public static class AlchemyCrafting
{
    public static bool Preview(AlchemyRecipeSO settings, IReadOnlyDictionary<InventorySlotData, int> selected,
        CharacterData crafter, out GeneratedPotionData minimum, out GeneratedPotionData maximum,
        out int bottles, out string report, out string message)
    {
        minimum = maximum = null;
        bottles = 0;
        report = "";
        message = "용매, 촉매, 성질을 가진 혈액 또는 약초와 제작자를 선택하세요.";
        var registry = GameDataRegistry.Instance;
        if (registry == null || settings == null || !settings.isFreeAlchemy || settings.result == null ||
            registry.GetItem(settings.result.uid) != settings.result || settings.result.consumableType != ConsumableType.Potion ||
            selected == null || !DispatchSettings.IsAvailable(PlayerManager.Instance?.GetCurrentPlayerData(), crafter) || crafter?.OriginBaseStats == null || !crafter.IsAlive || crafter.CurrentHp <= 0) return false;
        var totals = new double[System.Enum.GetValues(typeof(AlchemyPropertyEffect)).Length];
        var counts = new Dictionary<MaterialCategory, long>();
        foreach (var entry in selected)
        {
            var slot = entry.Key;
            if (slot == null || entry.Value < 1 || entry.Value > slot.count || slot.craftingLocked ||
                MultiplayerSession.Instance?.IsFriendlyStakeLocked(slot) == true || slot.potion != null || slot.IsGeneratedEquipment() ||
                registry.GetItem(slot.itemUid) is not MaterialDefinitionSO definition ||
                (definition.materialCategory != MaterialCategory.Blood && definition.materialCategory != MaterialCategory.Herb &&
                 definition.materialCategory != MaterialCategory.Catalyst && definition.materialCategory != MaterialCategory.Solvent))
            { message = "재료 종류·수량·잠금이 변경되었습니다."; return false; }
            var material = MaterialInstanceData.FromSlot(slot, definition);
            if (material == null || material.tier < 1 || material.tier > 5)
            { message = "재료 티어가 유효하지 않습니다."; return false; }
            counts.TryGetValue(definition.materialCategory, out long count);
            counts[definition.materialCategory] = count + entry.Value;
            foreach (var property in material.properties ?? new List<MaterialPropertyData>())
            {
                var data = property != null ? registry.GetMaterialProperty(property.propertyId) : null;
                if (data == null || property.strength < 1 || property.strength > 64 ||
                    (data.allowedCategories & definition.materialCategory) == 0)
                { message = "재료 성질 설정을 확인하세요."; return false; }
                if (data.alchemyEffect == AlchemyPropertyEffect.None) continue;
                int value = property.strength;
                if (data.alchemyEffect == AlchemyPropertyEffect.Tolerance || data.alchemyEffect == AlchemyPropertyEffect.Purification)
                    value = ToleranceValue(settings, property.strength);
                totals[(int)data.alchemyEffect] += (double)value * entry.Value;
            }
        }
        counts.TryGetValue(MaterialCategory.Solvent, out long water);
        if (water < 1 || water > int.MaxValue) { message = "용매를 1병 이상 넣으세요."; return false; }
        bottles = (int)water;
        counts.TryGetValue(MaterialCategory.Catalyst, out long catalysts);
        counts.TryGetValue(MaterialCategory.Blood, out long blood);
        counts.TryGetValue(MaterialCategory.Herb, out long herbs);
        if (catalysts < 1 || catalysts > water || blood > water || herbs > water || blood + herbs < 1)
        { message = $"용매 {bottles}병: 혈액·약초는 각각 최대 {bottles}개, 촉매는 1~{bottles}개 필요합니다."; return false; }
        var remaining = (double[])totals.Clone();
        void React(AlchemyPropertyEffect a, AlchemyPropertyEffect b)
        {
            double cancel = System.Math.Min(remaining[(int)a], remaining[(int)b]);
            remaining[(int)a] -= cancel;
            remaining[(int)b] -= cancel;
        }
        React(AlchemyPropertyEffect.Acid, AlchemyPropertyEffect.Neutralization);
        React(AlchemyPropertyEffect.Poison, AlchemyPropertyEffect.Detoxification);
        React(AlchemyPropertyEffect.EffectBoost, AlchemyPropertyEffect.AbsorptionPenalty);
        React(AlchemyPropertyEffect.Regeneration, AlchemyPropertyEffect.RegenerationSuppression);
        React(AlchemyPropertyEffect.Tolerance, AlchemyPropertyEffect.Purification);
        var text = new StringBuilder("성질  ·  투입 → 반응 후 → 1병당\n");
        foreach (AlchemyPropertyEffect effect in System.Enum.GetValues(typeof(AlchemyPropertyEffect)))
        {
            int i = (int)effect;
            if (totals[i] <= 0) continue;
            string name = registry.materialProperties.Find(p => p != null && p.alchemyEffect == effect)?.propertyName ?? effect.ToString();
            text.AppendLine($"{name}: {totals[i]:0.##} → {remaining[i]:0.##} → {remaining[i] / water:0.##}");
        }
        float Strength(AlchemyPropertyEffect effect) => (float)(remaining[(int)effect] / water);
        float boost = 1 + Mathf.Clamp((Strength(AlchemyPropertyEffect.EffectBoost) - Strength(AlchemyPropertyEffect.AbsorptionPenalty)) *
            settings.boostPerStrength, -settings.maxRecoveryModifier, settings.maxRecoveryModifier);
        float hp = Strength(AlchemyPropertyEffect.Regeneration) * settings.hpPerStrength * boost;
        float stamina = Strength(AlchemyPropertyEffect.Vitality) * settings.staminaPerStrength * boost;
        float mentality = Strength(AlchemyPropertyEffect.Awakening) * settings.mentalityPerStrength * boost;
        float cure = Strength(AlchemyPropertyEffect.Detoxification) * 0.25f * boost;
        if (hp <= 0 && stamina <= 0 && mentality <= 0 && cure < 1)
        { report = text.ToString(); message = "희석·반응 후 유효한 회복 또는 해독 효과가 없습니다."; return false; }
        if (cure < 1) cure = 0;
        float main = Mathf.Max(hp / settings.hpPerStrength, stamina / settings.staminaPerStrength,
            mentality / settings.mentalityPerStrength, cure * 4);
        int poison = 0;
        for (float value = Strength(AlchemyPropertyEffect.Poison); value >= Mathf.Max(1, settings.minimumPoisonStrength); value /= 2) poison++;
        var basis = new GeneratedPotionData
        {
            version = 3, grade = (TraitGrade)Mathf.Clamp(Mathf.FloorToInt(Mathf.Log(Mathf.Max(1, main), 2)), 0, 6),
            hasQuality = true, hpLoss = Mathf.CeilToInt(Strength(AlchemyPropertyEffect.Acid) * settings.corrosionPerStrength),
            staminaLoss = Mathf.CeilToInt(Strength(AlchemyPropertyEffect.Exhaustion) * settings.resourceLossPerStrength),
            mentalityLoss = Mathf.CeilToInt(Strength(AlchemyPropertyEffect.Confusion) * settings.resourceLossPerStrength),
            poisonStacks = poison, toleranceGain = (int)System.Math.Ceiling(remaining[(int)AlchemyPropertyEffect.Tolerance] / water)
        };
        GeneratedPotionData Build(float multiplier)
        {
            int Amount(float value) => Mathf.Max(0, Mathf.FloorToInt(value * multiplier));
            var potion = basis.Clone();
            potion.hpRecovery = Amount(hp);
            potion.staminaRecovery = Amount(stamina);
            potion.mentalityRecovery = Amount(mentality);
            potion.poisonCure = Amount(cure);
            potion.generatedName = potion.EffectName;
            return potion;
        }
        minimum = Build(settings.minimumEffectMultiplier);
        maximum = Build(settings.maximumEffectMultiplier);
        if (minimum.hpRecovery + minimum.staminaRecovery + minimum.mentalityRecovery + minimum.poisonCure == 0)
        { report = text.ToString(); message = "너무 묽어 최소 품질에서 유효한 효과가 없습니다. 용매를 줄이거나 재료를 추가하세요."; return false; }
        text.Append($"내성: {remaining[(int)AlchemyPropertyEffect.Tolerance]:0.##} ÷ {water} → 병당 +{basis.toleranceGain} (올림)");
        report = text.ToString();
        string Range(int min, int max) => min == max ? min.ToString() : $"{min}~{max}";
        string previewName = minimum.generatedName == maximum.generatedName ? minimum.generatedName : $"{minimum.generatedName} / {maximum.generatedName}";
        var result = new StringBuilder($"{previewName} ×{bottles}\n{basis.grade}급 · 품질은 제조 시 결정\n1병당 예상 효과\n");
        if (maximum.hpRecovery > 0) result.AppendLine($"체력 회복 {Range(minimum.hpRecovery, maximum.hpRecovery)}");
        if (maximum.staminaRecovery > 0) result.AppendLine($"지구력 회복 {Range(minimum.staminaRecovery, maximum.staminaRecovery)}");
        if (maximum.mentalityRecovery > 0) result.AppendLine($"정신력 회복 {Range(minimum.mentalityRecovery, maximum.mentalityRecovery)}");
        if (maximum.poisonCure > 0) result.AppendLine($"중독 해소 {Range(minimum.poisonCure, maximum.poisonCure)}");
        if (basis.hpLoss > 0) result.AppendLine($"산성 피해 {basis.hpLoss}");
        if (basis.staminaLoss > 0) result.AppendLine($"탈진 {basis.staminaLoss}");
        if (basis.mentalityLoss > 0) result.AppendLine($"혼탁 {basis.mentalityLoss}");
        if (poison > 0) result.AppendLine($"중독 +{poison}");
        result.Append($"복용 시 내성 +{basis.toleranceGain}\n제조 비용 {(long)settings.goldCost * bottles:N0} G");
        message = result.ToString();
        return true;
    }

    internal static int ToleranceValue(AlchemyRecipeSO settings, int strength)
    {
        int grade = Mathf.Clamp(Mathf.FloorToInt(Mathf.Log(Mathf.Max(1, strength), 2)), 0, 6);
        int[] values = settings?.toleranceByGrade;
        return values != null && values.Length == 7 ? Mathf.Max(0, values[grade]) : new[] { 1, 2, 4, 6, 9, 13, 18 }[grade];
    }

    internal static float GetQualityBias(CharacterData crafter, int grade)
    {
        float intelligence = crafter.OriginBaseStats.Intelligence, wisdom = crafter.OriginBaseStats.Wisdom;
        float intelligencePercent = 0, wisdomPercent = 0;
        bool alchemist = false;
        foreach (var runtime in crafter.Traits ?? new List<TraitRuntimeData>())
        {
            var trait = runtime != null ? GameDataRegistry.Instance?.GetTrait(runtime.traitId) : null;
            if (trait == null) continue;
            alchemist |= trait.specialFlags?.Contains(TraitSpecialFlag.Alchemist) == true;
            var stats = trait.statDelta?.ShiftOperator(TraitGradeUtility.GetGradeShift(runtime, trait));
            if (stats == null) continue;
            if (trait.isPercentage) { intelligencePercent += stats.Intelligence; wisdomPercent += stats.Wisdom; }
            else { intelligence += stats.Intelligence; wisdom += stats.Wisdom; }
        }
        intelligence = Mathf.Max(0, intelligence + Mathf.RoundToInt(intelligence * intelligencePercent / 100));
        wisdom = Mathf.Max(0, wisdom + Mathf.RoundToInt(wisdom * wisdomPercent / 100));
        float ability = intelligence * 0.7f + wisdom * 0.3f;
        return Mathf.Clamp(0.7f * ability / (ability + 10f * Mathf.Max(1, grade + 1)) + (alchemist ? 0.2f : 0), 0, 0.85f);
    }

    public static bool TryCraft(PlayerData player, CharacterData crafter, AlchemyRecipeSO settings,
        IReadOnlyDictionary<InventorySlotData, int> selected, out string message)
    {
        message = "마을에서 소속 생존 단원을 선택하세요.";
        if (PlayerManager.Instance?.CanManageCompany != true || player == null ||
            !ReferenceEquals(player, PlayerManager.Instance.GetCurrentPlayerData()) || crafter == null ||
            player.characterIds?.Contains(crafter.ID) != true || GameDataRegistry.Instance?.alchemyRecipes.Contains(settings) != true ||
            player.accountStorage == null || selected == null || selected.Any(e => !player.accountStorage.Contains(e.Key))) return false;
        if (!Preview(settings, selected, crafter, out var min, out var max, out int bottles, out _, out message)) return false;
        long cost = (long)Mathf.Max(0, settings.goldCost) * bottles;
        if (cost > player.gold) { message = "골드가 부족합니다."; return false; }
        var previousRandom = Random.state;
        float quality = Random.value;
        if (Random.value < GetQualityBias(crafter, (int)min.grade)) quality = Mathf.Max(quality, Random.value);
        var potion = min.Clone();
        float sum = 0; int variable = 0;
        int Roll(int low, int high)
        {
            if (low == high) return low;
            int value = Mathf.Min(high, low + Mathf.FloorToInt(quality * (high - low + 1)));
            sum += (value - low) / (float)(high - low); variable++;
            return value;
        }
        potion.hpRecovery = Roll(min.hpRecovery, max.hpRecovery);
        potion.staminaRecovery = Roll(min.staminaRecovery, max.staminaRecovery);
        potion.mentalityRecovery = Roll(min.mentalityRecovery, max.mentalityRecovery);
        potion.poisonCure = Roll(min.poisonCure, max.poisonCure);
        potion.generatedName = potion.EffectName;
        potion.qualityPercent = variable == 0 ? 100 : Mathf.RoundToInt(sum / variable * 100);
        var output = new InventorySlotData { itemUid = settings.result.uid, count = bottles, potion = potion };
        var simulation = player.accountStorage.Select(SharedInventoryUtility.CloneInventorySlot).ToList();
        foreach (var entry in selected) simulation[player.accountStorage.IndexOf(entry.Key)].count -= entry.Value;
        simulation.RemoveAll(slot => slot == null || slot.count <= 0);
        if (!SharedInventoryUtility.AddCraftedSlot(simulation, output) || simulation.Count > player.CompanyStorageCapacity)
        { Random.state = previousRandom; message = "완성 포션을 보관할 창고 공간이 부족합니다."; return false; }
        var previousStorage = player.accountStorage.ToArray();
        var previousCounts = previousStorage.Where(s => s != null).Distinct().ToDictionary(s => s, s => s.count);
        int gold = player.gold;
        foreach (var entry in selected) entry.Key.count -= entry.Value;
        player.accountStorage.RemoveAll(slot => slot == null || slot.count <= 0);
        bool stored = SharedInventoryUtility.AddCraftedSlot(player.accountStorage, output);
        if (stored) player.gold -= (int)cost;
        if (!stored || !PlayerManager.Instance.TrySavePlayerData())
        {
            player.gold = gold;
            player.accountStorage.Clear(); player.accountStorage.AddRange(previousStorage);
            foreach (var entry in previousCounts) entry.Key.count = entry.Value;
            Random.state = previousRandom;
            message = "보관 또는 저장에 실패하여 제조를 취소하고 재료·골드를 복원했습니다.";
            return false;
        }
        SharedInventoryUtility.NotifyInventoryChanged();
        UIManager.Instance?.ShowItemPickup(output);
        message = $"{potion.generatedName} ×{bottles} · {potion.grade}급 · {potion.QualityText} 제조 완료";
        return true;
    }

    public static bool Preview(AlchemyRecipeSO recipe, IReadOnlyList<InventorySlotData> selected,
        CharacterData crafter, out GeneratedPotionData potion, out float upgradeChance, out string message)
    {
        potion = null;
        upgradeChance = 0;
        message = "레시피와 재료, 작업자를 선택하세요.";
        if (recipe == null || recipe.result == null || recipe.result.consumableType != ConsumableType.Potion ||
            GameDataRegistry.Instance?.GetItem(recipe.result.uid) != recipe.result ||
            recipe.ingredients == null || recipe.ingredients.Count == 0 || selected == null ||
            selected.Count != recipe.ingredients.Count || !DispatchSettings.IsAvailable(PlayerManager.Instance?.GetCurrentPlayerData(), crafter) || crafter?.FinalStats == null || !crafter.IsAlive ||
            GameDataRegistry.Instance == null) return false;
        if (crafter.FinalStats.Intelligence < recipe.minimumIntelligence)
        {
            message = $"작업자의 지능이 {recipe.minimumIntelligence} 이상이어야 합니다.";
            return false;
        }
        var quantities = new Dictionary<InventorySlotData, int>();
        var strengths = new float[System.Enum.GetValues(typeof(AlchemyPropertyEffect)).Length];
        var rawProperties = new Dictionary<int, int>();
        bool neutralize = false;
        int catalystQuality = 0;
        for (int i = 0; i < selected.Count; i++)
        {
            var slot = selected[i];
            var requirement = recipe.ingredients[i];
            if (!Matches(slot, requirement) || slot.craftingLocked)
            {
                message = $"{i + 1}번 재료의 종류·티어·등급·잠금을 확인하세요.";
                return false;
            }
            quantities.TryGetValue(slot, out int used);
            quantities[slot] = used + requirement.count;
            if (quantities[slot] > slot.count) { message = "같은 묶음에서 사용할 재료 수량이 부족합니다."; return false; }
            var definition = (MaterialDefinitionSO)GameDataRegistry.Instance.GetItem(slot.itemUid);
            var material = MaterialInstanceData.FromSlot(slot, definition);
            if (definition.materialCategory == MaterialCategory.Catalyst)
            {
                neutralize |= definition.supportsNeutralization;
                catalystQuality = Mathf.Max(catalystQuality, (int)material.rarity);
            }
            foreach (var property in material.properties ?? new List<MaterialPropertyData>())
            {
                var data = property != null ? GameDataRegistry.Instance.GetMaterialProperty(property.propertyId) : null;
                if (data == null || property.strength < 1 || property.strength > 64 ||
                    (data.allowedCategories & definition.materialCategory) == 0)
                { message = "재료 성질 데이터가 유효하지 않습니다."; return false; }
                rawProperties.TryGetValue(property.propertyId, out int previous);
                rawProperties[property.propertyId] = previous + property.strength * requirement.count;
                if (data.alchemyEffect != AlchemyPropertyEffect.None)
                    strengths[(int)data.alchemyEffect] += property.strength * requirement.count;
            }
        }
        float originalRegeneration = strengths[(int)AlchemyPropertyEffect.Regeneration];
        var report = new StringBuilder();
        if (neutralize)
        {
            Cancel(strengths, AlchemyPropertyEffect.Acid, AlchemyPropertyEffect.Neutralization, "산성·중화", report);
            Cancel(strengths, AlchemyPropertyEffect.Poison, AlchemyPropertyEffect.Detoxification, "독성·해독", report);
            Cancel(strengths, AlchemyPropertyEffect.EffectBoost, AlchemyPropertyEffect.AbsorptionPenalty, "효과 증진·흡수 저해", report);
            Cancel(strengths, AlchemyPropertyEffect.Regeneration, AlchemyPropertyEffect.RegenerationSuppression, "재생·재생 억제", report);
        }
        else report.AppendLine("촉매가 중화 반응을 지원하지 않습니다.");
        float regeneration = Mathf.Max(0, strengths[(int)AlchemyPropertyEffect.Regeneration] -
            strengths[(int)AlchemyPropertyEffect.RegenerationSuppression]);
        int required = (int)recipe.requiredEffect;
        if ((required != 1 && required != 5 && required != 13) || strengths[required] <= 0 ||
            (required == (int)AlchemyPropertyEffect.Regeneration && regeneration <= 0))
        { message = "이 레시피에 필요한 회복 성질이 없습니다."; return false; }
        if (recipe.requiredSecondaryEffect != AlchemyPropertyEffect.None &&
            (strengths[(int)recipe.requiredSecondaryEffect] <= 0 ||
            (recipe.requiredSecondaryEffect == AlchemyPropertyEffect.Regeneration && regeneration <= 0)))
        { message = "복합 레시피에 필요한 두 번째 회복 성질이 없습니다."; return false; }
        float hpMultiplier = required == 1 ? recipe.primaryRecoveryMultiplier : recipe.secondaryRecoveryMultiplier;
        float hp = regeneration * hpMultiplier;
        float stamina = strengths[13] * (required == 13 ? recipe.primaryRecoveryMultiplier : recipe.secondaryRecoveryMultiplier);
        float mentality = strengths[5] * (required == 5 ? recipe.primaryRecoveryMultiplier : recipe.secondaryRecoveryMultiplier);
        float total = originalRegeneration * hpMultiplier + stamina + mentality;
        float budget = Mathf.Min(1, Mathf.Max(1, recipe.maximumRecoveryStrength) / Mathf.Max(1, total));
        float modifier = 1 + Mathf.Clamp((strengths[4] - strengths[12]) * recipe.boostPerStrength,
            -recipe.maxRecoveryModifier, recipe.maxRecoveryModifier);
        float primary = Mathf.Clamp(required == (int)AlchemyPropertyEffect.Regeneration ? regeneration : strengths[required], 1, 64);
        var grade = (TraitGrade)Mathf.Clamp(Mathf.FloorToInt(Mathf.Log(primary, 2)), 0, 6);
        int poisonStacks = 0;
        for (float poison = strengths[(int)AlchemyPropertyEffect.Poison];
            poison >= Mathf.Max(1, recipe.minimumPoisonStrength); poison /= 2)
            poisonStacks++;
        potion = new GeneratedPotionData
        {
            version = 2, recipeId = recipe.id, grade = grade,
            hpRecovery = Mathf.FloorToInt(hp * budget * modifier * recipe.hpPerStrength),
            staminaRecovery = Mathf.FloorToInt(stamina * budget * modifier * recipe.staminaPerStrength),
            mentalityRecovery = Mathf.FloorToInt(mentality * budget * modifier * recipe.mentalityPerStrength),
            hpLoss = Mathf.CeilToInt(strengths[2] * recipe.corrosionPerStrength),
            staminaLoss = Mathf.CeilToInt(strengths[10] * recipe.resourceLossPerStrength),
            mentalityLoss = Mathf.CeilToInt(strengths[11] * recipe.resourceLossPerStrength),
            poisonStacks = poisonStacks
        };
        if (potion.hpRecovery + potion.staminaRecovery + potion.mentalityRecovery <= 0)
        { potion = null; message = "회복 효과가 너무 약해 포션을 만들 수 없습니다."; return false; }
        foreach (var entry in rawProperties.OrderBy(entry => entry.Key))
        {
            var property = GameDataRegistry.Instance.GetMaterialProperty(entry.Key);
            int remaining = property.alchemyEffect == AlchemyPropertyEffect.None ? entry.Value :
                Mathf.FloorToInt(strengths[(int)property.alchemyEffect]);
            if (remaining > 0) potion.residualProperties.Add(new MaterialPropertyData { propertyId = entry.Key, strength = remaining });
        }
        SetTolerance(potion, recipe, strengths[8] - strengths[9]);
        if (strengths[4] > 0 && grade < TraitGrade.S)
            upgradeChance = Mathf.Min(recipe.maximumUpgradeChance,
                (0.02f + catalystQuality * 0.03f + Mathf.Max(0, crafter.FinalStats.Intelligence) * 0.001f) *
                Mathf.Min(1, strengths[4] / Mathf.Max(1, primary)));
        message = report + PotionEffects.Describe(potion) +
            $"\n품질 {grade}  ·  상급 결과 확률 {upgradeChance:P0}\n제작 비용 {recipe.goldCost:N0} G";
        return true;
    }

    public static bool Matches(InventorySlotData slot, CraftingMaterialRequirement requirement)
    {
        if (slot == null || requirement == null || requirement.count < 1 || slot.count < 1 ||
            slot.IsGeneratedEquipment() || slot.potion != null || slot.IsMonsterEssence() || slot.IsSkillBook() ||
            GameDataRegistry.Instance?.GetItem(slot.itemUid) is not MaterialDefinitionSO material) return false;
        if (requirement.material != null ? material != requirement.material :
            (material.materialCategory & requirement.allowedCategories) == 0) return false;
        var data = MaterialInstanceData.FromSlot(slot, material);
        return data.tier >= Mathf.Max(1, requirement.minTier) && data.rarity >= requirement.minRarity;
    }

    public static bool TryCraft(PlayerData player, CharacterData crafter, AlchemyRecipeSO recipe,
        IReadOnlyList<InventorySlotData> selected, out string message)
    {
        message = "연금은 마을에서 할 수 있습니다.";
        if (PlayerManager.Instance?.CanManageCompany != true ||
            !ReferenceEquals(player, PlayerManager.Instance.GetCurrentPlayerData()) ||
            crafter == null || player.characterIds?.Contains(crafter.ID) != true ||
            GameDataRegistry.Instance?.alchemyRecipes.Contains(recipe) != true) return false;
        if (!Preview(recipe, selected, crafter, out var potion, out float chance, out message)) return false;
        if (player.gold < Mathf.Max(0, recipe.goldCost)) { message = "골드가 부족합니다."; return false; }
        var quantities = new Dictionary<InventorySlotData, int>();
        for (int i = 0; i < selected.Count; i++)
        {
            var slot = selected[i];
            if (!player.accountStorage.Contains(slot)) { message = "창고 재료가 변경되었습니다."; return false; }
            quantities.TryGetValue(slot, out int count);
            quantities[slot] = count + recipe.ingredients[i].count;
        }
        var upgraded = Upgrade(potion, recipe);
        var simulation = player.accountStorage.Select(SharedInventoryUtility.CloneInventorySlot).ToList();
        foreach (var entry in quantities)
            simulation[player.accountStorage.IndexOf(entry.Key)].count -= entry.Value;
        simulation.RemoveAll(slot => slot == null || slot.count <= 0);
        if (!CanStore(simulation, potion, recipe.result, player.CompanyStorageCapacity) ||
            (chance > 0 && !CanStore(simulation, upgraded, recipe.result, player.CompanyStorageCapacity)))
        { message = "완성 포션을 보관할 창고 공간이 부족합니다."; return false; }
        var previousStorage = player.accountStorage.ToArray();
        var previousCounts = previousStorage.Where(slot => slot != null).Distinct().ToDictionary(slot => slot, slot => slot.count);
        int previousGold = player.gold;
        var previousRandom = Random.state;
        if (chance > 0 && Random.value < chance) potion = upgraded;
        foreach (var entry in quantities) entry.Key.count -= entry.Value;
        player.accountStorage.RemoveAll(slot => slot == null || slot.count <= 0);
        var output = new InventorySlotData { itemUid = recipe.result.uid, count = 1, potion = potion };
        bool stored = SharedInventoryUtility.AddCraftedSlot(player.accountStorage, output);
        if (stored) player.gold -= Mathf.Max(0, recipe.goldCost);
        if (!stored || !PlayerManager.Instance.TrySavePlayerData())
        {
            player.gold = previousGold;
            player.accountStorage.Clear();
            player.accountStorage.AddRange(previousStorage);
            foreach (var entry in previousCounts) entry.Key.count = entry.Value;
            Random.state = previousRandom;
            message = stored ? "저장에 실패하여 제조를 취소하고 재료와 골드를 복원했습니다." :
                "포션을 보관하지 못해 재료 소비를 취소했습니다.";
            return false;
        }
        SharedInventoryUtility.NotifyInventoryChanged();
        UIManager.Instance?.ShowItemPickup(output);
        message = $"{recipe.result.itemName} ({potion.grade}) 제작 완료\n" + PotionEffects.Describe(potion);
        return true;
    }

    private static bool CanStore(List<InventorySlotData> storage, GeneratedPotionData potion,
        ConsumableDefinitionSO item, int capacity) => storage.Count < capacity ||
        storage.Any(slot => !slot.craftingLocked && slot.itemUid == item.uid && slot.potion?.StackKey() == potion.StackKey() &&
            slot.count < Mathf.Max(1, item.maxStack));

    private static void Cancel(float[] values, AlchemyPropertyEffect a, AlchemyPropertyEffect b, string name, StringBuilder report)
    {
        float amount = Mathf.Min(values[(int)a], values[(int)b]);
        values[(int)a] -= amount;
        values[(int)b] -= amount;
        if (amount > 0) report.AppendLine($"{name} 상쇄 {amount:0}");
    }

    private static void SetTolerance(GeneratedPotionData potion, AlchemyRecipeSO recipe, float propertyDifference)
    {
        float power = potion.hpRecovery / Mathf.Max(0.01f, recipe.hpPerStrength) +
            potion.staminaRecovery / Mathf.Max(0.01f, recipe.staminaPerStrength) +
            potion.mentalityRecovery / Mathf.Max(0.01f, recipe.mentalityPerStrength);
        potion.toleranceGain = Mathf.Clamp(Mathf.CeilToInt(recipe.baseTolerance + power * recipe.tolerancePerRecoveryStrength +
            propertyDifference * recipe.tolerancePerPropertyStrength), Mathf.Max(1, recipe.minimumTolerance),
            Mathf.Max(recipe.minimumTolerance, recipe.maximumTolerance));
    }

    public static GeneratedPotionData Upgrade(GeneratedPotionData potion, AlchemyRecipeSO recipe)
    {
        var result = potion.Clone();
        if (result.grade == TraitGrade.S) return result;
        result.grade++;
        result.hpRecovery = Mathf.FloorToInt(result.hpRecovery * 1.25f);
        result.staminaRecovery = Mathf.FloorToInt(result.staminaRecovery * 1.25f);
        result.mentalityRecovery = Mathf.FloorToInt(result.mentalityRecovery * 1.25f);
        float extraPower = (result.hpRecovery - potion.hpRecovery) / Mathf.Max(0.01f, recipe.hpPerStrength) +
            (result.staminaRecovery - potion.staminaRecovery) / Mathf.Max(0.01f, recipe.staminaPerStrength) +
            (result.mentalityRecovery - potion.mentalityRecovery) / Mathf.Max(0.01f, recipe.mentalityPerStrength);
        result.toleranceGain = Mathf.Clamp(potion.toleranceGain + Mathf.CeilToInt(extraPower * recipe.tolerancePerRecoveryStrength),
            Mathf.Max(1, recipe.minimumTolerance), Mathf.Max(recipe.minimumTolerance, recipe.maximumTolerance));
        return result;
    }
}
