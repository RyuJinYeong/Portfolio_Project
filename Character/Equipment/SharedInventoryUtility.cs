using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

public enum SharedInventoryType
{
    CompanyStorage,
    ExpeditionStorage
}

public static class SharedInventoryUtility
{
    public const int InitialCompanyStorageCapacity = 100;
    public const int ExpeditionStorageCapacity = 20;
    public const int MonsterEssenceItemUid = 20001;
    public const int FadedEssenceItemUid = 20002;
    public const int SkillBookItemUid = 20003;

    public static event Action InventoryChanged;
    public static event Action<CharacterManager> EquipmentChanged;
    public static event Action<CharacterManager> CharacterChanged;

    public static void NotifyInventoryChanged()
    {
        InventoryChanged?.Invoke();
    }

    public static List<InventorySlotData> GetStorage(
        PlayerData playerData,
        SharedInventoryType inventoryType)
    {
        if (playerData == null)
            return null;

        if (inventoryType == SharedInventoryType.CompanyStorage)
        {
            if (playerData.accountStorage == null)
                playerData.accountStorage = new List<InventorySlotData>();

            return playerData.accountStorage;
        }

        if (playerData.expeditionStorage == null)
            playerData.expeditionStorage = new List<InventorySlotData>();

        return playerData.expeditionStorage;
    }

    public static int GetStorageCapacity(
        PlayerData playerData,
        SharedInventoryType inventoryType)
    {
        return inventoryType == SharedInventoryType.CompanyStorage
            ? playerData?.CompanyStorageCapacity ?? InitialCompanyStorageCapacity
            : MultiplayerSession.Instance?.InExpedition == true && MultiplayerSession.Instance.Expedition != null
                ? MultiplayerSession.Instance.GetExpeditionBagCapacity(MultiplayerSession.Instance.ApplyingInventoryOwner ?? MultiplayerSession.Instance.LocalProfileId)
                : playerData?.ExpeditionBagCapacity ?? ExpeditionStorageCapacity;
    }

    public static bool AddItem(
        List<InventorySlotData> storage,
        int itemUid,
        int count = 1,
        string equipmentInstanceId = null,
        int skillBookSkillUid = 0)
    {
        if (!AddItemInternal(
                storage,
                itemUid,
                count,
                equipmentInstanceId,
                skillBookSkillUid))
            return false;

        InventoryChanged?.Invoke();
        return true;
    }

    public static bool AddMonsterEssence(
        List<InventorySlotData> storage,
        string questId,
        CharacterData monster)
    {
        InventorySlotData essence = CreateMonsterEssence(questId, monster);

        return essence != null && AddInventorySlot(storage, essence);
    }

    public static InventorySlotData CreateMonsterEssence(
        string questId,
        CharacterData monster)
    {
        if (string.IsNullOrEmpty(questId) ||
            monster == null ||
            GameDataRegistry.Instance == null ||
            GameDataRegistry.Instance.GetItem(MonsterEssenceItemUid) == null)
        {
            return null;
        }

        List<MonsterEssenceTraitData> traits = new List<MonsterEssenceTraitData>();
        var essenceDefinition = GameDataRegistry.Instance.GetItem(MonsterEssenceItemUid) as ConsumableDefinitionSO;
        if (essenceDefinition == null) return null;

        foreach (TraitRuntimeData runtime in monster.GetAllTraitRuntimes())
        {
            if (runtime == null || runtime.traitId <= 0)
                continue;

            var definition = GameDataRegistry.Instance.GetTrait(runtime.traitId);
            if (definition == null || essenceDefinition.GetMonsterEssenceTraitWeight(
                TraitGradeUtility.GetGrade(Mathf.Max(1, runtime.point), definition)) <= 0) continue;

            MonsterEssenceTraitData existing = traits.Find(
                trait => trait.traitId == runtime.traitId);

            if (existing == null)
            {
                traits.Add(new MonsterEssenceTraitData
                {
                    traitId = runtime.traitId,
                    point = Mathf.Max(1, runtime.point)
                });
            }
            else
            {
                existing.point = Mathf.Max(existing.point, runtime.point);
            }
        }

        if (traits.Count == 0) return null;

        return new InventorySlotData
        {
            itemUid = MonsterEssenceItemUid,
            count = 1,
            essenceQuestId = questId,
            essenceMonsterRoleId = monster.monsterRoleId,
            essenceMonsterName = monster.Name,
            essenceTraits = traits
        };
    }

    public static bool AddInventorySlot(
        List<InventorySlotData> storage,
        InventorySlotData source)
    {
        if (storage == null || source == null || source.itemUid <= 0 || source.count <= 0)
            return false;

        if (source.material != null || source.potion != null ||
            GameDataRegistry.Instance?.GetItem(source.itemUid) is MaterialDefinitionSO)
        {
            bool added = AddCraftedSlot(storage, source);
            if (added) InventoryChanged?.Invoke();
            return added;
        }

        if (!source.IsMonsterEssence())
        {
            return AddItem(
                storage,
                source.itemUid,
                source.count,
                source.equipmentInstanceId,
                source.skillBookSkillUid);
        }

        if (GameDataRegistry.Instance == null ||
            GameDataRegistry.Instance.GetItem(source.itemUid) is not ItemDefinitionSO item ||
            !HasCapacityFor(storage, item, source.count, null))
        {
            return false;
        }

        List<MonsterEssenceTraitData> traits = new List<MonsterEssenceTraitData>();
        List<MonsterEssenceTraitAppraisalData> appraisals =
            CloneEssenceTraitAppraisals(source.essenceTraitAppraisals);

        if (source.essenceTraits != null)
        {
            foreach (MonsterEssenceTraitData trait in source.essenceTraits)
            {
                if (trait == null)
                    continue;

                traits.Add(new MonsterEssenceTraitData
                {
                    traitId = trait.traitId,
                    point = trait.point
                });
            }
        }

        storage.Add(new InventorySlotData
        {
            itemUid = source.itemUid,
            count = source.count,
            essenceQuestId = source.essenceQuestId,
            essenceMonsterRoleId = source.essenceMonsterRoleId,
            essenceMonsterName = source.essenceMonsterName,
            essenceTraits = traits,
            essenceAppraised = source.essenceAppraised,
            essenceTraitCountRevealed = source.essenceTraitCountRevealed,
            essenceTraitAppraisals = appraisals,
            material = source.material?.Clone(),
            potion = source.potion?.Clone(),
            craftingLocked = source.craftingLocked,
            skillBookSkillUid = source.skillBookSkillUid
        });

        InventoryChanged?.Invoke();
        return true;
    }

    public static void ArchiveDefeatedExpedition(
        PlayerData playerData,
        string sourceQuestId,
        List<string> characterIds)
    {
        if (playerData == null || string.IsNullOrEmpty(sourceQuestId))
            return;

        if (playerData.lostExpeditionInventories == null)
            playerData.lostExpeditionInventories = new List<LostExpeditionInventoryData>();

        LostExpeditionInventoryData lost = playerData.lostExpeditionInventories.Find(
            inventory => inventory != null && inventory.sourceQuestId == sourceQuestId);

        if (lost == null)
        {
            lost = new LostExpeditionInventoryData
            {
                sourceQuestId = sourceQuestId
            };
            playerData.lostExpeditionInventories.Add(lost);
        }

        lost.characterIds = characterIds != null
            ? new List<string>(characterIds)
            : new List<string>();
        lost.items ??= new List<InventorySlotData>();
        lost.items.AddRange(CloneInventorySlots(playerData.expeditionStorage));
        lost.gold += playerData.expeditionGold;
        playerData.expeditionGold = 0;

        if (playerData.expeditionStorage == null)
            playerData.expeditionStorage = new List<InventorySlotData>();
        else
            playerData.expeditionStorage.Clear();

        InventoryChanged?.Invoke();
    }

