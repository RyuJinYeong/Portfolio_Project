using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class QuestEncounterResolution
{
    public string message;
    public bool startsBattle;
    public bool retryChoice;
    public List<int> monsterRoleIds = new();
}

public static class QuestEncounterResolver
{
    private static readonly StatRequirementType[] DefaultStats =
    {
        StatRequirementType.Strength,
        StatRequirementType.Dexterity,
        StatRequirementType.Speed,
        StatRequirementType.Intelligence,
        StatRequirementType.Wisdom,
        StatRequirementType.Health,
        StatRequirementType.Vitality,
        StatRequirementType.Endurance,
        StatRequirementType.Detection,
        StatRequirementType.Insight
    };

    public static QuestEncounterResolution Resolve(
        QuestEncounterChoiceData choice,
        CharacterManager selectedCharacter,
        MultiplayerSession.ExpeditionState shared = null)
    {
        QuestEncounterResolution resolution = new QuestEncounterResolution();
        if (MultiplayerSession.Instance?.InExpedition == true && shared == null)
        {
            resolution.retryChoice = true;
            resolution.message = "공동 원정 선택을 기다려 주세요.";
            return resolution;
        }
        var rest = QuestManager.Instance?.GetCurrentRouteNode()?.type == QuestRouteNodeType.Rest
            ? QuestManager.Instance.GetCurrentRouteNode() : null;
        if (rest?.encounterResolved == true)
        {
            resolution.message = "이미 이용한 쉼터입니다. 다음 목적지로 이동하세요.";
            return resolution;
        }

        if (!CanChoose(choice, out string unavailable, shared))
        {
            resolution.message = unavailable;
            resolution.retryChoice = true;
            return resolution;
        }

        if (choice != null && choice.requiresCharacter &&
            !CanSelectCharacter(choice, selectedCharacter))
        {
            resolution.message =
                "현재 퀘스트 티어에서 과잉전력으로 판정된 캐릭터는 이 선택을 실행할 수 없습니다.";
            return resolution;
        }

        bool checkAttempted = choice != null && choice.abilityCheck != null &&
                              choice.abilityCheck.enabled;
        float successChance = GetSuccessChance(choice, selectedCharacter);
        bool checkSucceeded = !checkAttempted || Random.Range(0f, 100f) < successChance;
        List<QuestEncounterOutcomeData> outcomePool = checkSucceeded
            ? choice?.outcomes
            : choice?.failureOutcomes;
        QuestEncounterOutcomeData outcome = PickOutcome(outcomePool);

        if (outcome == null)
        {
            resolution.message = checkAttempted && !checkSucceeded
                ? $"[{GetCheckStatName(choice.abilityCheck.stat)} 판정 실패]\n아무 일도 일어나지 않았습니다."
                : "아무 일도 일어나지 않았습니다.";
            return resolution;
        }

        var currentNode = QuestManager.Instance?.GetCurrentRouteNode();
        if (outcome.routeHint != QuestEncounterRouteHint.None && currentNode?.encounterResolved == true)
        {
            resolution.message = "이미 봉헌물을 받았습니다.";
            return resolution;
        }

        List<CharacterManager> targets = GetTargets(
            outcome.targetScope,
            selectedCharacter,
            outcome.effectType == QuestEncounterEffectType.RandomPermanentStat);
        if (rest != null && (outcome.effectType == QuestEncounterEffectType.RecoverResources ||
                            outcome.effectType == QuestEncounterEffectType.FirstAid) &&
            QuestManager.Instance.active.partyCharacterIds.Any(id => !targets.Exists(m => m.character.ID == id)))
        {
            resolution.retryChoice = true;
            resolution.message = "원정대 정보를 불러오지 못했습니다. 다시 시도하세요.";
            return resolution;
        }
        var restBefore = rest != null ? targets.Select(m => (manager: m, hp: m.character.CurrentHp,
            stamina: m.character.CurrentStamina, mentality: m.character.CurrentMentality,
            morale: m.character.Morale, alive: m.character.IsAlive)).ToList() : null;
        var player = PlayerManager.Instance.GetCurrentPlayerData();
        int suppliesBefore = player.supplies;
        if (rest != null && choice.supplyCostPerMember > 0)
        {
            if (shared != null)
            {
                string hostId = shared.players.Find(p => p.host).ownerId;
                shared.supplies[hostId] -= (int)GetSupplyCost(choice, shared.party.Count);
            }
            else player.supplies -= (int)GetSupplyCost(choice, QuestManager.Instance.active.partyCharacterIds.Count);
        }
        string characterName = selectedCharacter != null && selectedCharacter.character != null
            ? selectedCharacter.character.Name
            : string.Empty;
        string statName = string.Empty;
        int amount = 0;
        string itemName = string.Empty;

        switch (outcome.effectType)
        {
            case QuestEncounterEffectType.RandomPermanentStat:
                ApplyPermanentStat(outcome, targets, out statName, out amount);
                break;

            case QuestEncounterEffectType.RecoverResources:
                RecoverResources(targets, Mathf.Clamp(outcome.recoveryPercent, 0, 100));
                break;

            case QuestEncounterEffectType.FirstAid:
                RecoverResources(targets, Mathf.Clamp(outcome.recoveryPercent, 0, 100), true);
                break;

            case QuestEncounterEffectType.TemporaryStatModifier:
                ApplyTemporaryEffect(outcome, targets);
                break;

            case QuestEncounterEffectType.RandomEquipment:
                itemName = AddRandomEquipment(outcome);
                break;

            case QuestEncounterEffectType.RefillCampSupplies:
                if (!TryGetCampRefill(shared, out string supplyOwner, out int current, out _, out int filled))
                {
                    resolution.retryChoice = true;
                    resolution.message = "원정대 보급품 정보를 확인할 수 없습니다.";
                    return resolution;
                }
                amount = filled - current;
                if (shared != null) shared.supplies[supplyOwner] = filled;
                else { player.supplies = filled; SharedInventoryUtility.NotifyInventoryChanged(); }
                break;

            case QuestEncounterEffectType.StartBattle:
                resolution.startsBattle = outcome.monsterRoleIds != null &&
                                          outcome.monsterRoleIds.Count > 0;
                resolution.monsterRoleIds = outcome.monsterRoleIds != null
                    ? new List<int>(outcome.monsterRoleIds)
                    : new List<int>();
                break;

            case QuestEncounterEffectType.RandomRegisteredItem:
                itemName = AddRandomRegisteredItem(outcome);
                break;

            case QuestEncounterEffectType.RandomCraftingMaterial:
            case QuestEncounterEffectType.RandomEquipmentRecipe:
                itemName = AddCraftingSupplies(outcome, outcome.effectType == QuestEncounterEffectType.RandomEquipmentRecipe,
                    Mathf.Max(1, outcome.itemCount));
                break;
        }

        string resultMessage = FormatResult(
            outcome.resultText,
            characterName,
            statName,
            amount,
            itemName);
        bool itemReward = outcome.effectType == QuestEncounterEffectType.RandomEquipment ||
            outcome.effectType == QuestEncounterEffectType.RandomRegisteredItem ||
            outcome.effectType == QuestEncounterEffectType.RandomCraftingMaterial ||
            outcome.effectType == QuestEncounterEffectType.RandomEquipmentRecipe;
        if (outcome.applyTemporaryModifierWithReward && outcome.effectType != QuestEncounterEffectType.TemporaryStatModifier &&
            (!itemReward || !string.IsNullOrEmpty(itemName)))
            ApplyTemporaryEffect(outcome, targets);
        if (itemReward && string.IsNullOrEmpty(itemName))
        {
            resolution.message = "보상을 받을 공간 또는 해당 보상 데이터가 없습니다. 다른 선택을 할 수 있습니다.";
            resolution.retryChoice = true;
            return resolution;
        }
        if ((outcome.effectType == QuestEncounterEffectType.RandomEquipment ||
                  outcome.effectType == QuestEncounterEffectType.RandomRegisteredItem) &&
                 !string.IsNullOrEmpty(itemName) && outcome.bonusMaterialChancePercent > 0f &&
                 Random.Range(0f, 100f) < outcome.bonusMaterialChancePercent)
        {
            string bonus = AddCraftingSupplies(outcome, false, 1);
            resultMessage += string.IsNullOrEmpty(bonus)
                ? "\n추가 재료는 원정 창고 공간 또는 보급품 부족으로 챙기지 못했습니다."
                : $"\n추가 보급품: {bonus}";
        }
        if (outcome.routeHint != QuestEncounterRouteHint.None && currentNode != null)
        {
            currentNode.encounterResolved = true;
            var discovered = QuestManager.RevealEncounterDestination(QuestManager.Instance.active, outcome.routeHint);
            resultMessage += discovered == null ? "\n앞길에 새로 밝힐 해당 지점이 없습니다."
                : $"\n경로 지도에 {(outcome.routeHint == QuestEncounterRouteHint.Combat ? "전투" : "비전투")} 지점 하나를 표시했습니다.";
        }
        string learnedSkillName = checkSucceeded ? TryLearnRandomSkill(choice, selectedCharacter) : string.Empty;

        if (!string.IsNullOrEmpty(learnedSkillName))
            resultMessage += $"\n\n책 속의 지식이 이어지며 {learnedSkillName} 스킬을 습득했습니다.";

        resolution.message = checkAttempted
            ? $"[{GetCheckStatName(choice.abilityCheck.stat)} 판정 {(checkSucceeded ? "성공" : "실패")}]\n{resultMessage}"
            : resultMessage;

        if (rest != null)
        {
            rest.encounterResolved = true;
            if (shared == null && PlayerManager.Instance.SaveGreedProgress() != true)
            {
                rest.encounterResolved = false;
                player.supplies = suppliesBefore;
                foreach (var before in restBefore)
                {
                    var character = before.manager.character;
                    character.CurrentHp = before.hp;
                    character.CurrentStamina = before.stamina;
                    character.CurrentMentality = before.mentality;
                    character.Morale = before.morale;
                    character.IsAlive = before.alive;
                    before.manager.battlePresentationHandler?.SetDeadState(!before.alive);
                    if (before.manager.characterUIHandler != null) before.manager.UpdateCharacterUI();
                }
                resolution.message = "휴식 결과 저장에 실패했습니다. 다시 시도하세요.";
                resolution.retryChoice = true;
            }
            else if (shared == null && player.supplies != suppliesBefore)
                SharedInventoryUtility.NotifyInventoryChanged();
        }
        else PlayerManager.Instance?.SavePlayerDataToPlayFab();
        return resolution;
    }

