using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

[CreateAssetMenu(menuName = "LL/Dispatch Settings")]
public class DispatchSettings : ScriptableObject
{
    [Serializable]
    public class Mission
    {
        public string id;
        public string title;
        public string description;
        public int facilityLevel = 1;
        public int maximumMembers = 3;
        [Min(1f)] public float expertiseMultiplier = 1f;
        public TraitSpecialFlag profession;
        public CharacterStats weights = new();
        public MaterialCategory primary;
        public MaterialCategory secondary;
        public MaterialCategory additional;
        [Range(0, 100)] public int additionalPercent;
    }

    [Serializable]
    public class Difficulty
    {
        public string title;
        public int facilityLevel = 1;
        public float expertisePerTier = 12;
        public int supplyCostPerTier = 10;
        public int primaryCount = 4;
        public int secondaryCount = 1;
        public int bonusCount = 1;
        public int uncommonPercent = 14;
        public int rarePercent = 1;
    }

    public int requiredNodes = 12;
    public int[] professionBonus = { 3, 5, 8, 12, 18, 26, 36 };
    public List<Mission> missions = new();
    public List<Difficulty> difficulties = new();
    public static DispatchSettings Current => Resources.Load<DispatchSettings>("DispatchSettings");

    public static bool IsDispatched(string id) => !string.IsNullOrEmpty(id) &&
        PlayerManager.Instance?.GetCurrentPlayerData()?.dispatches?.Any(d => d != null && !d.returned && d.characterIds.Contains(id)) == true;

    public static bool IsAvailable(PlayerData player, CharacterData character)
    {
        return character != null && character.IsAlive && character.CurrentHp > 0 &&
            player?.characterIds?.Contains(character.ID) == true && !IsDispatched(character.ID) &&
            player.missingCharacterIds?.Contains(character.ID) != true &&
            player.revivalRequiredCharacterIds?.Contains(character.ID) != true &&
            QuestManager.Instance?.active?.partyCharacterIds?.Contains(character.ID) != true &&
            MultiplayerSession.Instance?.IsExpeditionCharacterLocked(character.ID) != true;
    }

    public float Expertise(CharacterData character, Mission mission)
    {
        if (character == null || mission == null) return 0;
        var copy = SaveMapper.FromDto(SaveMapper.ToDto(character));
        var stats = copy.BaseStats + copy.ModifiedStats;
        var w = mission.weights;
        float score = (Mathf.Max(0, stats.Strength) * w.Strength + Mathf.Max(0, stats.Dexterity) * w.Dexterity +
            Mathf.Max(0, stats.Speed) * w.Speed + Mathf.Max(0, stats.Intelligence) * w.Intelligence +
            Mathf.Max(0, stats.Wisdom) * w.Wisdom + Mathf.Max(0, stats.Health) * w.Health +
            Mathf.Max(0, stats.Vitality) * w.Vitality + Mathf.Max(0, stats.Endurance) * w.Endurance) / 100f;
        int bonus = 0;
        int additionalBonus = 0;
        foreach (var group in copy.GetAllTraitRuntimes().GroupBy(trait => trait.traitId))
        {
            var trait = group.OrderByDescending(value => value.point).First();
            var definition = GameDataRegistry.Instance.GetTrait(trait.traitId);
            if (definition == null) continue;
            if (definition?.specialFlags?.Contains(mission.profession) == true)
                bonus = Mathf.Max(bonus, professionBonus[Mathf.Clamp((int)TraitGradeUtility.GetGrade(trait.point, definition), 0, professionBonus.Length - 1)]);
            if (definition.dispatchBonuses != null)
                foreach (var entry in definition.dispatchBonuses)
                    if (entry != null && entry.profession == mission.profession)
                        additionalBonus += Mathf.Max(0, entry.expertise) * TraitGradeUtility.GetGradeMultiplier(trait, definition);
        }
        return score + bonus + additionalBonus;
    }

    public static float BonusChance(float expertise, float requirement) =>
        Mathf.Min(0.15f, Mathf.Max(0, expertise / Mathf.Max(1, requirement) - 1) * 0.25f);

    public static IEnumerable<string> CompletedKeys(ActiveQuestRuntime runtime)
    {
        if (runtime?.def == null || runtime.routeNodes == null) yield break;
        foreach (var node in runtime.routeNodes)
            if (node != null && node.cleared && node.type != QuestRouteNodeType.Start && node.type != QuestRouteNodeType.GreedGate)
                yield return $"{runtime.def.id}:{runtime.greed?.floor ?? 0}:{node.id}";
    }

    public List<InventorySlotData> RollRewards(Mission mission, Difficulty difficulty, int tier, float chance)
    {
        var result = new List<InventorySlotData>();
        Add(mission.primary, difficulty.primaryCount + (UnityEngine.Random.value < chance ? difficulty.bonusCount : 0));
        int additionalCount = 0;
        if (mission.additional != MaterialCategory.None)
            for (int i = 0; i < difficulty.secondaryCount; i++)
                if (UnityEngine.Random.Range(0, 100) < Mathf.Clamp(mission.additionalPercent, 0, 100))
                    additionalCount++;
        Add(mission.secondary, difficulty.secondaryCount - additionalCount);
        if (additionalCount > 0) Add(mission.additional, additionalCount);
        return result;

        void Add(MaterialCategory category, int count)
        {
            if (count <= 0) return;
            var material = GameDataRegistry.Instance.items.OfType<MaterialDefinitionSO>()
                .FirstOrDefault(m => m.tier == tier && m.materialCategory == category);
            if (material == null) throw new InvalidOperationException($"T{tier} {category} 재료가 없습니다.");
            for (int i = 0; i < count; i++)
            {
                int roll = UnityEngine.Random.Range(0, 100);
                var rarity = roll < difficulty.rarePercent ? EquipmentRarity.Rare :
                    roll < difficulty.rarePercent + difficulty.uncommonPercent ? EquipmentRarity.Uncommon : EquipmentRarity.Common;
                result.Add(new InventorySlotData { itemUid = material.uid, count = 1,
                    material = MaterialInstanceData.Create(material, externalReward: true, rarity: rarity) });
            }
        }
    }
}

[Serializable]
public class DispatchData
{
    public string id;
    public string missionId;
    public string title;
    public int tier;
    public int difficulty;
    public List<string> characterIds = new();
    public List<string> characterNames = new();
    public float expertise;
    public float requirement;
    public float bonusChance;
    public int cost;
    public int requiredNodes;
    public int progress;
    public bool returned;
    public bool repeat;
    public int completedRuns;
    public List<InventorySlotData> bankedRewards = new();
    public string repeatStopReason;
    public List<string> creditedNodes = new();
    public List<InventorySlotData> rewards = new();
    public bool Complete => progress >= requiredNodes;
}

public enum DispatchAction { Return, Claim, Cancel, StopRepeat }
