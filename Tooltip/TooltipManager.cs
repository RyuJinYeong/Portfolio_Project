using System.Collections.Generic;
using System.Text;
using TMPro;
using Unity.VisualScripting.Antlr3.Runtime.Misc;
using UnityEngine;
using UnityEngine.UI;

public class TooltipManager : MonoBehaviour
{
    public static TooltipManager Instance;

    [Header("Tooltip UI Components")]
    public RawImage skillIcon;
    public Text skillNameText;
    public Text skillTypeText;
    public Text skillSpeedText;
    public Text costText;
    public Text descriptionText;
    [SerializeField] private RectTransform skillRangePanel;
    [SerializeField] private Text skillRangeCaption;
    [SerializeField] private Image[] skillRangeCells;
    [SerializeField] private GameObject[] skillRangeAnchors;
    private float skillTooltipBaseHeight = -1f;
    public GameObject tooltipObject;
    public GameObject simpleTooltipObject;
    public Texture2D concealedSkillIcon;

    public TextMeshProUGUI tooltipText;
    public TextMeshProUGUI counterChanceText;

    public Vector3 tooltipOffset = new Vector3(40, -25, 0);
    public Vector2 counterChanceOffset = new Vector2(22f, -18f);
    public Color counterChanceAdvantageColor = new Color(0.45f, 0.92f, 0.78f, 1f);
    public Color counterChanceDisadvantageColor = new Color(1f, 0.55f, 0.55f, 1f);
    public Color counterChanceNeutralColor = new Color(1f, 0.84f, 0.35f, 1f);
    public Vector2 minimumSimpleTooltipSize = new Vector2(80f, 50f);
    public float maximumSimpleTooltipWidth = 160f;
    public Vector2 simpleTooltipPadding = new Vector2(8f, 8f);
    private bool isTooltipActive = false;
    private string lastSizedTooltipText;
    private GameObject activeTooltipObject;
    private bool isCounterChanceActive;
    [System.NonSerialized] public GameObject hoveredBattleIcon;
    private bool trackingBattleIcon;

    public Dictionary<string, string> keywordTooltips = new Dictionary<string, string>
    {
        { "근력", "무기 기반 물리 피해에 영향을 줍니다." },
        { "기교", "경량 무기 기반 물리 피해에 영향을 줍니다." },
        { "속도", "최대 지구력과 공격 속도에 영향을 줍니다." },
        { "지능", "마법 공격력과 정신력 회복량에 영향을 줍니다." },
        { "지혜", "최대 정신력과 시전 속도에 영향을 줍니다." },
        { "건강", "최대 HP와 상태이상 저항에 영향을 줍니다." },
        { "활력", "최대 HP와 지구력 회복량에 영향을 줍니다." },
        { "인내", "방어력에 영향을 줍니다." },
        { "LV", "캐릭터의 현재 레벨입니다." },

        { "눈썰미", "간파 판정에 영향을 줍니다." },
        { "통찰력", "통찰 판정에 영향을 줍니다." },

        { "HP", "캐릭터의 최대 체력입니다." },
        { "지구력", "물리 스킬 사용에 소모되는 자원입니다." },
        { "정신력", "마법 및 정신 계열 스킬 사용에 소모되는 자원입니다." },
        { "턴당 지구력 회복량", "턴마다 회복하는 지구력입니다." },
        { "턴당 정신력 회복량", "턴마다 회복하는 정신력입니다." },

        { "물리 공격력", "물리 스킬과 무기 공격의 피해에 영향을 줍니다." },
        { "마법 공격력", "마법 스킬 피해에 영향을 줍니다." },
        { "물리 방어력", "받는 물리 피해를 줄입니다." },
        { "마법 방어력", "받는 마법 피해를 줄입니다." },
        { "공격 속도", "물리 행동의 발동 속도에 영향을 줍니다." },
        { "시전 속도", "마법 행동의 발동 속도에 영향을 줍니다." },

        { "화염 저항", "받는 화염 피해를 줄입니다." },
        { "번개 저항", "받는 번개 피해를 줄입니다." },
        { "얼음 저항", "받는 얼음 피해를 줄입니다." },
        { "관통 저항", "받는 관통 피해를 줄입니다." },
        { "참격 저항", "받는 참격 피해를 줄입니다." },
        { "타격 저항", "받는 타격 피해를 줄입니다." },

        { "화염 특화", "화염 공격의 성능에 영향을 줍니다." },
        { "번개 특화", "번개 공격의 성능에 영향을 줍니다." },
        { "얼음 특화", "얼음 공격의 성능에 영향을 줍니다." },
        { "관통 특화", "관통 공격의 성능에 영향을 줍니다." },
        { "참격 특화", "참격 공격의 성능에 영향을 줍니다." },
        { "타격 특화", "타격 공격의 성능에 영향을 줍니다." }
    };

    private void Awake()
    {
        if (Instance == null)
            Instance = this;
        else
            Destroy(gameObject);

        if (tooltipObject != null)
        {
            tooltipObject.transform.SetAsLastSibling();

            Canvas tooltipCanvas = tooltipObject.GetComponent<Canvas>();

            if (tooltipCanvas != null)
            {
                tooltipCanvas.overrideSorting = true;
                tooltipCanvas.sortingOrder = short.MaxValue;
            }
        }

        if (simpleTooltipObject != null && simpleTooltipObject != tooltipObject)
        {
            simpleTooltipObject.transform.SetAsLastSibling();

            Canvas tooltipCanvas = simpleTooltipObject.GetComponent<Canvas>();

            if (tooltipCanvas != null)
            {
                tooltipCanvas.overrideSorting = true;
                tooltipCanvas.sortingOrder = short.MaxValue;
            }
        }

        if (counterChanceText != null)
        {
            counterChanceText.gameObject.SetActive(false);
            counterChanceText.transform.SetAsLastSibling();
        }
    }

    private void Update()
    {
        if (hoveredBattleIcon != null) trackingBattleIcon = true;
        if (trackingBattleIcon && (hoveredBattleIcon == null || !hoveredBattleIcon.activeInHierarchy))
            HideTooltip();
        if (isTooltipActive)
            UpdateTooltipPosition(Input.mousePosition);

        if (isCounterChanceActive)
            UpdateCounterChancePosition(Input.mousePosition);
    }

