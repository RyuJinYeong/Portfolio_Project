using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

[Serializable]
public class GreedDungeonState
{
    public int floor = 1;
    public int offerFloor;
    public List<GreedDungeonChoice> choices = new();
    public float[] categoryBonus = new float[4];
    public float rareBonus;
    public float epicBonus;
    public float lowRarityReduction;
    public int monsterDropBonus;
    public int enemyHealthBonus;
    public int enemyAttackBonus;
    public bool penaltiesMigrated;
    public bool upperTier;
    public int chestNode = -1;
    public int eliteRewardNode = -1;
    public int guardianNode = -1;
    public int[] penalties = new int[15];
    public float[] weaponBonus = new float[13];
    public float[] armorBonus = new float[3];
    public int extraChestChance;
    public int qualityRolls = 1;
    public List<InventorySlotData> pendingLoot = new();
    public List<GeneratedEquipmentData> lootEquipment = new();
    public List<string> lostEquipment = new();
    public bool settled;
    public bool failed;
}

[Serializable]
public class GreedDungeonChoice
{
    public int reward;
    public float amount;
    public int penalty;
    public int strength;
    public int penaltyAmount;
    public int subtype;
    public int penaltyStatusId;
}

public static class GreedDungeon
{
    public const int FloorCount = 3;
    public const int TicketUid = 29001;
    public static bool IsActive => QuestManager.Instance?.active?.def?.isGreedDungeon == true;
    public static int LossChance(int floor) => Mathf.Clamp(20 + (floor - 1) * 15, 20, 80);
    public static T Copy<T>(T value) => JsonConvert.DeserializeObject<T>(JsonConvert.SerializeObject(value));

    public static List<EquipmentDefinitionSO> Pool(int tier) =>
        GameDataRegistry.Instance?.GetEquipmentsByTier(tier).FindAll(e => e != null && e.canDrop && !e.isUnique)
        ?? new List<EquipmentDefinitionSO>();

    public static List<QuestStageDefinitionSO> AvailableStages(int tier) =>
        GameDataRegistry.Instance.GetAllQuestStages().FindAll(stage => stage != null &&
            stage.mapPrefabs?.Exists(map => map != null) == true &&
            GameDataRegistry.Instance.GetMonsterRolesByTypeAndTags(CharacterType.Normal, stage.monsterTags)
                .Exists(role => role.minGreedTier <= tier && role.maxGreedTier >= tier) &&
            GameDataRegistry.Instance.GetMonsterRolesByTypeAndTags(CharacterType.Elite, stage.monsterTags)
                .Exists(role => role.minGreedTier <= tier && role.maxGreedTier >= tier));

    public static int GetTicketUid(int tier) => tier >= 1 && tier <= 5 ? TicketUid + tier - 1 : 0;
    public static int GetTicketTier(int uid) => uid >= TicketUid && uid < TicketUid + 5 ? uid - TicketUid + 1 : 0;
    public static bool HasTicket(PlayerData player, int tier = 1) => player?.accountStorage?.Exists(s =>
        s != null && s.itemUid == GetTicketUid(tier) && s.count > 0) == true;

    public static bool ConsumeTicket(List<InventorySlotData> storage, int tier = 1)
    {
        var slot = storage?.Find(s => s != null && s.itemUid == GetTicketUid(tier) && s.count > 0);
        if (slot == null) return false;
        if (--slot.count == 0) storage.Remove(slot);
        return true;
    }

    public static bool OpenTicket(InventorySlotData slot)
    {
        var pm = PlayerManager.Instance;
        var player = pm?.GetCurrentPlayerData();
        var session = MultiplayerSession.Instance;
        int tier = GetTicketTier(slot?.itemUid ?? 0);
        if (tier == 0 || player?.currentStage != "Town" || !HasTicket(player, tier) ||
            QuestManager.Instance?.active != null || session?.InExpedition == true ||
            session?.HasSavedExpedition == true || (session?.Connected == true && !session.IsHost) ||
            UIManager.Instance?.partyFormationPanel == null) return false;
        var quest = QuestManager.Instance.CreateGreedQuest(tier);
        if (quest == null) return false;
        UIManager.Instance.CloseManagedWindows();
        UIManager.Instance.partyFormationPanel.Open(quest);
        return true;
    }

