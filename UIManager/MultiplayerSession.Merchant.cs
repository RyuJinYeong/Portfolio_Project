using System;
using System.Collections.Generic;
using System.Linq;
using FishNet.Transporting;
using UnityEngine;

public partial class MultiplayerSession
{
    internal bool ApplyingMerchantItem { get; private set; }
    internal string ApplyingInventoryOwner { get; private set; }

    internal int GetExpeditionBagCapacity(string owner)
    {
        var state = IsHost ? serverExpedition ?? Expedition : Expedition;
        if (owner != null && state?.bagCapacities?.TryGetValue(owner, out int capacity) == true)
            return Mathf.Max(1, capacity);
        return owner == LocalProfileId
            ? PlayerManager.Instance.GetCurrentPlayerData().ExpeditionBagCapacity
            : Mathf.Max(1, state?.bagCapacity ?? SharedInventoryUtility.ExpeditionStorageCapacity);
    }

    internal void RequestMerchantTrade(bool buying, int index, int quantity)
    {
        if (!Connected || !InExpedition || Expedition?.decision?.kind != "merchant") return;
        networkManager.ClientManager.Broadcast(new ExpeditionCommand
        {
            expeditionId = Expedition.id, revision = Expedition.revision, action = "merchant",
            nodeId = Expedition.runtime.currentRouteNodeId, value = $"{(buying ? 1 : 0)}:{index}:{quantity}"
        });
    }

    private void HandleMerchantCommand(string owner, ExpeditionCommand command)
    {
        var state = serverExpedition;
        if (state.friendly != null || state.phase != ExpeditionPhase.Encounter || state.decision?.kind != "merchant" ||
            state.decision.winner != null || state.revision != command.revision || state.runtime.currentRouteNodeId != command.nodeId ||
            !state.players.Any(p => p.ownerId == owner) || state.decision.ballots.Any(b => b.ownerId == owner && b.optionId == "leave")) return;
        var parts = command.value?.Split(':');
        if (parts?.Length != 3 || !int.TryParse(parts[0], out int buy) || (buy != 0 && buy != 1) ||
            !int.TryParse(parts[1], out int index) || !int.TryParse(parts[2], out int quantity)) return;
        var node = state.runtime.routeNodes.Find(n => n.id == command.nodeId);
        int previousNet = state.merchantGold.GetValueOrDefault(owner);
        long balance = (long)state.travelGold.GetValueOrDefault(owner) + state.battleGold.GetValueOrDefault(owner) + previousNet;
        if (balance < 0 || balance > int.MaxValue) return;
        int wallet = (int)balance;
        var inventoryBefore = GreedDungeon.Copy(state.inventory);
        var stockBefore = GreedDungeon.Copy(node?.merchantInventories?.GetValueOrDefault(owner));
        var equipmentBefore = state.equipment.ToList();
        var ownersBefore = new Dictionary<string, string>(state.merchantEquipmentOwners);
        if (!TownShopPanel.TradeMerchant(node, owner, state.inventory, ref wallet, buy == 1, index, quantity, false, out _, out string message))
        { state.text = message; PublishExpedition(); return; }
        state.merchantGold[owner] = previousNet + wallet - (int)balance;
        foreach (var slot in state.inventory.Where(s => s.IsGeneratedEquipment()))
        {
            var equipment = EquipmentInstanceRepository.Get(slot.equipmentInstanceId);
            if (equipment != null && !state.equipment.Any(e => e.instanceId == equipment.instanceId)) state.equipment.Add(equipment);
            if (!string.IsNullOrEmpty(slot.ownerId)) state.merchantEquipmentOwners[slot.equipmentInstanceId] = slot.ownerId;
        }
        if (!PlayerManager.Instance.SaveSharedCheckpoint(state))
        {
            state.inventory = inventoryBefore;
            node.merchantInventories[owner] = stockBefore;
            state.equipment = equipmentBefore;
            state.merchantEquipmentOwners = ownersBefore;
            state.merchantGold[owner] = previousNet;
            message = "거래 저장에 실패해 원정 자금과 재고를 복원했습니다.";
        }
        PlayerManager.Instance.GetCurrentPlayerData().expeditionStorage = state.inventory;
        state.text = message;
        PublishExpedition();
    }