    internal static bool CanChoose(QuestEncounterChoiceData choice, out string message,
        MultiplayerSession.ExpeditionState shared = null)
    {
        message = string.Empty;
        if (choice == null) { message = "선택지 정보를 불러올 수 없습니다."; return false; }
        if (choice.outcomes?.Exists(o => o?.effectType == QuestEncounterEffectType.FirstAid) == true &&
            !GetTargets(QuestEncounterTargetScope.WholeParty, null, false).Exists(m =>
                !m.character.IsAlive || m.character.CurrentHp <= 0))
        { message = "응급처치가 필요한 쓰러진 단원이 없습니다."; return false; }
        if (choice.outcomes?.Exists(o => o?.effectType == QuestEncounterEffectType.RefillCampSupplies) == true)
        {
            if (!TryGetCampRefill(shared, out _, out int current, out int capacity, out int filled))
            { message = "원정대 보급품 정보를 확인할 수 없습니다."; return false; }
            message = $"보급품 {current} → {filled} / {capacity}";
        }
        if (choice.supplyCostPerMember <= 0) return true;
        if (QuestManager.Instance?.GetCurrentRouteNode()?.type != QuestRouteNodeType.Rest)
        { message = "야영은 쉼터에서만 가능합니다."; return false; }
        if (shared != null)
        {
            var host = shared.players?.Find(p => p.host);
            if (host == null || string.IsNullOrEmpty(host.ownerId) || shared.party.Count == 0 ||
                !shared.supplies.TryGetValue(host.ownerId, out int remaining))
            { message = "호스트 보급품 정보를 불러올 수 없습니다."; return false; }
            long required = GetSupplyCost(choice, shared.party.Count);
            message = $"호스트 {host.name}: 전체 {shared.party.Count}명 보급품 {required} 필요 / 잔여 {remaining}" +
                (remaining >= required ? "" : " (부족)");
            return remaining >= required;
        }
        var player = PlayerManager.Instance?.GetCurrentPlayerData();
        int count = QuestManager.Instance?.active?.partyCharacterIds?.Count ?? 0;
        long cost = GetSupplyCost(choice, count);
        message = $"보급품 {cost} 필요 / 잔여 {player?.supplies ?? 0}";
        if (player == null || count == 0) { message = "원정대 정보를 불러올 수 없습니다."; return false; }
        if (player.supplies < cost) { message += " (부족)"; return false; }
        return true;
    }

