using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

public partial class MultiplayerSession
{
    private void BeginSharedNodeRewards()
    {
        serverExpedition.phase = ExpeditionPhase.Result;
        var pending = serverExpedition.friendly == null ? serverExpedition.party.FirstOrDefault(slot => slot.character.pendingLevelUps > 0) : null;
        if (pending != null)
        {
            var manager = FindBattleCharacter(pending.character.id);
            LevelGrowthUtility.GetGrowthRange(manager.character, out int minimum, out int maximum);
            var choices = LevelGrowthUtility.CreateChoices(minimum, maximum, new System.Random());
            string[] names = choices.Select(choice => choice.stat switch
            {
                StatRequirementType.Strength => "근력", StatRequirementType.Dexterity => "기량",
                StatRequirementType.Speed => "속도", StatRequirementType.Health => "건강",
                StatRequirementType.Vitality => "활력", StatRequirementType.Intelligence => "지능",
                StatRequirementType.Wisdom => "지혜", StatRequirementType.Endurance => "인내",
                StatRequirementType.Detection => "눈썰미", StatRequirementType.Insight => "통찰력", _ => choice.stat.ToString()
            }).ToArray();
            serverExpedition.decision = new SharedDecision
            {
                id = ++sharedDecisionId, kind = "growth", title = $"{pending.character.name} 레벨업 · 남은 성장 {pending.character.pendingLevelUps}회",
                ownerId = pending.ownerId, characterId = pending.character.id, growthChoices = choices,
                options = choices.Select((choice, i) => new SharedOption { id = i.ToString(), label = $"{names[i]} +{choice.amount}" }).ToList()
            };
            serverExpedition.text = "해당 용병의 소유자가 성장 보상을 선택합니다.";
            PublishExpedition();
            return;
        }
        if (serverExpedition.pendingLoot.Count > 0)
        {
            var item = serverExpedition.pendingLoot[0];
            var generated = EquipmentInstanceRepository.Get(item.equipmentInstanceId);
            var definition = GameDataRegistry.Instance.GetItem(item.itemUid);
            string name = generated?.generatedName ?? (definition is MaterialDefinitionSO material
                ? material.GetDisplayName(item) : definition.itemName);
            CreateSharedDecision("loot", $"전리품 분배 · {name} ×{item.count}\n입찰하면 투입한 용병마다 한 번씩 굴립니다. 동점이면 최고값끼리 재굴림합니다.",
                new List<SharedOption> { new() { id = "need", label = "입찰" }, new() { id = "pass", label = "양보" } });
            return;
        }
        if (serverExpedition.friendly != null)
        {
            CompleteSharedExpedition();
            return;
        }
        CreateSharedDecision(serverExpedition.afterRewards, serverExpedition.rewardSummary,
            new List<SharedOption> { new() { id = "continue", label = "계속" } });
    }

    private void CompleteSharedExpedition()
    {
        serverExpedition.phase = ExpeditionPhase.Result;
        serverExpedition.settlementPrepared = true;
        serverExpedition.decision = null;
        serverExpedition.text = serverExpedition.friendly == null ? "원정 완료 · 각 참가자의 보상을 저장하고 있습니다." :
            serverExpedition.rewardSummary + "\n내기 아이템을 정산하고 있습니다.";
        expeditionAcks.Clear();
        expeditionDeadline = Time.realtimeSinceStartup + 90f;
        PublishExpedition();
    }

