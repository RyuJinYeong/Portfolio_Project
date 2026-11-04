using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public partial class MultiplayerSession
{
    public bool ApplyingSharedPotion { get; private set; }

    public void RequestPotionUse(CharacterManager target, List<InventorySlotData> storage, InventorySlotData slot)
    {
        if (!Connected || !InExpedition || Expedition?.phase != ExpeditionPhase.Map || Expedition.friendly != null ||
            target?.character == null || !ReferenceEquals(storage, PlayerManager.Instance.GetCurrentPlayerData().expeditionStorage) ||
            !Expedition.party.Any(member => member.ownerId == LocalProfileId && member.character.id == target.character.ID)) return;
        int index = storage.IndexOf(slot);
        if (index < 0) return;
        networkManager.ClientManager.Broadcast(new ExpeditionCommand
        {
            expeditionId = Expedition.id, revision = Expedition.revision, action = "potion",
            nodeId = Expedition.runtime?.currentRouteNodeId ?? -1,
            value = index.ToString(), characterId = target.character.ID
        });
    }

    private void HandlePotionCommand(string profileId, ExpeditionCommand command)
    {
        if (serverExpedition.phase != ExpeditionPhase.Map || serverExpedition.friendly != null ||
            serverExpedition.revision != command.revision ||
            (serverExpedition.runtime?.currentRouteNodeId ?? -1) != command.nodeId ||
            !int.TryParse(command.value, out int index) || index < 0 || index >= serverExpedition.inventory.Count) return;
        var member = serverExpedition.party.Find(entry => entry.ownerId == profileId && entry.character.id == command.characterId);
        if (member == null) return;
        var manager = GameManager.Instance.GetAllCharacters().Find(entry => entry != null && entry.character.ID == command.characterId)
            ?? CharacterPoolManager.Instance.Get(command.characterId);
        var slot = serverExpedition.inventory[index];
        if (!string.IsNullOrEmpty(slot.ownerId) && slot.ownerId != profileId) return;
        var definition = GameDataRegistry.Instance.GetItem(slot.itemUid) as ConsumableDefinitionSO;
        if (manager == null || PotionEffects.Resolve(slot, definition) == null) return;
        PlayerManager.Instance.GetCurrentPlayerData().expeditionStorage = serverExpedition.inventory;
        bool changed;
        ApplyingSharedPotion = true;
        try { changed = SharedInventoryUtility.UseItem(manager, serverExpedition.inventory, slot); }
        finally { ApplyingSharedPotion = false; }
        if (!changed) return;
        member.character = SaveMapper.ToDto(manager.character);
        CaptureExpeditionCharacters();
        serverExpedition.text = $"{manager.character.Name}이(가) 포션을 복용했습니다.";
        PublishExpedition();
    }
}