    public static void BuildRoute(ActiveQuestRuntime runtime)
    {
        runtime.greed ??= new GreedDungeonState();
        MigratePenalties(runtime);
        var state = runtime.greed;
        int start = state.floor * 100;
        var random = new System.Random(runtime.def.seed ^ start);
        var stages = AvailableStages(runtime.def.tier);
        if (stages.Count > 0)
        {
            var stage = stages[random.Next(stages.Count)];
            runtime.stageKey = runtime.def.stageKey = stage.stageKey;
            runtime.def.enemyPool.Clear();
            foreach (var role in GameDataRegistry.Instance.GetMonsterRolesByTypeAndTags(CharacterType.Normal, stage.monsterTags)
                .Concat(GameDataRegistry.Instance.GetMonsterRolesByTypeAndTags(CharacterType.Elite, stage.monsterTags)))
                if (role.minGreedTier <= runtime.def.tier && role.maxGreedTier >= runtime.def.tier)
                    runtime.def.enemyPool.Add(new MonsterSpawn { monsterUid = role.id, count = 1 });
        }
        int maps = GameDataRegistry.Instance.GetQuestStage(runtime.stageKey)?.mapPrefabs?.Count ?? 0;
        runtime.routeNodes = new List<QuestRouteNode>();
        QuestRouteNode Add(int depth, int column, QuestRouteNodeType type)
        {
            var node = new QuestRouteNode { id = start + runtime.routeNodes.Count, depth = depth, column = column,
                type = type, cleared = type == QuestRouteNodeType.Start, mapPrefabIndex = maps > 0 ? random.Next(maps) : -1 };
            runtime.routeNodes.Add(node);
            return node;
        }
        var origin = Add(0, 0, QuestRouteNodeType.Start);
        var firstEnds = new List<QuestRouteNode>();
        int branches = random.Next(2, 4);
        for (int i = 0; i < branches; i++)
        {
            bool restFirst = random.Next(2) == 0;
            var combat = QuestRouteNodeType.Battle;
            var first = Add(1, i, restFirst ? QuestRouteNodeType.Rest : combat);
            var second = Add(2, i, restFirst ? combat : QuestRouteNodeType.Rest);
            origin.nextNodeIds.Add(first.id);
            first.nextNodeIds.Add(second.id);
            firstEnds.Add(second);
        }
        var endings = new List<QuestRouteNode>();
        var patterns = new List<int> { 0, 1, 2, 3 };
        branches = random.Next(2, 4);
        for (int i = 0; i < branches; i++)
        {
            int pick = random.Next(patterns.Count);
            int pattern = patterns[pick]; patterns.RemoveAt(pick);
            var firstType = pattern == 0 || pattern == 3 ? QuestRouteNodeType.Battle : QuestRouteNodeType.GreedChest;
            var secondType = pattern == 0 ? QuestRouteNodeType.GreedChest : pattern == 1 ? QuestRouteNodeType.Rest : QuestRouteNodeType.Battle;
            if (firstType == QuestRouteNodeType.Battle && !firstEnds.Any(n => n.type == QuestRouteNodeType.Elite) &&
                random.Next(100) < 15 + state.penalties[13]) firstType = QuestRouteNodeType.Elite;
            var first = Add(3, i, firstType);
            var second = Add(4, i, secondType);
            foreach (var end in firstEnds) end.nextNodeIds.Add(first.id);
            first.nextNodeIds.Add(second.id);
            if (pattern == 3 && random.Next(2) == 0)
            {
                var detour = Add(5, 0, QuestRouteNodeType.GreedChest);
                second.nextNodeIds.Add(detour.id);
                endings.Add(detour);
            }
            else endings.Add(second);
        }
        int guardianDepth = runtime.routeNodes.Any(n => n.depth == 5) ? 6 : 5;
        var guardian = Add(guardianDepth, 0, QuestRouteNodeType.Elite);
        var chest = Add(guardianDepth + 1, 0, QuestRouteNodeType.GreedChest);
        var gate = Add(guardianDepth + 2, 0, QuestRouteNodeType.GreedGate);
        foreach (var end in endings) end.nextNodeIds.Add(guardian.id);
        guardian.nextNodeIds.Add(chest.id); chest.nextNodeIds.Add(gate.id);
        state.guardianNode = guardian.id;
        runtime.currentRouteNodeId = origin.id;
        runtime.stageNodeIndex = 0;
    }

