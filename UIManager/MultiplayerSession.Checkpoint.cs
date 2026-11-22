using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

public partial class MultiplayerSession
{
    private ExpeditionState resumeCheckpoint;
    public bool HasSavedExpedition => PlayerManager.Instance.SharedCheckpoint != null;
    public bool IsExpeditionCharacterLocked(string id) => !InExpedition && PlayerManager.Instance.SharedCheckpoint?.party
        .Any(slot => slot.ownerId == LocalProfileId && slot.character.id == id) == true;

    public void ResumeSavedExpedition()
    {
        var saved = PlayerManager.Instance.SharedCheckpoint;
        if (saved == null || !Editable || InExpedition) return;
        if (saved.friendly != null && !saved.finished && !saved.settlementPrepared)
        {
            Status = "친선전 초대 코드로 다시 참가하세요. 보관된 친선전을 포기하면 내기 아이템을 잃고 몰수패합니다.";
            RefreshControls();
            return;
        }
        if (saved.finished || saved.settlementPrepared)
        {
            beforeExpedition = SaveMapper.ToDto(PlayerManager.Instance.GetCurrentPlayerData());
            beforeCharacters.Clear();
            foreach (var manager in CharacterPoolManager.Instance.All())
                beforeCharacters[manager.character.ID] = SaveMapper.ToDto(manager.character);
            Expedition = saved;
            previousSaveSuppression = PlayerManager.Instance.suppressRemotePersistence;
            if (CommitSharedRewards(saved))
            {
                RestoreBeforeExpedition();
                Status = "미수령 원정 보상을 저장했습니다.";
            }
            else { beforeExpedition = null; Expedition = null; Status = "보상 저장에 실패했습니다. 다시 시도해 주세요."; }
            RefreshControls();
            return;
        }
        if (saved.players.First(player => player.host).ownerId != LocalProfileId)
        {
            Status = "기존 호스트가 보관된 원정을 연 뒤 새 초대 코드로 참가하세요.";
            RefreshControls();
            return;
        }
        resumeCheckpoint = JsonConvert.DeserializeObject<ExpeditionState>(JsonConvert.SerializeObject(saved));
        var formation = new PlayerData();
        foreach (var slot in resumeCheckpoint.party)
            formation.SetPosition(slot.character.id, slot.isFront, slot.formationLane);
        formation.NormalizeFormation(resumeCheckpoint.party.Select(slot => slot.character.id).ToList());
        foreach (var slot in resumeCheckpoint.party)
        {
            var position = formation.positions.Find(p => p.characterId == slot.character.id);
            slot.isFront = position.isFront;
            slot.formationLane = position.formationLane;
        }
        pendingQuest = resumeCheckpoint.runtime.def;
        serverFormation.quest = resumeCheckpoint.runtime.def;
        serverFormation.slots = resumeCheckpoint.party;
        serverFormation.savedExpeditionId = resumeCheckpoint.id;
        transportIndex = 1;
        HostRoom();
    }

    public void AbandonSavedExpedition()
    {
        if (!Editable || InExpedition || PlayerManager.Instance.SharedCheckpoint?.settlementPrepared == true) return;
        var saved = PlayerManager.Instance.SharedCheckpoint;
        if (saved?.runtime?.greed != null) { AbandonSavedGreed(saved); return; }
        if (saved?.friendly != null)
        {
            beforeExpedition = SaveMapper.ToDto(PlayerManager.Instance.GetCurrentPlayerData());
            beforeCharacters.Clear();
            foreach (var manager in CharacterPoolManager.Instance.All())
                beforeCharacters[manager.character.ID] = SaveMapper.ToDto(manager.character);
            previousSaveSuppression = PlayerManager.Instance.suppressRemotePersistence;
            Expedition = saved;
            ResolveOfflineFriendlyForfeit(saved, FriendlyTeam(LocalProfileId));
            return;
        }
        if (PlayerManager.Instance.SaveSharedCheckpoint(null))
            Status = "보관된 원정을 포기하고 반입 여비를 금고로 돌려받았습니다. 용병을 다시 편성할 수 있습니다.";
        RefreshControls();
    }

    private void SaveExpeditionProgress(ExpeditionState state)
    {
        if (PlayerManager.Instance.HasSharedReceipt(state.id)) return;
        if (state.friendly == null && state.phase == ExpeditionPhase.Battle)
        {
            var saved = PlayerManager.Instance.SharedCheckpoint;
            if (saved?.id != state.id || saved.finished || saved.settlementPrepared) return;
            var checkpoint = GreedDungeon.Copy(saved);
            bool changed = false;
            foreach (var slot in checkpoint.party)
            {
                var current = state.party.Find(p => p.character.id == slot.character.id);
                if (current == null || current.formationLane < 0 || current.formationLane >= FormationUtility.LaneCount ||
                    (slot.isFront == current.isFront && slot.formationLane == current.formationLane)) continue;
                slot.isFront = current.isFront;
                slot.formationLane = current.formationLane;
                changed = true;
            }
            if (changed && !PlayerManager.Instance.SaveSharedCheckpoint(checkpoint))
                Status = "공동 원정 배치 정보를 저장하지 못했습니다.";
            return;
        }
        if (state.friendly == null && state.phase != ExpeditionPhase.Map && state.phase != ExpeditionPhase.Result &&
            !(state.phase == ExpeditionPhase.Encounter && state.decision?.kind == "merchant")) return;
        int repeatCost = 0;
        bool progressed = state.friendly != null || PlayerManager.Instance.AdvanceDispatches(state.runtime, out repeatCost, true);
        if (beforeExpedition != null) beforeExpedition.gold -= repeatCost;
        if (!progressed || !PlayerManager.Instance.SaveSharedCheckpoint(state))
        {
            Status = "공동 원정 진행 상태를 저장하지 못했습니다.";
            SendExpeditionCommand("reject");
        }
        else if (state.friendly == null && beforeExpedition != null)
        {
            if (beforeExpedition.reservedExpeditionId != state.id)
            {
                state.travelGold.TryGetValue(LocalProfileId, out int travel);
                state.supplyCosts.TryGetValue(LocalProfileId, out int supplyCost);
                beforeExpedition.gold -= travel + supplyCost;
                beforeExpedition.reservedTravelGold = travel;
                beforeExpedition.reservedSupplyCost = supplyCost;
                beforeExpedition.reservedExpeditionId = state.id;
            }
            if (state.supplies.TryGetValue(LocalProfileId, out int supply)) beforeExpedition.supplies = supply;
        }
    }

    private void ResumeLoadedNode()
    {
        var saved = resumeCheckpoint;
        int revision = serverExpedition.revision;
        serverExpedition = JsonConvert.DeserializeObject<ExpeditionState>(JsonConvert.SerializeObject(saved));
        serverExpedition.revision = revision;
        serverExpedition.resuming = false;
        sharedDecisionId = Mathf.Max(sharedDecisionId, serverExpedition.decision?.id ?? 0);
        sharedResolution = serverExpedition.resolution;
        QuestManager.Instance.active = serverExpedition.runtime;
        resumeCheckpoint = null;
        if (serverExpedition.questCompleted) QuestManager.Instance.active = null;
        if (serverExpedition.decision?.winner != null) decisionDeadline = Time.realtimeSinceStartup + 1f;
        PublishExpedition();
    }
}