    public void ShowTooltip(SkillQueueData queueData, Vector3 position)
    {
        if (queueData == null || queueData.skill == null)
            return;

        if (SkillConcealUtility.ShouldHideFromLocalPlayer(queueData))
        {
            switch (queueData.revealLevel)
            {
                case RevealLevel.None:
                    ShowConcealedTooltip(position);
                    return;

                case RevealLevel.Partial:
                    ShowPartialSkillTooltip(queueData.skill, position);
                    return;

                case RevealLevel.Full:
                    break;
            }
        }

        ShowTooltip(queueData.skill, position);
        if (queueData.approachPath != null && !queueData.skill.isRangedSkill)
        {
            string approach = $"접근 {queueData.approachPath.Count}칸 · 기술 이동 {queueData.skill.approachTiles}칸 · 접근 지구력 {queueData.approachCost}";
            if (costText != null) costText.text += $"\n{approach}";
            else if (tooltipText != null) tooltipText.text += $"\n{approach}";
        }
        UpdateSkillRange(queueData.skill, queueData.targetFront, queueData.targetLane, false);
        UpdateTooltipPosition(position);
    }

    public void ShowTooltip(SkillDefinitionSO skill, Vector3 position)
    {
        if (skill == null)
            return;

        SetSkillTooltipMode();

        if (tooltipText != null && skillNameText == null && descriptionText == null)
            tooltipText.text = BuildSimpleSkillTooltip(skill);

        if (skillIcon != null)
            skillIcon.texture = skill.icon;

        if (skillNameText != null)
            skillNameText.text = GetSkillDisplayName(skill);

        if (skillTypeText != null)
            skillTypeText.text = GetSkillTypeText(skill);

        if (skillSpeedText != null)
            skillSpeedText.text = $"발동속도: {skill.activationSpeed} / 스타일: {GetStyleText(skill.style)}";

        if (costText != null)
            costText.text = GetCostText(skill);

        if (descriptionText != null)
            descriptionText.text = BuildSkillDescription(skill);

        UpdateSkillRange(skill, true, 1, true);
        UpdateTooltipPosition(position);

        if (skill.uid != 0 && activeTooltipObject != null)
            activeTooltipObject.SetActive(true);

        isTooltipActive = true;
    }

    public void ShowTraitTooltip(int traitId, Vector3 position)
    {
        TraitDefinitionSO trait = GameDataRegistry.Instance.GetTrait(traitId);
        ShowTraitTooltip(trait, position);
    }

    public void ShowTraitTooltip(TraitDefinitionSO trait, Vector3 position)
    {
        ShowTraitTooltip(trait, null, position);
    }

    public void ShowTraitTooltip(
        TraitDefinitionSO trait,
        TraitRuntimeData runtime,
        Vector3 position)
    {
        if (trait == null)
            return;

        SetTextTooltipMode();

        TraitGrade grade = runtime != null
            ? TraitGradeUtility.GetGrade(runtime.point, trait)
            : trait.defaultAcquireGrade;
        string traitDescription = TownTraitPreviewCardUI.BuildDescription(runtime, trait);

        if (skillNameText != null)
            skillNameText.text = $"{grade} {trait.traitName}";

        if (skillTypeText != null)
            skillTypeText.text = "특성";

        if (skillSpeedText != null)
            skillSpeedText.text = "";

        if (costText != null)
            costText.text = "";

        if (descriptionText != null)
            descriptionText.text = traitDescription;

        if (tooltipText != null)
            tooltipText.text = $"<b>{grade} {trait.traitName}</b>\n{traitDescription}";

        UpdateTooltipPosition(position);

        if (activeTooltipObject != null)
            activeTooltipObject.SetActive(true);

        isTooltipActive = true;
    }

    public void ShowSkillConcealTooltip(Vector3 position)
    {
        SetSkillTooltipMode();

        UIManager uiManager = UIManager.Instance;
        bool concealEnabled = uiManager != null && uiManager.IsSkillConcealEnabled;

        if (skillIcon != null)
            skillIcon.texture = uiManager != null
                ? (concealEnabled ? uiManager.concealEnabledIcon : uiManager.concealDisabledIcon)
                : null;

        if (skillNameText != null)
            skillNameText.text = "스킬 은닉";

        if (skillTypeText != null)
            skillTypeText.text = concealEnabled ? "활성화" : "비활성화";

        if (skillSpeedText != null)
            skillSpeedText.text = "";

        if (costText != null)
            costText.text = "추가 비용: 기본 자원 비용의 30%";

        if (descriptionText != null)
            descriptionText.text = "다음 사용하는 스킬의 타겟팅 정보를 제외한 정보를 숨깁니다.\n간파 단계에 따라 일부 정보가 공개됩니다. 단, 해당 공격이 완전히 간파되면 대응이 쉬워집니다.";

        UpdateTooltipPosition(position);

        if (activeTooltipObject != null)
            activeTooltipObject.SetActive(true);

        isTooltipActive = true;
    }

