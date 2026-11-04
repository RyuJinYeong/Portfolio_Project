using UnityEngine;
using UnityEngine.EventSystems;

public class EquipmentInfoHoverTooltip : MonoBehaviour,
    IPointerEnterHandler,
    IPointerExitHandler
{
    private string statKeyword;
    private TraitDefinitionSO trait;
    private TraitRuntimeData runtime;

    public void BindStat(string keyword)
    {
        statKeyword = keyword;
        trait = null;
        runtime = null;
    }

    public void BindTrait(TraitDefinitionSO traitDefinition, TraitRuntimeData traitRuntime = null)
    {
        trait = traitDefinition;
        runtime = traitRuntime;
        statKeyword = null;
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (TooltipManager.Instance == null)
            return;

        if (trait != null)
            TooltipManager.Instance.ShowTraitTooltip(trait, runtime, Input.mousePosition);
        else if (!string.IsNullOrWhiteSpace(statKeyword))
            TooltipManager.Instance.ShowKeywordTooltip(statKeyword, Input.mousePosition);
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (TooltipManager.Instance != null)
            TooltipManager.Instance.HideTooltip();
    }
}
