using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class ExpeditionReportPanel : MonoBehaviour
{
    public GameObject window;
    public TMP_Text titleText;
    public TMP_Text goldText;
    public TMP_Text itemsText;
    public TMP_Text pendingText;
    public TMP_Text goalText;
    public Button closeButton;
    public Button previousPageButton;
    public Button nextPageButton;
    public TMP_Text pageText;
    public Button collectButton;
    public RawImage[] depositedIcons, remainingIcons;
    public TMP_Text[] depositedLabels, remainingLabels;
    private int page;

    private void Awake()
    {
        closeButton.onClick.AddListener(() => window.SetActive(false));
        previousPageButton.onClick.AddListener(() => { page--; Refresh(); });
        nextPageButton.onClick.AddListener(() => { page++; Refresh(); });
        collectButton.onClick.AddListener(() =>
        {
            if (!PlayerManager.Instance.CanManageCompany) return;
            PlayerData player = PlayerManager.Instance.GetCurrentPlayerData();
            int moved = SharedInventoryUtility.TransferExpeditionToCompany(player);
            int gold = QuestManager.Instance.ClaimCompletedRewards(player);
            PlayerManager.Instance.SavePlayerDataToPlayFab();
            Refresh();
            goalText.text = $"추가 회수 · 원정 창고 {moved}개 / 의뢰 보수 {gold:N0} G. 보관한 물품은 용병단 창고에서 확인하세요.";
        });
    }

    private void Update()
    {
        PlayerData player = PlayerManager.Instance.GetCurrentPlayerData();
        if (player?.expeditionReport?.unread == true && player.expeditionReport.finished &&
            player.currentStage == "Town" && MultiplayerSession.Instance?.Connected != true &&
            MultiplayerSession.Instance?.InExpedition != true && !window.activeSelf)
            Open();
    }

    public void Open()
    {
        PlayerData player = PlayerManager.Instance.GetCurrentPlayerData();
        if (player?.expeditionReport?.finished != true) return;
        page = 0;
        Refresh();
        window.SetActive(true);
        transform.SetAsLastSibling();
        UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(closeButton.gameObject);
        player.expeditionReport.unread = false;
        PlayerManager.Instance.SavePlayerDataToPlayFab();
    }

    private void Refresh()
    {
        PlayerData player = PlayerManager.Instance.GetCurrentPlayerData();
        ExpeditionReportData report = player.expeditionReport;
        titleText.text = $"귀환 보고서 · {report.title}\n<size=24>{report.outcome}</size>";
        long net = (long)report.endGold - report.startGold;
        long other = net - report.battleGold - report.questGold + report.sortiePay + report.supplyCost;
        goldText.text = $"전투 골드  +{report.battleGold:N0} G\n수령 의뢰 보수  +{report.questGold:N0} G\n" +
            $"출전 수당 -{report.sortiePay:N0} G · 보급 충전 -{report.supplyCost:N0} G\n기타 획득·소비  {other:+#,0;-#,0;0} G\n" +
            $"<size=80%>반입 여비 {report.travelGold:N0} G · 회수 자금 {report.returnedGold:N0} G</size>\n" +
            $"실제 골드 증감  {net:+#,0;-#,0;0} G\n귀환 시 보유  {report.endGold:N0} G";
        bool cards = depositedLabels?.Length > 0 && remainingLabels?.Length == depositedLabels.Length;
        int pageSize = cards ? depositedLabels.Length : 9;
        int pages = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(report.depositedItems.Count, report.remainingItems.Count) / (float)pageSize));
        page = Mathf.Clamp(page, 0, pages - 1);
        int start = page * pageSize;
        itemsText.text = "창고에 보관한 물품\n\n" + (report.depositedItems.Count == 0 ? "없음" :
            string.Join("\n", report.depositedItems.GetRange(Mathf.Min(start, report.depositedItems.Count), Mathf.Clamp(report.depositedItems.Count - start, 0, 9))));
        pendingText.text = "귀환 당시 원정 창고 잔여\n\n" + (report.remainingItems.Count == 0 ? "없음" :
            string.Join("\n", report.remainingItems.GetRange(Mathf.Min(start, report.remainingItems.Count), Mathf.Clamp(report.remainingItems.Count - start, 0, 9))));
        if (cards)
        {
            itemsText.text = report.depositedItems.Count == 0 ? "창고에 보관한 물품 · 없음" : "창고에 보관한 물품";
            pendingText.text = report.remainingItems.Count == 0 ? "귀환 당시 원정 창고 · 없음" : "귀환 당시 원정 창고";
            for (int column = 0; column < 2; column++)
            {
                var labels = column == 0 ? depositedLabels : remainingLabels;
                var icons = column == 0 ? depositedIcons : remainingIcons;
                var entries = column == 0 ? report.depositedItems : report.remainingItems;
                var uids = column == 0 ? report.depositedItemUids : report.remainingItemUids;
                for (int i = 0; i < labels.Length; i++)
                {
                    int index = start + i;
                    labels[i].transform.parent.gameObject.SetActive(index < entries.Count);
                    if (index >= entries.Count) continue;
                    labels[i].text = entries[index].Replace(" ×", "  ") + (entries[index].Contains(" ×") ? "개" : "");
                    var item = uids != null && index < uids.Count ? GameDataRegistry.Instance.GetItem(uids[index]) : null;
                    icons[i].texture = item?.icon;
                    icons[i].enabled = item?.icon != null;
                }
            }
        }
        int pendingRewards = QuestManager.Instance.completed.FindAll(entry => entry.status == QuestStatus.CompletedPendingReward).Count;
        int remaining = player.expeditionStorage?.FindAll(slot => slot != null && slot.count > 0).Count ?? 0;
        if (cards) pendingText.text += $"  ·  미수령 보수 {pendingRewards}건 / 잔여 {remaining}칸";
        else pendingText.text += $"\n\n현재 미수령 의뢰 보상  {pendingRewards}건\n현재 원정 창고 잔여  {remaining}칸\n빈 공간 확보 후 [남은 물품 회수]를 누르세요.";
        collectButton.interactable = PlayerManager.Instance.CanManageCompany && (pendingRewards > 0 || remaining > 0);
        pageText.text = $"{page + 1} / {pages}";
        pageText.gameObject.SetActive(pages > 1);
        previousPageButton.gameObject.SetActive(pages > 1);
        nextPageButton.gameObject.SetActive(pages > 1);
        previousPageButton.interactable = page > 0;
        nextPageButton.interactable = page < pages - 1;
        goalText.text = "용병단 관리에서 다음 강화 목표를 지정할 수 있습니다.";
        if (player.facilityGoal >= 0 && player.facilityGoal < CompanyFacilitySettings.Current.facilities.Length)
        {
            var type = (CompanyFacilityType)player.facilityGoal;
            var definition = CompanyFacilitySettings.Current.facilities[player.facilityGoal];
            int level = player.GetFacilityLevel(type);
            var next = CompanyFacilitySettings.Current.GetLevel(type, level + 1);
            goalText.text = level >= definition.levels.Length ? $"강화 목표 달성 · {definition.title} 최고 레벨" :
                $"강화 목표 · {definition.title} Lv.{level + 1}  |  " +
                (player.gold < next.goldCost ? $"골드 {next.goldCost - player.gold:N0} G 더 필요" : "필요 골드 확보") +
                (next.materialCount > 0 ? " · 재료 조건은 시설 창에서 확인" : "");
        }
    }
}