    public void ShowItemTooltip(InventorySlotData slot, Vector3 position)
    {
        if (slot == null || GameDataRegistry.Instance == null)
            return;

        ItemDefinitionSO item = GameDataRegistry.Instance.GetItem(slot.itemUid);

        if (item == null)
            return;

        SetSkillTooltipMode();

        EquipmentRuntimeData equipment = item is EquipmentDefinitionSO
            ? EquipmentRuntimeResolver.Resolve(slot.itemUid, slot.equipmentInstanceId)
            : null;

        string displayName;

        if (slot.IsMonsterEssence() && !string.IsNullOrEmpty(slot.essenceMonsterName))
        {
            displayName = $"{slot.essenceMonsterName}의 정수";
        }
        else if (slot.IsSkillBook())
        {
            SkillDefinitionSO skill = GameDataRegistry.Instance.GetSkill(
                slot.skillBookSkillUid);
            displayName = skill != null
                ? $"{skill.skillName} 스킬북"
                : item.itemName;
        }
        else
        {
            displayName = item is MaterialDefinitionSO material ? material.GetDisplayName(slot) : equipment != null && !string.IsNullOrEmpty(equipment.displayName)
                ? equipment.displayName
                : item.itemName;
        }

        string typeText = GetItemTypeText(slot, item, equipment);
        var displayedPotion = item is ConsumableDefinitionSO potionDefinition ? PotionEffects.Resolve(slot, potionDefinition) : null;
        if (!string.IsNullOrEmpty(slot.potion?.generatedName)) displayName = slot.potion.generatedName;
        string detailText = BuildItemDescription(slot, item, equipment);

        if (skillIcon != null)
            skillIcon.texture = item.icon;

        if (skillNameText != null)
            skillNameText.text = displayName;

        if (skillTypeText != null)
            skillTypeText.text = typeText;

        if (skillSpeedText != null)
        {
            skillSpeedText.text = equipment != null
                ? $"티어 {equipment.tier} · {equipment.rarity} · {equipment.QualityText}"
                : displayedPotion != null ? (slot.potion != null ? $"{slot.potion.grade}급 · " : "") + displayedPotion.QualityText
                : slot.count > 1
                    ? $"보유 수량: {slot.count}"
                    : "";
        }

        if (costText != null)
            costText.text = $"가격: {item.price} / 무게: {item.weight:0.##}";

        if (descriptionText != null)
            descriptionText.text = detailText;

        if (tooltipText != null && skillNameText == null && descriptionText == null)
        {
            tooltipText.text =
                $"<b>{displayName}</b>\n{typeText}\n" +
                (equipment != null ? $"티어 {equipment.tier} · {equipment.rarity} · {equipment.QualityText}\n" : "") + detailText;
        }

        UpdateTooltipPosition(position);

        if (activeTooltipObject != null)
            activeTooltipObject.SetActive(true);

        isTooltipActive = true;
    }

    public void ShowTooltip(string text, Vector3 position)
    {
        SetTextTooltipMode();

        if (tooltipText != null)
            tooltipText.text = text;

        if (skillNameText != null)
            skillNameText.text = "정보";

        if (skillTypeText != null)
            skillTypeText.text = "";

        if (skillSpeedText != null)
            skillSpeedText.text = "";

        if (costText != null)
            costText.text = "";

        if (descriptionText != null)
            descriptionText.text = text;

        UpdateTooltipPosition(position);

        if (activeTooltipObject != null)
            activeTooltipObject.SetActive(true);

        isTooltipActive = true;
    }

    public void ShowKeywordTooltip(string keyword, Vector3 position)
    {
        if (string.IsNullOrEmpty(keyword))
            return;

        if (keywordTooltips != null && keywordTooltips.TryGetValue(keyword, out string desc))
        {
            ShowTooltip(desc, position);
            return;
        }

        ShowTooltip(keyword, position);
    }

    public void HideTooltip()
    {
        hoveredBattleIcon = null;
        trackingBattleIcon = false;
        if (tooltipObject != null)
            tooltipObject.SetActive(false);

        if (simpleTooltipObject != null && simpleTooltipObject != tooltipObject)
            simpleTooltipObject.SetActive(false);

        activeTooltipObject = null;
        isTooltipActive = false;
        HideCounterSuccessChance();
    }

    public void ShowCounterSuccessChance(
        int chance,
        SkillStyle counterStyle,
        SkillStyle attackStyle,
        string costDescription = null)
    {
        if (counterChanceText == null)
            return;

        counterChanceText.text = (chance > 0 ? $"대응 성공률 {Mathf.Clamp(chance, 0, 100)}%" : "대응 불가") +
            (string.IsNullOrEmpty(costDescription) ? "" : "\n" + costDescription);
        counterChanceText.color = SkillStyleUtility.Beats(counterStyle, attackStyle)
            ? counterChanceAdvantageColor
            : SkillStyleUtility.Beats(attackStyle, counterStyle)
                ? counterChanceDisadvantageColor
                : counterChanceNeutralColor;
        counterChanceText.gameObject.SetActive(true);
        counterChanceText.transform.SetAsLastSibling();
        isCounterChanceActive = true;
        UpdateCounterChancePosition(Input.mousePosition);
    }

    public void HideCounterSuccessChance()
    {
        if (counterChanceText != null)
            counterChanceText.gameObject.SetActive(false);

        isCounterChanceActive = false;
    }

    private void UpdateCounterChancePosition(Vector2 cursorPosition)
    {
        if (counterChanceText == null)
            return;

        RectTransform chanceRect = counterChanceText.rectTransform;
        if (!(chanceRect.parent is RectTransform parent)) return;
        var canvas = counterChanceText.canvas.rootCanvas;
        var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        Vector2 min = RectTransformUtility.WorldToScreenPoint(camera, chanceRect.TransformPoint(chanceRect.rect.min));
        Vector2 max = RectTransformUtility.WorldToScreenPoint(camera, chanceRect.TransformPoint(chanceRect.rect.max));
        Vector2 size = max - min;
        Vector2 corner = cursorPosition + counterChanceOffset;
        if (corner.x + size.x > Screen.width)
            corner.x = cursorPosition.x - Mathf.Abs(counterChanceOffset.x) - size.x;
        corner.y -= size.y * chanceRect.pivot.y;
        corner.x = Mathf.Clamp(corner.x, 0f, Mathf.Max(0f, Screen.width - size.x));
        corner.y = Mathf.Clamp(corner.y, 0f, Mathf.Max(0f, Screen.height - size.y));
        if (RectTransformUtility.ScreenPointToWorldPointInRectangle(parent, corner + size * chanceRect.pivot, camera, out var world))
            chanceRect.position = world;
    }