    public static int Category(EquipmentDefinitionSO equipment) => equipment.equipType switch
    {
        EquipmentType.Weapon => 0, EquipmentType.SubWeapon => 1,
        EquipmentType.Ring or EquipmentType.Necklace => 3, _ => 2
    };

    public static float[] CategoryWeights(GreedDungeonState state, int tier)
    {
        float[] weights = { 30, 15, 40, 15 };
        var pool = Pool(tier);
        for (int i = 0; i < weights.Length; i++)
            weights[i] = pool.Exists(e => Category(e) == i) ? weights[i] * (1 + state.categoryBonus[i]) : 0;
        return weights;
    }

    public static float[] RarityWeights(GreedDungeonState state, int floor)
    {
        float[] weights = floor <= 1 ? new float[] { 45, 38, 15, 2 } :
            floor == 2 ? new float[] { 30, 40, 25, 5 } : new float[] { 15, 35, 40, 10 };
        weights[0] *= Mathf.Max(0.2f, 1 - state.lowRarityReduction);
        weights[1] *= Mathf.Max(0.2f, 1 - state.lowRarityReduction);
        weights[2] *= 1 + state.rareBonus;
        weights[3] *= 1 + state.epicBonus;
        return weights;
    }

    private static int Roll(float[] weights, System.Random random)
    {
        double value = random.NextDouble() * weights.Sum();
        for (int i = 0; i < weights.Length; i++)
        {
            value -= weights[i];
            if (value < 0) return i;
        }
        return weights.Length - 1;
    }

    public static void MigratePenalties(ActiveQuestRuntime runtime)
    {
        var state = runtime?.greed;
        if (state == null || state.penaltiesMigrated || GameDataRegistry.Instance == null) return;
        state.penalties ??= new int[15];
        if (state.penalties.Length < 15) Array.Resize(ref state.penalties, 15);
        for (int i = 1; i <= 12; i++)
        {
            int value = i == 1 ? state.enemyHealthBonus : i == 2 ? state.enemyAttackBonus : state.penalties[i];
            if (value > 0 && !StatusEffectProcessor.AddExpeditionStatus(runtime, 9300 + i, value)) return;
            if (i == 1) state.enemyHealthBonus = 0;
            else if (i == 2) state.enemyAttackBonus = 0;
            else state.penalties[i] = 0;
        }
        state.penaltiesMigrated = true;
    }

