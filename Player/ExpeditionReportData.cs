using System;
using System.Collections.Generic;

[Serializable]
public class ExpeditionReportData
{
    public string questId;
    public string title;
    public string outcome = "귀환";
    public int startGold;
    public int endGold;
    public int sortiePay;
    public int supplyCost;
    public int travelGold;
    public int returnedGold;
    public int battleGold;
    public int questGold;
    public bool finished;
    public bool unread;
    public List<string> depositedItems = new();
    public List<string> remainingItems = new();

    public List<int> depositedItemUids = new();
    public List<int> remainingItemUids = new();

    public static Dictionary<string, int> CountItems(List<InventorySlotData> items, Dictionary<string, int> itemUids = null)
    {
        var counts = new Dictionary<string, int>();
        if (items == null) return counts;
        foreach (var slot in items)
        {
            if (slot == null || slot.itemUid <= 0 || slot.count <= 0) continue;
            string name = EquipmentInstanceRepository.Get(slot.equipmentInstanceId)?.generatedName ??
                GameDataRegistry.Instance.GetItem(slot.itemUid)?.itemName ?? $"아이템 {slot.itemUid}";
            if (slot.skillBookSkillUid > 0)
                name += $" ({GameDataRegistry.Instance.GetSkill(slot.skillBookSkillUid)?.skillName ?? slot.skillBookSkillUid.ToString()})";
            if (itemUids != null) itemUids[name] = slot.itemUid;
            counts.TryGetValue(name, out int count);
            counts[name] = count + slot.count;
        }
        return counts;
    }

    public void Finish(PlayerData player, Dictionary<string, int> storageBefore)
    {
        depositedItems.Clear();
        var itemUids = new Dictionary<string, int>();
        depositedItemUids = new List<int>();
        remainingItemUids = new List<int>();
        foreach (var entry in CountItems(player.accountStorage, itemUids))
        {
            storageBefore.TryGetValue(entry.Key, out int before);
            if (entry.Value <= before) continue;
            depositedItems.Add($"{entry.Key} ×{entry.Value - before}");
            depositedItemUids.Add(itemUids[entry.Key]);
        }
        remainingItems.Clear();
        foreach (var entry in CountItems(player.expeditionStorage, itemUids))
        {
            remainingItems.Add($"{entry.Key} ×{entry.Value}");
            remainingItemUids.Add(itemUids[entry.Key]);
        }
        endGold = player.gold;
        finished = unread = true;
    }
}