    public void UpdateTooltipPosition(Vector3 position)
    {
        GameObject currentTooltipObject = activeTooltipObject != null
            ? activeTooltipObject
            : tooltipObject;

        if (currentTooltipObject == null)
            return;

        RectTransform tooltipRect = currentTooltipObject.transform as RectTransform;

        if (tooltipRect == null)
        {
            currentTooltipObject.transform.position = position + tooltipOffset;
            return;
        }

        ResizeSimpleTooltipToContent(tooltipRect);

        Canvas rootCanvas = currentTooltipObject.GetComponentInParent<Canvas>()?.rootCanvas;
        Camera uiCamera = rootCanvas != null && rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay
            ? rootCanvas.worldCamera
            : null;

        Vector3[] corners = new Vector3[4];
        tooltipRect.GetWorldCorners(corners);

        Vector2 bottomLeft = RectTransformUtility.WorldToScreenPoint(uiCamera, corners[0]);
        Vector2 topRight = RectTransformUtility.WorldToScreenPoint(uiCamera, corners[2]);
        float tooltipWidth = Mathf.Abs(topRight.x - bottomLeft.x);
        float tooltipHeight = Mathf.Abs(topRight.y - bottomLeft.y);

        float horizontalGap = Mathf.Abs(tooltipOffset.x);
        float verticalGap = Mathf.Abs(tooltipOffset.y);
        float rightSpace = Screen.width - position.x;
        float leftSpace = position.x;
        float upperSpace = Screen.height - position.y;
        float lowerSpace = position.y;

        bool placeRight = rightSpace >= tooltipWidth + horizontalGap || rightSpace >= leftSpace;
        bool placeAbove = upperSpace >= tooltipHeight + verticalGap || upperSpace >= lowerSpace;

        tooltipRect.pivot = new Vector2(placeRight ? 0f : 1f, placeAbove ? 0f : 1f);

        Vector2 targetScreenPosition = new Vector2(
            position.x + (placeRight ? horizontalGap : -horizontalGap),
            position.y + (placeAbove ? verticalGap : -verticalGap));

        targetScreenPosition.x = placeRight
            ? Mathf.Clamp(targetScreenPosition.x, 0f, Mathf.Max(0f, Screen.width - tooltipWidth))
            : Mathf.Clamp(targetScreenPosition.x, tooltipWidth, Screen.width);

        targetScreenPosition.y = placeAbove
            ? Mathf.Clamp(targetScreenPosition.y, 0f, Mathf.Max(0f, Screen.height - tooltipHeight))
            : Mathf.Clamp(targetScreenPosition.y, tooltipHeight, Screen.height);

        if (tooltipRect.parent is RectTransform parentRect &&
            RectTransformUtility.ScreenPointToWorldPointInRectangle(
                parentRect,
                targetScreenPosition,
                uiCamera,
                out Vector3 worldPosition))
        {
            tooltipRect.position = worldPosition;
        }
        else
        {
            tooltipRect.position = targetScreenPosition;
        }
    }

    private string BuildSimpleSkillTooltip(SkillDefinitionSO skill)
    {
        string text = $"<b>{GetSkillDisplayName(skill)}</b>\n{GetSkillTypeText(skill)}";

        if (skill.staminaCost > 0)
            text += $"\n지구력: {skill.staminaCost}";

        if (skill.mentalCost > 0)
            text += $"\n정신력: {skill.mentalCost}";

        text += $"\n발동 속도: {skill.activationSpeed:0.##}\n\n{BuildSkillDescription(skill)}";
        return text;
    }

    private string GetItemTypeText(
        InventorySlotData slot,
        ItemDefinitionSO item,
        EquipmentRuntimeData equipment)
    {
        if (slot != null && slot.IsMonsterEssence())
        {
            string baseType = item is ConsumableDefinitionSO ? "소모품" : "기타 아이템";
            return $"{baseType} - 몬스터의 정수";
        }

        if (item is WeaponDefinitionSO weapon)
            return $"장비 - {GetEquipmentTypeText(weapon.equipType)} / {weapon.weaponType}";

        if (item is EquipmentDefinitionSO equipmentDefinition)
            return $"장비 - {GetEquipmentTypeText(equipmentDefinition.equipType)}";

        if (item is ConsumableDefinitionSO)
            return "소모품";

        return "기타 아이템";
    }

    private string BuildItemDescription(
        InventorySlotData slot,
        ItemDefinitionSO item,
        EquipmentRuntimeData equipment)
    {
        StringBuilder builder = new StringBuilder();

        if (item is not MaterialDefinitionSO && !string.IsNullOrEmpty(item.description))
            builder.Append(item.description);

        if (equipment != null)
        {
            AppendSection(builder, "능력치");
            AppendCharacterStats(builder, equipment.statModifiers);
            AppendSpecialStats(builder, equipment.specialStatModifiers);

            if (equipment.grantedTraitIds != null)
            {
                foreach (int traitId in equipment.grantedTraitIds)
                {
                    TraitDefinitionSO trait = GameDataRegistry.Instance.GetTrait(traitId);

                    if (trait != null)
                        AppendLine(builder, $"특성: {trait.traitName} ({trait.defaultAcquireGrade})");
                }
            }
        }
        else if (item is MaterialDefinitionSO)
        {
            AppendSection(builder, "재료 성질");
            AppendLine(builder, MaterialDescription(slot, false));
        }
        else if (item is ConsumableDefinitionSO consumable)
        {
            AppendSection(builder, "사용 효과");
            AppendLine(builder, GetConsumableEffectText(slot, consumable));

            string appraisal = SharedInventoryUtility.GetMonsterEssenceAppraisalText(slot);

            if (!string.IsNullOrEmpty(appraisal))
            {
                AppendSection(builder, "감정 결과");
                AppendLine(builder, appraisal);
            }
        }

        return builder.ToString();
    }