    public static void EnsureChoices(ActiveQuestRuntime runtime)
    {
        MigratePenalties(runtime);
        var state = runtime.greed;
        if (state.floor >= FloorCount || state.offerFloor == state.floor) return;
        var random = new System.Random(runtime.def.seed ^ (state.floor * 7919));
        var pool = Pool(runtime.def.tier);
        var rewards = new List<int> { 4, 5, 6, 7, 11 };
        for (int i = 0; i < 4; i++)
            if (CategoryWeights(state, runtime.def.tier)[i] > 0 && pool.Select(Category).Distinct().Count() > 1) rewards.Add(i);
        if (pool.OfType<WeaponDefinitionSO>().Select(e => e.weaponType).Distinct().Count() > 1) rewards.Add(9);
        if (pool.OfType<ArmorDefinitionSO>().Select(e => e.armorCategory).Distinct().Count() > 1) rewards.Add(10);
        if (state.lowRarityReduction >= 0.8f) rewards.Remove(6);
        if (state.monsterDropBonus >= 15) rewards.Remove(7);
        if (state.extraChestChance >= 70) rewards.Remove(11);
        state.choices.Clear();
        var usedPenalties = new HashSet<int>();
        for (int i = 0; i < 3; i++)
        {
            int strength = i < 2 ? i + 1 : random.Next(2, 4);
            var statusOptions = GameDataRegistry.Instance.GetExpeditionStatuses().Where(d =>
                !usedPenalties.Contains(d.id) && d.greedChoiceStacks != null && d.greedChoiceStacks.Length >= strength &&
                d.greedChoiceStacks[strength - 1] > 0 && (d.maxStack <= 0 ||
                (runtime.expeditionStatuses?.Find(e => e.statusEffectId == d.id)?.stack ?? 0) + d.greedChoiceStacks[strength - 1] <= d.maxStack)).ToList();
            var penalties = statusOptions.Select(d => d.id).ToList();
            if (!usedPenalties.Contains(13) && state.penalties[13] + strength * 10 <= 50) penalties.Add(13);
            if (strength == 3 && !usedPenalties.Contains(14) && state.penalties[14] < 1) penalties.Add(14);
            if (penalties.Count == 0) break;
            int penalty = penalties[random.Next(penalties.Count)]; usedPenalties.Add(penalty);
            var status = statusOptions.Find(d => d.id == penalty);
            var available = new List<int>(rewards);
            if (strength >= 2 && state.qualityRolls < strength && !state.choices.Any(c => c.reward == 12)) available.Add(12);
            if (strength == 3 && !state.upperTier && runtime.def.tier < 5 && Pool(runtime.def.tier + 1).Count > 0 &&
                random.NextDouble() < 0.05) available = new List<int> { 8 };
            if (available.Count == 0) break;
            int reward = available[random.Next(available.Count)]; rewards.Remove(reward);
            float amount = reward < 4 ? new[] {.25f,.5f,.8f}[strength-1] : reward switch {
                4 => new[] {.25f,.5f,.8f}[strength-1], 5 => new[] {.25f,.6f,1f}[strength-1],
                6 => new[] {.1f,.2f,.3f}[strength-1], 7 => new[] {2f,4f,6f}[strength-1],
                8 => .08f, 9 or 10 => new[] {.4f,.8f,1.2f}[strength-1],
                11 => new[] {10f,20f,35f}[strength-1], _ => strength };
            if (penalty == 13) amount *= reward is 8 or 12 ? 1f : .8f;
            if (reward == 6) amount = Mathf.Min(amount, .8f-state.lowRarityReduction);
            if (reward == 7) amount = Mathf.Min(amount, 15-state.monsterDropBonus);
            if (reward == 11) amount = Mathf.Min(amount, 70-state.extraChestChance);
            int subtype = reward == 9 ? (int)pool.OfType<WeaponDefinitionSO>().Select(e => e.weaponType).Distinct().OrderBy(e => (int)e).ToList()
                [random.Next(pool.OfType<WeaponDefinitionSO>().Select(e => e.weaponType).Distinct().Count())] :
                reward == 10 ? (int)pool.OfType<ArmorDefinitionSO>().Select(e => e.armorCategory).Distinct().OrderBy(e => (int)e).ToList()
                [random.Next(pool.OfType<ArmorDefinitionSO>().Select(e => e.armorCategory).Distinct().Count())] : 0;
            state.choices.Add(new GreedDungeonChoice { reward=reward, amount=amount, penalty=status != null ? 0 : penalty, penaltyStatusId=status?.id ?? 0,
                penaltyAmount=status != null ? status.greedChoiceStacks[strength-1] : penalty == 13 ? strength * 10 : 1, strength=strength, subtype=subtype });
        }
    
        state.offerFloor = state.floor;
    }

    private static void Apply(ActiveQuestRuntime runtime, GreedDungeonChoice choice)
    {
        MigratePenalties(runtime);
        var state = runtime.greed;
        if (choice.reward < 4) state.categoryBonus[choice.reward] += choice.amount;
        else switch (choice.reward)
        {
            case 4: state.rareBonus += choice.amount; break;
            case 5: state.epicBonus += choice.amount; break;
            case 6: state.lowRarityReduction = Mathf.Min(.8f, state.lowRarityReduction + choice.amount); break;
            case 7: state.monsterDropBonus = Mathf.Min(15, state.monsterDropBonus + (int)choice.amount); break;
            case 8: state.upperTier = true; break;
            case 9: state.weaponBonus[choice.subtype] += choice.amount; break;
            case 10: state.armorBonus[choice.subtype] += choice.amount; break;
            case 11: state.extraChestChance = Mathf.Min(70,state.extraChestChance+(int)choice.amount); break;
            case 12: state.qualityRolls = Mathf.Max(state.qualityRolls,(int)choice.amount); break;
        }
        int penalty = choice.penaltyAmount > 0 ? choice.penaltyAmount : choice.penalty == 1 ? 10 : choice.penalty == 2 ? 5 : 0;
        int statusId = choice.penaltyStatusId > 0 ? choice.penaltyStatusId :
            choice.penalty >= 1 && choice.penalty <= 12 ? 9300 + choice.penalty : 0;
        if (statusId > 0) StatusEffectProcessor.AddExpeditionStatus(runtime, statusId, penalty);
        else if (choice.penalty == 13) state.penalties[13] = Mathf.Min(50, state.penalties[13] + penalty);
        else if (choice.penalty == 14) state.penalties[14] = Mathf.Min(1, state.penalties[14] + penalty);
    }

