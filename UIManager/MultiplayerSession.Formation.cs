using System;
using System.Collections.Generic;
using System.Linq;
using FishNet.Broadcast;
using FishNet.Connection;
using FishNet.Transporting;
using Newtonsoft.Json;
using UnityEngine;

public partial class MultiplayerSession
{
    [Serializable]
    public class FormationMember
    {
        public string ownerId;
        public string name;
        public bool ready;
        public bool host;
    }

    [Serializable]
    public class FormationSlot
    {
        public string ownerId;
        public CharacterSaveDTO character;
        public bool isFront;
        public int formationLane = -1;
        public List<GeneratedEquipmentData> equipment = new();
    }

    [Serializable]
    public class FormationState
    {
        public int revision;
        public QuestDef quest;
        public List<FormationSlot> slots = new();
        public List<FormationMember> members = new();
        public string savedExpeditionId;
        public FriendlyMatchSettings friendly;
        public Dictionary<string, int> travelGold = new();
        public Dictionary<string, int> supplies = new();
        public Dictionary<string, int> supplyCapacities = new();
        public Dictionary<string, int> bagCapacities = new();
    }

    public struct FormationMessage : IBroadcast
    {
        public int revision;
        public string slots;
        public string removeCharacterId;
        public bool travelGoldOnly;
        public int travelGold;
        public int supplies;
        public int supplyCapacity;
        public int bagCapacity;
    }

    public FormationState Formation { get; private set; } = new();
    private FormationState serverFormation = new();
    private string openedQuestId;
    public string LocalProfileId => PlayerManager.Instance != null ? PlayerManager.Instance.GetCurrentPlayerData()?.profileId : null;
    public event Action FormationChanged;

    public int LocalTravelGold { get; private set; }

    public void SetTravelGold(int amount)
    {
        if (amount != LocalTravelGold && Connected && !InExpedition && !IsFriendlyRoom && IsReady)
            SetReady(false);
        LocalTravelGold = amount;
        if (!Connected || InExpedition || IsFriendlyRoom || Formation.savedExpeditionId != null || Formation.quest == null ||
            amount < 0 || amount > QuestManager.Instance.GetTravelGoldLimit(Formation.quest)) return;
        var player = PlayerManager.Instance.GetCurrentPlayerData();
        if (player == null) return;
        int remaining = Mathf.Clamp(player.supplies, 0, player.SupplyCapacity);
        if (Formation.travelGold.TryGetValue(LocalProfileId, out int current) && current == amount &&
            Formation.supplies.TryGetValue(LocalProfileId, out int supply) && supply == remaining &&
            Formation.supplyCapacities.TryGetValue(LocalProfileId, out int capacity) && capacity == player.SupplyCapacity &&
            Formation.bagCapacities.TryGetValue(LocalProfileId, out int bagCapacity) && bagCapacity == player.ExpeditionBagCapacity) return;
        networkManager.ClientManager.Broadcast(new FormationMessage
        { revision = Formation.revision, travelGoldOnly = true, travelGold = amount, supplies = remaining, supplyCapacity = player.SupplyCapacity, bagCapacity = player.ExpeditionBagCapacity });
    }

    public void SelectQuest(QuestDef quest)
    {
        if (!IsHost || quest == null || serverFormation.quest?.id == quest.id || resumeCheckpoint != null) return;
        serverFormation.quest = JsonConvert.DeserializeObject<QuestDef>(JsonConvert.SerializeObject(quest));
        if (quest.id != "friendly") serverFormation.friendly = null;
        serverFormation.slots.Clear();
        serverFormation.travelGold.Clear();
        serverFormation.supplies.Clear();
        serverFormation.supplyCapacities.Clear();
        serverFormation.bagCapacities.Clear();
        InvalidateReady();
        if (members.Count > 0) PublishMembers();
    }