    private static bool TryGetCampRefill(MultiplayerSession.ExpeditionState shared, out string owner,
        out int current, out int capacity, out int filled)
    {
        owner = null;
        current = capacity = filled = 0;
        var camp = GameDataRegistry.Instance?.GetQuestEncounter("common_safe_rest")?.choices?.Find(c => c != null && c.supplyCostPerMember > 0);
        int members = shared != null ? shared.party.Count : QuestManager.Instance?.active?.partyCharacterIds?.Count ?? 0;
        if (members == 0 || camp == null) return false;
        if (shared != null)
        {
            owner = shared.players?.Find(p => p.host)?.ownerId;
            if (string.IsNullOrEmpty(owner) || !shared.supplies.TryGetValue(owner, out current) ||
                !shared.supplyCapacities.TryGetValue(owner, out capacity)) return false;
        }
        else
        {
            var player = PlayerManager.Instance?.GetCurrentPlayerData();
            if (player == null) return false;
            current = player.supplies;
            capacity = player.SupplyCapacity;
        }
        filled = (int)System.Math.Min(capacity, current + GetSupplyCost(camp, members));
        return true;
    }

    private static long GetSupplyCost(QuestEncounterChoiceData choice, int memberCount)
    {
        var quest = QuestManager.Instance?.active?.def;
        int tierPercent = 100 + 5 * (Mathf.Clamp(quest?.tier ?? 1, 1, 5) - 1);
        int difficultyPercent = quest?.isGreedDungeon == true ? 100 : quest?.difficulty switch
        {
            QuestDifficulty.Normal => 110,
            QuestDifficulty.Hard => 120,
            _ => 100
        };
        long amount = (long)Mathf.Max(0, choice.supplyCostPerMember) * Mathf.Max(0, memberCount);
        return (amount * tierPercent * difficultyPercent + 9999) / 10000;
    }

