using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class ExpeditionMapPanel : MonoBehaviour
{
    [Serializable]
    public class Region
    {
        public string title;
        public string[] stageKeys;
        public string[] dispatchMissionIds;
        public Button button;
        public TMP_Text label;
        public Sprite workIcon;
        public DispatchMarker[] dispatchMarkers;
        public Button moreDispatchButton;
        public TMP_Text moreDispatchLabel;
    }

    [Serializable]
    public class DispatchMarker
    {
        public Button button;
        public Image workIcon;
        public RawImage[] portraits;
        public GameObject completed;
        [NonSerialized] public string dispatchId;
    }

    public Region[] regions;
    public TMP_Text boardLabel;
    public Texture2D missingPortrait;

    public Button closeButton;
    public Button boardButton;
    public Button greedButton;
    public TMP_Text greedLabel;
    public Button mainDungeonButton;
    public Button townButton;
    public TMP_Text townLabel;
    public TMP_Text detailTitle;
    public TMP_Text detailText;
    public TMP_Text statusText;
    public Button formationButton;
    public TMP_Text formationLabel;
    public GameObject tierControls;
    public Button previousTierButton;
    public Button nextTierButton;
    public TMP_Text tierText;
    public Button[] dispatchButtons;
    public TMP_Text[] dispatchLabels;
    public TMP_Text dispatchDetailText;
    public Button dispatchDetailButton;
    public Button previousPageButton;
    public Button nextPageButton;
    public TMP_Text pageText;

    private int selectedRegion;
    private int tier = 1;
    private int page;
    private string selectedDispatchId;
    private string focusedQuestId;
    private bool hasOpened;
    private List<DispatchData> visibleDispatches = new();

    private void Awake()
    {
        closeButton.onClick.AddListener(Close);
        boardButton.onClick.AddListener(() =>
        {
            var accepted = PlayerManager.Instance.GetCurrentPlayerData()?.acceptedQuest;
            if (accepted == null) UIManager.Instance.OpenQuest();
            else SelectRegion(FindRegion(accepted.stageKey, null));
        });
        for (int i = 0; i < regions.Length; i++)
        {
            int index = i;
            regions[i].button.onClick.AddListener(() => SelectRegion(index));
            foreach (var marker in regions[i].dispatchMarkers ?? Array.Empty<DispatchMarker>())
            {
                var row = marker;
                row.button.onClick.AddListener(() =>
                {
                    selectedRegion = index;
                    selectedDispatchId = row.dispatchId;
                    page = 0;
                    Refresh();
                });
            }
            if (regions[i].moreDispatchButton != null)
                regions[i].moreDispatchButton.onClick.AddListener(() =>
                {
                    selectedRegion = index;
                    selectedDispatchId = null;
                    page = (regions[index].dispatchMarkers?.Length ?? 0) / Mathf.Max(1, dispatchButtons.Length);
                    Refresh();
                });
        }
        greedButton.onClick.AddListener(() => SelectRegion(-1));
        mainDungeonButton.onClick.AddListener(() => SelectRegion(-2));
        townButton.onClick.AddListener(() => SelectRegion(-3));
        previousTierButton.onClick.AddListener(() => { tier = Mathf.Max(1, tier - 1); Refresh(); });
        nextTierButton.onClick.AddListener(() => { tier = Mathf.Min(5, tier + 1); Refresh(); });
        formationButton.onClick.AddListener(OpenFormation);
        previousPageButton.onClick.AddListener(() => { page--; Refresh(); });
        nextPageButton.onClick.AddListener(() => { page++; Refresh(); });
        for (int i = 0; i < dispatchButtons.Length; i++)
        {
            int index = i;
            dispatchButtons[i].onClick.AddListener(() =>
            {
                int position = page * dispatchButtons.Length + index;
                if (position >= visibleDispatches.Count) return;
                selectedDispatchId = visibleDispatches[position].id;
                Refresh();
            });
        }
        dispatchDetailButton.onClick.AddListener(() =>
        {
            if (PlayerManager.Instance.GetCurrentPlayerData()?.dispatches?.Any(d => d?.id == selectedDispatchId) != true)
            {
                Refresh();
                return;
            }
            UIManager.Instance.settingsPanel.dispatchPanel.OpenReport(selectedDispatchId);
        });
    }

    public void Open()
    {
        if (!PlayerManager.Instance.CanManageCompany) return;
        var accepted = PlayerManager.Instance.GetCurrentPlayerData().acceptedQuest;
        if (accepted != null && (!hasOpened || focusedQuestId != accepted.id))
            selectedRegion = FindRegion(accepted.stageKey, null);
        focusedQuestId = accepted?.id;
        hasOpened = true;
        gameObject.SetActive(true);
        transform.SetAsLastSibling();
        Refresh();
    }

    public void Close()
    {
        gameObject.SetActive(false);
        UIManager.Instance?.ReturnToTownCameraWhenIdle();
    }

    private void SelectRegion(int index)
    {
        selectedRegion = index;
        page = 0;
        selectedDispatchId = null;
        Refresh();
    }

    private int FindRegion(string stageKey, DispatchData dispatch)
    {
        string missionId = dispatch?.missionId;
        if (dispatch != null && string.IsNullOrEmpty(missionId))
            missionId = DispatchSettings.Current?.missions?.Find(m => m != null && m.title == dispatch.title)?.id;
        for (int i = 0; i < regions.Length; i++)
            if (dispatch == null ? regions[i].stageKeys?.Contains(stageKey) == true :
                regions[i].dispatchMissionIds?.Contains(missionId) == true) return i;
        return -4;
    }

    private void Refresh()
    {
        var player = PlayerManager.Instance.GetCurrentPlayerData();
        if (player == null || regions == null || regions.Length == 0) return;
        var records = player.dispatches?.Where(d => d != null).ToList() ?? new List<DispatchData>();
        var accepted = player.acceptedQuest;
        int questRegion = accepted == null ? -1 : FindRegion(accepted.stageKey, null);
        if (boardLabel != null) boardLabel.text = accepted == null ? "의뢰 찾기" : "수락 의뢰 보기";
        for (int i = 0; i < regions.Length; i++)
        {
            var region = regions[i];
            var dispatches = records.Where(d => !d.returned && FindRegion(null, d) == i).ToList();
            region.label.text = (selectedRegion == i ? "● " : "") + (questRegion == i ? "수락 의뢰" : "");
            var markers = region.dispatchMarkers ?? Array.Empty<DispatchMarker>();
            for (int m = 0; m < markers.Length; m++)
            {
                var marker = markers[m];
                bool visible = m < dispatches.Count;
                marker.button.gameObject.SetActive(visible);
                marker.dispatchId = visible ? dispatches[m].id : null;
                if (!visible) continue;
                var dispatch = dispatches[m];
                marker.workIcon.sprite = region.workIcon;
                marker.completed.SetActive(dispatch.Complete);
                var hint = marker.button.GetComponent<IconTooltipHandler>();
                if (hint != null) hint.tooltipDescription = $"T{dispatch.tier} {dispatch.title}\n" +
                    (dispatch.Complete ? "완료 · 귀환 대기" : $"진행 {dispatch.progress}/{dispatch.requiredNodes}노드");
                for (int member = 0; member < marker.portraits.Length; member++)
                {
                    var portrait = marker.portraits[member];
                    bool occupied = member < (dispatch.characterIds?.Count ?? 0);
                    portrait.gameObject.SetActive(occupied);
                    if (!occupied) { portrait.texture = null; continue; }
                    var character = CharacterPoolManager.Instance?.Get(dispatch.characterIds[member])?.character;
                    portrait.texture = character?.Portrait != null ? character.Portrait : missingPortrait;
                    var tooltip = portrait.GetComponent<IconTooltipHandler>();
                    if (tooltip != null) tooltip.tooltipDescription = member < (dispatch.characterNames?.Count ?? 0)
                        ? dispatch.characterNames[member] : "파견 단원";
                }
            }
            int remaining = Mathf.Max(0, dispatches.Count - markers.Length);
            if (region.moreDispatchButton != null) region.moreDispatchButton.gameObject.SetActive(remaining > 0);
            if (region.moreDispatchLabel != null) region.moreDispatchLabel.text = $"+{remaining}건";
        }
        int ticketCount = player.accountStorage?.Where(s => s != null && GreedDungeon.GetTicketTier(s.itemUid) > 0)
            .Sum(s => Mathf.Max(0, s.count)) ?? 0;
        greedLabel.text = (selectedRegion == -1 ? "● " : "") + $"열쇠 {ticketCount}개";
        townLabel.text = (selectedRegion == -3 ? "● " : "") + (records.Any(d => d.returned) ? $"보상 대기 {records.Count(d => d.returned)}건" : "");
        int unmapped = records.Count(d => !d.returned && FindRegion(null, d) == -4);
        if (unmapped > 0) townLabel.text += $"\n위치 미등록 {unmapped}건";
        tierControls.SetActive(selectedRegion == -1);
        formationButton.interactable = false;
        formationLabel.text = "파티 편성";
        statusText.text = "목적지를 선택한 뒤 파티를 편성하세요.";

        if (selectedRegion == -1)
        {
            int keys = player.accountStorage?.Where(s => s != null && s.itemUid == GreedDungeon.GetTicketUid(tier))
                .Sum(s => Mathf.Max(0, s.count)) ?? 0;
            bool available = GameDataRegistry.Instance != null && GreedDungeon.Pool(tier).Count > 0 && GreedDungeon.AvailableStages(tier).Count > 0;
            detailTitle.text = $"탐욕던전 T{tier}";
            tierText.text = $"T{tier} · 열쇠 {keys}개";
            previousTierButton.interactable = tier > 1;
            nextTierButton.interactable = tier < 5;
            detailText.text = $"T{tier} 장비 탐색\n입장: T{tier} 이하 단원 (Lv.{ProgressionRules.GetQuestTierMaximumLevel(tier)} 이하)\n\n" +
                "열쇠 1개는 실제 출발할 때 소모됩니다.\n경험치·특성 보상 없음\n실패 시 전원 생환, 획득 장비 일부 소실";
            formationButton.interactable = available && keys > 0;
            statusText.text = !available ? "이 티어의 장비·몬스터 풀이 아직 준비되지 않았습니다." :
                keys <= 0 ? "용병단 창고에 해당 티어의 열쇠가 필요합니다." : "열쇠와 단원 입장 조건은 출발 시 다시 확인합니다.";
        }
        else if (selectedRegion == -2)
        {
            detailTitle.text = "고대 성채";
            detailText.text = "아직 개방되지 않은 지역입니다.";
            statusText.text = "현재 출발할 수 없는 목적지입니다.";
        }
        else if (selectedRegion == -3)
        {
            detailTitle.text = "용병단";
            detailText.text = "귀환한 파견의 보상을 확인할 수 있습니다.\n원정 의뢰는 게시판에서 수락하세요.";
        }
        else
        {
            if (selectedRegion != -4) selectedRegion = Mathf.Clamp(selectedRegion, 0, regions.Length - 1);
            detailTitle.text = selectedRegion == -4 ? "의뢰 목적지" : regions[selectedRegion].title;
            bool hasQuest = accepted != null && questRegion == selectedRegion;
            detailText.text = hasQuest ? $"{accepted.title}\nT{accepted.tier} · " +
                (accepted.difficulty == QuestDifficulty.Easy ? "쉬움" : accepted.difficulty == QuestDifficulty.Hard ? "어려움" : "보통") +
                $"\n권장 Lv.{accepted.recommendedLevel} · 권장 {accepted.recommendedPartySize}명\n\n" +
                (accepted.isRescueQuest ? "실종된 원정대원을 구출합니다." : "수락한 의뢰입니다. 파티를 편성한 뒤 출발하세요.") :
                "이 지역에 수락한 의뢰가 없습니다.\n의뢰 게시판에서 먼저 수락하세요.";
            formationButton.interactable = hasQuest;
            if (selectedRegion == -4) statusText.text = "지도 위치가 등록되지 않은 목적지입니다.";
        }
        if (MultiplayerSession.Instance?.HasSavedExpedition == true)
        {
            formationButton.interactable = false;
            statusText.text = "보관된 공동 원정을 재개하거나 포기한 뒤 새 원정을 출발할 수 있습니다.";
        }
        if (!PlayerManager.Instance.CanManageCompany)
        {
            formationButton.interactable = false;
            statusText.text = "마을에서 대기방을 나간 뒤 출발할 수 있습니다.";
        }

        visibleDispatches = records.Where(d => selectedRegion == -3 ? d.returned || FindRegion(null, d) == -4 :
            (selectedRegion >= 0 || selectedRegion == -4) && !d.returned && FindRegion(null, d) == selectedRegion).ToList();
        int pages = Mathf.Max(1, Mathf.CeilToInt(visibleDispatches.Count / (float)dispatchButtons.Length));
        page = Mathf.Clamp(page, 0, pages - 1);
        pageText.text = $"지역 파견 {visibleDispatches.Count}건 · {page + 1}/{pages}";
        previousPageButton.interactable = page > 0;
        nextPageButton.interactable = page + 1 < pages;
        if (!visibleDispatches.Any(d => d.id == selectedDispatchId))
            selectedDispatchId = visibleDispatches.Skip(page * dispatchButtons.Length).FirstOrDefault()?.id;
        for (int i = 0; i < dispatchButtons.Length; i++)
        {
            int position = page * dispatchButtons.Length + i;
            dispatchButtons[i].gameObject.SetActive(position < visibleDispatches.Count);
            if (position >= visibleDispatches.Count) continue;
            var record = visibleDispatches[position];
            dispatchLabels[i].text = (record.id == selectedDispatchId ? "● " : "") + $"T{record.tier} {record.title} · {record.characterIds?.Count ?? 0}명\n" +
                (record.returned ? "보상 수령 대기" : record.Complete ? "완료 · 귀환 대기" : $"진행 {record.progress}/{record.requiredNodes}노드");
        }
        var selected = visibleDispatches.Find(d => d.id == selectedDispatchId);
        dispatchDetailText.text = selected == null ? "이 지역에 진행 중인 파견이 없습니다." :
            string.Join(", ", selected.characterNames ?? new List<string>()) + "\n" +
            (selected.returned ? "단원 귀환 완료 · 보상을 수령하세요." : selected.Complete ? "귀환 처리 후 단원을 다시 이용할 수 있습니다." : "임무 수행 중 · 원정 노드를 완료하면 진행됩니다.");
        dispatchDetailButton.interactable = selected != null && PlayerManager.Instance.CanManageCompany;
    }

    private void OpenFormation()
    {
        Refresh();
        if (!formationButton.interactable || UIManager.Instance.partyFormationPanel == null) return;
        var player = PlayerManager.Instance.GetCurrentPlayerData();
        QuestDef quest = selectedRegion == -1 ? QuestManager.Instance.CreateGreedQuest(tier) : player.acceptedQuest;
        if (quest == null)
        {
            statusText.text = "출발할 의뢰를 찾을 수 없습니다. 목적지를 다시 확인하세요.";
            return;
        }
        if (selectedRegion == -1 && !PlayerManager.Instance.TrySavePlayerData())
        {
            statusText.text = "목적지를 저장하지 못했습니다. 다시 시도해 주세요.";
            return;
        }
        UIManager.Instance.CloseManagedWindows();
        UIManager.Instance.partyFormationPanel.OpenFromMap(quest);
    }
}