    public static int RecoverDefeatedExpedition(
        PlayerData playerData,
        string sourceQuestId)
    {
        if (playerData == null ||
            string.IsNullOrEmpty(sourceQuestId) ||
            playerData.lostExpeditionInventories == null)
        {
            return 0;
        }

        LostExpeditionInventoryData lost = playerData.lostExpeditionInventories.Find(
            inventory => inventory != null && inventory.sourceQuestId == sourceQuestId);

        if (lost == null)
            return 0;

        if (playerData.expeditionStorage == null)
            playerData.expeditionStorage = new List<InventorySlotData>();

        int recoveredCount = 0;
        List<InventorySlotData> remaining = new();
        playerData.expeditionGold += lost.gold;
        lost.gold = 0;

        foreach (InventorySlotData slot in lost.items ?? new List<InventorySlotData>())
        {
            if (AddInventorySlot(playerData.expeditionStorage, slot))
                recoveredCount += Mathf.Max(1, slot.count);
            else
                remaining.Add(CloneInventorySlot(slot));
        }

        if (remaining.Count == 0)
            playerData.lostExpeditionInventories.Remove(lost);
        else
            lost.items = remaining;

        return recoveredCount;
    }

    public static int DiscardDefeatedExpedition(
        PlayerData playerData,
        string sourceQuestId)
    {
        if (playerData == null ||
            string.IsNullOrEmpty(sourceQuestId) ||
            playerData.lostExpeditionInventories == null)
        {
            return 0;
        }

        LostExpeditionInventoryData lost = playerData.lostExpeditionInventories.Find(
            inventory => inventory != null && inventory.sourceQuestId == sourceQuestId);

        if (lost == null)
            return 0;

        int discardedCount = 0;

        foreach (InventorySlotData slot in lost.items ?? new List<InventorySlotData>())
        {
            if (slot == null)
                continue;

            discardedCount += Mathf.Max(1, slot.count);

            if (slot.IsGeneratedEquipment())
                EquipmentInstanceRepository.RemoveFromPlayer(slot.equipmentInstanceId);
        }

        playerData.lostExpeditionInventories.Remove(lost);
        InventoryChanged?.Invoke();
        return discardedCount;
    }

    public static int TransferExpeditionToCompany(PlayerData playerData)
    {
        if (playerData == null)
            return 0;
        if (playerData.currentStage == "Town" && MultiplayerSession.Instance?.InExpedition != true)
        {
            playerData.gold += playerData.expeditionGold;
            if (playerData.expeditionReport != null && !playerData.expeditionReport.finished)
                playerData.expeditionReport.returnedGold += playerData.expeditionGold;
            playerData.expeditionGold = 0;
        }
        playerData.expeditionStorage ??= new List<InventorySlotData>();

        if (playerData.accountStorage == null)
            playerData.accountStorage = new List<InventorySlotData>();

        int movedCount = 0;
        InventorySlotData[] slots = playerData.expeditionStorage.ToArray();

        foreach (InventorySlotData slot in slots)
        {
            if (slot != null && (slot.potion != null || GameDataRegistry.Instance?.GetItem(slot.itemUid) is ConsumableDefinitionSO { consumableType: ConsumableType.Potion })) continue;
            if (slot == null || !AddInventorySlot(playerData.accountStorage, slot))
                continue;

            movedCount += Mathf.Max(1, slot.count);
            RemoveItemInternal(
                playerData.expeditionStorage,
                slot,
                Mathf.Max(1, slot.count));
        }

        if (movedCount > 0)
            InventoryChanged?.Invoke();

        return movedCount;
    }

    public static bool DiscardInventorySlot(
        List<InventorySlotData> storage,
        InventorySlotData slot)
    {
        var merchantSession = MultiplayerSession.Instance;
        if (merchantSession?.InExpedition == true && !merchantSession.ApplyingMerchantItem && !merchantSession.ApplyingSharedPotion &&
            !string.IsNullOrEmpty(slot?.ownerId))
        {
            merchantSession.RequestMerchantItem("discard", null, storage, slot);
            return false;
        }

        if (MultiplayerSession.Instance?.IsFriendlyStakeLocked(slot) == true)
            return false;

        ItemDefinitionSO item = slot != null && GameDataRegistry.Instance != null
            ? GameDataRegistry.Instance.GetItem(slot.itemUid)
            : null;

        if (storage == null || slot == null || item == null || !item.deletable ||
            (item is MaterialDefinitionSO && slot.craftingLocked))
            return false;

        int count = slot.IsGeneratedEquipment() ? 1 : Mathf.Max(1, slot.count);
        string equipmentInstanceId = slot.equipmentInstanceId;

        if (!RemoveItemInternal(storage, slot, count))
            return false;

        if (!string.IsNullOrEmpty(equipmentInstanceId))
            EquipmentInstanceRepository.RemoveFromPlayer(equipmentInstanceId);

        InventoryChanged?.Invoke();
        return true;
    }

    public static bool SellInventorySlot(
        PlayerData playerData,
        List<InventorySlotData> storage,
        InventorySlotData slot)
    {
        if (MultiplayerSession.Instance?.InExpedition == true) return false;
        if (MultiplayerSession.Instance?.IsFriendlyStakeLocked(slot) == true)
            return false;

        ItemDefinitionSO item = slot != null && GameDataRegistry.Instance != null
            ? GameDataRegistry.Instance.GetItem(slot.itemUid)
            : null;

        if (playerData == null || storage == null || slot == null ||
            item == null || !item.tradeable || (item is MaterialDefinitionSO && slot.craftingLocked))
        {
            return false;
        }

        int count = slot.IsGeneratedEquipment() ? 1 : Mathf.Max(1, slot.count);
        string equipmentInstanceId = slot.equipmentInstanceId;
        int salePrice = GetSalePrice(slot);

        if (!RemoveItemInternal(storage, slot, count))
            return false;

        if (playerData.currentStage != "Town" && ReferenceEquals(storage, playerData.expeditionStorage))
            playerData.expeditionGold += salePrice;
        else playerData.gold += salePrice;

        if (!string.IsNullOrEmpty(equipmentInstanceId))
            EquipmentInstanceRepository.RemoveFromPlayer(equipmentInstanceId);

        InventoryChanged?.Invoke();
        return true;
    }

    public static int GetSalePrice(InventorySlotData slot)
    {
        ItemDefinitionSO item = slot != null && GameDataRegistry.Instance != null
            ? GameDataRegistry.Instance.GetItem(slot.itemUid)
            : null;

        if (slot == null || item == null)
            return 0;

        int count = slot.IsGeneratedEquipment() ? 1 : Mathf.Max(1, slot.count);
        int basePrice = Mathf.Max(0, item.price) * count;

        if (item is MaterialDefinitionSO material)
        {
            var data = MaterialInstanceData.FromSlot(slot, material);
            return Mathf.RoundToInt(basePrice * (float)Mathf.Max(1, data.tier) / Mathf.Max(1, material.tier)) *
                (1 << Mathf.Clamp((int)data.rarity, 0, (int)EquipmentRarity.Legendary));
        }

        if (!slot.IsGeneratedEquipment())
            return basePrice;

        GeneratedEquipmentData equipment =
            EquipmentInstanceRepository.Get(slot.equipmentInstanceId);

        if (equipment == null)
            return basePrice;

        float tierMultiplier = 1f + Mathf.Max(0, equipment.tier - 1) * 0.5f;
        float rarityMultiplier = equipment.rarity switch
        {
            EquipmentRarity.Uncommon => 1.25f,
            EquipmentRarity.Rare => 1.6f,
            EquipmentRarity.Epic => 2.1f,
            EquipmentRarity.Legendary => 3f,
            _ => 1f
        };
        int adjustedPrice = Mathf.RoundToInt(basePrice * tierMultiplier * rarityMultiplier);

        return Mathf.Max(basePrice, Mathf.RoundToInt(adjustedPrice / 5f) * 5);
    }