    private static float EquipmentWeight(EquipmentDefinitionSO equipment, GreedDungeonState state) =>
        1 + (equipment is WeaponDefinitionSO weapon ? state.weaponBonus[(int)weapon.weaponType] :
            equipment is ArmorDefinitionSO armor ? state.armorBonus[(int)armor.armorCategory] : 0);

    public static string ChoiceTitle(GreedDungeonChoice choice) => choice.reward switch
    {
        0 => "무기 탐색", 1 => "보조무기 탐색", 2 => "방어구 탐색", 3 => "장신구 탐색",
        4 => "희귀 장비 탐색", 5 => "에픽 장비 탐색", 6 => "전리품 선별",
        7 => "사냥의 보상", 8 => "상위 티어 개방", 9 => "무기 특화", 10 => "방어구 특화",
        11 => "풍성한 보물상자", 12 => "품질 향상", _ => "보상 강화"
    };

    public static string ChoiceText(ActiveQuestRuntime runtime, GreedDungeonChoice choice)
    {
        string[] names = { "무기", "보조무기", "방어구", "장신구", "Rare 장비", "Epic 장비", "Common·Uncommon 장비" };
        MigratePenalties(runtime);
        var state = runtime.greed; var preview = Copy(runtime); Apply(preview, choice); var next = preview.greed;
        string text;
        if (choice.reward <= 6)
        {
            var before = choice.reward < 4 ? CategoryWeights(state, runtime.def.tier) : RarityWeights(state,state.floor+1);
            var after = choice.reward < 4 ? CategoryWeights(next, runtime.def.tier) : RarityWeights(next,state.floor+1);
            int index = choice.reward < 4 ? choice.reward : choice.reward == 4 ? 2 : choice.reward == 5 ? 3 : 0;
            float b=before[index]+(choice.reward==6?before[1]:0), a=after[index]+(choice.reward==6?after[1]:0);
            text=$"{names[choice.reward]} 확률\n{b/before.Sum():P1} → {a/after.Sum():P1} (T{runtime.def.tier})";
        }
        else if (choice.reward is 9 or 10)
        {
            string[] weapons={"양손검","대검","장검","단검","활","철퇴","망치","방패","도끼","창","지팡이","마도서","오브"};
            string[] armors={"중갑","경갑","의복"};
            var pool=Pool(runtime.def.tier);
            float Chance(GreedDungeonState value)
            {
                float result=0; var categories=CategoryWeights(value,runtime.def.tier);
                for(int i=0;i<4;i++)
                {
                    var group=pool.FindAll(e=>Category(e)==i); if(group.Count==0)continue;
                    result+=categories[i]/categories.Sum()*group.Where(e=>choice.reward==9?
                        e is WeaponDefinitionSO w&&(int)w.weaponType==choice.subtype:
                        e is ArmorDefinitionSO a&&(int)a.armorCategory==choice.subtype).Sum(e=>EquipmentWeight(e,value))/group.Sum(e=>EquipmentWeight(e,value));
                }
                return result;
            }
            text=$"{(choice.reward==9?weapons[choice.subtype]:armors[choice.subtype])} 확률\n{Chance(state):P1} → {Chance(next):P1} (T{runtime.def.tier})";
        }
        else text=choice.reward switch {
            7=>$"몬스터 장비 드롭률 +{(int)choice.amount}%p (누적 +{next.monsterDropBonus}%p)",
            8=>$"상자 장비마다 8% 확률로 T{runtime.def.tier+1}",
            11=>$"상자 추가 장비 1개 확률\n{state.extraChestChance}% → {next.extraChestChance}%",
            _=>$"동일 장비·수식어의 수치 {next.qualityRolls}회 추첨\n가장 높은 품질 채택"};
        int statusId = choice.penaltyStatusId > 0 ? choice.penaltyStatusId :
            choice.penalty >= 1 && choice.penalty <= 12 ? 9300 + choice.penalty : 0;
        var definition = GameDataRegistry.Instance.GetStatusEffect(statusId);
        if (definition != null)
        {
            int before = runtime.expeditionStatuses?.Find(e => e.statusEffectId == statusId)?.stack ?? 0;
            int after = preview.expeditionStatuses?.Find(e => e.statusEffectId == statusId)?.stack ?? 0;
            text += $"\n\n{definition.statusName}\n{StatusEffectProcessor.ExpeditionEffectText(definition, before)} → {StatusEffectProcessor.ExpeditionEffectText(definition, after)}";
            var delta = definition.expeditionFlatStats;
            if (delta != null && (delta.MentalityRecovery < 0 || delta.StaminaRecovery < 0))
            {
                var party = runtime.partyCharacterIds.Select(id => GameManager.Instance?.GetAllCharacters().Find(m => m?.character?.ID == id)
                    ?? CharacterPoolManager.Instance?.Get(id)).Where(m => m?.character != null);
                text += "\n" + string.Join(" / ", party.Select(m => {
                    int value = delta.MentalityRecovery < 0 ? m.character.FinalStats.MentalityRecovery : m.character.FinalStats.StaminaRecovery;
                    int change = (delta.MentalityRecovery < 0 ? delta.MentalityRecovery : delta.StaminaRecovery) * (after - before);
                    return $"{m.character.Name} {value}→{Mathf.Max(0, value + change)}"; }));
            }
        }
        else if (choice.penalty == 13)
            text += $"\n\n일반 노드 정예 전환 +{state.penalties[13]}%p → +{next.penalties[13]}%p\n경로별 일반 전투 1회 유지";
        else if (choice.penalty == 14)
            text += $"\n\n일반 전투 추가 몬스터 {state.penalties[14]} → {next.penalties[14]}마리 (최대 5마리)";
        return text;
    }

