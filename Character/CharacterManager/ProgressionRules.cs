using System.Collections.Generic;
using UnityEngine;

public static class ProgressionRules
{
    public const int OverpoweredLevelDifference = 10;

    public static float CalculateMissionBelonging(CharacterData character, bool completed,
        bool dispatch, int casualties = 0, int? moraleAtCompletion = null)
    {
        if (character == null || !completed || character.Belonging >= 100) return 0f;
        return 3f * (dispatch ? 0.5f : 1f);
    }

    public static void GrantMissionBelonging(CharacterData character, bool completed, bool dispatch,
        int casualties = 0, int? moraleAtCompletion = null, string missionId = null)
    {
        if (character == null || !completed || (!string.IsNullOrEmpty(missionId) && character.LastBelongingMissionId == missionId)) return;
        float total = character.BelongingRemainder + CalculateMissionBelonging(character, completed, dispatch, casualties, moraleAtCompletion);
        int gain = Mathf.FloorToInt(total);
        character.Belonging = Mathf.Clamp(character.Belonging + gain, 0, 100);
        character.BelongingRemainder = character.Belonging >= 100 ? 0 : total - gain;
        if (!string.IsNullOrEmpty(missionId)) character.LastBelongingMissionId = missionId;
    }

    public static int GetRequiredExperience(int currentLevel)
    {
        return 15 * (Mathf.Max(1, currentLevel) + 5);
    }

    public static int GetQuestTierMaximumLevel(int questTier)
    {
        return Mathf.Max(1, questTier) * 10;
    }

    public static bool IsOverpoweredForQuest(CharacterData character, QuestDef quest)
    {
        if (character == null || quest == null)
            return false;

        return character.Level - GetQuestTierMaximumLevel(quest.tier) >=
               OverpoweredLevelDifference;
    }

    public static int CalculateMonsterExperience(
        CharacterData participant,
        CharacterData monster,
        int highestPartyLevel)
    {
        if (participant == null || monster == null || monster.GrantsExperience == false)
            return 0;

        int characterLevel = Mathf.Max(1, participant.Level);
        int monsterLevel = Mathf.Max(1, monster.Level);
        int companionDifference = Mathf.Max(0, highestPartyLevel - characterLevel);
        bool isLowLevelCompanion = companionDifference >= 10;
        int creditedMonsterLevel = Mathf.Min(monsterLevel, characterLevel + 5);

        if (isLowLevelCompanion)
            creditedMonsterLevel = Mathf.Min(creditedMonsterLevel, characterLevel);

        float levelMultiplier = GetEnemyLevelMultiplier(
            characterLevel,
            creditedMonsterLevel);
        float companionMultiplier = GetCompanionMultiplier(companionDifference);
        int rankMultiplier = GetMonsterRankMultiplier(monster.Type);
        float experience = (creditedMonsterLevel + 5) *
                           rankMultiplier *
                           levelMultiplier *
                           companionMultiplier;

        return Mathf.Max(0, Mathf.FloorToInt(experience));
    }

    public static int SettleVictoryExperience(List<CharacterManager> combatants)
    {
        if (combatants == null || GreedDungeon.IsActive)
            return 0;

        List<CharacterManager> participants = combatants.FindAll(manager =>
            manager != null && manager.character != null && manager.character.IsMine);
        List<CharacterData> monsters = new List<CharacterData>();

        foreach (CharacterManager manager in combatants)
        {
            if (manager != null && manager.character != null && !manager.character.IsMine)
                monsters.Add(manager.character);
        }

        int highestPartyLevel = 1;

        foreach (CharacterManager participant in participants)
            highestPartyLevel = Mathf.Max(highestPartyLevel, participant.character.Level);

        int totalGrantedExperience = 0;

        foreach (CharacterManager participant in participants)
        {
            int gainedExperience = 0;

            foreach (CharacterData monster in monsters)
            {
                gainedExperience += CalculateMonsterExperience(
                    participant.character,
                    monster,
                    highestPartyLevel);
            }

            if (gainedExperience <= 0)
                continue;

            GrantExperience(participant, gainedExperience);
            totalGrantedExperience += gainedExperience;
            Debug.Log($"[Experience] {participant.character.Name}: +{gainedExperience} XP");
        }

        return totalGrantedExperience;
    }

    public static int ApplyWealthGoldBonus(int gold, IEnumerable<CharacterData> participants)
    {
        if (gold <= 0 || participants == null)
            return gold;

        decimal bonusRate = 0;
        foreach (CharacterData character in participants)
            if (character?.FinalSpecialStats != null)
                bonusRate += character.FinalSpecialStats.GoldAcquisitionRateBonus / 100m;

        return (int)System.Math.Min(int.MaxValue, gold * System.Math.Max(0m, 1m + bonusRate));
    }