    private static string TryLearnRandomSkill(
        QuestEncounterChoiceData choice,
        CharacterManager selectedCharacter)
    {
        if (choice == null || choice.randomSkillChancePercent <= 0f ||
            selectedCharacter == null || selectedCharacter.character == null ||
            GameDataRegistry.Instance == null ||
            Random.Range(0f, 100f) >= choice.randomSkillChancePercent)
        {
            return string.Empty;
        }

        ActiveQuestRuntime active = QuestManager.Instance != null
            ? QuestManager.Instance.active
            : null;
        int questTier = active?.def != null
            ? Mathf.Max(1, active.def.tier)
            : 1;
        CharacterData character = selectedCharacter.character;
        List<SkillDefinitionSO> candidates = GameDataRegistry.Instance
            .GetRewardSkills()
            .FindAll(skill =>
                skill != null &&
                skill.CanAppearInRewardPool(questTier) &&
                !SkillManager.HasSkill(character, skill.uid));

        if (candidates.Count == 0)
            return string.Empty;

        SkillDefinitionSO learnedSkill = candidates[Random.Range(0, candidates.Count)];

        if (!SkillManager.AddSkill(character, learnedSkill))
            return string.Empty;

        selectedCharacter.UpdateCharacterUI();
        PlayerManager.Instance?.SaveCharacter(character);
        return learnedSkill.skillName;
    }

    public static float GetSuccessChance(
        QuestEncounterChoiceData choice,
        CharacterManager selectedCharacter)
    {
        if (choice == null || choice.abilityCheck == null || !choice.abilityCheck.enabled)
            return 100f;

        QuestEncounterAbilityCheckData check = choice.abilityCheck;
        int statValue = GetCheckValue(check.stat, selectedCharacter);
        ActiveQuestRuntime active = QuestManager.Instance != null
            ? QuestManager.Instance.active
            : null;
        int tier = active != null && active.def != null
            ? Mathf.Max(1, active.def.tier)
            : 1;
        int difficultyStep = active != null && active.def != null
            ? (int)active.def.difficulty
            : 0;
        float chance = check.baseSuccessChancePercent +
                       statValue * check.chancePerStatPoint -
                       (tier - 1) * check.tierPenaltyPercent -
                       difficultyStep * check.difficultyPenaltyPercent;
        float minimum = Mathf.Min(
            check.minimumSuccessChancePercent,
            check.maximumSuccessChancePercent);
        float maximum = Mathf.Max(
            check.minimumSuccessChancePercent,
            check.maximumSuccessChancePercent);
        return Mathf.Clamp(chance, minimum, maximum);
    }

    public static string GetCheckStatName(QuestEncounterCheckStat stat)
    {
        return stat switch
        {
            QuestEncounterCheckStat.Strength => "근력",
            QuestEncounterCheckStat.Dexterity => "기교",
            QuestEncounterCheckStat.Speed => "속도",
            QuestEncounterCheckStat.Intelligence => "지능",
            QuestEncounterCheckStat.Wisdom => "지혜",
            QuestEncounterCheckStat.Health => "건강",
            QuestEncounterCheckStat.Vitality => "활력",
            QuestEncounterCheckStat.Endurance => "인내",
            QuestEncounterCheckStat.Detection => "눈썰미",
            QuestEncounterCheckStat.Insight => "통찰력",
            QuestEncounterCheckStat.PhysicalAttack => "물리 공격력",
            QuestEncounterCheckStat.MagicalAttack => "마법 공격력",
            QuestEncounterCheckStat.HigherPhysicalOrMagicalAttack => "물리/마법 공격력",
            _ => "능력"
        };
    }

