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

    public static Dictionary<string, int> CountItems(List<InventorySlotData> items)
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
            counts.TryGetValue(name, out int count);
            counts[name] = count + slot.count;
        }
        return counts;
    }

    public void Finish(PlayerData player, Dictionary<string, int> storageBefore)
    {
        depositedItems.Clear();
        foreach (var entry in CountItems(player.accountStorage))
        {
            storageBefore.TryGetValue(entry.Key, out int before);
            if (entry.Value > before) depositedItems.Add($"{entry.Key} ×{entry.Value - before}");
        }
        remainingItems.Clear();
        foreach (var entry in CountItems(player.expeditionStorage))
            remainingItems.Add($"{entry.Key} ×{entry.Value}");
        endGold = player.gold;
        finished = unread = true;
    }
}