    private void AppendCharacterStats(StringBuilder builder, CharacterStats stats)
    {
        if (stats == null)
            return;

        AppendStat(builder, "근력", stats.Strength);
        AppendStat(builder, "기교", stats.Dexterity);
        AppendStat(builder, "속도", stats.Speed);
        AppendStat(builder, "지능", stats.Intelligence);
        AppendStat(builder, "지혜", stats.Wisdom);
        AppendStat(builder, "건강", stats.Health);
        AppendStat(builder, "활력", stats.Vitality);
        AppendStat(builder, "인내", stats.Endurance);
        AppendStat(builder, "HP", stats.MaxHp);
        AppendStat(builder, "지구력", stats.MaxStamina);
        AppendStat(builder, "정신력", stats.MaxMentality);
        AppendStat(builder, "물리 공격력", stats.PhysicalAttack);
        AppendStat(builder, "마법 공격력", stats.MagicalAttack);
        AppendStat(builder, "물리 방어력", stats.PhysicalDefense);
        AppendStat(builder, "마법 방어력", stats.MagicalDefense);
        AppendStat(builder, "화염 저항", stats.FireResistance);
        AppendStat(builder, "얼음 저항", stats.IceResistance);
        AppendStat(builder, "번개 저항", stats.LightningResistance);
        AppendStat(builder, "관통 저항", stats.PierceResistance);
        AppendStat(builder, "참격 저항", stats.SlashResistance);
        AppendStat(builder, "타격 저항", stats.SmashResistance);
        AppendStat(builder, "화염 특화", stats.FireAffinity);
        AppendStat(builder, "얼음 특화", stats.IceAffinity);
        AppendStat(builder, "번개 특화", stats.LightningAffinity);
        AppendStat(builder, "관통 특화", stats.PierceAffinity);
        AppendStat(builder, "참격 특화", stats.SlashAffinity);
        AppendStat(builder, "타격 특화", stats.SmashAffinity);
        AppendFloatStat(builder, "공격 속도", stats.AttackSpeed);
        AppendFloatStat(builder, "시전 속도", stats.CastSpeed);
    }

    private void AppendSpecialStats(StringBuilder builder, CharacterSpecialStats stats)
    {
        if (stats == null)
            return;

        AppendStat(builder, "치명타 확률", stats.CriticalChance);
        AppendStat(builder, "치명타 피해", stats.CriticalDamageBonus);
        AppendStat(builder, "방어 스킬 성공률", stats.DefenseSkillSuccessRateBonus);
        AppendStat(builder, "상태이상 저항", stats.StatusResistance);
        AppendStat(builder, "기본기 스킬 특화 (%)", stats.BasicSpecialization);
        AppendStat(builder, "무기술 스킬 특화 (%)", stats.WeaponArtSpecialization);
        AppendStat(builder, "검술 스킬 특화 (%)", stats.SwordsmanshipSpecialization);
        AppendStat(builder, "궁술 스킬 특화 (%)", stats.ArcherySpecialization);
        AppendStat(builder, "방패술 스킬 특화 (%)", stats.ShieldArtSpecialization);
        AppendStat(builder, "체술 스킬 특화 (%)", stats.MartialArtSpecialization);
        AppendStat(builder, "단검술 스킬 특화 (%)", stats.DaggerArtSpecialization);
        AppendStat(builder, "마법 스킬 특화 (%)", stats.MagicSpecialization);
        AppendStat(builder, "몬스터 스킬 특화 (%)", stats.MonsterSpecialization);
        AppendStat(builder, "지도 탐지 범위", stats.MapDetectionRange);
        AppendStat(builder, "골드 획득률 (%)", stats.GoldAcquisitionRateBonus);
        AppendStat(builder, "아이템 드롭률 (%)", stats.ItemDropRateBonus);
        AppendStat(builder, "이동력", stats.Movement);
        AppendStat(builder, "처치 시 HP 회복", stats.KillHpRecovery);
        AppendStat(builder, "처치 시 지구력 회복", stats.KillStaminaRecovery);
        AppendStat(builder, "처치 시 정신력 회복", stats.KillMentalityRecovery);
        AppendStat(builder, "공격·시전 속도 (%)", stats.SkillActivationSpeedBonus);
        AppendStat(builder, "개인 휴식 HP 회복 (%p)", stats.PersonalRestHpRecoveryBonus);
        AppendStat(builder, "개인 휴식 사기 회복 (%p)", stats.PersonalRestMoraleRecoveryBonus);
        AppendStat(builder, "원정대 휴식 HP 회복 (%p)", stats.PartyRestHpRecoveryBonus);
        AppendStat(builder, "원정대 휴식 사기 회복 (%p)", stats.PartyRestMoraleRecoveryBonus);
        AppendStat(builder, "최소 레벨업 상승치", stats.MinLevelUpStatGainBonus);
        AppendStat(builder, "최대 레벨업 상승치", stats.MaxLevelUpStatGainBonus);
    }

    public static string MaterialDescription(InventorySlotData slot, bool includeCraftingDetails = true)
    {
        var definition = GameDataRegistry.Instance?.GetItem(slot.itemUid) as MaterialDefinitionSO;
        var material = MaterialInstanceData.FromSlot(slot, definition);
        if (material == null) return "";
        var text = new StringBuilder($"T{material.tier} · {material.rarity}");
        foreach (var property in material.properties ?? new List<MaterialPropertyData>())
        {
            var data = GameDataRegistry.Instance.GetMaterialProperty(property.propertyId);
            int grade = Mathf.Clamp(Mathf.FloorToInt(Mathf.Log(Mathf.Max(1, property.strength), 2)), 0, 6);
            if (!includeCraftingDetails)
            {
                text.Append($"\n{(data != null ? data.propertyName : property.propertyId.ToString())} ({(TraitGrade)grade})");
                continue;
            }
            bool tolerance = data != null && (data.alchemyEffect == AlchemyPropertyEffect.Tolerance || data.alchemyEffect == AlchemyPropertyEffect.Purification);
            int amount = tolerance ? AlchemyCrafting.ToleranceValue(GameDataRegistry.Instance.alchemyRecipes.Find(r => r != null && r.isFreeAlchemy), property.strength) : property.strength;
            text.Append($"\n{(data != null ? data.propertyName : property.propertyId.ToString())} ({(TraitGrade)grade}) · {amount}{(tolerance ? " 내성" : "")}");
            if (data == null) continue;
            var favored = new List<string>();
            foreach (var affix in data.favoredAffixes ?? new List<EquipmentAffixDefinitionSO>())
                if (affix != null && !favored.Contains(affix.affixName)) favored.Add(affix.affixName);
            if (favored.Count > 0) text.Append("\n  대장 우대: " + string.Join(" · ", favored));
            foreach (var source in GameDataRegistry.Instance.materialProperties)
            {
                if (source == null) continue;
                foreach (var combination in source.forgeCombinations ?? new List<MaterialAffixCombination>())
                {
                    if (combination?.otherProperty == null || (source != data && combination.otherProperty != data)) continue;
                    var targets = new List<string>();
                    foreach (var affix in combination.affixes ?? new List<EquipmentAffixDefinitionSO>())
                        if (affix != null && !targets.Contains(affix.affixName)) targets.Add(affix.affixName);
                    if (targets.Count == 0) continue;
                    var other = source == data ? combination.otherProperty : source;
                    text.Append($"\n  + {other.propertyName} → {string.Join(" · ", targets)}");
                }
            }
        }
        if (material.properties == null || material.properties.Count == 0) text.Append("\n성질 없음");
        if (slot.craftingLocked) text.Append("\n재료 잠금: 제작·시설 강화·판매·버리기에서 보호");
        return text.ToString();
    }