    public static bool Descend(ActiveQuestRuntime runtime, int index)
    {
        if (runtime?.greed == null || runtime.greed.settled || runtime.greed.floor >= FloorCount ||
            runtime.greed.offerFloor != runtime.greed.floor || index < 0 || index >= runtime.greed.choices.Count ||
            QuestManager.Instance.GetCurrentRouteNode()?.type != QuestRouteNodeType.GreedGate) return false;
        Apply(runtime, runtime.greed.choices[index]);
        runtime.greed.floor++;
        runtime.greed.choices.Clear();
        BuildRoute(runtime);
        return true;
    }

    public static void PrepareChest(ActiveQuestRuntime runtime)
    {
        var node = QuestManager.Instance.GetCurrentRouteNode();
        var state = runtime.greed;
        if (node == null || node.type != QuestRouteNodeType.GreedChest || node.cleared || state.chestNode == node.id) return;
        var random = new System.Random(runtime.def.seed ^ (node.id * 104729));
        var unityState = UnityEngine.Random.state;
        try
        {
            UnityEngine.Random.InitState(runtime.def.seed ^ (node.id * 104729));
            state.pendingLoot.Clear();
            int count = 1 + (random.Next(100) < state.extraChestChance ? 1 : 0);
            for (int i = 0; i < count; i++)
            {
                var equipment = RollEquipment(runtime, random, true);
                if (equipment == null) continue;
                EquipmentInstanceRepository.AddRuntime(equipment);
                state.pendingLoot.Add(new InventorySlotData { itemUid = equipment.definitionUid, count = 1,
                    equipmentInstanceId = equipment.instanceId });
                Track(runtime, equipment);
            }
            state.chestNode = node.id;
        }
        finally { UnityEngine.Random.state = unityState; }
    }

    public static GeneratedEquipmentData RollEquipment(ActiveQuestRuntime runtime, System.Random random, bool chest)
    {
        var state=runtime.greed;
        int tier=runtime.def.tier;
        if(chest && state.upperTier && tier<5 && Pool(tier+1).Count>0 && random.NextDouble()<.08)tier++;
        var pool=Pool(tier); if(pool.Count==0)return null;
        int category=Roll(CategoryWeights(state,tier),random);
        var candidates=pool.FindAll(e=>Category(e)==category);
        var definition=candidates[Roll(candidates.Select(e=>EquipmentWeight(e,state)).ToArray(),random)];
        return EquipmentGenerator.GenerateWithQualityRolls(definition,(EquipmentRarity)Roll(RarityWeights(state,state.floor),random),state.qualityRolls);
    }