    public static bool CanSelectCharacter(
        QuestEncounterChoiceData choice,
        CharacterManager selectedCharacter)
    {
        if (selectedCharacter == null || selectedCharacter.character == null)
            return false;

        ActiveQuestRuntime active = QuestManager.Instance != null
            ? QuestManager.Instance.active
            : null;

        if (active == null || active.def == null ||
            !ProgressionRules.IsOverpoweredForQuest(selectedCharacter.character, active.def))
        {
            return true;
        }

        QuestRouteNode node = QuestManager.Instance.GetCurrentRouteNode();
        bool hasRandomEncounterAbilityCheck =
            node != null && node.type == QuestRouteNodeType.RandomEncounter &&
            choice != null && choice.abilityCheck != null && choice.abilityCheck.enabled;

        return !hasRandomEncounterAbilityCheck && !HasPermanentGrowthOutcome(choice);
    }

    private static QuestEncounterOutcomeData PickOutcome(
        List<QuestEncounterOutcomeData> outcomes)
    {
        if (outcomes == null)
            return null;

        int totalWeight = 0;

        foreach (QuestEncounterOutcomeData outcome in outcomes)
        {
            if (outcome != null && outcome.weight > 0)
                totalWeight += outcome.weight;
        }

        if (totalWeight <= 0)
            return null;

        int roll = Random.Range(0, totalWeight);
        int current = 0;

        foreach (QuestEncounterOutcomeData outcome in outcomes)
        {
            if (outcome == null || outcome.weight <= 0)
                continue;

            current += outcome.weight;

            if (roll < current)
                return outcome;
        }

        return null;
    }

    private static int GetCheckValue(
        QuestEncounterCheckStat stat,
        CharacterManager selectedCharacter)
    {
        if (selectedCharacter != null && selectedCharacter.character != null)
            return GetCheckValue(stat, selectedCharacter.character.FinalStats);

        int best = 0;

        if (GameManager.Instance == null)
            return best;

        foreach (CharacterManager manager in GameManager.Instance.GetAllCharacters())
        {
            if (manager == null || manager.character == null || !manager.character.IsMine)
                continue;

            ActiveQuestRuntime active = QuestManager.Instance != null
                ? QuestManager.Instance.active
                : null;
            QuestRouteNode node = QuestManager.Instance != null
                ? QuestManager.Instance.GetCurrentRouteNode()
                : null;

            if (active != null && active.def != null && node != null &&
                node.type == QuestRouteNodeType.RandomEncounter &&
                ProgressionRules.IsOverpoweredForQuest(manager.character, active.def))
            {
                continue;
            }

            best = Mathf.Max(best, GetCheckValue(stat, manager.character.FinalStats));
        }

        return best;
    }

    private static int GetCheckValue(QuestEncounterCheckStat stat, CharacterStats stats)
    {
        if (stats == null)
            return 0;

        return stat switch
        {
            QuestEncounterCheckStat.Strength => stats.Strength,
            QuestEncounterCheckStat.Dexterity => stats.Dexterity,
            QuestEncounterCheckStat.Speed => stats.Speed,
            QuestEncounterCheckStat.Intelligence => stats.Intelligence,
            QuestEncounterCheckStat.Wisdom => stats.Wisdom,
            QuestEncounterCheckStat.Health => stats.Health,
            QuestEncounterCheckStat.Vitality => stats.Vitality,
            QuestEncounterCheckStat.Endurance => stats.Endurance,
            QuestEncounterCheckStat.Detection => stats.Detection,
            QuestEncounterCheckStat.Insight => stats.Insight,
            QuestEncounterCheckStat.PhysicalAttack => stats.PhysicalAttack,
            QuestEncounterCheckStat.MagicalAttack => stats.MagicalAttack,
            QuestEncounterCheckStat.HigherPhysicalOrMagicalAttack =>
                Mathf.Max(stats.PhysicalAttack, stats.MagicalAttack),
            _ => 0
        };
    }

    private static List<CharacterManager> GetTargets(
        QuestEncounterTargetScope targetScope,
        CharacterManager selectedCharacter,
        bool excludeOverpowered)
    {
        List<CharacterManager> result = new List<CharacterManager>();

        if (targetScope == QuestEncounterTargetScope.SelectedCharacter)
        {
            if (selectedCharacter != null && selectedCharacter.character != null &&
                (!excludeOverpowered || !IsOverpowered(selectedCharacter.character)))
            {
                result.Add(selectedCharacter);
            }

            return result;
        }

        if (targetScope != QuestEncounterTargetScope.WholeParty || GameManager.Instance == null)
            return result;

        foreach (CharacterManager manager in GameManager.Instance.GetAllCharacters())
        {
            if (manager != null && manager.character != null && manager.character.IsMine &&
                (!excludeOverpowered || !IsOverpowered(manager.character)))
            {
                result.Add(manager);
            }
        }

        return result;
    }