    internal void RequestMerchantItem(string action, CharacterManager target, List<InventorySlotData> storage,
        InventorySlotData slot, int argument = 1)
    {
        if (slot == null || !Connected || !InExpedition || Expedition == null ||
            (Expedition.phase != ExpeditionPhase.Map && Expedition.phase != ExpeditionPhase.Encounter) || Expedition.friendly != null ||
            !ReferenceEquals(storage, PlayerManager.Instance.GetCurrentPlayerData().expeditionStorage) ||
            (!string.IsNullOrEmpty(slot?.ownerId) && slot.ownerId != LocalProfileId)) return;
        if (target != null && !Expedition.party.Any(p => p.ownerId == LocalProfileId && p.character.id == target.character.ID)) return;
        int index = action == "unequip" ? (int)(GameDataRegistry.Instance.GetEquipment(slot.itemUid)?.equipType ?? EquipmentType.Weapon) : storage.IndexOf(slot);
        if (index < 0) return;
        networkManager.ClientManager.Broadcast(new ExpeditionCommand
        {
            expeditionId = Expedition.id, revision = Expedition.revision, action = "merchantItem",
            nodeId = Expedition.runtime.currentRouteNodeId, value = $"{action}:{index}:{argument}:{slot.itemUid}:{slot.equipmentInstanceId}", characterId = target?.character?.ID
        });
    }

