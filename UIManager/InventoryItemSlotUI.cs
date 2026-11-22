using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class InventoryItemSlotUI : MonoBehaviour,
    IPointerClickHandler,
    IPointerEnterHandler,
    IPointerExitHandler
{
    public RawImage icon;
    public Texture emptyIcon;
    public Image frame;
    public Color emptyFrameColor = Color.white;
    public TMP_Text nameText;
    public TMP_Text countText;
    public Text legacyNameText;
    public Text legacyCountText;
    public GameObject selectedFrame;
    public GameObject favoriteMark;

    public InventorySlotData Slot { get; private set; }
    internal bool IsHovered { get; private set; }

    private Action<InventorySlotData, int> clickCallback;

    public void Bind(
        InventorySlotData slot,
        Action<InventorySlotData, int> onClick = null)
    {
        Slot = slot;
        clickCallback = onClick;
        if (favoriteMark != null)
            favoriteMark.SetActive(slot != null && PlayerManager.Instance?.GetCurrentPlayerData()?.inventoryFavorites?
                .Contains(SharedInventoryWindowUI.FavoriteKey(slot)) == true);

        ItemDefinitionSO item = slot != null && GameDataRegistry.Instance != null
            ? GameDataRegistry.Instance.GetItem(slot.itemUid)
            : null;

        if (icon != null)
        {
            icon.texture = item != null && item.icon != null ? item.icon : emptyIcon;
            icon.enabled = icon.texture != null;
        }

        if (nameText != null)
            nameText.text = GetDisplayName(slot, item);

        if (legacyNameText != null)
            legacyNameText.text = GetDisplayName(slot, item);

        if (countText != null)
        {
            bool showCount = slot != null && slot.count > 1;
            countText.gameObject.SetActive(showCount);
            countText.text = showCount ? slot.count.ToString() : "";
        }

        if (legacyCountText != null)
        {
            bool showCount = slot != null && slot.count > 1;
            legacyCountText.gameObject.SetActive(showCount);
            legacyCountText.text = showCount ? slot.count.ToString() : "";
        }

        if (frame != null)
            frame.color = slot == null ? emptyFrameColor : GetFrameColor(slot, item);

        SetSelected(false);
    }

    public void SetSelected(bool selected)
    {
        if (selectedFrame != null)
            selectedFrame.SetActive(selected);
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (Slot == null)
            return;

        clickCallback?.Invoke(Slot, (int)eventData.button);
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (Slot == null)
            return;

        IsHovered = true;
        if (InventoryItemTooltipUI.Instance != null)
        {
            InventoryUIController controller = InventoryUIController.Instance;
            CharacterManager comparisonCharacter = controller != null &&
                                                   controller.equipmentWindow != null &&
                                                   controller.equipmentWindow.gameObject.activeInHierarchy
                ? controller.SelectedCharacter
                : null;

            InventoryItemTooltipUI.Instance.Show(
                Slot,
                comparisonCharacter,
                Input.mousePosition);
        }
        else if (TooltipManager.Instance != null)
        {
            TooltipManager.Instance.ShowItemTooltip(Slot, Input.mousePosition);
        }
    }

    private void OnDisable()
    {
        if (IsHovered) OnPointerExit(null);
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        IsHovered = false;
        if (InventoryItemTooltipUI.Instance != null)
            InventoryItemTooltipUI.Instance.Hide();

        if (TooltipManager.Instance != null)
            TooltipManager.Instance.HideTooltip();
    }

    internal static string GetDisplayName(
        InventorySlotData slot,
        ItemDefinitionSO item)
    {
        if (slot == null || item == null)
            return "";

        if (slot.IsMonsterEssence() && !string.IsNullOrEmpty(slot.essenceMonsterName))
            return $"{slot.essenceMonsterName}의 정수";

        if (slot.IsSkillBook() && GameDataRegistry.Instance != null)
        {
            SkillDefinitionSO skill = GameDataRegistry.Instance.GetSkill(
                slot.skillBookSkillUid);

            if (skill != null)
                return $"{skill.skillName} 스킬북";
        }

        if (item is EquipmentDefinitionSO)
        {
            EquipmentRuntimeData runtime = EquipmentRuntimeResolver.Resolve(
                slot.itemUid,
                slot.equipmentInstanceId);

            if (runtime != null && !string.IsNullOrEmpty(runtime.displayName))
                return runtime.displayName;
        }

        if (item is MaterialDefinitionSO material)
            return (slot.craftingLocked ? "[잠금] " : "") + material.GetDisplayName(slot);
        return slot.potion != null ? $"{(string.IsNullOrEmpty(slot.potion.generatedName) ? item.itemName : slot.potion.generatedName)} ({slot.potion.grade})" : item.itemName;
    }

    internal static Color GetFrameColor(
        InventorySlotData slot,
        ItemDefinitionSO item)
    {
        if (slot != null && item is MaterialDefinitionSO material)
            return EquipmentRarityUtility.GetColor(MaterialInstanceData.FromSlot(slot, material).rarity);
        if (slot == null || !(item is EquipmentDefinitionSO))
            return Color.white;

        EquipmentRuntimeData runtime = EquipmentRuntimeResolver.Resolve(
            slot.itemUid,
            slot.equipmentInstanceId);

        return runtime != null
            ? EquipmentRarityUtility.GetColor(runtime.rarity)
            : Color.white;
    }
}