    private static bool HasPermanentGrowthOutcome(QuestEncounterChoiceData choice)
    {
        return ContainsEffect(choice?.outcomes, QuestEncounterEffectType.RandomPermanentStat) ||
               ContainsEffect(choice?.failureOutcomes, QuestEncounterEffectType.RandomPermanentStat);
    }

    private static bool ContainsEffect(
        List<QuestEncounterOutcomeData> outcomes,
        QuestEncounterEffectType effectType)
    {
        if (outcomes == null)
            return false;

        return outcomes.Exists(outcome => outcome != null && outcome.effectType == effectType);
    }

    private static bool IsOverpowered(CharacterData character)
    {
        ActiveQuestRuntime active = QuestManager.Instance != null
            ? QuestManager.Instance.active
            : null;

        return active != null && active.def != null &&
               ProgressionRules.IsOverpoweredForQuest(character, active.def);
    }

    private static void ApplyPermanentStat(
        QuestEncounterOutcomeData outcome,
        List<CharacterManager> targets,
        out string statName,
        out int amount)
    {
        statName = string.Empty;
        amount = 0;

        foreach (CharacterManager manager in targets)
        {
            CharacterData character = manager.character;
            List<StatRequirementType> candidates = outcome.candidateStats != null &&
                                                   outcome.candidateStats.Count > 0
                ? outcome.candidateStats
                : new List<StatRequirementType>(DefaultStats);

            StatRequirementType stat = candidates[Random.Range(0, candidates.Count)];
            int minimum = Mathf.Min(outcome.minAmount, outcome.maxAmount);
            int maximum = Mathf.Max(outcome.minAmount, outcome.maxAmount);
            int rolledAmount = Random.Range(minimum, maximum + 1);

            LevelGrowthUtility.AddStat(character.OriginBaseStats, stat, rolledAmount);
            character.OriginBaseStats.ClampNonNegative();
            character.RemoveAllTraits(manager);
            character.ApplyAllTraits(manager);
            character.UpdateFinalStats();

            if (manager.characterUIHandler != null)
                manager.UpdateCharacterUI();

            PlayerManager.Instance?.SaveCharacter(character);
            statName = GetStatName(stat);
            amount = rolledAmount;
        }
    }

    private static void RecoverResources(List<CharacterManager> targets, int recoveryPercent, bool firstAid = false)
    {
        bool isRest = QuestManager.Instance?.GetCurrentRouteNode()?.type == QuestRouteNodeType.Rest;
        int partyHpBonus = 0;
        int partyMoraleBonus = 0;
        if (isRest)
        {
            var sharedTraitBonuses = new Dictionary<int, Vector2Int>();
            foreach (CharacterManager member in GetTargets(QuestEncounterTargetScope.WholeParty, null, false))
            {
                if (!member.character.IsAlive || member.character.CurrentHp <= 0) continue;
                partyHpBonus += member.character.FinalSpecialStats.PartyRestHpRecoveryBonus;
                partyMoraleBonus += member.character.FinalSpecialStats.PartyRestMoraleRecoveryBonus;
                foreach (TraitRuntimeData runtime in member.character.GetAllTraitRuntimes())
                {
                    if (runtime.traitId != 1016 && runtime.traitId != 1017) continue;
                    TraitDefinitionSO definition = GameDataRegistry.Instance.GetTrait(runtime.traitId);
                    if (definition == null || definition.specialStatDelta == null) continue;
                    CharacterSpecialStats bonus = definition.specialStatDelta.ShiftOperator(
                        TraitGradeUtility.GetGradeShift(runtime, definition));
                    partyHpBonus -= bonus.PartyRestHpRecoveryBonus;
                    partyMoraleBonus -= bonus.PartyRestMoraleRecoveryBonus;
                    sharedTraitBonuses.TryGetValue(runtime.traitId, out Vector2Int strongest);
                    sharedTraitBonuses[runtime.traitId] = new Vector2Int(
                        Mathf.Max(strongest.x, bonus.PartyRestHpRecoveryBonus),
                        Mathf.Max(strongest.y, bonus.PartyRestMoraleRecoveryBonus));
                }
            }
            foreach (Vector2Int bonus in sharedTraitBonuses.Values)
            {
                partyHpBonus += bonus.x;
                partyMoraleBonus += bonus.y;
            }
        }

        foreach (CharacterManager manager in targets)
        {
            CharacterData character = manager.character;
            bool wasDead = !character.IsAlive || character.CurrentHp <= 0;
            if (isRest && wasDead && !firstAid) continue;
            int resourcePercent = firstAid && wasDead ? 25 : recoveryPercent;
            int hpPercent = firstAid && wasDead ? 25 : isRest ? Mathf.Clamp(recoveryPercent +
                partyHpBonus + character.FinalSpecialStats.PersonalRestHpRecoveryBonus, 0, 100) : recoveryPercent;
            int hpRecovery = (int)(((long)character.FinalStats.MaxHp * hpPercent + 99) / 100);
            if (GreedDungeon.IsActive && wasDead && !isRest && !firstAid) continue;
            hpRecovery = hpRecovery * StatusEffectProcessor.ExpeditionRecoveryPercent(character, false, true) / 100;
            if (wasDead) hpRecovery = Mathf.Max(1, hpRecovery);
            int staminaRecovery = (int)(((long)character.FinalStats.MaxStamina * resourcePercent + 99) / 100);
            int mentalityRecovery = (int)(((long)character.FinalStats.MaxMentality * resourcePercent + 99) / 100);

            character.CurrentHp = wasDead
                ? hpRecovery
                : Mathf.Min(character.CurrentHp + hpRecovery, character.FinalStats.MaxHp);
            character.CurrentStamina = Mathf.Min(
                character.CurrentStamina + staminaRecovery,
                character.FinalStats.MaxStamina);
            character.CurrentMentality = Mathf.Min(
                character.CurrentMentality + mentalityRecovery,
                character.FinalStats.MaxMentality);

            if (isRest)
            {
                int moraleRecovery = Mathf.Clamp(recoveryPercent +
                    partyMoraleBonus + character.FinalSpecialStats.PersonalRestMoraleRecoveryBonus, 0, 100);
                character.Morale = Mathf.Clamp(character.Morale + moraleRecovery, 0, 100);
            }

            if (wasDead)
            {
                character.IsAlive = true;
                manager.battlePresentationHandler?.SetDeadState(false);
            }

            if (manager.characterUIHandler != null)
                manager.UpdateCharacterUI();

            if (!isRest && !GreedDungeon.IsActive) PlayerManager.Instance?.SaveCharacter(character);
        }
    }