    public static int SettleVictoryGold(List<CharacterManager> combatants)
    {
        PlayerData playerData = PlayerManager.Instance != null
            ? PlayerManager.Instance.GetCurrentPlayerData()
            : null;
        QuestDef quest = QuestManager.Instance != null
            ? QuestManager.Instance.active?.def
            : null;

        if (combatants == null || playerData == null)
            return 0;

        int questTier = Mathf.Max(1, quest?.tier ?? 1);
        int difficultyStep = Mathf.Clamp((int)(quest?.difficulty ?? QuestDifficulty.Normal), 0, 2);
        int totalGold = 0;

        foreach (CharacterManager manager in combatants)
        {
            CharacterData monster = manager != null ? manager.character : null;

            if (monster == null || monster.IsMine || monster.IsAlive ||
                !monster.GrantsExperience)
            {
                continue;
            }

            int baseGold = 20 +
                           Mathf.Max(1, monster.Level) * 5 +
                           questTier * 15 +
                           difficultyStep * 10;

            totalGold += baseGold * GetMonsterRankMultiplier(monster.Type);
        }

        if (quest != null && MultiplayerSession.Instance?.InExpedition != true)
            totalGold = ApplyWealthGoldBonus(totalGold, combatants
                .FindAll(manager => manager != null && manager.character != null && manager.character.IsMine)
                .ConvertAll(manager => manager.character));

        if (totalGold > 0)
        {
            playerData.expeditionGold += totalGold;
            if (playerData.expeditionReport != null && !playerData.expeditionReport.finished)
                playerData.expeditionReport.battleGold += totalGold;
        }

        return totalGold;
    }

    public static int SettleVictoryEssenceDrops(List<CharacterManager> combatants)
    {
        ActiveQuestRuntime activeQuest = QuestManager.Instance != null
            ? QuestManager.Instance.active
            : null;
        PlayerData playerData = PlayerManager.Instance != null
            ? PlayerManager.Instance.GetCurrentPlayerData()
            : null;

        if (combatants == null || activeQuest?.def == null || playerData == null || activeQuest.greed != null)
            return 0;

        List<InventorySlotData> storage = SharedInventoryUtility.GetStorage(
            playerData,
            SharedInventoryType.ExpeditionStorage);
        int droppedCount = 0;

        foreach (CharacterManager manager in combatants)
        {
            CharacterData monster = manager != null ? manager.character : null;

            if (monster == null || monster.IsMine || monster.IsAlive ||
                (monster.Type != CharacterType.Elite && monster.Type != CharacterType.Boss))
            {
                continue;
            }

            if (SharedInventoryUtility.AddMonsterEssence(
                    storage,
                    activeQuest.def.id,
                    monster))
            {
                droppedCount++;
            }
        }

        return droppedCount;
    }