    public static InventorySlotData CloneInventorySlot(InventorySlotData source)
    {
        if (source == null)
            return null;

        List<MonsterEssenceTraitData> traits = new();
        List<MonsterEssenceTraitAppraisalData> appraisals =
            CloneEssenceTraitAppraisals(source.essenceTraitAppraisals);

        foreach (MonsterEssenceTraitData trait in
                 source.essenceTraits ?? new List<MonsterEssenceTraitData>())
        {
            if (trait == null)
                continue;

            traits.Add(new MonsterEssenceTraitData
            {
                traitId = trait.traitId,
                point = trait.point
            });
        }

        return MaterialInstanceData.NormalizeSlot(new InventorySlotData
        {
            itemUid = source.itemUid,
            count = source.count,
            equipmentInstanceId = source.equipmentInstanceId,
            ownerId = source.ownerId,
            essenceQuestId = source.essenceQuestId,
            essenceMonsterRoleId = source.essenceMonsterRoleId,
            essenceMonsterName = source.essenceMonsterName,
            essenceTraits = traits,
            essenceAppraised = source.essenceAppraised,
            essenceTraitCountRevealed = source.essenceTraitCountRevealed,
            essenceTraitAppraisals = appraisals,
            material = source.material?.Clone(),
            potion = source.potion?.Clone(),
            craftingLocked = source.craftingLocked,
            skillBookSkillUid = source.skillBookSkillUid
        });
    }

    public static bool AppraiseMonsterEssence(
        CharacterManager manager,
        List<InventorySlotData> storage,
        InventorySlotData sourceSlot)
    {
        var merchantSession = MultiplayerSession.Instance;
        if (merchantSession?.InExpedition == true && !merchantSession.ApplyingMerchantItem && !merchantSession.ApplyingSharedPotion &&
            !string.IsNullOrEmpty(sourceSlot?.ownerId))
        {
            merchantSession.RequestMerchantItem("appraise", manager, storage, sourceSlot);
            return false;
        }

        if (MultiplayerSession.Instance?.IsFriendlyMatch == true)
            return false;

        if (MultiplayerSession.Instance?.IsFriendlyStakeLocked(sourceSlot) == true)
            return false;

        if (manager == null ||
            manager.character == null ||
            manager.character.FinalStats == null ||
            !manager.character.IsAlive ||
            storage == null ||
            sourceSlot == null ||
            !storage.Contains(sourceSlot) ||
            !sourceSlot.IsMonsterEssence() ||
            sourceSlot.essenceAppraised)
        {
            return false;
        }

        int perception = Mathf.Max(
            manager.character.FinalStats.Detection,
            manager.character.FinalStats.Insight);
        sourceSlot.essenceAppraised = true;
        sourceSlot.essenceTraitCountRevealed = RollAppraisal(
            GetAppraisalChance(45, perception));
        sourceSlot.essenceTraitAppraisals =
            new List<MonsterEssenceTraitAppraisalData>();

        if (sourceSlot.essenceTraitCountRevealed)
        {
            foreach (MonsterEssenceTraitData trait in
                     sourceSlot.essenceTraits ?? new List<MonsterEssenceTraitData>())
            {
                if (trait == null)
                    continue;

                MonsterEssenceAppraisalRevealLevel revealLevel =
                    MonsterEssenceAppraisalRevealLevel.None;

                if (RollAppraisal(GetAppraisalChance(35, perception)))
                {
                    revealLevel = MonsterEssenceAppraisalRevealLevel.Polarity;

                    if (RollAppraisal(GetAppraisalChance(25, perception)))
                    {
                        revealLevel = MonsterEssenceAppraisalRevealLevel.Grade;

                        if (RollAppraisal(GetAppraisalChance(15, perception)))
                            revealLevel = MonsterEssenceAppraisalRevealLevel.Details;
                    }
                }

                sourceSlot.essenceTraitAppraisals.Add(
                    new MonsterEssenceTraitAppraisalData
                    {
                        traitId = trait.traitId,
                        revealLevel = revealLevel
                    });
            }
        }

        InventoryChanged?.Invoke();
        return true;
    }

    public static string GetMonsterEssenceAppraisalText(InventorySlotData slot)
    {
        if (slot == null || !slot.IsMonsterEssence() || !slot.essenceAppraised)
            return string.Empty;

        if (!slot.essenceTraitCountRevealed)
            return "아무것도 간파하지 못했습니다.";

        List<MonsterEssenceTraitData> traits =
            slot.essenceTraits ?? new List<MonsterEssenceTraitData>();
        StringBuilder builder = new StringBuilder();
        builder.Append($"특성 수: {traits.Count}");

        for (int i = 0; i < traits.Count; i++)
        {
            MonsterEssenceTraitData essenceTrait = traits[i];
            MonsterEssenceTraitAppraisalData appraisal =
                slot.essenceTraitAppraisals?.Find(entry =>
                    entry != null &&
                    essenceTrait != null &&
                    entry.traitId == essenceTrait.traitId);
            MonsterEssenceAppraisalRevealLevel revealLevel = appraisal != null
                ? appraisal.revealLevel
                : MonsterEssenceAppraisalRevealLevel.None;
            TraitDefinitionSO trait = essenceTrait != null && GameDataRegistry.Instance != null
                ? GameDataRegistry.Instance.GetTrait(essenceTrait.traitId)
                : null;

            builder.Append($"\n{i + 1}. ");

            if (trait == null || revealLevel == MonsterEssenceAppraisalRevealLevel.None)
            {
                builder.Append("???");
                continue;
            }

            builder.Append(GetTraitPolarityText(trait.polarity));

            if (revealLevel < MonsterEssenceAppraisalRevealLevel.Grade)
            {
                builder.Append(" · ???");
                continue;
            }

            TraitRuntimeData runtime = new TraitRuntimeData
            {
                traitId = essenceTrait.traitId,
                point = Mathf.Max(1, essenceTrait.point)
            };
            TraitGrade grade = TraitGradeUtility.GetGrade(runtime.point, trait);
            builder.Append($" · {grade}");

            if (revealLevel < MonsterEssenceAppraisalRevealLevel.Details)
            {
                builder.Append(" · ???");
                continue;
            }

            builder.Append($" {trait.traitName}");
            string details = TownTraitPreviewCardUI.BuildDescription(runtime, trait);

            if (!string.IsNullOrWhiteSpace(details))
                builder.Append($"\n   {details.Replace("\n", "\n   ")}");
        }

        return builder.ToString();
    }

    private static int GetAppraisalChance(int baseChance, int perception)
    {
        return Mathf.Clamp(
            Mathf.RoundToInt(baseChance + Mathf.Max(0, perception) * 0.75f),
            5,
            95);
    }

    private static bool RollAppraisal(int chance)
    {
        return UnityEngine.Random.Range(1, 101) <= chance;
    }

    private static string GetTraitPolarityText(TraitPolarity polarity)
    {
        return polarity switch
        {
            TraitPolarity.Positive => "긍정",
            TraitPolarity.Negative => "부정",
            TraitPolarity.Mixed => "혼합",
            _ => "???"
        };
    }