    public static void AddEliteReward(ActiveQuestRuntime runtime, List<InventorySlotData> loot)
    {
        var node=QuestManager.Instance.GetCurrentRouteNode();
        if(runtime?.greed==null || node?.type!=QuestRouteNodeType.Elite || node.cleared || runtime.greed.eliteRewardNode==node.id)return;
        var previous=UnityEngine.Random.state;
        try
        {
            int seed=runtime.def.seed^(node.id*104729)^27183;
            UnityEngine.Random.InitState(seed);
            var equipment=RollEquipment(runtime,new System.Random(seed),false);
            if(equipment==null)return;
            EquipmentInstanceRepository.AddRuntime(equipment); Track(runtime,equipment);
            loot.Add(new InventorySlotData {itemUid=equipment.definitionUid,count=1,equipmentInstanceId=equipment.instanceId});
            runtime.greed.eliteRewardNode=node.id;
        }
        finally {UnityEngine.Random.state=previous;}
    }

    public static void Track(ActiveQuestRuntime runtime, GeneratedEquipmentData equipment)
    {
        if (runtime?.greed == null || equipment == null || runtime.greed.lootEquipment.Exists(e => e.instanceId == equipment.instanceId)) return;
        runtime.greed.lootEquipment.Add(Copy(equipment));
    }

    public static void ApplyMonster(CharacterData monster, ActiveQuestRuntime runtime)
    {
        if(monster==null || runtime?.greed==null)return;
        monster.UpdateFinalStats(); monster.CurrentHp=monster.FinalStats.MaxHp;
    }

    public static void ApplyStats(CharacterData character)
    {
        var runtime=QuestManager.Instance?.active; var state=runtime?.greed;
        if(state==null || state.settled || character?.FinalStats==null)return;
        if (!runtime.partyCharacterIds.Contains(character.ID) && !character.IsMine && character.monsterRoleId > 0)
        {
            var stats = character.FinalStats;
            stats.MaxHp += Mathf.RoundToInt(stats.MaxHp * (state.floor - 1) * .1f);
            stats.PhysicalAttack += Mathf.RoundToInt(stats.PhysicalAttack * (state.floor - 1) * .05f);
            stats.MagicalAttack += Mathf.RoundToInt(stats.MagicalAttack * (state.floor - 1) * .05f);
        }
    }

    public static void ResolveLoss(ActiveQuestRuntime runtime, bool failed)
    {
        var state = runtime.greed;
        if (state.settled) return;
        state.failed = failed;
        if (failed)
        {
            var random = new System.Random(runtime.def.seed ^ (state.floor * 65537) ^ 0x670DC);
            foreach (var item in state.lootEquipment.OrderBy(e => e.instanceId, StringComparer.Ordinal))
                if (random.Next(100) < LossChance(state.floor)) state.lostEquipment.Add(item.instanceId);
        }
        state.settled = true;
    }

    public static void RemoveLostEquipment(EquipmentSlotData slots, ICollection<string> lost)
    {
        if (slots == null) return;
        if (lost.Contains(slots.helmetInstanceId)) { slots.helmetUid = 0; slots.helmetInstanceId = null; }
        if (lost.Contains(slots.armorInstanceId)) { slots.armorUid = 0; slots.armorInstanceId = null; }
        if (lost.Contains(slots.glovesInstanceId)) { slots.glovesUid = 0; slots.glovesInstanceId = null; }
        if (lost.Contains(slots.shoesInstanceId)) { slots.shoesUid = 0; slots.shoesInstanceId = null; }
        if (lost.Contains(slots.ring1InstanceId)) { slots.ring1Uid = 0; slots.ring1InstanceId = null; }
        if (lost.Contains(slots.ring2InstanceId)) { slots.ring2Uid = 0; slots.ring2InstanceId = null; }
        if (lost.Contains(slots.necklaceInstanceId)) { slots.necklaceUid = 0; slots.necklaceInstanceId = null; }
        if (lost.Contains(slots.weaponInstanceId)) { slots.weaponUid = 0; slots.weaponInstanceId = null; }
        if (lost.Contains(slots.subWeaponInstanceId)) { slots.subWeaponUid = 0; slots.subWeaponInstanceId = null; }
    }