    private static void ApplyTemporaryEffect(
        QuestEncounterOutcomeData outcome,
        List<CharacterManager> targets)
    {
        if (QuestManager.Instance == null)
            return;

        QuestRouteNode currentNode = QuestManager.Instance.GetCurrentRouteNode();

        foreach (CharacterManager manager in targets)
        {
            QuestManager.Instance.AddEncounterEffect(new QuestEncounterRuntimeEffect
            {
                characterId = manager.character.ID,
                effectName = outcome.temporaryEffectName,
                remainingRooms = Mathf.Max(1, outcome.durationRooms),
                sourceNodeId = currentNode != null ? currentNode.id : -1,
                statModifiers = outcome.temporaryStatModifiers != null
                    ? outcome.temporaryStatModifiers.Copy()
                    : new CharacterStats()
            });

            manager.character.UpdateFinalStats();

            if (manager.characterUIHandler != null)
                manager.UpdateCharacterUI();
        }
    }

    private static string AddRandomEquipment(QuestEncounterOutcomeData outcome)
    {
        if (GameDataRegistry.Instance == null || PlayerManager.Instance == null)
            return string.Empty;

        int tier = Mathf.Max(1, QuestManager.Instance?.active?.def?.tier ?? outcome.equipmentTier);
        List<EquipmentDefinitionSO> candidates = GameDataRegistry.Instance.GetEquipmentsByTier(tier);

        candidates.RemoveAll(equipment => equipment == null || !equipment.canDrop || equipment.isUnique);

        if (candidates.Count == 0)
            return string.Empty;

        EquipmentDefinitionSO definition = candidates[Random.Range(0, candidates.Count)];
        int maximumRarity = Mathf.Clamp(
            (int)outcome.maxEquipmentRarity,
            (int)EquipmentRarity.Common,
            (int)EquipmentRarity.Legendary);
        EquipmentRarity rarity = (EquipmentRarity)Random.Range(
            Mathf.Clamp((int)outcome.minEquipmentRarity, (int)EquipmentRarity.Common, maximumRarity),
            maximumRarity + 1);
        GeneratedEquipmentData generated = EquipmentGenerator.Generate(definition, rarity);

        if (generated == null)
            return string.Empty;

        PlayerData playerData = PlayerManager.Instance.GetCurrentPlayerData();

        if (playerData == null)
            return string.Empty;

        List<InventorySlotData> storage = SharedInventoryUtility.GetStorage(
            playerData,
            SharedInventoryType.ExpeditionStorage);

        EquipmentInstanceRepository.AddToPlayer(generated);

        if (!SharedInventoryUtility.AddItem(
                storage,
                definition.uid,
                1,
                generated.instanceId))
        {
            EquipmentInstanceRepository.RemoveFromPlayer(generated.instanceId);
            return string.Empty;
        }

        return generated.generatedName;
    }

