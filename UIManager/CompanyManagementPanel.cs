using TMPro;
using UnityEngine;
using UnityEngine.UI;
using System.Linq;

public class CompanyManagementPanel : MonoBehaviour
{
    public TMP_InputField companyNameInput;
    public TMP_Text goldText;
    public TMP_Text rosterText;
    public TMP_Text[] facilityTexts;
    public Button[] facilityButtons;
    public TMP_Text selectedTitle;
    public TMP_Text descriptionText;
    public TMP_Text currentText;
    public TMP_Text nextText;
    public TMP_Text costText;
    public TMP_Text feedbackText;
    public Button upgradeButton;
    public Button renameButton;
    public Button closeButton;
    public Button goalButton;
    public TMP_Text upgradeReasonText;
    [System.Serializable]
    public class ReputationView
    {
        public QuestIssuer issuer;
        public Button button;
        public GameObject details;
        public TMP_Text name, progress, detailName, detailProgress, currentSupply, nextSupply, pointsRequirement, questsRequirement;
        public Image progressFill, detailProgressFill;
    }
    public GameObject facilitiesTab, reputationTab;
    public Button facilitiesTabButton, reputationTabButton;
    public ReputationView[] reputationViews;
    private CompanyFacilityType selected;
    private int selectedInstitution;

    private void Awake()
    {
        for (int i = 0; i < facilityButtons.Length; i++)
        {
            int index = i;
            facilityButtons[i].onClick.AddListener(() => { selected = (CompanyFacilityType)index; Refresh(); });
        }
        upgradeButton.onClick.AddListener(Upgrade);
        renameButton.onClick.AddListener(Rename);
        closeButton.onClick.AddListener(Close);
        facilitiesTabButton?.onClick.AddListener(() =>
        {
            facilitiesTab.SetActive(true); reputationTab.SetActive(false);
            facilitiesTabButton.interactable = false; reputationTabButton.interactable = true;
        });
        reputationTabButton?.onClick.AddListener(() =>
        {
            facilitiesTab.SetActive(false); reputationTab.SetActive(true);
            facilitiesTabButton.interactable = true; reputationTabButton.interactable = false;
            RefreshReputation();
        });
        for (int i = 0; i < (reputationViews?.Length ?? 0); i++)
        {
            int index = i;
            reputationViews[i].button.onClick.AddListener(() => { selectedInstitution = index; RefreshReputation(); });
        }
        goalButton?.onClick.AddListener(() =>
        {
            PlayerManager.Instance.GetCurrentPlayerData().facilityGoal = (int)selected;
            PlayerManager.Instance.SavePlayerDataToPlayFab();
            feedbackText.text = "귀환 보고서에 표시할 강화 목표를 지정했습니다.";
            Refresh();
        });
    }

    private void OnEnable()
    {
        PlayerData player = PlayerManager.Instance.GetCurrentPlayerData();
        companyNameInput.SetTextWithoutNotify(player?.playerName ?? "");
        feedbackText.text = "";
        Refresh();
        RefreshReputation();
    }

