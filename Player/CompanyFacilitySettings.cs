using System;
using UnityEngine;
using System.Collections.Generic;
using System.Linq;

public enum CompanyFacilityType { Storage, Quarters, QuestOffice, Recruitment, Dispatch, SupplyPouch, ExpeditionBag }

[CreateAssetMenu(menuName = "LL/Company Facilities")]
public class CompanyFacilitySettings : ScriptableObject
{
    [Serializable]
    public class Level
    {
        [Min(0)] public int goldCost;
        public int materialUid;
        [Min(0)] public int materialCount;
        [Min(1)] public int capacity;
        [Min(0)] public int reservationLimit;
        [Range(0, 30)] public int discountPercent;
    }

    [Serializable]
    public class Facility
    {
        public string title;
        [TextArea] public string description;
        public Level[] levels;
    }

    public Facility[] facilities;
    [Serializable]
    public class ReputationLevel
    {
        [Min(0)] public int points;
        [Range(1, 5)] public int questTier = 1;
        [Min(0)] public int questCount;
    }

    [Serializable]
    public class InstitutionSupply
    {
        public QuestIssuer issuer;
        [Min(1)] public int level = 2;
        public int itemUid;
        public int skillUid;
        [Min(1)] public int stock = 1;
        [Min(1)] public int price = 500;
    }

    public ReputationLevel[] reputationLevels;
    [Min(1)] public int reputationPerTier = 10;
    [Min(0)] public int reputationPerDifficulty = 5;
    public InstitutionSupply[] institutionSupplies;

    public int GetReputation(QuestIssuer issuer, out int points, out List<QuestDef> quests)
    {
        quests = (QuestManager.Instance?.completed ?? new List<CompletedQuestEntry>())
            .Where(e => e?.def != null && !string.IsNullOrEmpty(e.def.id) && e.def.issuer == issuer &&
                !e.def.isGreedDungeon && !e.def.isRescueQuest &&
                (e.status == QuestStatus.CompletedPendingReward || e.status == QuestStatus.Rewarded))
            .Select(e => e.def).GroupBy(q => q.id).Select(g => g.First()).ToList();
        long total = quests.Sum(q => (long)Mathf.Clamp(q.tier, 1, 5) * Mathf.Max(1, reputationPerTier) +
            Mathf.Clamp((int)q.difficulty, 0, 2) * Mathf.Max(0, reputationPerDifficulty));
        points = (int)Math.Min(int.MaxValue, total);
        int level = 1;
        if (reputationLevels != null)
            for (int i = 1; i < reputationLevels.Length; i++)
            {
                var rule = reputationLevels[i];
                if (rule == null || points < rule.points || quests.Count(q => q.tier >= rule.questTier) < rule.questCount) break;
                level = i + 1;
            }
        return level;
    }

    public InstitutionSupply GetSupply(InventorySlotData slot) => slot == null ? null :
        institutionSupplies?.FirstOrDefault(s => s != null && s.itemUid == slot.itemUid && s.skillUid == slot.skillBookSkillUid);

    public string SupplyName(InstitutionSupply supply)
    {
        var registry = GameDataRegistry.Instance;
        return supply.skillUid != 0 ? $"{registry.GetSkill(supply.skillUid)?.skillName} 기술서" : registry.GetItem(supply.itemUid)?.itemName ?? "";
    }
    [Min(0)] public int supplyUnitPrice = 5;

    public int CalculateSupplyRefillCost(int remaining, int capacity)
    {
        long missing = Mathf.Max(0, capacity) - Mathf.Clamp(remaining, 0, Mathf.Max(0, capacity));
        return (int)Math.Min(int.MaxValue, missing * Mathf.Max(0, supplyUnitPrice));
    }
    private static CompanyFacilitySettings current;
    public static CompanyFacilitySettings Current => current != null
        ? current : current = Resources.Load<CompanyFacilitySettings>("CompanyFacilities");

    public Level GetLevel(CompanyFacilityType type, int level)
    {
        Level[] levels = facilities[(int)type].levels;
        return levels[Mathf.Clamp(level - 1, 0, levels.Length - 1)];
    }
}
