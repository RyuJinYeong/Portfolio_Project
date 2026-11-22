using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class SkillButton : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
{
    public SkillDefinitionSO skill;
    public SkillQueueData queueData;

    public int queueIndex = -1;
    public bool isCounterSkill;
    public SkillQueueData pairedAttackQueueData;
    public SkillDefinitionSO pairedCounterSkill;
    public CharacterManager counterUser;
    public CharacterManager protectedTarget;
    public System.Action onRightClick;
    public bool isConcealToggle;
    public RawImage concealBadge;
    private bool executionHighlighted;
    private Vector3 executionBaseScale;

    private void LateUpdate()
    {
        var action = BattlePresentationDirector.Instance?.PresentingAction;
        bool highlight = queueData != null && !isCounterSkill &&
            action != null && (action == queueData ||
                (queueData.user == action.user && queueData.skill == action.skill &&
                 queueData.order == action.order && queueData.target == action.target));
        if (highlight == executionHighlighted) return;
        if (highlight)
        {
            executionBaseScale = transform.localScale;
            transform.localScale = executionBaseScale * 1.15f;
        }
        else transform.localScale = executionBaseScale;
        executionHighlighted = highlight;
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (TooltipManager.Instance == null)
            return;

        TooltipManager.Instance.hoveredBattleIcon = gameObject;
        if (isConcealToggle)
        {
            TooltipManager.Instance.ShowSkillConcealTooltip(Input.mousePosition);
            return;
        }

        bool hasCounterChanceContext =
            isCounterSkill &&
            pairedAttackQueueData != null &&
            pairedAttackQueueData.skill != null &&
            counterUser != null &&
            protectedTarget != null;

        if (!hasCounterChanceContext && queueData != null && queueData.skill != null)
        {
            TooltipManager.Instance.ShowTooltip(queueData, Input.mousePosition);
        }
        else if (!hasCounterChanceContext && skill != null)
        {
            TooltipManager.Instance.ShowTooltip(skill, Input.mousePosition);
        }

        ShowCounterSuccessChance();
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (TooltipManager.Instance == null)
            return;

        if (TooltipManager.Instance.hoveredBattleIcon == gameObject)
            TooltipManager.Instance.HideTooltip();
    }

    private void OnDisable()
    {
        if (executionHighlighted)
        {
            transform.localScale = executionBaseScale;
            executionHighlighted = false;
        }
        if (TooltipManager.Instance?.hoveredBattleIcon == gameObject)
            TooltipManager.Instance.HideTooltip();
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button == PointerEventData.InputButton.Right)
            onRightClick?.Invoke();
    }

    public void SetConcealedBadge(bool concealed, Texture2D icon)
    {
        if (concealBadge == null)
            return;

        concealBadge.texture = icon;
        concealBadge.gameObject.SetActive(concealed && icon != null);
    }

    private void ShowCounterSuccessChance()
    {
        if (pairedAttackQueueData == null ||
            pairedAttackQueueData.skill == null ||
            counterUser == null ||
            counterUser.combatHandler == null ||
            protectedTarget == null)
        {
            return;
        }

        SkillDefinitionSO counterSkill = pairedCounterSkill;
        CharacterTargeting targeting = UIManager.Instance != null
            ? UIManager.Instance.characterTargeting
            : null;

        if (targeting != null &&
            targeting.isDefenseSkillTargeting &&
            targeting.selectedSkill != null)
        {
            counterSkill = targeting.selectedSkill;
        }

        var combat = counterUser.combatHandler;
        var counters = combat.GetCounterSkillQueue();
        int index = counters.FindIndex(entry => entry != null && entry.incomingOrder == pairedAttackQueueData.order &&
            entry.protectedTarget == protectedTarget);
        if (index < 0 || counterSkill == null)
        {
            if (isCounterSkill) TooltipManager.Instance.ShowTooltip("예약된 대응 없음", Input.mousePosition);
            return;
        }

        int cell = counters[index].responseCell;
        int reserve = combat.GetProtectionReservation(counterSkill, protectedTarget, index, cell);
        int lead = 0;
        bool reachable = reserve != CombatHandler.UnreachableProtectionCost &&
            (cell < 0 || combat.CanReserveResponse(index, counterSkill, cell, out lead));
        int chance = combat.GetCounterSuccessChancePreview(
            pairedAttackQueueData.skill,
            pairedAttackQueueData.user,
            protectedTarget,
            counterSkill,
            pairedAttackQueueData.revealLevel);

        TooltipManager.Instance.ShowCounterSuccessChance(
            reachable && chance > 0 ? Mathf.Min(95, chance + lead) : 0,
            counterSkill.style,
            pairedAttackQueueData.skill.style,
            reachable ? $"지구력 {counterSkill.staminaCost} · 정신력 {counterSkill.mentalCost}\n보호 접근 총 지구력 {reserve}"
                : "예약 경로로 접근 불가");
    }
}