    private void RefreshReputation()
    {
        var settings = CompanyFacilitySettings.Current;
        if (settings == null || reputationViews == null) return;
        for (int i = 0; i < reputationViews.Length; i++)
        {
            var view = reputationViews[i];
            int level = settings.GetReputation(view.issuer, out int points, out var quests);
            string name = view.issuer switch
            {
                QuestIssuer.WarriorGuild => "전사 길드", QuestIssuer.SwordDojo => "검술 도장",
                QuestIssuer.HunterGuild => "사냥꾼 길드", QuestIssuer.MageTower => "마법사 탑",
                QuestIssuer.TownCouncil => "마을 의회", _ => "도적 길드"
            };
            view.name.text = $"{name}  Lv.{level}";
            view.detailName.text = $"{name}  ·  신뢰도 Lv.{level}";
            view.details.SetActive(i == selectedInstitution);
            view.button.interactable = i != selectedInstitution;
            bool maximum = level >= (settings.reputationLevels?.Length ?? 0);
            var next = maximum ? null : settings.reputationLevels[level];
            view.progress.text = maximum ? $"{points} · 최고 레벨" : $"{points} / {next.points}";
            view.detailProgress.text = view.progress.text;
            float progress = maximum ? 1 : Mathf.Clamp01(points / (float)Mathf.Max(1, next.points));
            view.progressFill.rectTransform.localScale = view.detailProgressFill.rectTransform.localScale = new Vector3(progress, 1, 1);
            var supplies = settings.institutionSupplies ?? System.Array.Empty<CompanyFacilitySettings.InstitutionSupply>();
            string Describe(CompanyFacilitySettings.InstitutionSupply s) => $"{settings.SupplyName(s)} {s.stock}{(s.skillUid > 0 ? "권" : "개")}   {s.price:N0} G";
            var current = supplies.Where(s => s.issuer == view.issuer && s.level <= level).Select(Describe).ToArray();
            var upcoming = supplies.Where(s => s.issuer == view.issuer && s.level == level + 1).Select(Describe).ToArray();
            view.currentSupply.text = current.Length > 0 ? string.Join("\n", current) : "기본 판매 품목 이용 가능";
            view.nextSupply.text = maximum ? "모든 납품 품목 해금" : upcoming.Length > 0 ? string.Join("\n", upcoming) : "추가 납품 없음";
            view.pointsRequirement.text = maximum ? "최고 레벨" : $"신뢰도 {points} / {next.points}";
            view.questsRequirement.text = maximum ? $"완료 의뢰 {quests.Count}건" :
                $"T{next.questTier} 이상 완료 {quests.Count(q => q.tier >= next.questTier)} / {next.questCount}건";
        }
    }

    public void Open()
    {
        if (!PlayerManager.Instance.CanManageCompany) return;
        UIManager.Instance?.CloseManagedWindows();
        gameObject.SetActive(true);
        transform.SetAsLastSibling();
        UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(closeButton.gameObject);
    }

    public void Close()
    {
        gameObject.SetActive(false);
        UIManager.Instance?.ReturnFromFacility();
    }

    private void Upgrade()
    {
        PlayerData player = PlayerManager.Instance.GetCurrentPlayerData();
        var previous = CompanyFacilitySettings.Current.GetLevel(selected, player.GetFacilityLevel(selected));
        bool upgraded = PlayerManager.Instance.TryUpgradeFacility(selected, out string message);
        if (upgraded)
        {
            var next = CompanyFacilitySettings.Current.GetLevel(selected, player.GetFacilityLevel(selected));
            message += $" · {previous.capacity} → {next.capacity}";
            if (selected == CompanyFacilityType.QuestOffice || selected == CompanyFacilityType.Recruitment)
                message += " (목록 수는 다음 갱신부터)";
        }
        feedbackText.text = message;
        Refresh();
    }

    private void Rename()
    {
        PlayerManager.Instance.TryRenameCompany(companyNameInput.text, out string message);
        feedbackText.text = message;
        companyNameInput.SetTextWithoutNotify(PlayerManager.Instance.GetCurrentPlayerData().playerName);
    }

