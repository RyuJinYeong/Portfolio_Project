using UnityEngine;
using UnityEngine.EventSystems;

public class PotionTargetPreview : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, ISelectHandler, IDeselectHandler
{
    public InventorySlotData slot;
    public CharacterManager target;

    public void OnPointerEnter(PointerEventData eventData) => Show(eventData.position);
    public void OnPointerExit(PointerEventData eventData) => Hide();
    public void OnSelect(BaseEventData eventData) => Show(RectTransformUtility.WorldToScreenPoint(null, transform.position));
    public void OnDeselect(BaseEventData eventData) => Hide();

    private void Show(Vector2 position)
    {
        if (target?.character == null || slot == null ||
            GameDataRegistry.Instance?.GetItem(slot.itemUid) is not ConsumableDefinitionSO definition ||
            PotionEffects.Resolve(slot, definition) == null) return;
        InventoryItemTooltipUI.Instance?.Show(slot, target, position);
    }

    private void Hide()
    {
        if (slot != null) InventoryItemTooltipUI.Instance?.Hide();
    }
}