    private string GetConsumableEffectText(
        InventorySlotData slot,
        ConsumableDefinitionSO consumable)
    {
        var potion = PotionEffects.Resolve(slot, consumable);
        if (potion != null) return PotionEffects.Describe(potion);
        switch (consumable.consumableType)
        {
            case ConsumableType.HealHp:
                return $"HP {consumable.hpAmount} 회복";

            case ConsumableType.RecoverStamina:
                return $"지구력 {consumable.staminaAmount} 회복";

            case ConsumableType.RecoverMentality:
                return $"정신력 {consumable.mentalityAmount} 회복";

            case ConsumableType.LearnSkill:
            {
                int skillUid = slot != null && slot.IsSkillBook()
                    ? slot.skillBookSkillUid
                    : consumable.skillUid;
                SkillDefinitionSO skill = GameDataRegistry.Instance.GetSkill(skillUid);
                return skill != null
                    ? $"스킬 습득: {skill.skillName}\n{skill.description?.Trim()}\n습득 조건: {skill.GetAcquisitionRequirementText()}"
                    : "스킬 습득";
            }

            case ConsumableType.GainTrait:
            {
                TraitDefinitionSO trait = GameDataRegistry.Instance.GetTrait(consumable.traitId);
                return trait != null ? $"특성 획득: {trait.traitName}" : "특성 획득";
            }

            default:
                return "사용 효과 없음";
        }
    }

    private string GetEquipmentTypeText(EquipmentType equipmentType)
    {
        switch (equipmentType)
        {
            case EquipmentType.Helmet: return "투구";
            case EquipmentType.Armor: return "갑옷";
            case EquipmentType.Gloves: return "장갑";
            case EquipmentType.Shoes: return "신발";
            case EquipmentType.Ring: return "반지";
            case EquipmentType.Necklace: return "목걸이";
            case EquipmentType.Weapon: return "주무기";
            case EquipmentType.SubWeapon: return "보조무기";
            default: return "장비";
        }
    }

    private void AppendSection(StringBuilder builder, string title)
    {
        if (builder.Length > 0)
            builder.Append("\n\n");

        builder.Append(title);
    }

    private void AppendLine(StringBuilder builder, string text)
    {
        if (string.IsNullOrEmpty(text))
            return;

        builder.Append('\n');
        builder.Append(text);
    }

    private void AppendStat(StringBuilder builder, string name, int value)
    {
        if (value == 0)
            return;

        AppendLine(builder, $"{name}: {(value > 0 ? "+" : "")}{value}");
    }

    private void AppendFloatStat(StringBuilder builder, string name, float value)
    {
        if (Mathf.Approximately(value, 0f))
            return;

        AppendLine(builder, $"{name}: {(value > 0f ? "+" : "")}{value:0.##}");
    }