    private void HandleMerchantItemCommand(string owner, ExpeditionCommand command)
    {
        var state = serverExpedition;
        if ((state.phase != ExpeditionPhase.Map && state.phase != ExpeditionPhase.Encounter) || state.friendly != null || state.revision != command.revision ||
            state.runtime.currentRouteNodeId != command.nodeId || !state.players.Any(p => p.ownerId == owner)) return;
        var parts = command.value?.Split(':');
        if (parts?.Length != 5 || !int.TryParse(parts[3], out int expectedUid) || !int.TryParse(parts[1], out int index) || !int.TryParse(parts[2], out int argument) || argument < 1 || argument > 2) return;
        string action = parts[0];
        var member = state.party.Find(p => p.ownerId == owner && p.character.id == command.characterId);
        var manager = member == null ? null : FindBattleCharacter(command.characterId) ?? CharacterPoolManager.Instance?.Get(command.characterId);
        if ((action != "discard" || member != null) && manager == null) return;
        var slot = action == "unequip" && manager != null ?
            SharedInventoryUtility.GetEquippedSlot(manager.character.EquipmentSlots, (EquipmentType)index, argument) :
            (index >= 0 && index < state.inventory.Count ? state.inventory[index] : null);
        if (slot == null || slot.itemUid != expectedUid || (slot.equipmentInstanceId ?? "") != parts[4]) return;
        string slotOwner = action == "unequip" ? state.merchantEquipmentOwners.GetValueOrDefault(slot.equipmentInstanceId ?? "") : slot.ownerId;
        if (slotOwner != owner)
        {
            if (action != "equip" || !string.IsNullOrEmpty(slotOwner) ||
                GameDataRegistry.Instance.GetEquipment(slot.itemUid) is not EquipmentDefinitionSO replacement) return;
            var equipped = SharedInventoryUtility.GetEquippedSlot(manager.character.EquipmentSlots, replacement.equipType, argument);
            var subWeapon = replacement is WeaponDefinitionSO weapon && weapon.equipType == EquipmentType.Weapon &&
                weapon.weaponTags?.Contains(WeaponTag.TwoHanded) == true
                ? SharedInventoryUtility.GetEquippedSlot(manager.character.EquipmentSlots, EquipmentType.SubWeapon) : null;
            if (state.merchantEquipmentOwners.GetValueOrDefault(equipped?.equipmentInstanceId ?? "") != owner &&
                state.merchantEquipmentOwners.GetValueOrDefault(subWeapon?.equipmentInstanceId ?? "") != owner) return;
        }
        if (action == "use" && GameDataRegistry.Instance.GetItem(slot.itemUid) is ConsumableDefinitionSO recipe && recipe.consumableType == ConsumableType.LearnEquipmentRecipe)
        { state.text = "제작법은 귀환 후 습득할 수 있습니다."; PublishExpedition(); return; }
        var inventoryBefore = GreedDungeon.Copy(state.inventory);
        var inventoryReferences = state.inventory.ToList();
        var characterBefore = manager?.character == null ? null : SaveMapper.ToDto(manager.character);
        var equipmentBefore = state.equipment.ToList();
        var ownersBefore = new Dictionary<string, string>(state.merchantEquipmentOwners);
        var personalEquipmentBefore = PlayerManager.Instance.GetCurrentPlayerData().generatedEquipments.ToList();
        PlayerManager.Instance.GetCurrentPlayerData().expeditionStorage = state.inventory;
        bool changed;
        ApplyingMerchantItem = true;
        ApplyingInventoryOwner = owner;
        try
        {
            changed = action switch
            {
                "use" => SharedInventoryUtility.UseItem(manager, state.inventory, slot),
                "equip" => SharedInventoryUtility.EquipFromStorage(manager, state.inventory, slot, argument),
                "unequip" => SharedInventoryUtility.UnequipToStorage(manager, state.inventory, (EquipmentType)index, argument),
                "appraise" => SharedInventoryUtility.AppraiseMonsterEssence(manager, state.inventory, slot),
                "discard" => SharedInventoryUtility.DiscardInventorySlot(state.inventory, slot),
                _ => false
            };
        }
        finally { ApplyingMerchantItem = false; ApplyingInventoryOwner = null; }
        if (!changed) return;
        foreach (var item in state.inventory.ToArray())
            if (string.IsNullOrEmpty(item.ownerId))
            {
                int previousIndex = inventoryReferences.IndexOf(item);
                int returnedCount = item.count - (previousIndex < 0 ? 0 : inventoryBefore[previousIndex].count);
                if (returnedCount <= 0) continue;
                if (returnedCount < item.count)
                {
                    item.count -= returnedCount;
                    var returned = SharedInventoryUtility.CloneInventorySlot(item);
                    returned.count = returnedCount;
                    returned.ownerId = owner;
                    state.inventory.Add(returned);
                }
                else item.ownerId = owner;
                if (item.IsGeneratedEquipment()) state.merchantEquipmentOwners[item.equipmentInstanceId] = owner;
            }
        if (member != null)
        {
            member.character = SaveMapper.ToDto(manager.character);
            member.equipment = GetFormationEquipment(manager.character);
            if (action == "equip" && slot.IsGeneratedEquipment())
                state.merchantEquipmentOwners[slot.equipmentInstanceId] = owner;
        }
        foreach (var item in state.inventory.Where(i => i.IsGeneratedEquipment()))
        {
            var equipment = EquipmentInstanceRepository.Get(item.equipmentInstanceId);
            if (equipment != null && !state.equipment.Any(e => e.instanceId == equipment.instanceId)) state.equipment.Add(equipment);
        }
        bool capacityExceeded = state.inventory.Count(item => item != null && item.count > 0 &&
            (string.IsNullOrEmpty(item.ownerId) || item.ownerId == owner)) > GetExpeditionBagCapacity(owner) - 1;
        if (capacityExceeded || !PlayerManager.Instance.SaveSharedCheckpoint(state))
        {
            state.inventory = inventoryBefore;
            state.equipment = equipmentBefore;
            state.merchantEquipmentOwners = ownersBefore;
            PlayerManager.Instance.GetCurrentPlayerData().generatedEquipments = personalEquipmentBefore;
            if (member != null && characterBefore != null)
            {
                var portrait = manager.character.Portrait;
                manager.character = SaveMapper.FromDto(characterBefore); manager.character.Portrait = portrait;
                member.character = characterBefore; member.equipment = GetFormationEquipment(manager.character);
                manager.GetComponent<CharacterCustomization>()?.UpdateEquipmentAppearance(manager.character);
            }
            state.text = capacityExceeded ? "돌려받을 장비를 보관할 인벤토리 공간이 부족합니다." : "물품 사용을 저장하지 못해 복원했습니다.";
        }
        else if (action == "use" && slot.IsMonsterEssence() && characterBefore != null)
        {
            var acquired = manager.character.Traits?.FirstOrDefault(t => t != null &&
                t.point > (characterBefore.traits?.Find(previous => previous.id == t.traitId)?.point ?? 0));
            if (acquired != null)
            {
                state.acquiredTraitRevision = state.revision + 1;
                state.acquiredTraitOwner = owner;
                state.acquiredTraitId = acquired.traitId;
                state.acquiredTraitGrade = TraitGradeUtility.GetGrade(acquired.point, GameDataRegistry.Instance.GetTrait(acquired.traitId));
            }
        }
        PlayerManager.Instance.GetCurrentPlayerData().expeditionStorage = state.inventory;
        if (manager != null) manager.UpdateCharacterUI();
        PublishExpedition();
    }
}