    public void SubmitFormation(List<CharacterData> characters, List<bool> rows, List<int> lanes = null)
    {
        if (!Connected || characters.Count != rows.Count || characters.Count > (IsFriendlyRoom ? Formation.friendly.teamSize : 4)) return;
        if (Formation.savedExpeditionId != null) return;
        if (lanes != null && lanes.Count != characters.Count) return;
        var player = PlayerManager.Instance.GetCurrentPlayerData();
        var slots = new List<FormationSlot>();
        for (int i = 0; i < characters.Count; i++)
        {
            if (!player.characterIds.Contains(characters[i].ID) || !characters[i].IsAlive || DispatchSettings.IsDispatched(characters[i].ID) || IsExpeditionCharacterLocked(characters[i].ID)) return;
            slots.Add(new FormationSlot
            {
                character = SaveMapper.ToDto(characters[i]), isFront = rows[i], ownerId = LocalProfileId,
                formationLane = lanes != null ? lanes[i] : -1,
                equipment = GetFormationEquipment(characters[i])
            });
        }
        networkManager.ClientManager.Broadcast(new FormationMessage
        {
            revision = Formation.revision, slots = JsonConvert.SerializeObject(slots), bagCapacity = player.ExpeditionBagCapacity
        });
    }

    public void RemoveFormationSlot(string characterId)
    {
        if (!Connected) return;
        networkManager.ClientManager.Broadcast(new FormationMessage
        {
            revision = Formation.revision, removeCharacterId = characterId
        });
    }