    private static List<MonsterEssenceTraitAppraisalData> CloneEssenceTraitAppraisals(
        List<MonsterEssenceTraitAppraisalData> source)
    {
        List<MonsterEssenceTraitAppraisalData> result = new();

        foreach (MonsterEssenceTraitAppraisalData appraisal in
                 source ?? new List<MonsterEssenceTraitAppraisalData>())
        {
            if (appraisal == null)
                continue;

            result.Add(new MonsterEssenceTraitAppraisalData
            {
                traitId = appraisal.traitId,
                revealLevel = appraisal.revealLevel
            });
        }

        return result;
    }

    private static List<InventorySlotData> CloneInventorySlots(
        List<InventorySlotData> source)
    {
        List<InventorySlotData> result = new();

        foreach (InventorySlotData slot in source ?? new List<InventorySlotData>())
        {
            InventorySlotData clone = CloneInventorySlot(slot);

            if (clone != null && clone.itemUid > 0 && clone.count > 0)
                result.Add(clone);
        }

        return result;
    }

    public static int ExpireMonsterEssences(
        List<InventorySlotData> storage,
        string questId)
    {
        if (storage == null ||
            string.IsNullOrEmpty(questId) ||
            GameDataRegistry.Instance == null ||
            GameDataRegistry.Instance.GetItem(FadedEssenceItemUid) == null)
        {
            return 0;
        }

        int changedCount = 0;

        foreach (InventorySlotData slot in storage)
        {
            if (slot == null || slot.essenceQuestId != questId)
                continue;

            slot.itemUid = FadedEssenceItemUid;
            slot.equipmentInstanceId = null;
            slot.essenceQuestId = null;
            slot.essenceMonsterRoleId = 0;
            slot.essenceMonsterName = null;
            slot.essenceTraits?.Clear();
            slot.essenceAppraised = false;
            slot.essenceTraitCountRevealed = false;
            slot.essenceTraitAppraisals?.Clear();
            changedCount += Mathf.Max(1, slot.count);
        }

        if (changedCount > 0)
            InventoryChanged?.Invoke();

        return changedCount;
    }

    public static bool RemoveItem(
        List<InventorySlotData> storage,
        InventorySlotData slot,
        int count = 1)
    {
        if (MultiplayerSession.Instance?.InExpedition == true && !string.IsNullOrEmpty(slot?.ownerId)) return false;

        if (MultiplayerSession.Instance?.IsFriendlyStakeLocked(slot) == true)
            return false;

        if (!RemoveItemInternal(storage, slot, count))
            return false;

        InventoryChanged?.Invoke();
        return true;
    }

    public static bool MoveItem(
        PlayerData playerData,
        SharedInventoryType sourceType,
        SharedInventoryType destinationType,
        InventorySlotData sourceSlot,
        int count = 1)
    {
        if (MultiplayerSession.Instance?.InExpedition == true && !string.IsNullOrEmpty(sourceSlot?.ownerId)) return false;

        if (MultiplayerSession.Instance?.IsFriendlyStakeLocked(sourceSlot) == true)
            return false;

        if (playerData == null || sourceType == destinationType || sourceSlot == null)
            return false;

        if (sourceSlot.IsMonsterEssence())
            return false;

        List<InventorySlotData> source = GetStorage(playerData, sourceType);
        List<InventorySlotData> destination = GetStorage(playerData, destinationType);

        if (source == null || destination == null || !source.Contains(sourceSlot))
            return false;

        int moveCount = sourceSlot.IsGeneratedEquipment()
            ? 1
            : Mathf.Clamp(count, 1, sourceSlot.count);

        if (sourceSlot.material != null || sourceSlot.potion != null ||
            GameDataRegistry.Instance?.GetItem(sourceSlot.itemUid) is MaterialDefinitionSO)
        {
            var moved = CloneInventorySlot(sourceSlot);
            moved.count = moveCount;
            if (!AddCraftedSlot(destination, moved)) return false;
            RemoveItemInternal(source, sourceSlot, moveCount);
            InventoryChanged?.Invoke();
            return true;
        }

        int itemUid = sourceSlot.itemUid;
        string instanceId = sourceSlot.equipmentInstanceId;
        int skillBookSkillUid = sourceSlot.skillBookSkillUid;

        if (!AddItemInternal(
                destination,
                itemUid,
                moveCount,
                instanceId,
                skillBookSkillUid))
            return false;

        if (!RemoveItemInternal(source, sourceSlot, moveCount))
        {
            RemoveMatchingItemInternal(
                destination,
                itemUid,
                moveCount,
                instanceId,
                skillBookSkillUid);
            return false;
        }

        InventoryChanged?.Invoke();
        return true;
    }

    public static bool EquipFromStorage(
        CharacterManager manager,
        List<InventorySlotData> storage,
        InventorySlotData sourceSlot,
        int slotIndex = 1)
    {
        var merchantSession = MultiplayerSession.Instance;
        if (merchantSession?.InExpedition == true && !merchantSession.ApplyingMerchantItem && !merchantSession.ApplyingSharedPotion &&
            !string.IsNullOrEmpty(sourceSlot?.ownerId))
        {
            merchantSession.RequestMerchantItem("equip", manager, storage, sourceSlot, slotIndex);
            return false;
        }

        if (MultiplayerSession.Instance?.IsFriendlyMatch == true)
            return false;

        if (MultiplayerSession.Instance?.IsFriendlyStakeLocked(sourceSlot) == true)
            return false;

        if (manager == null || manager.character == null || DispatchSettings.IsDispatched(manager.character.ID) || storage == null || sourceSlot == null)
            return false;

        if (!storage.Contains(sourceSlot) || sourceSlot.count <= 0 || GameDataRegistry.Instance == null)
            return false;

        EquipmentDefinitionSO equipment = GameDataRegistry.Instance.GetEquipment(sourceSlot.itemUid);

        if (sourceSlot.IsGeneratedEquipment())
        {
            string instance = sourceSlot.equipmentInstanceId;
            bool AlreadyWorn(CharacterManager unit) => unit?.character != null &&
                GetAllEquippedSlots(unit.character.EquipmentSlots).Exists(slot => slot.equipmentInstanceId == instance);
            if (sourceSlot.count != 1 || AlreadyWorn(manager) ||
                GameManager.Instance?.GetAllCharacters().Exists(AlreadyWorn) == true) return false;
        }

        if (equipment == null || !CanEquip(manager.character, equipment))
            return false;

        InventorySlotData equipped = GetEquippedSlot(
            manager.character.EquipmentSlots,
            equipment.equipType,
            slotIndex);

        bool replacesSubWeapon = equipment.equipType == EquipmentType.Weapon &&
            equipment is WeaponDefinitionSO weapon &&
            weapon.weaponTags != null && weapon.weaponTags.Contains(WeaponTag.TwoHanded);
        InventorySlotData subWeapon = replacesSubWeapon
            ? GetEquippedSlot(manager.character.EquipmentSlots, EquipmentType.SubWeapon)
            : null;
        if (merchantSession?.InExpedition == true && !merchantSession.ApplyingMerchantItem &&
            (merchantSession.Expedition?.merchantEquipmentOwners.ContainsKey(equipped?.equipmentInstanceId ?? "") == true ||
             merchantSession.Expedition?.merchantEquipmentOwners.ContainsKey(subWeapon?.equipmentInstanceId ?? "") == true))
        {
            merchantSession.RequestMerchantItem("equip", manager, storage, sourceSlot, slotIndex);
            return false;
        }
        var originalSlots = new List<InventorySlotData>(storage);
        int[] originalCounts = originalSlots.ConvertAll(slot => slot != null ? slot.count : 0).ToArray();
        int newItemUid = sourceSlot.itemUid;
        string newInstanceId = sourceSlot.equipmentInstanceId;

        if (!RemoveItemInternal(storage, sourceSlot, 1))
            return false;

        foreach (InventorySlotData returned in new[] { equipped, subWeapon })
        {
            if (returned != null && returned.itemUid > 0 &&
                !AddItemInternal(storage, returned.itemUid, 1, returned.equipmentInstanceId))
            {
                storage.Clear();
                storage.AddRange(originalSlots);
                for (int i = 0; i < originalSlots.Count; i++)
                    if (originalSlots[i] != null)
                        originalSlots[i].count = originalCounts[i];
                return false;
            }
        }

        if (replacesSubWeapon)
            SetEquippedSlot(manager.character.EquipmentSlots, EquipmentType.SubWeapon, 1, 0, null);

        SetEquippedSlot(
            manager.character.EquipmentSlots,
            equipment.equipType,
            slotIndex,
            newItemUid,
            newInstanceId);

        RefreshEquipment(manager);

        InventoryChanged?.Invoke();
        EquipmentChanged?.Invoke(manager);
        CharacterChanged?.Invoke(manager);
        return true;
    }

