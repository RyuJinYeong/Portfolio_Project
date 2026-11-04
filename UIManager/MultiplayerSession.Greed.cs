using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public partial class MultiplayerSession
{
    private bool SaveGreedDeparture()
    {
        var snapshot = GreedDungeon.Copy(beforeExpedition);
        if (!GreedDungeon.ConsumeTicket(snapshot.accountStorage, serverExpedition.runtime.def.tier)) return false;
        snapshot.questState.board.RemoveAll(e => e.def?.isGreedDungeon == true);
        var checkpoint = GreedDungeon.Copy(serverExpedition);
        checkpoint.phase = ExpeditionPhase.Map;
        var node = checkpoint.runtime.routeNodes.Find(n => n.id == checkpoint.runtime.currentRouteNodeId);
        checkpoint.decision = new SharedDecision
        {
            id = ++sharedDecisionId, kind = "route", title = "다음 목적지 선택",
            options = checkpoint.runtime.routeNodes.Where(n => node.nextNodeIds.Contains(n.id))
                .Select(n => new SharedOption { id = n.id.ToString(), label = RouteNodeLabel(n.type) }).ToList(),
            ballots = checkpoint.party.Select(s => new SharedBallot { characterId = s.character.id, ownerId = s.ownerId }).ToList()
        };
        if (!PlayerManager.Instance.SaveGreedDeparture(snapshot, checkpoint)) return false;
        beforeExpedition = snapshot;
        GreedDungeon.ConsumeTicket(PlayerManager.Instance.GetCurrentPlayerData().accountStorage, serverExpedition.runtime.def.tier);
        return true;
    }

    private void BeginGreedNode()
    {
        var runtime = serverExpedition.runtime;
        var node = QuestManager.Instance.GetCurrentRouteNode();
        serverExpedition.phase = ExpeditionPhase.Result;
        if (node.type == QuestRouteNodeType.GreedChest)
        {
            GreedDungeon.PrepareChest(runtime);
            foreach (var item in runtime.greed.lootEquipment) EquipmentInstanceRepository.AddRuntime(item);
            foreach (var item in runtime.greed.pendingLoot) EquipmentInstanceRepository.PromoteRuntimeToPlayer(item.equipmentInstanceId);
            serverExpedition.pendingLoot.AddRange(runtime.greed.pendingLoot);
            runtime.greed.pendingLoot.Clear();
            QuestManager.Instance.CompleteCurrentRouteNode();
            CaptureExpeditionCharacters();
            serverExpedition.afterRewards = "battleContinue";
            serverExpedition.rewardSummary = $"탐욕의 보물상자 · 장비 {serverExpedition.pendingLoot.Count}개";
            BeginSharedNodeRewards();
            return;
        }
        GreedDungeon.EnsureChoices(runtime);
        var options = new List<SharedOption>();
        if (runtime.greed.floor < GreedDungeon.FloorCount)
            for (int i = 0; i < runtime.greed.choices.Count; i++)
                options.Add(new SharedOption { id = i.ToString(), label = GreedDungeon.ChoiceText(runtime, runtime.greed.choices[i]) });
        options.Add(new SharedOption { id = "return", label = "전리품을 가지고 귀환" });
        CreateSharedDecision("greedGate", GreedDungeon.Summary(runtime) + "\n한 명이라도 귀환을 선택하면 함께 귀환합니다.", options);
    }

    private void FinishGreedExpedition(bool failed)
    {
        if (serverExpedition?.runtime?.greed == null) return;
        CaptureExpeditionCharacters();
        PrepareGreedSettlement(serverExpedition, failed);
        serverExpedition.questCompleted = true;
        QuestManager.Instance.active = null;
        serverExpedition.rewardSummary = failed ? "탐욕던전 실패 · 전원 생환 · 일부 장비 소실" : "탐욕던전 귀환 · 전리품 보존";
        CompleteSharedExpedition();
    }

    private static void PrepareGreedSettlement(ExpeditionState state, bool failed)
    {
        GreedDungeon.ResolveLoss(state.runtime, failed);
        var lost = state.runtime.greed.lostEquipment;
        state.claimedLoot.RemoveAll(l => lost.Contains(l.item.equipmentInstanceId));
        state.pendingLoot.RemoveAll(l => lost.Contains(l.equipmentInstanceId));
        state.inventory.RemoveAll(l => lost.Contains(l.equipmentInstanceId));
        foreach (var slot in state.party)
        {
            var character = SaveMapper.FromDto(slot.character);
            GreedDungeon.RemoveLostEquipment(character.EquipmentSlots, lost);
            EquipmentManager.RebuildEquipmentStats(character);
            character.UpdateFinalStats();
            character.IsAlive = true;
            character.CurrentHp = Mathf.Max(1, character.FinalStats.MaxHp);
            slot.character = SaveMapper.ToDto(character);
            slot.equipment.RemoveAll(e => lost.Contains(e.instanceId));
        }
        state.equipment.RemoveAll(e => lost.Contains(e.instanceId));
    }

    private void AbandonSavedGreed(ExpeditionState saved)
    {
        var state = GreedDungeon.Copy(saved);
        PrepareGreedSettlement(state, true);
        state.questCompleted = true;
        state.settlementPrepared = true;
        state.phase = ExpeditionPhase.Result;
        state.decision = null;
        if (!PlayerManager.Instance.SaveSharedCheckpoint(state)) return;
        ResumeSavedExpedition();
    }
}