    private void OnFormationMessage(NetworkConnection connection, FormationMessage message, Channel channel)
    {
        if (serverExpedition != null || resumeCheckpoint != null) return;
        if (!members.TryGetValue(connection.ClientId, out var member) || serverFormation.quest == null) return;
        if (string.IsNullOrEmpty(message.removeCharacterId) &&
            !CompanyFacilitySettings.Current.facilities[(int)CompanyFacilityType.ExpeditionBag].levels.Any(l => l.capacity == message.bagCapacity)) return;
        if (message.travelGoldOnly)
        {
            if (serverFormation.friendly != null || message.travelGold < 0 ||
                message.travelGold > QuestManager.Instance.GetTravelGoldLimit(serverFormation.quest) ||
                message.supplies < 0 || message.supplies > message.supplyCapacity ||
                !CompanyFacilitySettings.Current.facilities[(int)CompanyFacilityType.SupplyPouch].levels.Any(l => l.capacity == message.supplyCapacity)) return;
            if (serverFormation.travelGold.TryGetValue(member.profileId, out int current) && current == message.travelGold &&
                serverFormation.supplies.TryGetValue(member.profileId, out int supply) && supply == message.supplies &&
                serverFormation.supplyCapacities.TryGetValue(member.profileId, out int capacity) && capacity == message.supplyCapacity &&
                serverFormation.bagCapacities.TryGetValue(member.profileId, out int bagCapacity) && bagCapacity == message.bagCapacity) return;
            serverFormation.travelGold[member.profileId] = message.travelGold;
            serverFormation.supplies[member.profileId] = message.supplies;
            serverFormation.supplyCapacities[member.profileId] = message.supplyCapacity;
        }
        else if (!string.IsNullOrEmpty(message.removeCharacterId))
        {
            int removed = serverFormation.slots.RemoveAll(slot => slot.character.id == message.removeCharacterId &&
                (slot.ownerId == member.profileId || member.profileId == LocalProfileId));
            if (removed == 0) return;
        }
        else
        {
            if (string.IsNullOrEmpty(message.slots) || message.slots.Length > 131072)
            {
                PublishMembers();
                return;
            }
            List<FormationSlot> submitted;
            try { submitted = JsonConvert.DeserializeObject<List<FormationSlot>>(message.slots); }
            catch (JsonException)
            {
                PublishMembers();
                return;
            }
            if (submitted == null || submitted.Count > (serverFormation.friendly?.teamSize ?? 4) ||
                submitted.Any(slot => slot?.character == null || string.IsNullOrEmpty(slot.character.id) ||
                    slot.formationLane < -1 || slot.formationLane >= FormationUtility.LaneCount ||
                    slot.character.id.Length > 64 || !slot.character.isAlive || slot.equipment == null ||
                    (serverFormation.quest.isGreedDungeon && (slot.character.level < 1 ||
                        slot.character.level > ProgressionRules.GetQuestTierMaximumLevel(serverFormation.quest.tier))) ||
                    slot.equipment.Count > 9 || slot.equipment.Any(item => item == null || string.IsNullOrEmpty(item.instanceId))) ||
                submitted.Select(slot => slot.character.id).Distinct().Count() != submitted.Count)
            {
                PublishMembers();
                return;
            }

            var others = serverFormation.slots.Where(slot => slot.ownerId != member.profileId).ToList();
            var friendly = serverFormation.friendly;
            int team = friendly?.participants.Find(p => p.ownerId == member.profileId)?.team ?? -1;
            int existingCount = friendly == null ? others.Count : others.Count(slot =>
                friendly.participants.Any(p => p.ownerId == slot.ownerId && p.team == team));
            if (existingCount + submitted.Count > (friendly?.teamSize ?? 4) || submitted.Any(slot =>
                others.Exists(other => other.character.id == slot.character.id)))
            {
                PublishMembers();
                return;
            }
            var occupied = new HashSet<int>(others.Where(slot => friendly == null ||
                friendly.participants.Any(p => p.ownerId == slot.ownerId && p.team == team))
                .Where(slot => slot.formationLane >= 0)
                .Select(slot => (slot.isFront ? 0 : FormationUtility.LaneCount) + slot.formationLane));
            foreach (var slot in submitted.Where(slot => slot.formationLane >= 0))
                if (!occupied.Add((slot.isFront ? 0 : FormationUtility.LaneCount) + slot.formationLane))
                { PublishMembers(); return; }
            foreach (var slot in submitted.Where(slot => slot.formationLane < 0))
            {
                foreach (int lane in FormationUtility.DefaultLaneOrder)
                    if (occupied.Add((slot.isFront ? 0 : FormationUtility.LaneCount) + lane))
                    { slot.formationLane = lane; break; }
                if (slot.formationLane < 0) { PublishMembers(); return; }
            }
            foreach (var slot in submitted) slot.ownerId = member.profileId;
            int insertIndex = serverFormation.slots.FindIndex(slot => slot.ownerId == member.profileId);
            serverFormation.slots.RemoveAll(slot => slot.ownerId == member.profileId);
            serverFormation.slots.InsertRange(insertIndex < 0 ? serverFormation.slots.Count : insertIndex, submitted);
        }
        if (string.IsNullOrEmpty(message.removeCharacterId)) serverFormation.bagCapacities[member.profileId] = message.bagCapacity;
        InvalidateReady();
        PublishMembers();
    }

    private void InvalidateReady()
    {
        serverFormation.revision++;
        if (serverFormation.friendly != null)
            foreach (var participant in serverFormation.friendly.participants)
                participant.locked = participant.accepted = false;
        foreach (int id in members.Keys.ToArray())
        {
            var member = members[id];
            member.ready = false;
            members[id] = member;
        }
    }

    private void ApplyFormation(string json)
    {
        if (string.IsNullOrEmpty(json)) return;
        Formation = JsonConvert.DeserializeObject<FormationState>(json);
        ready = Formation.members.Find(member => member.ownerId == LocalProfileId)?.ready ?? false;
        FormationChanged?.Invoke();
    }