    private bool CommitSharedRewards(ExpeditionState state)
    {
        var playerManager = PlayerManager.Instance;
        if (playerManager.HasSharedReceipt(state.id)) return true;
        if (state.friendly != null) return CommitFriendlyRewards(state);
        var originalQuest = JsonConvert.DeserializeObject<QuestStateDTO>(JsonConvert.SerializeObject(SaveMapper.ToDto(QuestManager.Instance)));
        var originalPlayer = playerManager.GetCurrentPlayerData();
        try
        {
            var player = SaveMapper.FromDto(JsonConvert.DeserializeObject<PlayerSaveDTO>(JsonConvert.SerializeObject(beforeExpedition)));
            player.inventoryFavorites = new List<string>(originalPlayer.inventoryFavorites ?? new List<string>());
            player.companyInventorySort = originalPlayer.companyInventorySort;
            player.expeditionInventorySort = originalPlayer.expeditionInventorySort;
            if (player.acceptedQuest?.id == state.runtime.def.id) player.acceptedQuest = null;
            playerManager.SetCurrentPlayerData(player);
            state.battleGold.TryGetValue(LocalProfileId, out int earned);
            int merchantNet = state.merchantGold.GetValueOrDefault(LocalProfileId);
            state.sortiePay.TryGetValue(LocalProfileId, out int pay);
            state.travelGold.TryGetValue(LocalProfileId, out int travel);
            state.supplyCosts.TryGetValue(LocalProfileId, out int supplyCost);
            if (state.supplies.TryGetValue(LocalProfileId, out int supply)) player.supplies = supply;
            int reserved = player.reservedExpeditionId == state.id ? player.reservedTravelGold : 0;
            if ((long)player.gold + earned + merchantNet + reserved < pay) return false;
            var storageBefore = ExpeditionReportData.CountItems(player.accountStorage);
            player.expeditionReport = new ExpeditionReportData
            {
                questId = state.runtime.def.id, title = state.runtime.def.title,
                outcome = state.runtime.greed == null ? "공동 원정 완료 · 내 배분 결과" :
                    state.runtime.greed.failed ? "탐욕던전 실패 · 전원 생환 · 소실 후 내 배분 결과" : "탐욕던전 귀환 · 내 배분 결과", startGold = player.gold + reserved + player.reservedSupplyCost,
                sortiePay = pay, supplyCost = supplyCost, battleGold = earned, travelGold = travel, returnedGold = earned + travel + merchantNet
            };
            player.gold += earned + merchantNet + reserved - pay;
            player.expeditionGold = 0;
            player.reservedExpeditionId = null;
            player.reservedTravelGold = 0;
            player.reservedSupplyCost = 0;
            var ownSlots = state.party.Where(slot => slot.ownerId == LocalProfileId).ToList();
            if (state.runtime.greed != null)
            {
                var lost = state.runtime.greed.lostEquipment;
                player.accountStorage.RemoveAll(s => lost.Contains(s.equipmentInstanceId));
                player.expeditionStorage.RemoveAll(s => lost.Contains(s.equipmentInstanceId));
                player.generatedEquipments.RemoveAll(e => lost.Contains(e.instanceId));
            }
            foreach (var equipment in state.equipment) EquipmentInstanceRepository.AddRuntime(equipment);
            foreach (var reward in state.claimedLoot.Where(loot => loot.ownerId == LocalProfileId).Concat(state.inventory.Where(i => i.ownerId == LocalProfileId && i.count > 0)
                .Select(i => new SharedLoot { ownerId = LocalProfileId, item = i })))
            {
                var item = JsonConvert.DeserializeObject<InventorySlotData>(JsonConvert.SerializeObject(reward.item));
                item.ownerId = null;
                if (item.IsMonsterEssence()) SharedInventoryUtility.ExpireMonsterEssences(new List<InventorySlotData> { item }, item.essenceQuestId);
                bool potion = item.potion != null || GameDataRegistry.Instance.GetItem(item.itemUid) is ConsumableDefinitionSO { consumableType: ConsumableType.Potion };
                if ((!potion || !SharedInventoryUtility.AddInventorySlot(player.expeditionStorage, item)) &&
                    !SharedInventoryUtility.AddInventorySlot(player.accountStorage, item)) return false;
                if (!string.IsNullOrEmpty(item.equipmentInstanceId))
                    EquipmentInstanceRepository.PromoteRuntimeToPlayer(item.equipmentInstanceId);
            }
            foreach (var slot in ownSlots)
                foreach (var equipment in slot.equipment)
                    if (state.merchantEquipmentOwners.GetValueOrDefault(equipment.instanceId) == LocalProfileId)
                        EquipmentInstanceRepository.PromoteRuntimeToPlayer(equipment.instanceId);
            var quest = JsonConvert.DeserializeObject<QuestDef>(JsonConvert.SerializeObject(state.runtime.def));
            var rewardDef = QuestManager.Instance.ResolveReward(quest);
            int index = 0;
            int questGold = 0;
            foreach (var slot in state.party)
            {
                if (slot.ownerId == LocalProfileId)
                    questGold += rewardDef.goldAmount / state.party.Count + (index < rewardDef.goldAmount % state.party.Count ? 1 : 0);
                index++;
            }
            rewardDef.goldAmount = ProgressionRules.ApplyWealthGoldBonus(questGold,
                ownSlots.Select(slot => SaveMapper.FromDto(slot.character)));
            rewardDef.goldClaimed = rewardDef.itemsClaimed = false;
            QuestManager.Instance.board.RemoveAll(entry => entry.def?.id == quest.id);
            QuestManager.Instance.completed.Add(new CompletedQuestEntry { def = quest, status = QuestStatus.CompletedPendingReward });
            QuestManager.Instance.ClaimCompletedRewards(player);
            player.recruitmentCandidatesInitialized = false;
            player.recruitmentRefreshCount = 0;
            player.townShopStock = null;
            player.townShopBuyback?.Clear();
            player.expeditionReport.Finish(player, storageBefore);
            var characters = ownSlots.Select(slot => JsonConvert.DeserializeObject<CharacterSaveDTO>(JsonConvert.SerializeObject(slot.character))).ToList();
            foreach (var dto in characters)
            {
                var character = SaveMapper.FromDto(dto);
                if (state.runtime.greed == null)
                {
                    ProgressionRules.GrantMissionBelonging(character, true, false, missionId: state.runtime.def.id);
                    dto.belonging = character.Belonging;
                    dto.belongingRemainder = character.BelongingRemainder;
                    dto.lastBelongingMissionId = character.LastBelongingMissionId;
                }
                character.IsAlive = true;
                character.CurrentHp = character.FinalStats.MaxHp;
                dto.potionTolerance = 0;
                dto.potionPoisons?.Clear();
                dto.currentHp = character.CurrentHp;
                dto.isAlive = true;
            }
            playerManager.RestoreDispatchProgress(player);
            bool committed = playerManager.CommitSharedResult(state.id, SaveMapper.ToDto(player), characters);
            if (committed && state.runtime.greed != null)
                foreach (var id in state.runtime.greed.lostEquipment) EquipmentInstanceRepository.RemoveRuntime(id);
            return committed;
        }
        finally
        {
            playerManager.SetCurrentPlayerData(originalPlayer);
            SaveMapper.FromDto(originalQuest);
        }
    }
}