    public static List<InventorySlotData> RollVictoryLoot(
        List<CharacterManager> combatants)
    {
        List<InventorySlotData> loot = new List<InventorySlotData>();
        ActiveQuestRuntime activeQuest = QuestManager.Instance != null
            ? QuestManager.Instance.active
            : null;

        if (combatants == null || activeQuest?.def == null)
            return loot;

        float itemDropBonus = 0f;
        foreach (CharacterManager member in combatants)
            if (member?.character?.IsMine == true && member.character.FinalSpecialStats != null)
                itemDropBonus += member.character.FinalSpecialStats.ItemDropRateBonus;
        float itemDropMultiplier = Mathf.Max(0f, 1f + itemDropBonus / 100f);

        foreach (CharacterManager manager in combatants)
        {
            CharacterData monster = manager != null ? manager.character : null;

            if (monster == null || monster.IsMine || monster.IsAlive)
                continue;

            MonsterRoleSO role = GameDataRegistry.Instance != null
                ? GameDataRegistry.Instance.GetMonsterRole(monster.monsterRoleId)
                : null;
            int equipmentDropChance = role != null
                ? role.equippedItemDropChance
                : 0;

            equipmentDropChance = Mathf.Min(100, equipmentDropChance + (activeQuest.greed?.monsterDropBonus ?? 0));
            foreach (GeneratedEquipmentData equipment in
                     EquipmentDropUtility.RollDroppedEquipments(
                         monster,
                         Mathf.Clamp(equipmentDropChance * itemDropMultiplier, 0f, 100f)))
            {
                if (equipment == null || equipment.definitionUid <= 0 ||
                    string.IsNullOrEmpty(equipment.instanceId))
                {
                    continue;
                }
                if (activeQuest.greed != null && equipment.tier != activeQuest.def.tier) continue;

                GreedDungeon.Track(activeQuest, equipment);
                loot.Add(new InventorySlotData
                {
                    itemUid = equipment.definitionUid,
                    count = 1,
                    equipmentInstanceId = equipment.instanceId
                });
            }

            if (activeQuest.greed != null) continue;
            if (role?.materialDrops != null && !role.suppressExperience && monster.GrantsExperience)
            {
                int tier = Mathf.Clamp((Mathf.Max(1, monster.Level) - 1) / 10 + 1, 1, 5);
                foreach (MonsterRoleSO.MaterialDrop drop in role.materialDrops)
                {
                    if (drop == null || drop.category == MaterialCategory.None || drop.chance <= 0)
                        continue;

                    MaterialDefinitionSO material = GameDataRegistry.Instance.items.Find(item =>
                        item is MaterialDefinitionSO definition && definition.tier == tier &&
                        definition.materialCategory == drop.category) as MaterialDefinitionSO;
                    if (material == null)
                        continue;
                    float materialDropChance = Mathf.Clamp(
                        Mathf.Clamp(drop.chance, 0, 100) * itemDropMultiplier, 0f, 100f);
                    if (materialDropChance <= 0f ||
                        (materialDropChance < 100f && Random.Range(0f, 100f) >= materialDropChance))
                        continue;

                    int minimum = Mathf.Max(1, drop.minCount);
                    int count = Random.Range(minimum, Mathf.Max(minimum, drop.maxCount) + 1);
                    for (int i = 0; i < count; i++)
                    {
                        int totalWeight = 0;
                        if (drop.rarityWeights != null)
                            foreach (EquipmentRarityWeightData weight in drop.rarityWeights)
                                if (weight != null && weight.rarity >= EquipmentRarity.Common &&
                                    weight.rarity <= EquipmentRarity.Legendary)
                                    totalWeight += Mathf.Max(0, weight.weight);

                        EquipmentRarity rarity = EquipmentRarity.Common;
                        if (totalWeight > 0)
                        {
                            int roll = Random.Range(0, totalWeight);
                            foreach (EquipmentRarityWeightData weight in drop.rarityWeights)
                            {
                                if (weight == null || weight.weight <= 0 || weight.rarity < EquipmentRarity.Common ||
                                    weight.rarity > EquipmentRarity.Legendary) continue;
                                roll -= weight.weight;
                                if (roll >= 0) continue;
                                rarity = weight.rarity;
                                break;
                            }
                        }

                        loot.Add(new InventorySlotData
                        {
                            itemUid = material.uid,
                            count = 1,
                            material = MaterialInstanceData.Create(material, monster.Traits,
                                externalReward: true, rarity: rarity)
                        });
                    }
                }
            }
            if (monster.Type != CharacterType.Elite &&
                monster.Type != CharacterType.Boss)
            {
                continue;
            }

            InventorySlotData essence = SharedInventoryUtility.CreateMonsterEssence(
                activeQuest.def.id,
                monster);

            if (essence != null)
                loot.Add(essence);
        }

        GreedDungeon.AddEliteReward(activeQuest, loot);
        return loot;
    }

    public static int GrantExperience(CharacterManager manager, int amount)
    {
        if (manager == null || manager.character == null || amount <= 0)
            return 0;

        CharacterData character = manager.character;
        character.Exp += amount;
        int gainedLevels = 0;

        while (character.Exp >= GetRequiredExperience(character.Level))
        {
            character.Exp -= GetRequiredExperience(character.Level);
            character.Level++;
            character.PendingLevelUps++;
            gainedLevels++;
        }

        CharacterManager pooledCharacter = CharacterPoolManager.Instance != null
            ? CharacterPoolManager.Instance.Get(character.ID)
            : null;

        if (pooledCharacter != null && pooledCharacter != manager)
            pooledCharacter.character = character;

        manager.UpdateCharacterUI();
        PlayerManager.Instance?.SaveCharacter(character);
        return gainedLevels;
    }

    public static float GetEssenceDropMultiplier(int highestPartyLevel, int questTier)
    {
        int difference = highestPartyLevel - GetQuestTierMaximumLevel(questTier);

        if (difference <= 0)
            return 1f;
        if (difference < 5)
            return 0.5f;
        if (difference < 10)
            return 0.2f;

        return 0f;
    }

    public static int GetEssenceAcquisitionChance(int characterLevel, int questTier)
    {
        int difference = characterLevel - GetQuestTierMaximumLevel(questTier);

        if (difference <= 0)
            return 100;
        if (difference < 5)
            return 35;
        if (difference < 10)
            return 10;

        return 0;
    }

    private static float GetEnemyLevelMultiplier(int characterLevel, int monsterLevel)
    {
        int difference = monsterLevel - characterLevel;

        if (difference >= 0)
            return 1f + Mathf.Min(5, difference) * 0.04f;

        int lowerLevelDifference = -difference;

        if (lowerLevelDifference < 5)
            return 0.75f;
        if (lowerLevelDifference < 10)
            return 0.4f;
        if (lowerLevelDifference < 15)
            return 0.1f;

        return 0f;
    }

    private static float GetCompanionMultiplier(int levelDifference)
    {
        if (levelDifference < 10)
            return 1f;
        if (levelDifference < 15)
            return 0.75f;
        if (levelDifference < 20)
            return 0.5f;

        return 0.25f;
    }

    private static int GetMonsterRankMultiplier(CharacterType type)
    {
        return type switch
        {
            CharacterType.Elite => 3,
            CharacterType.Boss => 8,
            _ => 1
        };
    }
}