    private void OpenFormationWhenAvailable()
    {
        if (InExpedition || !Connected || Formation.quest == null || openedQuestId == Formation.quest.id ||
            UIManager.Instance == null || UIManager.Instance.partyFormationPanel == null ||
            CharacterPoolManager.Instance == null || !CharacterPoolManager.Instance.IsBuilt) return;
        openedQuestId = Formation.quest.id;
        if (IsHost && UIManager.Instance.partyFormationPanel.gameObject.activeInHierarchy) return;
        UIManager.Instance.CloseManagedWindows();
        UIManager.Instance.partyFormationPanel.Open(Formation.quest);
    }

    public void RefreshSavedCharacter(CharacterData character)
    {
        if (InExpedition) return;
        if (!Connected || character == null || !Formation.slots.Exists(slot =>
            slot.ownerId == LocalProfileId && slot.character.id == character.ID)) return;
        var slots = Formation.slots.Where(slot => slot.ownerId == LocalProfileId).Select(slot =>
            new FormationSlot
            {
                ownerId = slot.ownerId, isFront = slot.isFront, formationLane = slot.formationLane,
                character = slot.character.id == character.ID ? SaveMapper.ToDto(character) : slot.character,
                equipment = slot.character.id == character.ID ? GetFormationEquipment(character) : slot.equipment
            }).ToList();
        string json = JsonConvert.SerializeObject(slots);
        if (json == JsonConvert.SerializeObject(Formation.slots.Where(slot => slot.ownerId == LocalProfileId))) return;
        networkManager.ClientManager.Broadcast(new FormationMessage { revision = Formation.revision, slots = json,
            bagCapacity = PlayerManager.Instance.GetCurrentPlayerData().ExpeditionBagCapacity });
    }

    public bool CanReady(out string reason)
    {
        reason = "";
        if (Formation.slots.Any(slot => slot.ownerId == LocalProfileId && DispatchSettings.IsDispatched(slot.character?.id)))
        {
            reason = "파견 중인 단원은 귀환 전까지 출전할 수 없습니다.";
            return false;
        }
        if (IsFriendlyRoom)
        {
            if (HasSavedExpedition) { reason = "보관된 원정을 먼저 재개하거나 정리하세요."; return false; }
            if (!Formation.slots.Any(slot => slot.ownerId == LocalProfileId))
            { reason = "본인 용병을 한 명 이상 편성하세요."; return false; }
            return ValidateFriendlyStake(out reason);
        }
        if (Formation.savedExpeditionId != null)
        {
            var saved = PlayerManager.Instance.SharedCheckpoint;
            if (!Formation.slots.Exists(slot => slot.ownerId == LocalProfileId))
                reason = "보관된 원정의 참가자 정보가 없습니다.";
            else if (saved?.id == Formation.savedExpeditionId && saved.sortiePay.TryGetValue(LocalProfileId, out int pay) &&
                     PlayerManager.Instance.GetCurrentPlayerData().gold < pay)
                reason = "보관된 원정의 출전 수당이 부족합니다.";
            return reason.Length == 0;
        }
        if (HasSavedExpedition)
            reason = "보관된 공동 원정을 재개하거나 포기한 뒤 새 공동 원정을 시작하세요.";
        else if (Formation.quest == null)
            reason = "호스트가 의뢰를 선택해야 합니다.";
        else if (!Formation.slots.Exists(slot => slot.ownerId == LocalProfileId))
            reason = "본인 소유의 캐릭터를 한 명 이상 편성하세요.";
        else
        {
            int pay = 0;
            foreach (var slot in Formation.slots.Where(slot => slot.ownerId == LocalProfileId))
            {
                var character = CharacterPoolManager.Instance?.Get(slot.character.id)?.character;
                if (character == null || !character.IsAlive || DispatchSettings.IsDispatched(character.ID) || IsExpeditionCharacterLocked(slot.character.id))
                {
                    reason = "편성된 캐릭터 정보를 다시 확인하세요.";
                    break;
                }
                pay += MercenaryGenerator.CalculateSortiePay(character);
                if (Formation.quest.isGreedDungeon && character.Level > ProgressionRules.GetQuestTierMaximumLevel(Formation.quest.tier))
                {
                    reason = $"T{Formation.quest.tier} 이하 캐릭터만 탐욕던전에 입장할 수 있습니다.";
                    break;
                }
            }
            if (string.IsNullOrEmpty(reason))
            {
                if (LocalTravelGold < 0 || LocalTravelGold > QuestManager.Instance.GetTravelGoldLimit(Formation.quest))
                    reason = "반입 여비가 상한을 초과했습니다.";
                else if (!Formation.travelGold.TryGetValue(LocalProfileId, out int travel) || travel != LocalTravelGold)
                    reason = "여비 설정을 동기화하고 있습니다. 잠시 후 다시 시도하세요.";
                else
                {
                    var player = PlayerManager.Instance.GetCurrentPlayerData();
                    if (IsHost && (!Formation.supplies.TryGetValue(LocalProfileId, out int supply) || supply != Mathf.Clamp(player.supplies, 0, player.SupplyCapacity) ||
                        !Formation.supplyCapacities.TryGetValue(LocalProfileId, out int capacity) || capacity != player.SupplyCapacity))
                        reason = "보급품 정보를 동기화하고 있습니다. 잠시 후 다시 시도하세요.";
                    else if (player.expeditionStorage?.Count(s => s != null && s.itemUid > 0 && s.count > 0) >= player.ExpeditionBagCapacity)
                        reason = $"보급품 주머니 자리가 필요합니다. 원정 물품을 {player.ExpeditionBagCapacity - 1}칸 이하로 정리하세요.";
                    else if ((long)player.gold < (long)pay + travel + (IsHost ? player.SupplyRefillCost : 0))
                        reason = "출전 수당·보급 충전비·반입 여비를 지급할 금고 골드가 부족합니다.";
                }
            }
        }
        return string.IsNullOrEmpty(reason);
    }