    private void ResizeSimpleTooltipToContent(RectTransform tooltipRect)
    {
        if (tooltipText == null || tooltipText.rectTransform != tooltipRect)
            return;

        string currentText = tooltipText.text ?? "";

        if (lastSizedTooltipText == currentText)
            return;

        lastSizedTooltipText = currentText;

        float maximumWidth = Mathf.Max(minimumSimpleTooltipSize.x, maximumSimpleTooltipWidth);
        Vector2 unconstrainedSize = tooltipText.GetPreferredValues(currentText);
        float tooltipWidth = Mathf.Clamp(
            unconstrainedSize.x + simpleTooltipPadding.x,
            minimumSimpleTooltipSize.x,
            maximumWidth);

        float textWidth = Mathf.Max(1f, tooltipWidth - simpleTooltipPadding.x);
        Vector2 constrainedSize = tooltipText.GetPreferredValues(currentText, textWidth, 0f);
        float tooltipHeight = Mathf.Max(
            minimumSimpleTooltipSize.y,
            constrainedSize.y + simpleTooltipPadding.y);

        tooltipRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, tooltipWidth);
        tooltipRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, tooltipHeight);
    }

    private void ShowConcealedTooltip(Vector3 position)
    {
        SetSkillTooltipMode();

        if (skillIcon != null)
            skillIcon.texture = concealedSkillIcon;

        if (skillNameText != null)
            skillNameText.text = "은폐된 스킬";

        if (skillTypeText != null)
            skillTypeText.text = "";

        if (skillSpeedText != null)
            skillSpeedText.text = "";

        if (costText != null)
            costText.text = "";

        if (descriptionText != null)
            descriptionText.text = "정보가 은폐되어 있습니다.";

        if (tooltipText != null)
            tooltipText.text = "은폐된 스킬";

        UpdateTooltipPosition(position);

        if (activeTooltipObject != null)
            activeTooltipObject.SetActive(true);

        isTooltipActive = true;
    }

    private void ShowPartialSkillTooltip(SkillDefinitionSO skill, Vector3 position)
    {
        if (skill == null)
            return;

        SetSkillTooltipMode();

        if (skillIcon != null)
            skillIcon.texture = concealedSkillIcon;

        if (skillNameText != null)
            skillNameText.text = "부분 간파된 스킬";

        if (skillTypeText != null)
            skillTypeText.text = $"{(skill.type == SkillType.Physical ? "물리" : skill.type == SkillType.Magical ? "마법" : "혼합")} / {GetStyleText(skill.style)} 스타일";

        if (skillSpeedText != null)
            skillSpeedText.text = $"{GetSkillRangeText(skill)} / 속도: {GetSpeedRankText(skill.activationSpeed)}";

        if (costText != null)
            costText.text = $"위력: {GetPowerRankText(skill.GetTotalDamageMultiplier())}";

        if (descriptionText != null)
            descriptionText.text = "스킬명, 세부 효과를 간파하지 못했습니다.";

        UpdateTooltipPosition(position);

        if (activeTooltipObject != null)
            activeTooltipObject.SetActive(true);

        isTooltipActive = true;
    }

    private void SetSkillTooltipMode()
    {
        UpdateSkillRange(null, true, 1, true);
        activeTooltipObject = tooltipObject;
        if (activeTooltipObject != null) activeTooltipObject.transform.SetAsLastSibling();

        if (simpleTooltipObject != null && simpleTooltipObject != tooltipObject)
            simpleTooltipObject.SetActive(false);

        if (tooltipText != null)
            tooltipText.text = "";
    }

    private void SetTextTooltipMode()
    {
        UpdateSkillRange(null, true, 1, true);
        activeTooltipObject = simpleTooltipObject != null
            ? simpleTooltipObject
            : tooltipObject;

        if (tooltipObject != null && tooltipObject != activeTooltipObject)
            tooltipObject.SetActive(false);

        if (skillIcon != null)
            skillIcon.texture = null;
    }

    private void UpdateSkillRange(SkillDefinitionSO skill, bool anchorFront, int anchorLane, bool example)
    {
        if (skillRangePanel == null || tooltipObject == null)
            return;

        var root = tooltipObject.transform as RectTransform;
        if (root == null) return;
        if (skillTooltipBaseHeight < 0f) skillTooltipBaseHeight = root.rect.height;
        bool visible = skill != null && !skill.isCounterSkill && skill.targetArea != SkillTargetArea.Single;
        skillRangePanel.gameObject.SetActive(visible);
        root.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,
            skillTooltipBaseHeight + (visible ? skillRangePanel.rect.height + 12f : 0f));
        if (!visible) return;

        if (skillRangeCaption != null)
            skillRangeCaption.text = "바라보는 방향 ↑ · 금색 테두리: 지정 칸";
        for (int i = 0; i < (skillRangeCells?.Length ?? 0); i++)
        {
            int column = i % 5;
            int row = i / 5;
            int previewCell = (5 - column) * FormationUtility.LaneCount + 2 - row;
            if (skillRangeCells[i] != null)
                skillRangeCells[i].enabled = skill.CoversBattleCell(13, previewCell, false, 12);
            if (skillRangeAnchors != null && i < skillRangeAnchors.Length && skillRangeAnchors[i] != null)
                skillRangeAnchors[i].SetActive(column == 2 && row == 1);
        }
    }

    private string GetSkillTypeText(SkillDefinitionSO skill)
    {
        string typeText = skill.type == SkillType.Physical ? "물리 스킬" : "마법 스킬";
        string rangeText = GetSkillRangeText(skill);

        if (skill.isCounterSkill)
            return $"{typeText} - {rangeText} 대응 - {GetCounterActionText(skill.counterActionType)}";

        return $"{typeText} - {rangeText}";
    }

    private static string GetSkillDisplayName(SkillDefinitionSO skill)
    {
        string disciplineText = skill.discipline switch
        {
            SkillDiscipline.Basic => "기본기",
            SkillDiscipline.WeaponArt => "무기술",
            SkillDiscipline.Swordsmanship => "검술",
            SkillDiscipline.Archery => "궁술",
            SkillDiscipline.ShieldArt => "방패술",
            SkillDiscipline.MartialArt => "체술",
            SkillDiscipline.DaggerArt => "단검술",
            SkillDiscipline.Magic => "마법",
            SkillDiscipline.Monster => "몬스터",
            _ => skill.discipline.ToString()
        };

        return $"{skill.skillName} · {disciplineText}";
    }

    private string GetSkillRangeText(SkillDefinitionSO skill)
    {
        return skill.isRangedSkill ? "원거리" : "근접";
    }

    private string GetCostText(SkillDefinitionSO skill)
    {
        string text = "";

        if (skill.staminaCost != 0)
            text += $"지구력 : {skill.staminaCost} 소모";

        if (skill.mentalCost != 0)
        {
            if (!string.IsNullOrEmpty(text))
                text += " / ";

            text += $"정신력 : {skill.mentalCost} 소모";
        }

        if (string.IsNullOrEmpty(text))
            text = "소모 없음";

        return text;
    }

    private string BuildSkillDescription(SkillDefinitionSO skill)
    {
        StringBuilder text = new StringBuilder();

        if (!string.IsNullOrWhiteSpace(skill.description))
            text.Append(skill.description.Trim());
        if (skill.installedObject != null)
        {
            text.Append($"\n설치 범위: {skill.placementRange}칸 · 유지 개수: {skill.placementLimit}");
            if (skill.installedObject.hidePlacement) text.Append("\n설치 위치는 적에게 숨겨지며, 적이 식별에 성공하면 드러납니다.");
            return text.ToString();
        }
        if (!skill.isCounterSkill && skill.aimType == SkillAimType.Tile) text.Append("\n전장 안의 타일 지정 가능 · 빈 칸 포함");
        if (!skill.isCounterSkill && (skill.affectedFactions & SkillTargetFaction.Ally) != 0) text.Append("\n범위 내 아군도 피격");
        if (!skill.isCounterSkill && (!skill.allowSelfCounter || skill.allowedCounters == SkillCounterKinds.None)) text.Append("\n피격자 직접 대응 불가");
        if (!skill.isCounterSkill && skill.allowedCounters != SkillCounterKinds.All && skill.allowedCounters != SkillCounterKinds.None)
        {
            var counters = new List<string>();
            if ((skill.allowedCounters & SkillCounterKinds.Evade) != 0) counters.Add("회피");
            if ((skill.allowedCounters & SkillCounterKinds.Parry) != 0) counters.Add("패링");
            if ((skill.allowedCounters & SkillCounterKinds.Guard) != 0) counters.Add("방어");
            if ((skill.allowedCounters & SkillCounterKinds.Break) != 0) counters.Add("파훼");
            text.Append("\n허용 대응: " + string.Join(" · ", counters));
        }
        if (!skill.isCounterSkill && skill.targetArea != SkillTargetArea.Single)
        {
            bool wide = (skill.targetArea == SkillTargetArea.CustomRelative && skill.areaCells?.Count == 5 &&
                 skill.areaCells.Contains(new Vector2Int(-2, 0)) && skill.areaCells.Contains(new Vector2Int(-1, 0)) &&
                 skill.areaCells.Contains(Vector2Int.zero) && skill.areaCells.Contains(new Vector2Int(1, 0)) &&
                 skill.areaCells.Contains(new Vector2Int(2, 0)));
            text.Append(wide ? "\n범위: 대상과 좌우 2칸씩 · 최대 5칸" : "\n범위: 아래 범위도 참고");
            text.Append("\n시전자가 지정 칸을 바라보는 방향 기준 · 전장 밖은 제외");
        }
        if (!skill.isCounterSkill && (!skill.allowAllyProtection || skill.deliveryType == SkillDeliveryType.Ground || skill.allowedCounters == SkillCounterKinds.None))
            text.Append("\n다른 아군이 대신 보호할 수 없음");

        if (!skill.isCounterSkill)
        {
            AppendSectionSeparator(text);
            text.Append("공격 성능:\n");
            text.Append(skill.GetDamageSummaryText());

            float total = skill.GetTotalDamageMultiplier();

            if (total > 0f)
                text.Append(skill.targetArea != SkillTargetArea.Single && !Mathf.Approximately(skill.secondaryTargetDamageMultiplier, 1f)
                    ? $"\n지정 칸 총 위력: {Mathf.RoundToInt(total * 100f)}%"
                    : $"\n총 위력: {Mathf.RoundToInt(total * 100f)}%");
        }

        if (skill.isCounterSkill)
        {
            AppendSectionSeparator(text);

            if (skill.counterActionType == CounterActionType.Evade)
            {
                int reductionPercent = Mathf.RoundToInt(skill.minEvadeReductionRate * 100f);
                text.Append($"성공 시 최소 {reductionPercent}% 피해 감소");
            }
            else
            {
                int armorPercent = Mathf.RoundToInt(skill.successArmorAttackMultiplier * 100f);
                string armorType = skill.type == SkillType.Magical ? "마법 방어도" : "물리 방어도";
                text.Append($"성공 시 공격력의 {armorPercent}%만큼 {armorType} 획득");
            }
        }

        if (skill.actionCategory == SkillActionCategory.Displacement)
        {
            AppendSectionSeparator(text);
            text.Append("위치변경 · 근접 공격 큐의 경합 해제");
            if ((skill.aimFactions & SkillTargetFaction.Ally) != 0) text.Append("\n아군 공격 가능 · 기본 대응만 적용");
        }

        if (skill.attackEffects != null && skill.attackEffects.Count > 0)
        {
            text.Append("\n공격 효과: ");

            for (int i = 0; i < skill.attackEffects.Count; i++)
            {
                text.Append(GetAttackEffectText(skill.attackEffects[i]));

                if (i < skill.attackEffects.Count - 1)
                    text.Append(", ");
            }
        }

        if (skill.statusEffects != null && skill.statusEffects.Count > 0)
        {
            AppendSectionSeparator(text);
            text.Append("상태이상 적용:");

            foreach (StatusEffectApplyData applyData in skill.statusEffects)
            {
                if (applyData == null)
                    continue;

                StatusEffectDefinitionSO status = GameDataRegistry.Instance != null
                    ? GameDataRegistry.Instance.GetStatusEffect(applyData.statusEffectId)
                    : null;
                string statusName = status != null && !string.IsNullOrWhiteSpace(status.statusName)
                    ? status.statusName
                    : $"상태이상 {applyData.statusEffectId}";

                if (status != null && status.effectType == StatusEffectType.Knockback)
                {
                    text.Append($"\n뒤쪽 빈 칸으로 1칸 밀치기 (기본 확률 {applyData.baseChance}%, 능력치·저항 보정)");
                    text.Append("\n밀치기 성공 후 벽·전장 경계·장애물에 막히면 대상에게 흐트러짐 1중첩. 유닛과 충돌하면 양쪽에 1중첩 (면역 적용).");
                }
                else if (applyData.statusEffectId == StatusEffectProcessor.PoisonStatusId)
                    text.Append($"\n{statusName} 1 부여를 {applyData.stackAmount}회 시도 (매회 기본 확률 {applyData.baseChance}%, 능력치·저항 보정 후 12/(12+중독 수치) 적용)");
                else
                    text.Append($"\n{statusName} {applyData.stackAmount}스택 적용 (기본 확률 {applyData.baseChance}%, 능력치·저항 보정)");
            }
        }

        return text.ToString();
    }

    private static void AppendSectionSeparator(StringBuilder text)
    {
        if (text.Length > 0)
            text.Append("\n\n");
    }

    private string GetStyleText(SkillStyle style)
    {
        return style switch
        {
            SkillStyle.Strength => "힘",
            SkillStyle.Dexterity => "기교",
            SkillStyle.Speed => "속도",
            _ => "-"
        };
    }

    private string GetCounterActionText(CounterActionType type)
    {
        return type switch
        {
            CounterActionType.Evade => "회피",
            CounterActionType.Parry => "패링",
            CounterActionType.Guard => "방어",
            CounterActionType.Break => "파훼",
            _ => "-"
        };
    }

    private string GetAttackEffectText(AttackEffectType type)
    {
        return type switch
        {
            AttackEffectType.Breakthrough => "돌파",
            AttackEffectType.Crush => "압쇄 (가드 일반 성공 획득 방어도 -50%)",
            AttackEffectType.Feint => "허초 (패링 성공률 -15%p)",
            AttackEffectType.Tracking => "추적 (회피 일반 성공 피해 감소량 60% 적용)",
            _ => "-"
        };
    }

    private string GetPowerRankText(float damageMultiplier)
    {
        if (damageMultiplier >= 1.5f)
            return "고위력";

        if (damageMultiplier >= 0.9f)
            return "중위력";

        return "저위력";
    }

    private string GetSpeedRankText(float activationSpeed)
    {
        if (activationSpeed >= 1.2f)
            return "빠름";

        if (activationSpeed >= 0.9f)
            return "보통";

        return "느림";
    }
}