    private void Refresh()
    {
        PlayerData player = PlayerManager.Instance.GetCurrentPlayerData();
        if (player == null) return;
        CompanyFacilitySettings settings = CompanyFacilitySettings.Current;
        goldText.text = $"보유 골드  {player.gold:N0} G";
        rosterText.text = $"보유 단원  {player.characterIds.Count} / {player.CharacterCapacity}명";
        for (int i = 0; i < facilityTexts.Length; i++)
        {
            var type = (CompanyFacilityType)i;
            int level = player.GetFacilityLevel(type);
            var facility = settings.facilities[i];
            bool maximum = level >= facility.levels.Length;
            facilityTexts[i].text = $"{facility.title}   Lv.{level}\n" +
                Describe(type, settings.GetLevel(type, level)) + "\n" +
                (maximum ? "최고 레벨" : $"강화 비용  {Cost(settings.GetLevel(type, level + 1))}");
            facilityButtons[i].interactable = type != selected;
        }
        int currentLevel = player.GetFacilityLevel(selected);
        var definition = settings.facilities[(int)selected];
        bool max = currentLevel >= definition.levels.Length;
        var next = settings.GetLevel(selected, currentLevel + 1);
        selectedTitle.text = definition.title;
        descriptionText.text = definition.description;
        currentText.text = $"현재  Lv.{currentLevel}\n\n{Describe(selected, settings.GetLevel(selected, currentLevel))}";
        nextText.text = max ? "최고 레벨에 도달했습니다." : $"강화 후  Lv.{currentLevel + 1}\n\n{Describe(selected, next)}";
        long materialCount = 0;
        if (player.accountStorage != null)
            foreach (var slot in player.accountStorage)
                if (slot != null && slot.itemUid == next.materialUid && slot.count > 0 && !slot.craftingLocked &&
                    (slot.material?.properties == null || slot.material.properties.Count == 0))
                    materialCount += slot.count;
        if (selected == CompanyFacilityType.SupplyPouch)
        {
            currentText.text += $"\n잔여 보급품  {player.supplies}/{player.SupplyCapacity}";
            if (!max) nextText.text += $"\n출발 시 충전비  {settings.CalculateSupplyRefillCost(player.supplies, next.capacity):N0} G\n잔여량 유지 · 다음 출발 때 유료 충전";
        }
        bool supplyLocked = selected == CompanyFacilityType.SupplyPouch && PlayerManager.Instance.SharedCheckpoint != null &&
            PlayerManager.Instance.SharedCheckpoint.friendly == null;
        costText.text = max ? "추가 강화 없음" : $"강화 비용  {Cost(next)}" +
            (next.materialCount > 0 ? $"\n창고 재료 보유량  {materialCount:N0}" : "");
        upgradeButton.interactable = !max && !supplyLocked && PlayerManager.Instance.CanManageCompany &&
            player.gold >= next.goldCost && materialCount >= next.materialCount;
        renameButton.interactable = PlayerManager.Instance.CanManageCompany;
        if (upgradeReasonText != null)
            upgradeReasonText.text = supplyLocked ? "보관 원정을 마무리한 뒤 강화할 수 있습니다." : max ? "최고 레벨입니다." : !PlayerManager.Instance.CanManageCompany
                ? "마을에서 강화할 수 있습니다." :
                (player.gold < next.goldCost ? $"골드 {next.goldCost - player.gold:N0} G 부족  " : "") +
                (materialCount < next.materialCount ? $"재료 {next.materialCount - materialCount:N0}개 부족" : "") +
                (player.gold >= next.goldCost && materialCount >= next.materialCount ? "강화 가능" : "");
        if (goalButton != null)
        {
            goalButton.interactable = !max && player.facilityGoal != (int)selected;
            var label = goalButton.GetComponentInChildren<TMP_Text>(true);
            if (label != null) label.text = player.facilityGoal == (int)selected ? "현재 강화 목표" : "강화 목표 지정";
        }
    }

    private static string Describe(CompanyFacilityType type, CompanyFacilitySettings.Level level)
    {
        switch (type)
        {
            case CompanyFacilityType.ExpeditionBag: return $"가방 {level.capacity}칸 · 일반 물품 {level.capacity - 1}칸";
            case CompanyFacilityType.SupplyPouch: return $"최대 보급량  {level.capacity} · 1당 {CompanyFacilitySettings.Current.supplyUnitPrice} G";
            case CompanyFacilityType.Dispatch:
                int index = System.Array.IndexOf(CompanyFacilitySettings.Current.facilities[(int)type].levels, level);
                return $"동시 파견  {level.capacity}건\n" + (index >= 3 ? "토벌 포함 전체 의뢰 · 어려움까지" :
                    index >= 1 ? "벌목·채굴·채집·사냥 · 보통까지" : "벌목·채굴·채집 · 쉬움");
            case CompanyFacilityType.Storage: return $"용병단 창고  {level.capacity}칸";
            case CompanyFacilityType.Quarters: return $"보유 가능한 단원  {level.capacity}명";
            case CompanyFacilityType.QuestOffice: return $"의뢰 목록  {level.capacity}개\n즐겨찾기  {level.reservationLimit}개";
            default: return $"고용 후보  {level.capacity}명\n계약금 할인  {level.discountPercent}%";
        }
    }

    private static string Cost(CompanyFacilitySettings.Level level)
    {
        string value = $"{level.goldCost:N0} G";
        if (level.materialCount > 0)
        {
            ItemDefinitionSO item = GameDataRegistry.Instance.GetItem(level.materialUid);
            value += $" + {(item != null ? item.itemName : "재료")} {level.materialCount}개";
        }
        return value;
    }
}