    public bool CanDepart(out string reason)
    {
        if (!IsHost)
        {
            reason = "호스트만 출발할 수 있습니다.";
            return false;
        }
        if (!CanReady(out reason)) return false;
        if (IsFriendlyRoom)
        {
            if (!FriendlyFormationComplete(Formation, out reason)) return false;
            if (!Formation.friendly.participants.All(p => p.locked && p.accepted))
            { reason = "모든 참가자가 내기를 잠그고 최종 수락해야 합니다."; return false; }
            return true;
        }
        if (Formation.savedExpeditionId == null && Formation.quest != null &&
            Formation.slots.Count > Mathf.Clamp(Formation.quest.recommendedPartySize, 1, 4))
        {
            reason = $"이 의뢰는 최대 {Mathf.Clamp(Formation.quest.recommendedPartySize, 1, 4)}명까지 출발할 수 있습니다.";
            return false;
        }
        if (resumeCheckpoint != null && resumeCheckpoint.players.Any(player => !Formation.members.Exists(member => member.ownerId == player.ownerId)))
        {
            reason = "기존 원정 참가자가 모두 돌아와야 재개할 수 있습니다.";
            return false;
        }
        if (Formation.savedExpeditionId == null && Formation.quest?.isGreedDungeon == true &&
            Formation.slots.Any(slot => slot?.character == null || slot.character.level < 1 ||
                slot.character.level > ProgressionRules.GetQuestTierMaximumLevel(Formation.quest.tier)))
        {
            reason = $"모든 참가자의 캐릭터가 T{Formation.quest.tier} 이하여야 탐욕던전에 입장할 수 있습니다.";
            return false;
        }
        foreach (var member in Formation.members)
        {
            if (!Formation.slots.Exists(slot => slot.ownerId == member.ownerId))
                reason = $"{member.name}의 캐릭터 편성을 기다리고 있습니다.";
            else if (!member.host && !member.ready)
                reason = $"{member.name}의 준비를 기다리고 있습니다.";
            if (!string.IsNullOrEmpty(reason)) return false;
        }
        return true;
    }
}
