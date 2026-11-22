using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class DispatchPanel : MonoBehaviour
{
    public GameObject window;
    public TMP_Text noticeText;
    public TMP_Text headerText;
    public TMP_Text capacityText;
    public TMP_Text goldText;
    public TMP_Text detailText;
    public TMP_Text reportText;
    public TMP_Text feedbackText;
    public TMP_Text tierText;
    public TMP_Text difficultyText;
    public Button closeButton;
    public Button tierPreviousButton;
    public Button tierNextButton;
    public Button difficultyButton;
    public Button rosterPreviousButton;
    public Button rosterNextButton;
    public Button startButton;
    public Toggle repeatToggle;
    public Button returnButton;
    public Button claimButton;
    public Button cancelButton;
    public TMP_Text rosterPageText;
    public Button[] missionButtons;
    public TMP_Text[] missionTexts;
    public Button[] characterButtons;
    [SerializeField] private Color characterSelectedColor = new Color(1f, 0.82f, 0.35f, 1f);
    [SerializeField] private Color characterUnselectedColor = new Color(0.42f, 0.38f, 0.34f, 1f);
    public TMP_Text[] characterTexts;
    public RawImage[] characterPortraits;
    public Button[] reportButtons;
    public TMP_Text[] reportTexts;

    private int tier = 1;
    private int difficulty;
    private int missionIndex;
    private int rosterPage;
    private string reportId;
    private bool confirmCancel;
    private bool returnToMap;
    private readonly List<string> selected = new();
    private List<CharacterData> roster = new();
    private float nextNoticeUpdate;

    private void Awake()
    {
        closeButton.onClick.AddListener(Close);
        tierPreviousButton.onClick.AddListener(() => { tier--; Refresh(); });
        tierNextButton.onClick.AddListener(() => { tier++; Refresh(); });
        difficultyButton.onClick.AddListener(() => { difficulty = (difficulty + 1) % DispatchSettings.Current.difficulties.Count; Refresh(); });
        rosterPreviousButton.onClick.AddListener(() => { rosterPage--; Refresh(); });
        rosterNextButton.onClick.AddListener(() => { rosterPage++; Refresh(); });
        for (int i = 0; i < missionButtons.Length; i++)
        {
            int index = i;
            missionButtons[i].onClick.AddListener(() => { missionIndex = index; Refresh(); });
        }
        for (int i = 0; i < characterButtons.Length; i++)
        {
            int index = i;
            characterButtons[i].onClick.AddListener(() =>
            {
                int position = rosterPage * characterButtons.Length + index;
                if (position >= roster.Count) return;
                string id = roster[position].ID;
                if (!selected.Remove(id)) selected.Add(id);
                Refresh();
            });
        }
        for (int i = 0; i < reportButtons.Length; i++)
        {
            int index = i;
            reportButtons[i].onClick.AddListener(() =>
            {
                var records = PlayerManager.Instance.GetCurrentPlayerData().dispatches;
                if (index >= records.Count) return;
                reportId = records[index].id;
                confirmCancel = false;
                Refresh();
            });
        }
        if (repeatToggle != null)
            repeatToggle.onValueChanged.AddListener(_ => Refresh());
        startButton.onClick.AddListener(() =>
        {
            if (PlayerManager.Instance.TryStartDispatch(DispatchSettings.Current.missions[missionIndex].id,
                tier, difficulty, selected, out string message, repeatToggle != null && repeatToggle.isOn))
            {
                selected.Clear();
                if (repeatToggle != null) repeatToggle.SetIsOnWithoutNotify(false);
            }
            feedbackText.text = message;
            Refresh();
        });
        returnButton.onClick.AddListener(() => Resolve(DispatchAction.Return));
        claimButton.onClick.AddListener(() => Resolve(DispatchAction.Claim));
        cancelButton.onClick.AddListener(() =>
        {
            var report = PlayerManager.Instance.GetCurrentPlayerData().dispatches?.Find(d => d.id == reportId);
            if (report?.repeat == true)
            {
                Resolve(DispatchAction.StopRepeat);
                return;
            }
            if (!confirmCancel)
            {
                confirmCancel = true;
                feedbackText.text = "이번 회차의 비용·보상·소속감은 잃고, 완료 회차 보상은 보관됩니다. '취소 확정'을 한 번 더 눌러 주세요.";
                Refresh();
                return;
            }
            Resolve(DispatchAction.Cancel);
        });
    }

    private void Update()
    {
        if (Time.unscaledTime < nextNoticeUpdate) return;
        nextNoticeUpdate = Time.unscaledTime + 1f;
        var records = PlayerManager.Instance?.GetCurrentPlayerData()?.dispatches;
        int ready = records?.Count(d => d != null && d.Complete && !d.returned) ?? 0;
        int rewards = records?.Count(d => d != null && d.returned) ?? 0;
        noticeText.text = ready + rewards == 0 ? "" : $"파견  귀환 대기 {ready}건 · 보상 대기 {rewards}건\n마을 설정 → 자동 파견";
    }

    public void Open()
    {
        if (!PlayerManager.Instance.CanManageCompany) return;
        returnToMap = false;
        UIManager.Instance.CloseManagedWindows();
        window.SetActive(true);
        window.transform.SetAsLastSibling();
        selected.Clear();
        if (repeatToggle != null) repeatToggle.SetIsOnWithoutNotify(false);
        confirmCancel = false;
        feedbackText.text = "원정 노드 완료로 진행됩니다. 완료 후 직접 귀환해야 단원을 다시 사용할 수 있습니다.";
        if (!CharacterPoolManager.Instance.IsBuilt)
        {
            startButton.interactable = false;
            CharacterPoolManager.Instance.BuildPoolFromPlayerData(() => { if (window.activeSelf) Refresh(); });
        }
        else Refresh();
    }

    public void Close()
    {
        window.SetActive(false);
        if (returnToMap) UIManager.Instance.OpenExpeditionMap();
        else UIManager.Instance.ReturnFromFacility();
    }

    public void OpenReport(string id)
    {
        if (!PlayerManager.Instance.CanManageCompany ||
            PlayerManager.Instance.GetCurrentPlayerData()?.dispatches?.Any(d => d?.id == id) != true) return;
        Open();
        reportId = id;
        returnToMap = true;
        if (CharacterPoolManager.Instance.IsBuilt) Refresh();
    }

    private void Resolve(DispatchAction action)
    {
        PlayerManager.Instance.TryResolveDispatch(reportId, action, out string message);
        feedbackText.text = message;
        confirmCancel = false;
        Refresh();
    }

    private void Refresh()
    {
        var player = PlayerManager.Instance.GetCurrentPlayerData();
        var settings = DispatchSettings.Current;
        if (player == null || settings == null) return;
        player.dispatches ??= new List<DispatchData>();
        int maximumTier = Mathf.Clamp(QuestManager.Instance.GetMaximumAvailableQuestTier(), 1, 5);
        int facilityLevel = player.GetFacilityLevel(CompanyFacilityType.Dispatch);
        tier = Mathf.Clamp(tier, 1, maximumTier);
        var mission = settings.missions[missionIndex];
        var rank = settings.difficulties[difficulty];
        tierText.text = $"T{tier} 재료 파견";
        difficultyText.text = $"난이도: {rank.title}" + (facilityLevel < rank.facilityLevel ? $" (시설 Lv.{rank.facilityLevel})" : "");
        tierPreviousButton.interactable = tier > 1;
        tierNextButton.interactable = tier < maximumTier;
        headerText.text = $"자동 파견 · 시설 Lv.{facilityLevel}";
        if (capacityText != null) capacityText.text = $"파견 중  {player.dispatches.Count} / {player.DispatchCapacity}";
        if (goldText != null) goldText.text = $"{player.gold:N0} G";
        for (int i = 0; i < missionButtons.Length; i++)
        {
            bool exists = i < settings.missions.Count;
            missionButtons[i].gameObject.SetActive(exists);
            if (!exists) continue;
            var definition = settings.missions[i];
            missionTexts[i].text = (i == missionIndex ? "● " : "") + definition.title + $"\n최대 {definition.maximumMembers}명" +
                (facilityLevel < definition.facilityLevel ? $" · 시설 Lv.{definition.facilityLevel} 필요" : "");
            missionButtons[i].interactable = facilityLevel >= definition.facilityLevel;
        }
        roster = player.characterIds.Select(id => CharacterPoolManager.Instance.Get(id)?.character).Where(c => c != null).ToList();
        selected.RemoveAll(id => !DispatchSettings.IsAvailable(player, roster.Find(c => c.ID == id)));
        rosterPage = Mathf.Clamp(rosterPage, 0, Mathf.Max(0, (roster.Count - 1) / characterButtons.Length));
        rosterPreviousButton.interactable = rosterPage > 0;
        rosterNextButton.interactable = (rosterPage + 1) * characterButtons.Length < roster.Count;
        rosterPageText.text = $"단원 선택  {selected.Count}/{mission.maximumMembers}명 · {rosterPage + 1}/{Mathf.Max(1, (roster.Count + characterButtons.Length - 1) / characterButtons.Length)}";
        for (int i = 0; i < characterButtons.Length; i++)
        {
            int index = rosterPage * characterButtons.Length + i;
            characterButtons[i].gameObject.SetActive(index < roster.Count);
            if (index >= roster.Count) continue;
            var c = roster[index];
            if (characterPortraits != null && i < characterPortraits.Length && characterPortraits[i] != null)
            {
                characterPortraits[i].texture = c.Portrait;
                characterPortraits[i].enabled = c.Portrait != null;
            }
            bool available = DispatchSettings.IsAvailable(player, c);
            bool chosen = selected.Contains(c.ID);
            if (characterButtons[i].targetGraphic != null)
                characterButtons[i].targetGraphic.color = chosen ? characterSelectedColor : characterUnselectedColor;
            characterTexts[i].text = (chosen ? "✓ " : "") + c.Name + $"  Lv.{c.Level}\n" + (available
                ? $"전문성 {settings.Expertise(c, mission):0.0} · 수당 {Mathf.CeilToInt(MercenaryGenerator.CalculateSortiePay(c) * 0.5f)} G"
                : DispatchSettings.IsDispatched(c.ID) ? "파견 중 · 귀환 전 이용 불가" : "원정·실종·부활 대기 / 이용 불가");
            characterButtons[i].interactable = available && (chosen || selected.Count < mission.maximumMembers);
        }
        bool valid = PlayerManager.Instance.PreviewDispatch(mission.id, tier, difficulty, selected, out float score, out int cost, out string reason);
        float required = rank.expertisePerTier * tier * Mathf.Max(1f, mission.expertiseMultiplier);
        detailText.text = $"{mission.description}\n\n전문성 {score:0.0} / {required:0.0} ({score / required:P0}) · 원정 {settings.requiredNodes}노드\n" +
            $"{(repeatToggle != null && repeatToggle.isOn ? "회차당 자동 결제" : "비용")} {cost:N0} G (보급비 {rank.supplyCostPerTier * tier} + 단원별 출전비 ½)\n" +
            $"T{tier} {CategoryName(mission.primary)} {rank.primaryCount}개 확정 + " +
            (mission.additional != MaterialCategory.None
                ? $"보조 재료 {rank.secondaryCount}개 (개별 추첨)\n{CategoryName(mission.secondary)} {100 - Mathf.Clamp(mission.additionalPercent, 0, 100)}% / {CategoryName(mission.additional)} {Mathf.Clamp(mission.additionalPercent, 0, 100)}%"
                : $"{CategoryName(mission.secondary)} {rank.secondaryCount}개 확정") + "\n" +
            $"등급: Common {100-rank.uncommonPercent-rank.rarePercent}% / Uncommon {rank.uncommonPercent}% / Rare {rank.rarePercent}%\n" +
            $"추가 성과: {DispatchSettings.BonusChance(score, required):P0} 확률로 주재료 {rank.bonusCount}개\n{reason}";
        startButton.interactable = valid;
        if (!player.dispatches.Any(d => d.id == reportId)) reportId = player.dispatches.FirstOrDefault()?.id;
        for (int i = 0; i < reportButtons.Length; i++)
        {
            bool exists = i < player.dispatches.Count;
            reportButtons[i].gameObject.SetActive(exists);
            if (!exists) continue;
            var d = player.dispatches[i];
            reportTexts[i].text = (d.id == reportId ? "● " : "") + $"T{d.tier} {d.title}\n" +
                (d.returned ? "보상 수령 대기" : d.Complete ? "완료 · 귀환 대기" : $"{(d.repeat ? "반복" : "진행")} {d.progress}/{d.requiredNodes}노드");
        }
        var report = player.dispatches.Find(d => d.id == reportId);
        reportText.text = report == null ? "진행 중인 파견이 없습니다.\n\n파견 중인 단원은 원정·제작·해고·장비 변경을 할 수 없습니다.\n\n귀환 후 보상을 수령해야 파견 자리가 비워집니다." :
            string.Join(", ", report.characterNames) + $"\n출발 전문성 {report.expertise:0.0} / {report.requirement:0.0}\n" +
            (report.completedRuns > 0 ? $"누적 완료 {report.completedRuns}회\n" : "") +
            (string.IsNullOrEmpty(report.repeatStopReason) ? "" : report.repeatStopReason + "\n") +
            (report.Complete ? string.Join("\n", (report.bankedRewards ?? new List<InventorySlotData>()).Concat(report.rewards).GroupBy(s =>
                (GameDataRegistry.Instance.GetItem(s.itemUid) as MaterialDefinitionSO)?.GetDisplayName(s) ?? "재료")
                .Select(g => $"{g.Key} ×{g.Sum(s => s.count)}")) : report.repeat ? $"반복 파견 중 · 회차당 {report.cost:N0} G" : "임무 수행 중\n원정을 진행하면 함께 진행됩니다.");
        returnButton.interactable = report?.Complete == true && !report.returned;
        claimButton.interactable = report?.returned == true;
        cancelButton.interactable = report != null && !report.Complete;
        cancelButton.GetComponentInChildren<TMP_Text>().text = report?.repeat == true ? "반복 중지" : confirmCancel ? "취소 확정" : "파견 취소";
    }

    private static string CategoryName(MaterialCategory category) => category switch
    {
        MaterialCategory.Wood => "목재", MaterialCategory.Metal => "광석", MaterialCategory.Fiber => "섬유",
        MaterialCategory.Hide => "가죽", MaterialCategory.Tendon => "힘줄", MaterialCategory.Blood => "혈액",
        MaterialCategory.Herb => "약초", MaterialCategory.Stone => "석재", MaterialCategory.Crystal => "결정", _ => category.ToString()
    };
}