    public static bool UnequipToStorage(
        CharacterManager manager,
        List<InventorySlotData> storage,
        EquipmentType equipmentType,
        int slotIndex = 1)
    {
        if (MultiplayerSession.Instance?.IsFriendlyMatch == true)
            return false;

        if (manager == null || manager.character == null || DispatchSettings.IsDispatched(manager.character.ID) || storage == null)
            return false;

        InventorySlotData equipped = GetEquippedSlot(
            manager.character.EquipmentSlots,
            equipmentType,
            slotIndex);

        var merchantSession = MultiplayerSession.Instance;
        if (merchantSession?.InExpedition == true && !merchantSession.ApplyingMerchantItem &&
            merchantSession.Expedition?.merchantEquipmentOwners.ContainsKey(equipped?.equipmentInstanceId ?? "") == true)
        {
            merchantSession.RequestMerchantItem("unequip", manager, storage, equipped, slotIndex);
            return false;
        }

        if (equipped == null || equipped.itemUid <= 0)
            return false;

        if (!AddItemInternal(
                storage,
                equipped.itemUid,
                1,
                equipped.equipmentInstanceId))
        {
            return false;
        }

        SetEquippedSlot(
            manager.character.EquipmentSlots,
            equipmentType,
            slotIndex,
            0,
            null);

        RefreshEquipment(manager);

        InventoryChanged?.Invoke();
        EquipmentChanged?.Invoke(manager);
        CharacterChanged?.Invoke(manager);
        return true;
    }

    internal static bool DrinkBattlePotion(CharacterManager actor, List<InventorySlotData> bag, InventorySlotData slot)
    {
        if (bag == null || slot == null || slot.count <= 0 || !bag.Contains(slot) || actor.character.CurrentStamina < 1) return false;
        var potion = PotionEffects.Resolve(slot, GameDataRegistry.Instance.GetItem(slot.itemUid) as ConsumableDefinitionSO);
        if (!PotionEffects.CanUse(actor.character, potion) || !RemoveItemInternal(bag, slot, 1)) return false;
        actor.character.CurrentStamina--;
        PotionEffects.Apply(actor.character, potion);
        actor.UpdateCharacterUI();
        InventoryChanged?.Invoke();
        CharacterChanged?.Invoke(actor);
        return true;
    }

    public static bool UseItem(
        CharacterManager manager,
        List<InventorySlotData> storage,
        InventorySlotData sourceSlot)
    {
        var merchantSession = MultiplayerSession.Instance;
        if (merchantSession?.InExpedition == true && !merchantSession.ApplyingMerchantItem && !merchantSession.ApplyingSharedPotion &&
            !string.IsNullOrEmpty(sourceSlot?.ownerId))
        {
            merchantSession.RequestMerchantItem("use", manager, storage, sourceSlot);
            return false;
        }

        if (MultiplayerSession.Instance?.IsFriendlyStakeLocked(sourceSlot) == true)
            return false;

        if (MultiplayerSession.Instance?.IsFriendlyMatch == true)
            return false;

        if (manager == null || manager.character == null || storage == null || sourceSlot == null)
            return false;

        if (!storage.Contains(sourceSlot) || sourceSlot.count <= 0 || GameDataRegistry.Instance == null)
            return false;

        ConsumableDefinitionSO consumable =
            GameDataRegistry.Instance.GetItem(sourceSlot.itemUid) as ConsumableDefinitionSO;

        if (consumable == null)
            return false;

        CharacterData character = manager.character;
        GeneratedPotionData potion = PotionEffects.Resolve(sourceSlot, consumable);
        if (potion != null)
        {
            var multiplayer = MultiplayerSession.Instance;
            if (multiplayer?.InExpedition == true && !multiplayer.ApplyingSharedPotion && !multiplayer.ApplyingMerchantItem)
            {
                multiplayer.RequestPotionUse(manager, storage, sourceSlot);
                return false;
            }
            if (TurnManager.Instance?.IsBattleInProgress == true) return false;
            if (!PotionEffects.CanUse(character, potion) || !RemoveItemInternal(storage, sourceSlot, 1))
                return false;
            PotionEffects.Apply(character, potion);
            manager.UpdateCharacterUI();
            InventoryChanged?.Invoke();
            CharacterChanged?.Invoke(manager);
            return true;
        }
        bool applied = false;

        switch (consumable.consumableType)
        {
            case ConsumableType.GreedTicket:
                return GreedDungeon.OpenTicket(sourceSlot);

            case ConsumableType.LearnEquipmentRecipe:
                return ForgeCrafting.TryLearnRecipe(PlayerManager.Instance?.GetCurrentPlayerData(), storage, sourceSlot, out _);

            case ConsumableType.HealHp:
            {
                int before = character.CurrentHp;
                character.CurrentHp = Mathf.Clamp(
                    character.CurrentHp + Mathf.Max(0, consumable.hpAmount) * StatusEffectProcessor.ExpeditionRecoveryPercent(character, false, true) / 100,
                    0,
                    character.FinalStats.MaxHp);
                applied = character.CurrentHp > before;
                break;
            }

            case ConsumableType.RecoverStamina:
            {
                int before = character.CurrentStamina;
                character.CurrentStamina = Mathf.Clamp(
                    character.CurrentStamina + Mathf.Max(0, consumable.staminaAmount),
                    0,
                    character.FinalStats.MaxStamina);
                applied = character.CurrentStamina > before;
                break;
            }

            case ConsumableType.RecoverMentality:
            {
                int before = character.CurrentMentality;
                character.CurrentMentality = Mathf.Clamp(
                    character.CurrentMentality + Mathf.Max(0, consumable.mentalityAmount),
                    0,
                    character.FinalStats.MaxMentality);
                applied = character.CurrentMentality > before;
                break;
            }

            case ConsumableType.LearnSkill:
            {
                int skillUid = sourceSlot.IsSkillBook()
                    ? sourceSlot.skillBookSkillUid
                    : consumable.skillUid;
                applied = SkillManager.AddSkill(character, skillUid);
                break;
            }

            case ConsumableType.GainTrait:
            {
                TraitDefinitionSO trait = GameDataRegistry.Instance.GetTrait(consumable.traitId);

                if (trait == null)
                    break;

                List<InventorySlotData> equippedBefore =
                    GetAllEquippedSlots(character.EquipmentSlots);

                int before = GetTraitPoint(character, consumable.traitId);
                TraitManager.AddTrait(manager, consumable.traitId);
                applied = GetTraitPoint(character, consumable.traitId) > before;

                if (applied)
                {
                    ReturnRemovedEquipments(
                        storage,
                        equippedBefore,
                        GetAllEquippedSlots(character.EquipmentSlots));
                }

                break;
            }


            case ConsumableType.MonsterEssence:
                applied = UseMonsterEssence(manager, storage, sourceSlot, consumable);
                break;
        }

        if (!applied || !RemoveItemInternal(storage, sourceSlot, 1))
            return false;

        manager.UpdateCharacterUI();
        InventoryChanged?.Invoke();
        CharacterChanged?.Invoke(manager);
        return true;
    }