    public static string Summary(ActiveQuestRuntime runtime) =>
        $"탐욕던전 T{runtime.def.tier} · {runtime.greed.floor}/{FloorCount}층\n" +
        $"실패 시 이번 원정에서 획득한 장비마다 {LossChance(runtime.greed.floor)}% 확률로 소실\n" +
        $"층 기본 강화: 적 체력 +{(runtime.greed.floor - 1) * 10}% · 공격력 +{(runtime.greed.floor - 1) * 5}%";

    public static void FinishSolo(bool failed)
    {
        var qm = QuestManager.Instance;
        var runtime = qm?.active;
        if (runtime?.greed == null || MultiplayerSession.Instance?.InExpedition == true) return;
        ResolveLoss(runtime, failed);
        var party = runtime.partyCharacterIds.Select(id =>
            GameManager.Instance.GetAllCharacters().Find(m => m != null && m.character?.ID == id)
            ?? CharacterPoolManager.Instance.Get(id)).Where(m => m?.character != null).ToList();
        if (party.Count != runtime.partyCharacterIds.Count ||
            !PlayerManager.Instance.SaveGreedProgress(party.Select(m => m.character).ToList()))
        { UIManager.Instance?.greedDungeonPanel?.Open(); return; }
        var player = PlayerManager.Instance.GetCurrentPlayerData();
        var before = Copy(SaveMapper.ToDto(player));
        var beforeCharacters = new Dictionary<CharacterManager, CharacterData>();
        var characters = new List<CharacterSaveDTO>();
        var storageBefore = ExpeditionReportData.CountItems(player.accountStorage);
        var lost = runtime.greed.lostEquipment;
        int lostCount = player.generatedEquipments.Count(e => lost.Contains(e.instanceId));
        player.accountStorage.RemoveAll(s => s != null && lost.Contains(s.equipmentInstanceId));
        player.expeditionStorage.RemoveAll(s => s != null && lost.Contains(s.equipmentInstanceId));
        foreach (var manager in party)
        {
            var character = manager.character;
            if (!runtime.partyCharacterIds.Contains(character.ID)) continue;
            beforeCharacters[manager] = character;
            character = SaveMapper.FromDto(SaveMapper.ToDto(character));
            character.Portrait = beforeCharacters[manager].Portrait;
            RemoveLostEquipment(character.EquipmentSlots, lost);
            character.IsAlive = true;
            EquipmentManager.RebuildEquipmentStats(character);
            character.RemoveAllTraits(manager);
            character.ApplyAllTraits(manager);
            character.UpdateFinalStats();
            character.CurrentHp = Mathf.Max(1, character.FinalStats.MaxHp);
            character.PotionTolerance = 0;
            character.PotionPoisons?.Clear();
            manager.character = character;
            characters.Add(SaveMapper.ToDto(character));
        }
        foreach (string id in lost) EquipmentInstanceRepository.RemoveFromPlayer(id);
        if (player.expeditionReport != null)
            player.expeditionReport.outcome = failed ? $"탐욕던전 실패 · 전원 생환 · 장비 소실 {lostCount}개" : "탐욕던전 귀환 · 전리품 보존";
        qm.active = null;
        player.currentStage = "Town";
        player.townShopStock = null;
        player.townShopBuyback?.Clear();
        SharedInventoryUtility.TransferExpeditionToCompany(player);
        player.expeditionReport?.Finish(player, storageBefore);
        if (!PlayerManager.Instance.CommitSharedResult("greed:" + runtime.def.id, SaveMapper.ToDto(player), characters))
        {
            PlayerManager.Instance.SetCurrentPlayerData(SaveMapper.FromDto(before));
            foreach (var pair in beforeCharacters) pair.Key.character = pair.Value;
            UIManager.Instance?.greedDungeonPanel?.Open();
            return;
        }
        foreach (var manager in party)
        {
            var pooled = CharacterPoolManager.Instance.Get(manager.character.ID);
            if (pooled != null) pooled.character = manager.character;
        }
        UIManager.Instance?.greedDungeonPanel?.gameObject.SetActive(false);
        GameManager.Instance.ReturnToTownAfterQuestAbandon();
    }
}