    private static string AddRandomRegisteredItem(QuestEncounterOutcomeData outcome)
    {
        if (outcome.itemUids == null || outcome.itemUids.Count == 0 ||
            GameDataRegistry.Instance == null || PlayerManager.Instance == null)
        {
            return string.Empty;
        }

        int itemUid = outcome.itemUids[Random.Range(0, outcome.itemUids.Count)];
        ItemDefinitionSO item = GameDataRegistry.Instance.GetItem(itemUid);

        if (item == null)
            return string.Empty;

        PlayerData playerData = PlayerManager.Instance.GetCurrentPlayerData();

        if (playerData == null)
            return string.Empty;

        List<InventorySlotData> storage = SharedInventoryUtility.GetStorage(
            playerData,
            SharedInventoryType.ExpeditionStorage);

        return SharedInventoryUtility.AddItem(
            storage,
            item.uid,
            Mathf.Max(1, outcome.itemCount))
            ? item.itemName
            : string.Empty;
    }

    private static string AddCraftingSupplies(QuestEncounterOutcomeData outcome, bool recipe, int count)
    {
        var registry = GameDataRegistry.Instance;
        var player = PlayerManager.Instance?.GetCurrentPlayerData();
        if (registry == null || player == null) return string.Empty;
        int tier = Mathf.Max(1, QuestManager.Instance?.active?.def?.tier ?? outcome.equipmentTier);
        var candidates = registry.items.Where(item => recipe
            ? item is ConsumableDefinitionSO book && book.consumableType == ConsumableType.LearnEquipmentRecipe &&
                book.recipeEquipment != null && book.recipeEquipment.canCraft && !book.recipeEquipment.isUnique &&
                book.recipeEquipment.tier <= tier && registry.GetItem(book.recipeEquipment.uid) == book.recipeEquipment
            : item is MaterialDefinitionSO material && material.tier <= tier &&
                (material.materialCategory & outcome.materialCategories) != 0).ToList();
        if (candidates.Count == 0) return string.Empty;
        int highestTier = candidates.Max(item => item is MaterialDefinitionSO material ? material.tier :
            ((ConsumableDefinitionSO)item).recipeEquipment.tier);
        candidates.RemoveAll(item => (item is MaterialDefinitionSO material ? material.tier :
            ((ConsumableDefinitionSO)item).recipeEquipment.tier) != highestTier);
        var definition = candidates[Random.Range(0, candidates.Count)];
        var slot = new InventorySlotData { itemUid = definition.uid, count = recipe ? 1 : count };
        string name = definition.itemName;
        if (definition is MaterialDefinitionSO materialDefinition)
        {
            var materialRarity = Random.Range(0f, 100f) < outcome.materialUncommonChancePercent
                ? EquipmentRarity.Uncommon : EquipmentRarity.Common;
            slot.material = MaterialInstanceData.Create(materialDefinition, externalReward: true, rarity: materialRarity);
            name = materialDefinition.GetDisplayName(slot);
        }
        return SharedInventoryUtility.AddInventorySlot(
            SharedInventoryUtility.GetStorage(player, SharedInventoryType.ExpeditionStorage), slot)
            ? $"{name} ×{slot.count}"
            : string.Empty;
    }

    private static string FormatResult(
        string source,
        string characterName,
        string statName,
        int amount,
        string itemName)
    {
        string result = string.IsNullOrEmpty(source)
            ? "선택의 결과가 결정되었습니다."
            : source;

        return result
            .Replace("{character}", characterName)
            .Replace("{stat}", statName)
            .Replace("{amount}", Mathf.Abs(amount).ToString())
            .Replace("{item}", string.IsNullOrEmpty(itemName) ? "알 수 없는 아이템" : itemName);
    }

    private static string GetStatName(StatRequirementType stat)
    {
        return stat switch
        {
            StatRequirementType.Strength => "근력",
            StatRequirementType.Dexterity => "기교",
            StatRequirementType.Speed => "속도",
            StatRequirementType.Intelligence => "지능",
            StatRequirementType.Wisdom => "지혜",
            StatRequirementType.Health => "건강",
            StatRequirementType.Vitality => "활력",
            StatRequirementType.Endurance => "인내",
            StatRequirementType.Detection => "눈썰미",
            StatRequirementType.Insight => "통찰력",
            _ => stat.ToString()
        };
    }
}