    public static bool CanUseMonsterEssence(CharacterData character, InventorySlotData slot, out string reason)
    {
        reason = "사용할 수 없는 정수";
        if (character == null || slot == null || !slot.IsMonsterEssence() || GameDataRegistry.Instance == null) return false;
        var active = QuestManager.Instance?.active;
        reason = "획득한 원정에서만 사용 가능";
        if (active?.def == null || active.def.id != slot.essenceQuestId) return false;
        var consumable = GameDataRegistry.Instance.GetItem(slot.itemUid) as ConsumableDefinitionSO;
        reason = "흡수 가능한 특성 없음";
        if (consumable == null || slot.essenceTraits == null) return false;
        bool hasValidTrait = false;
        foreach (var entry in slot.essenceTraits)
        {
            var trait = entry != null ? GameDataRegistry.Instance.GetTrait(entry.traitId) : null;
            if (trait == null || consumable.GetMonsterEssenceTraitWeight(
                TraitGradeUtility.GetGrade(Mathf.Max(1, entry.point), trait)) <= 0) continue;
            hasValidTrait = true;
            var owned = character.Traits?.Find(t => t != null && t.traitId == trait.id);
            if (owned == null || (trait.canGradeUp && owned.point < TraitGradeUtility.MaxPoint))
            {
                reason = null;
                return true;
            }
        }
        if (hasValidTrait) reason = "모든 특성 보유 · 추가 성장 불가";
        return false;
    }

    private static bool UseMonsterEssence(
        CharacterManager manager,
        List<InventorySlotData> storage,
        InventorySlotData sourceSlot,
        ConsumableDefinitionSO consumable)
    {
        ActiveQuestRuntime active = QuestManager.Instance != null
            ? QuestManager.Instance.active
            : null;

        if (!CanUseMonsterEssence(manager.character, sourceSlot, out _) ||
            !sourceSlot.IsMonsterEssence() ||
            active?.def == null ||
            active.def.id != sourceSlot.essenceQuestId ||
            sourceSlot.essenceTraits == null)
        {
            return false;
        }

        CharacterData character = manager.character;
        List<MonsterEssenceTraitData> candidates = new List<MonsterEssenceTraitData>();
        List<int> weights = new List<int>();
        int totalWeight = 0;

        foreach (MonsterEssenceTraitData essenceTrait in sourceSlot.essenceTraits)
        {
            TraitDefinitionSO trait = essenceTrait != null && GameDataRegistry.Instance != null
                ? GameDataRegistry.Instance.GetTrait(essenceTrait.traitId)
                : null;

            if (trait == null)
                continue;

            TraitRuntimeData owned = character.Traits?.Find(
                runtime => runtime != null && runtime.traitId == trait.id);

            if (owned != null &&
                (!trait.canGradeUp || owned.point >= TraitGradeUtility.MaxPoint))
            {
                continue;
            }

            TraitGrade grade = TraitGradeUtility.GetGrade(
                Mathf.Max(1, essenceTrait.point), trait);
            int weight = Mathf.Max(0, consumable.GetMonsterEssenceTraitWeight(grade));

            weight *= trait.polarity == TraitPolarity.Negative ? 1 : 2;

            if (weight <= 0)
                continue;

            candidates.Add(essenceTrait);
            weights.Add(weight);
            totalWeight += weight;
        }

        if (candidates.Count == 0 || totalWeight <= 0)
            return false;

        int roll = UnityEngine.Random.Range(0, totalWeight);
        int selectedIndex = 0;

        for (int i = 0; i < weights.Count; i++)
        {
            if (roll < weights[i])
            {
                selectedIndex = i;
                break;
            }

            roll -= weights[i];
        }

        MonsterEssenceTraitData selected = candidates[selectedIndex];
        List<InventorySlotData> equippedBefore =
            GetAllEquippedSlots(character.EquipmentSlots);
        int before = GetTraitPoint(character, selected.traitId);

        TraitManager.AddTrait(
            manager,
            selected.traitId,
            TraitGradeUtility.GetGrade(Mathf.Max(1, selected.point), GameDataRegistry.Instance.GetTrait(selected.traitId)));

        bool applied = GetTraitPoint(character, selected.traitId) > before;

        if (applied)
        {
            TraitDefinitionSO acquiredTrait = GameDataRegistry.Instance.GetTrait(
                selected.traitId);
            TraitRuntimeData acquiredRuntime = character.Traits?.Find(
                runtime => runtime != null && runtime.traitId == selected.traitId);

            if (acquiredTrait != null && acquiredRuntime != null && MultiplayerSession.Instance?.ApplyingMerchantItem != true)
            {
                UIManager.Instance?.ShowTraitAcquisition(
                    acquiredTrait,
                    TraitGradeUtility.GetGrade(acquiredRuntime.point, acquiredTrait));
            }

            ReturnRemovedEquipments(
                storage,
                equippedBefore,
                GetAllEquippedSlots(character.EquipmentSlots));
        }

        return applied;
    }

    public static void SaveChanges(CharacterManager manager = null)
    {
        if (PlayerManager.Instance == null)
            return;

        PlayerManager.Instance.TrySaveInventoryChange(manager?.character);
    }

    public static InventorySlotData GetEquippedSlot(
        EquipmentSlotData slots,
        EquipmentType equipmentType,
        int slotIndex = 1)
    {
        if (slots == null)
            return null;

        int itemUid = 0;
        string instanceId = null;

        switch (equipmentType)
        {
            case EquipmentType.Helmet:
                itemUid = slots.helmetUid;
                instanceId = slots.helmetInstanceId;
                break;

            case EquipmentType.Armor:
                itemUid = slots.armorUid;
                instanceId = slots.armorInstanceId;
                break;

            case EquipmentType.Gloves:
                itemUid = slots.glovesUid;
                instanceId = slots.glovesInstanceId;
                break;

            case EquipmentType.Shoes:
                itemUid = slots.shoesUid;
                instanceId = slots.shoesInstanceId;
                break;

            case EquipmentType.Ring:
                if (slotIndex == 2)
                {
                    itemUid = slots.ring2Uid;
                    instanceId = slots.ring2InstanceId;
                }
                else
                {
                    itemUid = slots.ring1Uid;
                    instanceId = slots.ring1InstanceId;
                }
                break;

            case EquipmentType.Necklace:
                itemUid = slots.necklaceUid;
                instanceId = slots.necklaceInstanceId;
                break;

            case EquipmentType.Weapon:
                itemUid = slots.weaponUid;
                instanceId = slots.weaponInstanceId;
                break;

            case EquipmentType.SubWeapon:
                itemUid = slots.subWeaponUid;
                instanceId = slots.subWeaponInstanceId;
                break;
        }

        if (itemUid <= 0)
            return null;

        return new InventorySlotData
        {
            itemUid = itemUid,
            count = 1,
            equipmentInstanceId = instanceId
        };
    }

