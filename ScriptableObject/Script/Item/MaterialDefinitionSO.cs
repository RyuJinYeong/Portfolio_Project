using System;
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "GameData/Item/Material")]
public class MaterialDefinitionSO : ItemDefinitionSO
{
    public MaterialCategory materialCategory;
    [Min(1)] public int tier = 1;
    public EquipmentRarity rarity;
    public List<MaterialPropertyAmount> defaultProperties = new();
    public bool supportsNeutralization;
    public bool generateAlchemyProperties;
    public List<MaterialPropertyDefinitionSO> additionalAlchemyProperties = new();
    public bool generateForgeProperties;
    public List<MaterialPropertyDefinitionSO> additionalForgeProperties = new();
    [HideInInspector] public List<LegacyMaterialVariant> legacyVariants = new();

    public string GetDisplayName(InventorySlotData slot)
    {
        var data = MaterialInstanceData.FromSlot(slot, this);
        var definition = this;
        if (data.tier != tier && GameDataRegistry.Instance != null)
            definition = GameDataRegistry.Instance.items.Find(i => i is MaterialDefinitionSO m &&
                m.materialCategory == materialCategory && m.tier == data.tier) as MaterialDefinitionSO ?? this;
        string prefix = data.rarity switch
        {
            EquipmentRarity.Uncommon => "양질의 ",
            EquipmentRarity.Rare => "우수한 ",
            EquipmentRarity.Epic => "최상급 ",
            EquipmentRarity.Legendary => "진귀한 ",
            _ => ""
        };
        return prefix + definition.itemName;
    }

    private void OnValidate()
    {
        category = ItemCategory.Misc;
        tier = Mathf.Max(1, tier);
        maxStack = Mathf.Max(1, maxStack);
    }
}

[Serializable]
public class LegacyMaterialVariant
{
    public int itemUid;
    public EquipmentRarity rarity;
}

[Serializable]
public class CraftingMaterialRequirement
{
    public MaterialDefinitionSO material;
    public MaterialCategory allowedCategories;
    [Min(1)] public int count = 1;
    [Min(1)] public int minTier = 1;
    public EquipmentRarity minRarity;
}
