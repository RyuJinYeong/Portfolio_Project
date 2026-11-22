using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public static class StatusEffectProcessor
{
    public const int WatchingStatusId = 1031;
    public const int LegInjuryStatusId = 1032;

    internal static bool RefreshWatching(CharacterManager target)
    {
        var effects = target?.character?.StatusEffects;
        if (effects == null || !effects.Exists(s => s?.statusEffectId == WatchingStatusId)) return false;
        bool changed = effects.RemoveAll(s =>
        {
            if (s?.statusEffectId != WatchingStatusId) return false;
            var watcher = GameManager.Instance?.GetAllCharacters()?.Find(c => c?.character?.ID == s.sourceCharacterId);
            return TurnManager.Instance?.IsBattleInProgress != true || target.character.IsAlive != true ||
                watcher?.character?.IsAlive != true || watcher.character.IsMine == target.character.IsMine ||
                SpawnPointManager.Instance?.IsInMeleeRange(watcher.BattleCell, target.BattleCell, 1) != true;
        }) > 0;
        if (changed) target.UpdateCharacterUI();
        return effects.Exists(s => s?.statusEffectId == WatchingStatusId && s.stack > 0);
    }

    public static bool AddExpeditionStatus(ActiveQuestRuntime runtime, int statusId, int stacks)
    {
        var definition = GameDataRegistry.Instance?.GetStatusEffect(statusId);
        if (runtime == null || stacks <= 0 || definition == null ||
            definition.durationType != StatusDurationType.Expedition ||
            definition.effectType != StatusEffectType.ExpeditionModifier) return false;
        runtime.expeditionStatuses ??= new();
        var effect = runtime.expeditionStatuses.Find(s => s != null && s.statusEffectId == statusId);
        if (effect == null)
        {
            effect = new StatusEffectRuntimeData { statusEffectId = statusId };
            runtime.expeditionStatuses.Add(effect);
        }
        effect.stack = definition.maxStack > 0 ? Mathf.Min(definition.maxStack, effect.stack + stacks) : effect.stack + stacks;
        return true;
    }

    public static IEnumerable<StatusEffectRuntimeData> GetExpeditionStatuses(CharacterData character)
    {
        var runtime = QuestManager.Instance?.active;
        if (character == null || runtime == null || runtime.greed?.settled == true) yield break;
        GreedDungeon.MigratePenalties(runtime);
        bool ally = runtime.partyCharacterIds?.Contains(character.ID) == true;
        bool enemy = !ally && !character.IsMine && character.monsterRoleId > 0;
        if (!ally && !enemy) yield break;
        var condition = runtime.greed == null && !runtime.stageConditionRemoved && runtime.def != null
            ? GameDataRegistry.Instance?.GetStatusEffect(runtime.def.stageConditionId) : null;
        if (condition?.durationType == StatusDurationType.Expedition &&
            condition.effectType == StatusEffectType.ExpeditionModifier &&
            (condition.expeditionTargetsBothSides || condition.expeditionTargetsEnemies == enemy))
            yield return new StatusEffectRuntimeData
            {
                statusEffectId = condition.id,
                stack = Mathf.Max(1, runtime.def.stageConditionStacks)
            };
        foreach (var effect in runtime.expeditionStatuses ?? new())
        {
            if (effect == null || effect.stack <= 0) continue;
            var definition = GameDataRegistry.Instance?.GetStatusEffect(effect.statusEffectId);
            if (definition?.durationType == StatusDurationType.Expedition &&
                definition.effectType == StatusEffectType.ExpeditionModifier &&
                (definition.expeditionTargetsBothSides || definition.expeditionTargetsEnemies == enemy))
                yield return effect;
        }
    }

    public static void ApplyExpeditionStats(CharacterData character)
    {
        if (character?.FinalStats == null) return;
        var flat = new CharacterStats();
        var percent = new CharacterStats();
        bool changed = false;
        foreach (var effect in GetExpeditionStatuses(character))
        {
            var definition = GameDataRegistry.Instance.GetStatusEffect(effect.statusEffectId);
            flat += definition.expeditionFlatStats?.ShiftOperator(effect.stack - 1);
            percent += definition.expeditionPercentStats?.ShiftOperator(effect.stack - 1);
            changed = true;
        }
        if (!changed) return;
        var before = character.FinalStats;
        var stats = before.Copy();
        CharacterData.ApplyPercentageStats(stats, percent);
        stats += flat;
        stats.ClampNonNegative();
        stats.MaxHp = Mathf.Max(1, stats.MaxHp);
        stats.MaxMentality = Mathf.Max(1, stats.MaxMentality);
        stats.MaxStamina = Mathf.Max(1, stats.MaxStamina);
        stats.SlashResistance = Mathf.Min(Mathf.Max(90, before.SlashResistance), stats.SlashResistance);
        stats.PierceResistance = Mathf.Min(Mathf.Max(90, before.PierceResistance), stats.PierceResistance);
        stats.SmashResistance = Mathf.Min(Mathf.Max(90, before.SmashResistance), stats.SmashResistance);
        stats.FireResistance = Mathf.Min(Mathf.Max(90, before.FireResistance), stats.FireResistance);
        stats.IceResistance = Mathf.Min(Mathf.Max(90, before.IceResistance), stats.IceResistance);
        stats.LightningResistance = Mathf.Min(Mathf.Max(90, before.LightningResistance), stats.LightningResistance);
        character.FinalStats = stats;
    }

    public static int ExpeditionRecoveryPercent(CharacterData character, bool potion, bool hp)
    {
        int healing = 100, effects = 100;
        foreach (var effect in GetExpeditionStatuses(character))
        {
            var definition = GameDataRegistry.Instance.GetStatusEffect(effect.statusEffectId);
            healing += definition.hpRecoveryPercentPerStack * effect.stack;
            effects += definition.potionEffectPercentPerStack * effect.stack;
        }
        int percent = (hp ? Mathf.Max(0, healing) : 100) * (potion ? Mathf.Max(0, effects) : 100) / 100;
        return potion && character?.HasTraitFlag(TraitSpecialFlag.PoorAbsorption) == true
            ? percent * 70 / 100 : percent;
    }

    public static string ExpeditionEffectText(StatusEffectDefinitionSO definition, int stacks) =>
        !string.IsNullOrEmpty(definition.expeditionEffectFormat)
            ? definition.expeditionEffectFormat.Replace("{0}", stacks.ToString())
            : $"{definition.statusName} {stacks}중첩";

    public const int PoisonStatusId = 3001;

    public static int ApplyPoisonAttempts(CharacterData source, CharacterData target, SkillDefinitionSO skill, StatusEffectApplyData effect)
    {
        if (effect == null || effect.statusEffectId != PoisonStatusId || target == null ||
            !target.IsAlive || target.CurrentHp <= 0 || !CanApplyStatus(target, PoisonStatusId)) return 0;
        int applied = 0;
        var single = new StatusEffectApplyData { statusEffectId = PoisonStatusId, stackAmount = 1 };
        for (int i = 0; i < Mathf.Max(1, effect.stackAmount); i++)
            if (StatusEffectCalculator.RollStatusApply(source, target, skill, effect, Random.Range(1, 101)))
            {
                ApplyStatus(target, single, source?.ID, source);
                applied++;
            }
        return applied;
    }

    public static void ApplyStatus(CharacterData target, StatusEffectApplyData applyData, string sourceCharacterId = null, CharacterData source = null)
    {
        if (target == null || applyData == null)
            return;

        StatusEffectDefinitionSO def = GameDataRegistry.Instance.GetStatusEffect(applyData.statusEffectId);

        if (def == null || !CanApplyStatus(target, def.id))
            return;

        if (def.id == PoisonStatusId)
        {
            target.PotionPoisons ??= new List<PotionPoisonData>();
            target.PotionPoisons.Add(new PotionPoisonData
            {
                stack = Mathf.Max(1, applyData.stackAmount), sourceCharacterId = sourceCharacterId
            });
            SyncPoisonStatus(target);
            return;
        }

        if (target.StatusEffects == null)
            target.StatusEffects = new List<StatusEffectRuntimeData>();

        StatusEffectRuntimeData existing = target.StatusEffects
            .FirstOrDefault(s => s != null && s.statusEffectId == applyData.statusEffectId &&
                (def.id != WatchingStatusId || s.sourceCharacterId == sourceCharacterId));

        int stackAmount = applyData.stackAmount;

        stackAmount = Mathf.Max(1, stackAmount);

        if (existing == null)
        {
            existing = new StatusEffectRuntimeData
            {
                statusEffectId = applyData.statusEffectId,
                sourceCharacterId = sourceCharacterId,
                remainingRounds = def.remainingRoundsOnApply
            };
            target.StatusEffects.Add(existing);
        }

        if (def.effectType == StatusEffectType.TurnDamage || def.effectType == StatusEffectType.DamageTakenPerHit)
        {
            EnsureDamageStacks(existing, def);
            if (source == null && !string.IsNullOrEmpty(sourceCharacterId))
                source = GameManager.Instance?.GetAllCharacters()
                    .Find(manager => manager != null && manager.character.ID == sourceCharacterId)?.character;
            int damage = def.fixedDamagePerStack;
            if (source?.FinalStats != null && def.damagePerStackAttackMultiplier > 0f)
                damage = Mathf.Max(1, Mathf.RoundToInt(GetDamageBasePower(source, def.damageType) * def.damagePerStackAttackMultiplier));
            existing.damageStacks.Add(new StatusEffectStackData
            {
                stack = stackAmount,
                damagePerStack = Mathf.Max(1, damage),
                sourceCharacterId = sourceCharacterId
            });
        }

        if (def.movementPerStack != 0)
            existing.remainingRounds = def.remainingRoundsOnApply;
        existing.stack += stackAmount;
        if (def.maxStack > 0 && existing.stack > def.maxStack)
        {
            if (def.automaticResultStatusId > 0 && CanApplyStatus(target, def.automaticResultStatusId))
            {
                ConsumeStatusStack(target, def.id, def.maxStack + 1, false);
                ApplyStatus(target, new StatusEffectApplyData
                {
                    statusEffectId = def.automaticResultStatusId,
                    stackAmount = 1
                }, sourceCharacterId, source);
            }
            if (existing.stack > def.maxStack)
                ConsumeStatusStack(target, def.id, existing.stack - def.maxStack, false);
        }
        if (def.movementPerStack != 0) target.UpdateFinalSpecialStats();
    }

    public static bool CanApplyStatus(CharacterData target, int statusEffectId)
    {
        StatusEffectDefinitionSO def = GameDataRegistry.Instance?.GetStatusEffect(statusEffectId);
        if (target == null || def == null)
            return false;
        if (def.immunityStatusId <= 0)
            return true;
        return target.StatusEffects == null || !target.StatusEffects.Any(s => s != null && s.stack > 0 &&
            (s.statusEffectId == statusEffectId ||
             (GameDataRegistry.Instance.GetStatusEffect(s.statusEffectId) is BuffDefinitionSO buff &&
              buff.blockedStatusId == statusEffectId)));
    }

    private static void EnsureDamageStacks(StatusEffectRuntimeData runtime, StatusEffectDefinitionSO def)
    {
        runtime.damageStacks ??= new List<StatusEffectStackData>();
        if (runtime.damageStacks.Count == 0 && runtime.stack > 0)
            runtime.damageStacks.Add(new StatusEffectStackData
            {
                stack = runtime.stack,
                damagePerStack = Mathf.Max(1, def.fixedDamagePerStack),
                sourceCharacterId = runtime.sourceCharacterId
            });
    }

    public static int GetPoisonStack(CharacterData target) => (int)System.Math.Min(int.MaxValue,
        target?.PotionPoisons?.Where(poison => poison != null && poison.stack > 0).Sum(poison => (long)poison.stack) ?? 0L);

    public static void SyncPoisonStatus(CharacterData target)
    {
        if (target == null) return;
        target.PotionPoisons?.RemoveAll(poison => poison == null || (poison.stack <= 0 && (poison.damage <= 0 || poison.rounds <= 0)));
        if (target.PotionPoisons == null || target.PotionPoisons.Count == 0)
        {
            target.StatusEffects?.RemoveAll(status => status != null && status.statusEffectId == PoisonStatusId);
            return;
        }
        target.StatusEffects ??= new List<StatusEffectRuntimeData>();
        var runtime = target.StatusEffects.FirstOrDefault(status => status != null && status.statusEffectId == PoisonStatusId);
        if (runtime == null)
        {
            runtime = new StatusEffectRuntimeData { statusEffectId = PoisonStatusId };
            target.StatusEffects.Add(runtime);
        }
        runtime.stack = (int)System.Math.Min(int.MaxValue, target.PotionPoisons.Sum(poison => (long)Mathf.Max(1, poison.stack)));
        runtime.remainingRounds = target.PotionPoisons.Max(poison => poison.rounds);
        runtime.damageStacks = target.PotionPoisons.Select(poison => new StatusEffectStackData
        {
            stack = Mathf.Max(1, poison.stack), damagePerStack = poison.stack > 0 ? 0 : poison.damage,
            sourceCharacterId = poison.sourceCharacterId
        }).ToList();
    }

    public static void ApplyTurnEffects(CharacterManager targetManager)
    {
        if (targetManager == null || targetManager.character == null)
            return;

        CharacterData target = targetManager.character;
        int poisonStack = GetPoisonStack(target);
        if (poisonStack > 0 && target.IsAlive && target.CurrentHp > 0)
        {
            var sourceId = target.PotionPoisons.LastOrDefault(poison => poison != null && poison.stack > 0)?.sourceCharacterId;
            int damage = (int)System.Math.Min(int.MaxValue, System.Math.Max(1L, (long)target.CurrentHp * poisonStack * 2 / 100));
            ApplyFixedDamage(targetManager, damage, "중독");
            target.PotionPoisons.First(poison => poison != null && poison.stack > 0).stack--;
            if (!target.IsAlive && !string.IsNullOrEmpty(sourceId))
                GameManager.Instance?.GetAllCharacters()
                    .Find(manager => manager != null && manager.character.ID == sourceId)?.RecoverOnKill(target, true);
        }
        if (target.PotionPoisons != null)
        {
            foreach (var poison in target.PotionPoisons.ToList())
            {
                if (!target.IsAlive) break;
                if (poison == null || poison.stack > 0 || poison.rounds <= 0) continue;
                ApplyFixedDamage(targetManager, poison.damage, "기존 포션 중독");
                poison.rounds--;
            }
            target.PotionPoisons.RemoveAll(poison => poison == null || (poison.stack <= 0 && poison.rounds <= 0));
        }
        SyncPoisonStatus(target);

        if (target.StatusEffects == null)
            return;

        foreach (StatusEffectRuntimeData runtime in target.StatusEffects.ToList())
        {
            if (runtime == null)
                continue;

            StatusEffectDefinitionSO def = GameDataRegistry.Instance.GetStatusEffect(runtime.statusEffectId);

            if (def == null)
                continue;

            if (def.effectType != StatusEffectType.TurnDamage)
                continue;

            EnsureDamageStacks(runtime, def);
            foreach (StatusEffectStackData batch in runtime.damageStacks)
            {
                bool wasAlive = target.IsAlive && target.CurrentHp > 0;
                if (!wasAlive) break;
                ApplyFixedDamage(targetManager, batch.stack * batch.damagePerStack, def.statusName);
                if (!target.IsAlive && !string.IsNullOrEmpty(batch.sourceCharacterId))
                {
                    CharacterManager source = GameManager.Instance?.GetAllCharacters()
                        .Find(manager => manager != null && manager.character.ID == batch.sourceCharacterId);
                    source?.RecoverOnKill(target, wasAlive);
                }
            }
        }
    }

    public static int ApplyCounterStatusPenalty(
    CharacterData target,
    SkillDefinitionSO counterSkill,
    int baseChance)
    {
        if (target == null || target.StatusEffects == null || counterSkill == null)
            return baseChance;

        float debuffPower = 0f;

        foreach (StatusEffectRuntimeData runtime in target.StatusEffects)
        {
            if (runtime == null)
                continue;

            StatusEffectDefinitionSO def = GameDataRegistry.Instance.GetStatusEffect(runtime.statusEffectId);

            if (def == null)
                continue;

            switch (def.effectType)
            {
                case StatusEffectType.CounterSuccessPenalty:
                    debuffPower += runtime.stack * def.counterPenaltyPerStack;
                    break;

                case StatusEffectType.PhysicalCounterPenalty:
                    if (counterSkill.type == SkillType.Physical)
                        debuffPower += runtime.stack * def.counterPenaltyPerStack;
                    break;

                case StatusEffectType.MagicalCounterPenalty:
                    if (counterSkill.type == SkillType.Magical)
                        debuffPower += runtime.stack * def.counterPenaltyPerStack;
                    break;
            }
        }

        if (debuffPower <= 0f)
            return baseChance;

        float finalChance = baseChance - debuffPower;

        return Mathf.Clamp(Mathf.RoundToInt(finalChance), 0, 100);
    }

    public static int ApplyDamageTakenPerHitEffects(CharacterManager targetManager)
    {
        if (targetManager == null || targetManager.character == null)
            return 0;

        CharacterData target = targetManager.character;

        if (target.StatusEffects == null)
            return 0;

        int totalAdditionalDamage = 0;

        foreach (StatusEffectRuntimeData runtime in target.StatusEffects)
        {
            if (runtime == null)
                continue;

            StatusEffectDefinitionSO def = GameDataRegistry.Instance.GetStatusEffect(runtime.statusEffectId);

            if (def == null)
                continue;

            if (def.effectType != StatusEffectType.DamageTakenPerHit)
                continue;

            EnsureDamageStacks(runtime, def);
            int damage = runtime.damageStacks.Sum(batch => batch.stack * batch.damagePerStack);
            totalAdditionalDamage += damage;
        }

        if (totalAdditionalDamage > 0)
            ApplyFixedDamage(targetManager, totalAdditionalDamage, "열상 추가 피해");

        return totalAdditionalDamage;
    }

    public static void ReduceDurations(CharacterData target)
    {
        if (target == null || target.StatusEffects == null)
            return;

        for (int i = target.StatusEffects.Count - 1; i >= 0; i--)
        {
            StatusEffectRuntimeData runtime =
                target.StatusEffects[i];

            if (runtime == null)
            {
                target.StatusEffects.RemoveAt(i);
                continue;
            }

            if (runtime.statusEffectId == WatchingStatusId) continue;

            StatusEffectDefinitionSO def =
                GameDataRegistry.Instance.GetStatusEffect(
                    runtime.statusEffectId);

            if (def != null && (IsCounterImmunity(def.effectType) || def.effectType == StatusEffectType.TurnDamage ||
                def.effectType == StatusEffectType.Poison))
                continue;
            if (def != null && def.remainingRoundsOnApply > 0)
            {
                if (runtime.remainingRounds <= 0)
                    runtime.remainingRounds = def.remainingRoundsOnApply;
                if (--runtime.remainingRounds <= 0)
                {
                    target.StatusEffects.RemoveAt(i);
                    if (def.movementPerStack != 0) target.UpdateFinalSpecialStats();
                }
                continue;
            }

            ConsumeStatusStack(target, runtime.statusEffectId, 1, false);
        }
    }

    public static int GetCounterSuccessPenalty(CharacterData target, SkillDefinitionSO counterSkill)
    {
        if (target == null || target.StatusEffects == null || counterSkill == null)
            return 0;

        int penalty = 0;

        foreach (StatusEffectRuntimeData runtime in target.StatusEffects)
        {
            if (runtime == null)
                continue;

            StatusEffectDefinitionSO def = GameDataRegistry.Instance.GetStatusEffect(runtime.statusEffectId);

            if (def == null)
                continue;

            switch (def.effectType)
            {
                case StatusEffectType.CounterSuccessPenalty:
                    penalty += runtime.stack * def.counterPenaltyPerStack;
                    break;

                case StatusEffectType.PhysicalCounterPenalty:
                    if (counterSkill.type == SkillType.Physical)
                        penalty += runtime.stack * def.counterPenaltyPerStack;
                    break;

                case StatusEffectType.MagicalCounterPenalty:
                    if (counterSkill.type == SkillType.Magical)
                        penalty += runtime.stack * def.counterPenaltyPerStack;
                    break;
            }
        }

        return penalty;
    }

    public static bool ConsumeCancelNextCounterStatus(CharacterData target, SkillDefinitionSO counterSkill = null)
    {
        if (target == null || target.StatusEffects == null)
            return false;

        for (int i = 0; i < target.StatusEffects.Count; i++)
        {
            StatusEffectRuntimeData runtime = target.StatusEffects[i];

            if (runtime == null)
                continue;

            StatusEffectDefinitionSO def = GameDataRegistry.Instance.GetStatusEffect(runtime.statusEffectId);

            if (def == null)
                continue;

            bool matches = def.effectType == StatusEffectType.CancelNextCounter ||
                (def.effectType == StatusEffectType.CancelNextPhysicalCounter &&
                 counterSkill != null && counterSkill.type != SkillType.Magical) ||
                (def.effectType == StatusEffectType.CancelNextMagicalCounter &&
                 counterSkill != null && counterSkill.type != SkillType.Physical);
            if (!matches)
                continue;

            target.StatusEffects.RemoveAt(i);
            if (GameDataRegistry.Instance.GetStatusEffect(def.immunityStatusId) is BuffDefinitionSO immunity)
                ApplyStatus(target, new StatusEffectApplyData
                {
                    statusEffectId = def.immunityStatusId,
                    stackAmount = Mathf.Max(1, immunity.incomingAttackDuration)
                });

            return true;
        }

        return false;
    }

    public static bool IsCounterImmunity(StatusEffectType effectType)
    {
        return effectType == StatusEffectType.CounterImmunity ||
            effectType == StatusEffectType.PhysicalCounterImmunity ||
            effectType == StatusEffectType.MagicalCounterImmunity;
    }

    public static void CompleteIncomingAttack(CharacterData target, SkillDefinitionSO skill,
        List<StatusEffectRuntimeData> immunitiesBeforeAttack)
    {
        if (target?.StatusEffects == null || skill == null || skill.isCounterSkill || immunitiesBeforeAttack == null)
            return;
        bool physical = skill.type != SkillType.Magical;
        bool magical = skill.type != SkillType.Physical;
        foreach (StatusEffectRuntimeData immunity in immunitiesBeforeAttack)
        {
            if (!target.StatusEffects.Contains(immunity))
                continue;
            StatusEffectDefinitionSO def = GameDataRegistry.Instance.GetStatusEffect(immunity.statusEffectId);
            if (def == null)
                continue;
            if (def.effectType == StatusEffectType.CounterImmunity ||
                (def.effectType == StatusEffectType.PhysicalCounterImmunity && physical) ||
                (def.effectType == StatusEffectType.MagicalCounterImmunity && magical))
            {
                if (--immunity.stack <= 0)
                    target.StatusEffects.Remove(immunity);
            }
        }
    }

    public static int ConsumeStatusStack(
    CharacterData target,
    int statusEffectId,
    int maxConsumeStack,
    bool consumeAllStacks,
    bool removeConsumedStacks = true)
    {
        if (target == null || target.StatusEffects == null)
            return 0;

        StatusEffectRuntimeData runtime = target.StatusEffects
            .FirstOrDefault(s => s != null && s.statusEffectId == statusEffectId);

        if (runtime == null)
            return 0;

        int consumeAmount = consumeAllStacks
            ? runtime.stack
            : Mathf.Min(runtime.stack, maxConsumeStack);

        if (consumeAmount <= 0)
            return 0;

        if (removeConsumedStacks)
        {
            if (statusEffectId == PoisonStatusId && target.PotionPoisons != null)
            {
                int poisonRemaining = consumeAmount;
                while (poisonRemaining > 0 && target.PotionPoisons.Count > 0)
                {
                    var poison = target.PotionPoisons[0];
                    int removed = Mathf.Min(poisonRemaining, Mathf.Max(1, poison.stack));
                    poisonRemaining -= removed;
                    poison.stack -= removed;
                    if (poison.stack <= 0) target.PotionPoisons.RemoveAt(0);
                }
            }
            int remaining = consumeAmount;
            if (runtime.damageStacks != null)
            {
                while (remaining > 0 && runtime.damageStacks.Count > 0)
                {
                    StatusEffectStackData batch = runtime.damageStacks[0];
                    int removed = Mathf.Min(remaining, batch.stack);
                    batch.stack -= removed;
                    remaining -= removed;
                    if (batch.stack <= 0)
                        runtime.damageStacks.RemoveAt(0);
                }
            }
            runtime.stack -= consumeAmount;

            if (runtime.stack <= 0)
                target.StatusEffects.Remove(runtime);
            if (statusEffectId == PoisonStatusId)
                SyncPoisonStatus(target);
            if ((GameDataRegistry.Instance?.GetStatusEffect(statusEffectId)?.movementPerStack ?? 0) != 0)
                target.UpdateFinalSpecialStats();
        }

        return consumeAmount;
    }

    public static int ApplyStatusConsumeEffect(
        CharacterManager casterManager,
        CharacterManager targetManager,
        StatusConsumeEffectData effect)
    {
        if (casterManager == null || casterManager.character == null)
            return 0;

        if (targetManager == null || targetManager.character == null)
            return 0;

        if (!targetManager.character.IsAlive || targetManager.character.CurrentHp <= 0)
            return 0;

        if (effect == null)
            return 0;

        if (effect.resultStatusId > 0 && !CanApplyStatus(targetManager.character, effect.resultStatusId))
            return 0;

        int consumedStack = ConsumeStatusStack(
            targetManager.character,
            effect.sourceStatusId,
            effect.maxConsumeStack,
            effect.consumeAllStacks,
            effect.resultStatusId <= 0 && effect.removeConsumedStacks);

        if (consumedStack <= 0)
            return 0;

        int totalDamage = 0;

        if (effect.damagePerStackAttackMultiplier > 0f)
        {
            int basePower = GetDamageBasePower(casterManager.character, effect.damageType);
            CharacterStats casterStats = casterManager.character.FinalStats;
            int affinityBonus = casterStats == null ? 0 : effect.damageAttribute switch
            {
                SkillAttribute.Fire => casterStats.FireAffinity,
                SkillAttribute.Ice => casterStats.IceAffinity,
                SkillAttribute.Lightning => casterStats.LightningAffinity,
                SkillAttribute.Slash => casterStats.SlashAffinity,
                SkillAttribute.Pierce => casterStats.PierceAffinity,
                SkillAttribute.Smash => casterStats.SmashAffinity,
                _ => 0
            };

            int damage = Mathf.RoundToInt(
                basePower *
                effect.damagePerStackAttackMultiplier *
                consumedStack *
                Mathf.Max(0f, 1f + affinityBonus / 100f));

            if (damage > 0)
            {
                SkillType damageType = effect.damageType;

                if (damageType == SkillType.Mixed)
                    damageType = SkillType.Physical;

                bool wasAlive = targetManager.character.IsAlive && targetManager.character.CurrentHp > 0;
                totalDamage = targetManager.TakeDamage(
                    damage,
                    damageType,
                    effect.damageAttribute);
                casterManager.RecoverOnKill(targetManager.character, wasAlive);
            }
        }

        if (effect.resultStatusId > 0)
        {
            StatusEffectApplyData resultApplyData =
                new StatusEffectApplyData
                {
                    statusEffectId =
                        effect.resultStatusId,

                    baseChance =
                        effect.resultBaseChance +
                        effect.resultChancePerConsumedStack *
                        consumedStack,

                    stackAmount = Mathf.Max(
                        1,
                        effect.resultStackAmount)
                };

            int chance =
                StatusEffectCalculator.GetStatusApplyChance(
                    casterManager.character,
                    targetManager.character,
                    null,
                    resultApplyData);

            int roll = Random.Range(1, 101);

            if (roll <= chance)
            {
                ConsumeStatusStack(targetManager.character, effect.sourceStatusId, consumedStack, false,
                    effect.removeConsumedStacks);
                ApplyStatus(
                    targetManager.character,
                    resultApplyData,
                    casterManager.character.ID,
                    casterManager.character);

                Debug.Log(
                    $"{targetManager.character.Name}에게 " +
                    $"결과 상태이상 {effect.resultStatusId} 적용 성공 " +
                    $"확률:{chance}% 굴림:{roll}");
            }
            else
            {
                Debug.Log(
                    $"{targetManager.character.Name}에게 " +
                    $"결과 상태이상 {effect.resultStatusId} 적용 실패 " +
                    $"확률:{chance}% 굴림:{roll}");
            }
        }

        return totalDamage;
    }

    private static int GetDamageBasePower(CharacterData caster, SkillType damageType)
    {
        if (caster == null || caster.FinalStats == null)
            return 0;

        switch (damageType)
        {
            case SkillType.Magical:
                return caster.FinalStats.MagicalAttack;

            case SkillType.Physical:
                return caster.FinalStats.PhysicalAttack;

            case SkillType.Mixed:
                return Mathf.Max(
                    caster.FinalStats.PhysicalAttack,
                    caster.FinalStats.MagicalAttack);

            default:
                return caster.FinalStats.PhysicalAttack;
        }
    }

    internal static void ApplyFixedDamage(CharacterManager targetManager, int damage, string sourceName)
    {
        if (targetManager == null || targetManager.character == null)
            return;

        if (damage <= 0)
            return;

        CharacterData target = targetManager.character;

        damage = target.LimitFatalDamage(damage);
        target.CurrentHp -= damage;

        if (target.CurrentHp <= 0)
        {
            target.CurrentHp = 0;
            target.IsAlive = false;
        }

        Debug.Log($"{target.Name} - {sourceName} 고정 피해 {damage}");

        targetManager.UpdateCharacterUI();
    }
}