    private static void SetEquippedSlot(
        EquipmentSlotData slots,
        EquipmentType equipmentType,
        int slotIndex,
        int itemUid,
        string instanceId)
    {
        if (slots == null)
            return;

        switch (equipmentType)
        {
            case EquipmentType.Helmet:
                slots.helmetUid = itemUid;
                slots.helmetInstanceId = instanceId;
                break;

            case EquipmentType.Armor:
                slots.armorUid = itemUid;
                slots.armorInstanceId = instanceId;
                break;

            case EquipmentType.Gloves:
                slots.glovesUid = itemUid;
                slots.glovesInstanceId = instanceId;
                break;

            case EquipmentType.Shoes:
                slots.shoesUid = itemUid;
                slots.shoesInstanceId = instanceId;
                break;

            case EquipmentType.Ring:
                if (slotIndex == 2)
                {
                    slots.ring2Uid = itemUid;
                    slots.ring2InstanceId = instanceId;
                }
                else
                {
                    slots.ring1Uid = itemUid;
                    slots.ring1InstanceId = instanceId;
                }
                break;

            case EquipmentType.Necklace:
                slots.necklaceUid = itemUid;
                slots.necklaceInstanceId = instanceId;
                break;

            case EquipmentType.Weapon:
                slots.weaponUid = itemUid;
                slots.weaponInstanceId = instanceId;
                break;

            case EquipmentType.SubWeapon:
                slots.subWeaponUid = itemUid;
                slots.subWeaponInstanceId = instanceId;
                break;
        }
    }

    private static void RefreshEquipment(CharacterManager manager)
    {
        CharacterData character = manager.character;

        EquipmentManager.RebuildEquipmentStats(character);
        EquipmentManager.UpdateAvailableAttributes(character);
        EquipmentManager.UpdateSkillAvailability(character);

        character.RemoveAllTraits(manager);
        character.ApplyAllTraits(manager);
        character.UpdateFinalStats();

        CharacterCustomization customization = manager.GetComponent<CharacterCustomization>();

        if (customization != null)
            customization.UpdateEquipmentAppearance(character);

        CharacterPoolManager.Instance?.RefreshPortrait(manager, () =>
        {
            if (GameManager.Instance != null)
                foreach (var unit in GameManager.Instance.GetAllCharacters())
                    if (unit != null && unit.character?.ID == character.ID)
                    { unit.character.Portrait = character.Portrait; unit.UpdateCharacterUI(); }
            var pooledCharacter = CharacterPoolManager.Instance?.Get(character.ID);
            if (pooledCharacter != null) pooledCharacter.character.Portrait = character.Portrait;
            if (TurnManager.Instance?.IsBattleInProgress == true) TurnManager.Instance.RefreshTurnOrderUI();
            if (UIManager.Instance?.characterManagementPanel?.isActiveAndEnabled == true)
                UIManager.Instance.characterManagementPanel.RefreshAll();
        });

        if (QuestManager.Instance?.active == null) return;
        var mirrors = new HashSet<CharacterManager>();
        if (GameManager.Instance != null)
            foreach (var unit in GameManager.Instance.GetAllCharacters())
                if (unit != null && unit.character?.ID == character.ID) mirrors.Add(unit);
        var pooled = CharacterPoolManager.Instance?.Get(character.ID);
        if (pooled != null) mirrors.Add(pooled);
        mirrors.Remove(manager);
        foreach (var mirror in mirrors)
        {
            if (!ReferenceEquals(mirror.character, character))
            {
                mirror.character.EquipmentSlots = character.EquipmentSlots;
                EquipmentManager.RebuildEquipmentStats(mirror.character);
                EquipmentManager.UpdateAvailableAttributes(mirror.character);
                EquipmentManager.UpdateSkillAvailability(mirror.character);
                mirror.character.RemoveAllTraits(mirror);
                mirror.character.ApplyAllTraits(mirror);
                mirror.character.UpdateFinalStats();
            }
            mirror.GetComponent<CharacterCustomization>()?.UpdateEquipmentAppearance(mirror.character);
            EquipmentChanged?.Invoke(mirror);
        }
    }

    private static bool CanEquip(CharacterData character, EquipmentDefinitionSO equipment)
    {
        if (character == null || equipment == null)
            return false;

        if (equipment.equipType == EquipmentType.SubWeapon &&
            !character.CanEquipSubWeapon())
        {
            return false;
        }

        if (equipment is WeaponDefinitionSO weapon)
        {
            if (character.HasTraitFlag(TraitSpecialFlag.FearOfBlades) &&
                weapon.weaponType != WeaponType.Mace && weapon.weaponType != WeaponType.Hammer &&
                weapon.weaponType != WeaponType.Shield && weapon.weaponType != WeaponType.Staff &&
                weapon.weaponType != WeaponType.Bow && weapon.weaponType != WeaponType.Book &&
                weapon.weaponType != WeaponType.Orb) return false;
            if (equipment.equipType == EquipmentType.Weapon &&
                !character.CanEquipMainWeapon(weapon, replacingSubWeapon: true))
            {
                return false;
            }

        }

        return true;
    }

    private static int GetTraitPoint(CharacterData character, int traitId)
    {
        if (character == null || character.Traits == null)
            return 0;

        TraitRuntimeData runtime = character.Traits.Find(t => t != null && t.traitId == traitId);
        return runtime != null ? runtime.point : 0;
    }

    private static List<InventorySlotData> GetAllEquippedSlots(EquipmentSlotData slots)
    {
        List<InventorySlotData> result = new List<InventorySlotData>();

        AddEquippedSlot(result, GetEquippedSlot(slots, EquipmentType.Helmet));
        AddEquippedSlot(result, GetEquippedSlot(slots, EquipmentType.Armor));
        AddEquippedSlot(result, GetEquippedSlot(slots, EquipmentType.Gloves));
        AddEquippedSlot(result, GetEquippedSlot(slots, EquipmentType.Shoes));
        AddEquippedSlot(result, GetEquippedSlot(slots, EquipmentType.Ring, 1));
        AddEquippedSlot(result, GetEquippedSlot(slots, EquipmentType.Ring, 2));
        AddEquippedSlot(result, GetEquippedSlot(slots, EquipmentType.Necklace));
        AddEquippedSlot(result, GetEquippedSlot(slots, EquipmentType.Weapon));
        AddEquippedSlot(result, GetEquippedSlot(slots, EquipmentType.SubWeapon));

        return result;
    }

    private static void AddEquippedSlot(
        List<InventorySlotData> result,
        InventorySlotData slot)
    {
        if (slot != null)
            result.Add(slot);
    }

    private static void ReturnRemovedEquipments(
        List<InventorySlotData> storage,
        List<InventorySlotData> before,
        List<InventorySlotData> after)
    {
        if (storage == null || before == null)
            return;

        List<InventorySlotData> remaining = after != null
            ? new List<InventorySlotData>(after)
            : new List<InventorySlotData>();

        foreach (InventorySlotData previous in before)
        {
            int index = remaining.FindIndex(current =>
                current != null &&
                current.itemUid == previous.itemUid &&
                current.equipmentInstanceId == previous.equipmentInstanceId);

            if (index >= 0)
            {
                remaining.RemoveAt(index);
                continue;
            }

            AddItemInternal(
                storage,
                previous.itemUid,
                1,
                previous.equipmentInstanceId);
        }
    }

