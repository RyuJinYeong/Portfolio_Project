using UnityEngine;
using UnityEngine.EventSystems;

public class TownShopItemUI : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
{
    public TownShopPanel panel;
    public bool buying;
    public int index;

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button == PointerEventData.InputButton.Right)
            panel.RightClickItem(buying, index,
                Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));
        panel.ShowItemTooltip(buying, index);
    }

    public void OnPointerEnter(PointerEventData eventData) => panel.ShowItemTooltip(buying, index);
    public void OnPointerExit(PointerEventData eventData) => panel.HideItemTooltip();
}