    private static bool SameCraftedStack(InventorySlotData a, InventorySlotData b)
    {
        return a.itemUid == b.itemUid && a.ownerId == b.ownerId && a.craftingLocked == b.craftingLocked &&
            a.material?.StackKey() == b.material?.StackKey() && a.potion?.StackKey() == b.potion?.StackKey();
    }

    internal static bool AddCraftedSlot(List<InventorySlotData> storage, InventorySlotData source)
    {
        source = CloneInventorySlot(source);
        var item = GameDataRegistry.Instance?.GetItem(source.itemUid);
        if (item == null || source.count <= 0 || source.IsGeneratedEquipment() || source.IsMonsterEssence() || source.IsSkillBook() ||
            (source.material != null && (item is not MaterialDefinitionSO || source.potion != null)) ||
            (source.potion != null && (item is not ConsumableDefinitionSO consumable || consumable.consumableType != ConsumableType.Potion)) ||
            !HasCapacityFor(storage, item, source.count, null, source)) return false;
        int remaining = source.count;
        int maximum = Mathf.Max(1, item.maxStack);
        foreach (var slot in storage)
        {
            if (slot == null || !SameCraftedStack(slot, source)) continue;
            int add = Mathf.Min(remaining, Mathf.Max(0, maximum - slot.count));
            slot.count += add;
            remaining -= add;
            if (remaining == 0) return true;
        }
        while (remaining > 0)
        {
            var added = CloneInventorySlot(source);
            added.count = Mathf.Min(remaining, maximum);
            storage.Add(added);
            remaining -= added.count;
        }
        return true;
    }

    private static bool AddItemInternal(
        List<InventorySlotData> storage,
        int itemUid,
        int count,
        string equipmentInstanceId,
        int skillBookSkillUid = 0)
    {
        if (storage == null || count <= 0 || GameDataRegistry.Instance == null)
            return false;

        ItemDefinitionSO item = GameDataRegistry.Instance.GetItem(itemUid);

        if (item == null)
            return false;

        if (item is ConsumableDefinitionSO potionDefinition && potionDefinition.consumableType == ConsumableType.Potion)
            return false;

        if (item is MaterialDefinitionSO && string.IsNullOrEmpty(equipmentInstanceId))
            return AddCraftedSlot(storage, new InventorySlotData { itemUid = itemUid, count = count });

        if (!HasCapacityFor(storage, item, count, equipmentInstanceId))
            return false;

        if (skillBookSkillUid > 0)
        {
            if (itemUid != SkillBookItemUid || count != 1)
                return false;

            storage.Add(new InventorySlotData
            {
                itemUid = itemUid,
                count = 1,
                skillBookSkillUid = skillBookSkillUid
            });

            return true;
        }

        if (!string.IsNullOrEmpty(equipmentInstanceId))
        {
            if (count != 1)
                return false;

            if (storage.Exists(slot =>
                    slot != null &&
                    slot.equipmentInstanceId == equipmentInstanceId))
            {
                return false;
            }

            storage.Add(new InventorySlotData
            {
                itemUid = itemUid,
                count = 1,
                equipmentInstanceId = equipmentInstanceId,
                ownerId = MultiplayerSession.Instance?.InExpedition == true
                    ? MultiplayerSession.Instance.Expedition?.merchantEquipmentOwners.GetValueOrDefault(equipmentInstanceId) : null
            });

            return true;
        }

        int remaining = count;
        int maxStack = Mathf.Max(1, item.maxStack);

        if (maxStack > 1)
        {
            foreach (InventorySlotData slot in storage)
            {
                if (slot == null || slot.itemUid != itemUid || !string.IsNullOrEmpty(slot.ownerId) || slot.IsGeneratedEquipment() || slot.material != null || slot.potion != null)
                    continue;

                int add = Mathf.Min(Mathf.Max(0, maxStack - slot.count), remaining);
                slot.count += add;
                remaining -= add;

                if (remaining <= 0)
                    break;
            }
        }

        while (remaining > 0)
        {
            int add = Mathf.Min(maxStack, remaining);

            storage.Add(new InventorySlotData
            {
                itemUid = itemUid,
                count = add,
                equipmentInstanceId = null
            });

            remaining -= add;
        }

        return true;
    }

    private static bool HasCapacityFor(
        List<InventorySlotData> storage,
        ItemDefinitionSO item,
        int count,
        string equipmentInstanceId, InventorySlotData source = null)
    {
        PlayerData playerData = PlayerManager.Instance != null
            ? PlayerManager.Instance.GetCurrentPlayerData()
            : null;

        if (playerData == null)
            return true;

        int capacity;

        if (ReferenceEquals(storage, playerData.accountStorage))
            capacity = GetStorageCapacity(playerData, SharedInventoryType.CompanyStorage);
        else if (ReferenceEquals(storage, playerData.expeditionStorage))
            capacity = GetStorageCapacity(playerData, SharedInventoryType.ExpeditionStorage) - 1;
        else
            return true;

        int occupiedSlots = 0;
        var multiplayer = MultiplayerSession.Instance;
        string owner = ReferenceEquals(storage, playerData.expeditionStorage) && multiplayer?.InExpedition == true
            ? multiplayer.ApplyingInventoryOwner ?? multiplayer.LocalProfileId : null;

        foreach (InventorySlotData slot in storage)
        {
            if (slot != null && slot.itemUid > 0 && slot.count > 0 &&
                (owner == null || string.IsNullOrEmpty(slot.ownerId) || slot.ownerId == owner))
                occupiedSlots++;
        }

        int requiredSlots;

        if (!string.IsNullOrEmpty(equipmentInstanceId))
        {
            requiredSlots = 1;
        }
        else
        {
            int remaining = count;
            int maxStack = Mathf.Max(1, item.maxStack);

            if (maxStack > 1)
            {
                foreach (InventorySlotData slot in storage)
                {
                    if (slot == null ||
                        slot.itemUid != item.uid ||
                        slot.IsGeneratedEquipment() ||
                        (source != null ? !SameCraftedStack(slot, source) : !string.IsNullOrEmpty(slot.ownerId) || slot.material != null || slot.potion != null))
                    {
                        continue;
                    }

                    remaining -= Mathf.Max(0, maxStack - slot.count);

                    if (remaining <= 0)
                        return true;
                }
            }

            requiredSlots = Mathf.CeilToInt(Mathf.Max(0, remaining) / (float)maxStack);
        }

        return occupiedSlots + requiredSlots <= capacity;
    }

    private static bool RemoveItemInternal(
        List<InventorySlotData> storage,
        InventorySlotData slot,
        int count)
    {
        if (storage == null || slot == null || count <= 0 || !storage.Contains(slot))
            return false;

        int removeCount = slot.IsGeneratedEquipment()
            ? 1
            : Mathf.Clamp(count, 1, slot.count);

        slot.count -= removeCount;

        if (slot.count <= 0)
            storage.Remove(slot);

        return true;
    }

    private static void RemoveMatchingItemInternal(
        List<InventorySlotData> storage,
        int itemUid,
        int count,
        string equipmentInstanceId,
        int skillBookSkillUid = 0)
    {
        if (storage == null || count <= 0)
            return;

        for (int i = storage.Count - 1; i >= 0 && count > 0; i--)
        {
            InventorySlotData slot = storage[i];

            if (slot == null ||
                slot.itemUid != itemUid ||
                slot.equipmentInstanceId != equipmentInstanceId ||
                slot.skillBookSkillUid != skillBookSkillUid)
            {
                continue;
            }

            int remove = Mathf.Min(count, slot.count);
            slot.count -= remove;
            count -= remove;

            if (slot.count <= 0)
                storage.RemoveAt(i);
        }
    }
}
