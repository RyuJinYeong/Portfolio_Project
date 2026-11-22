using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class BattleLootPanel : MonoBehaviour
{
    public RectTransform content;
    public InventoryItemSlotUI itemPrefab;
    public Button collectAllButton;
    public Button closeButton;
    public TMP_Text titleText;
    public Text legacyTitleText;
    public BattleLootPickupMessageUI pickupMessagePrefab;

    [SerializeField] private GameObject splitLayout;
    [SerializeField] private GameObject[] singlePaneElements;
    [SerializeField] private RectTransform splitLootContent, splitBagContent;
    [SerializeField] private TMP_Text splitLootTitle, splitBagTitle;
    [SerializeField] private Button splitCollectButton, splitCloseButton;
    private bool SplitOpen => splitLayout != null && splitLayout.activeSelf;

    private readonly List<InventorySlotData> remainingLoot = new();
    private readonly List<InventoryItemSlotUI> itemViews = new();
    private Action completed;
    private bool finishing;
    private bool showingExpeditionStorage;
    private bool returnToTownAfterLoot;
    private bool preparingReturn;
    private int acquiredGold;
    private bool sharedDecisionMode;
    private bool settledRewardMode;

    public void Open(IReadOnlyList<InventorySlotData> loot, Action onCompleted)
    {
        Open(loot, 0, onCompleted);
    }

    public void Open(
        IReadOnlyList<InventorySlotData> loot,
        int gold,
        Action onCompleted,
        bool settledRewards = false)
    {
        ClearViews();
        sharedDecisionMode = false;
        settledRewardMode = settledRewards;
        remainingLoot.Clear();
        finishing = false;
        showingExpeditionStorage = false;
        preparingReturn = false;
        acquiredGold = Mathf.Max(0, gold);
        QuestRouteNode currentNode = QuestManager.Instance?.GetCurrentRouteNode();
        returnToTownAfterLoot = !settledRewardMode && currentNode != null &&
            (currentNode.type == QuestRouteNodeType.Boss ||
             currentNode.nextNodeIds == null || currentNode.nextNodeIds.Count == 0);
        completed = onCompleted;

        if (loot != null)
        {
            foreach (InventorySlotData slot in loot)
            {
                if (slot != null && slot.itemUid > 0 && slot.count > 0)
                    remainingLoot.Add(slot);
            }
        }

        collectAllButton?.onClick.RemoveAllListeners();
        collectAllButton?.onClick.AddListener(OnPrimaryButton);
        closeButton?.onClick.RemoveAllListeners();
        closeButton?.onClick.AddListener(() =>
        {
            if (settledRewardMode) OnPrimaryButton();
            else Finish(true);
        });
        if (splitCollectButton != null)
        {
            splitCollectButton.onClick.RemoveListener(OnPrimaryButton);
            splitCollectButton.onClick.AddListener(OnPrimaryButton);
        }
        if (splitCloseButton != null)
        {
            splitCloseButton.onClick.RemoveAllListeners();
            splitCloseButton.onClick.AddListener(() => Finish(true));
        }
        if (collectAllButton != null) collectAllButton.interactable = true;
        if (closeButton != null) closeButton.interactable = true;

        Transform blocker = transform.Find("BlockControl");
        if (blocker != null)
        {
            blocker.gameObject.SetActive(true);
            blocker.SetAsFirstSibling();
        }

        gameObject.SetActive(true);
        RefreshPanel();
        transform.SetAsLastSibling();
    }

    public void OpenSharedDecision(
        InventorySlotData item,
        string title,
        Action onNeed,
        Action onPass)
    {
        ClearViews();
        remainingLoot.Clear();
        sharedDecisionMode = true;
        if (splitLayout != null)
        {
            splitLayout.SetActive(false);
            foreach (var element in singlePaneElements) element.SetActive(true);
        }
        finishing = false;
        showingExpeditionStorage = false;
        preparingReturn = false;
        acquiredGold = 0;
        completed = null;

        if (item != null)
            remainingLoot.Add(item);

        collectAllButton?.onClick.RemoveAllListeners();
        collectAllButton?.onClick.AddListener(() => onNeed?.Invoke());
        closeButton?.onClick.RemoveAllListeners();
        closeButton?.onClick.AddListener(() => onPass?.Invoke());
        SetButtonText(collectAllButton, "입찰");
        SetButtonText(closeButton, "양보");
        SetTitle(title);

        Transform blocker = transform.Find("BlockControl");
        if (blocker != null)
        {
            blocker.gameObject.SetActive(true);
            blocker.SetAsFirstSibling();
        }

        gameObject.SetActive(true);
        BuildViews();
        transform.SetAsLastSibling();
    }

    public void RefreshSharedDecision(string title, bool canChoose, string selectedOption)
    {
        if (!sharedDecisionMode)
            return;

        SetTitle(title);
        if (collectAllButton != null)
        {
            collectAllButton.interactable = canChoose;
            SetButtonText(collectAllButton, selectedOption == "need" ? "입찰 선택됨" : "입찰");
        }
        if (closeButton != null)
        {
            closeButton.interactable = canChoose;
            SetButtonText(closeButton, selectedOption == "pass" ? "양보 선택됨" : "양보");
        }
    }

    public void CloseSharedDecision()
    {
        if (!sharedDecisionMode)
            return;

        sharedDecisionMode = false;
        ClearViews();
        remainingLoot.Clear();
        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    private void BuildViews()
    {
        if (content == null || itemPrefab == null)
            return;

        if (SplitOpen)
        {
            Populate(splitLootContent, remainingLoot, CollectOne);
            Populate(splitBagContent, GetDisplayedSlots(), OnExpeditionStorageItemClicked);
            return;
        }
        Populate(content, GetDisplayedSlots(), sharedDecisionMode ? null :
            showingExpeditionStorage ? (Action<InventorySlotData, int>)OnExpeditionStorageItemClicked : CollectOne);
    }

    private void Populate(RectTransform container, IReadOnlyList<InventorySlotData> slots, Action<InventorySlotData, int> onClick)
    {

        foreach (InventorySlotData slot in slots)
        {
            if (slot == null || slot.itemUid <= 0 || slot.count <= 0)
                continue;

            InventoryItemSlotUI view = Instantiate(itemPrefab, container);
            view.gameObject.SetActive(true);
            view.Bind(slot, onClick);
            itemViews.Add(view);
        }
    }

    private IReadOnlyList<InventorySlotData> GetDisplayedSlots()
    {
        if (!showingExpeditionStorage)
            return remainingLoot;

        PlayerData playerData = PlayerManager.Instance != null
            ? PlayerManager.Instance.GetCurrentPlayerData()
            : null;

        return playerData?.expeditionStorage ?? new List<InventorySlotData>();
    }

    private void CollectOne(InventorySlotData slot, int button)
    {
        if (button != (int)PointerEventData.InputButton.Left ||
            slot == null ||
            !remainingLoot.Contains(slot))
        {
            return;
        }

        if (!Collect(slot))
        {
            showingExpeditionStorage = true;
            RefreshPanel();
            return;
        }

        UIManager.Instance?.ShowItemPickup(slot);
        remainingLoot.Remove(slot);

        if (remainingLoot.Count == 0)
            Finish();
        else
            RefreshPanel();
    }

    private void OnPrimaryButton()
    {
        if (showingExpeditionStorage && !SplitOpen)
        {
            if (preparingReturn && remainingLoot.Count == 0)
            {
                Finish(true);
                return;
            }

            showingExpeditionStorage = false;
            RefreshPanel();
            return;
        }

        InventorySlotData[] loot = remainingLoot.ToArray();

        foreach (InventorySlotData slot in loot)
        {
            if (Collect(slot))
            {
                UIManager.Instance?.ShowItemPickup(slot);
                remainingLoot.Remove(slot);
            }
        }

        if (remainingLoot.Count == 0)
        {
            Finish();
            return;
        }

        showingExpeditionStorage = true;
        RefreshPanel();
    }

    private void OnExpeditionStorageItemClicked(InventorySlotData slot, int button)
    {
        PlayerData playerData = PlayerManager.Instance != null
            ? PlayerManager.Instance.GetCurrentPlayerData()
            : null;
        List<InventorySlotData> storage = SharedInventoryUtility.GetStorage(
            playerData,
            SharedInventoryType.ExpeditionStorage);

        if (storage == null || slot == null || !storage.Contains(slot))
            return;

        ItemDefinitionSO item = GameDataRegistry.Instance != null
            ? GameDataRegistry.Instance.GetItem(slot.itemUid)
            : null;
        bool directTargetSelection = button == (int)PointerEventData.InputButton.Left;

        if (button != (int)PointerEventData.InputButton.Left &&
            button != (int)PointerEventData.InputButton.Right)
        {
            return;
        }

        if (directTargetSelection &&
            item is not EquipmentDefinitionSO &&
            item is not ConsumableDefinitionSO)
        {
            return;
        }

        InventoryItemTooltipUI.Instance?.Hide();
        UIManager.Instance?.OpenInventoryItemActionMenu(
            slot,
            directTargetSelection,
            false,
            target =>
            {
                if (!UseOrEquip(target, storage, slot))
                    return;

                SharedInventoryUtility.SaveChanges(target);
                RefreshPanel();
            },
            target =>
            {
                if (!SharedInventoryUtility.AppraiseMonsterEssence(target, storage, slot))
                    return;

                SharedInventoryUtility.SaveChanges(target);
                RefreshPanel();
            },
            null,
            () =>
            {
                if (!SharedInventoryUtility.DiscardInventorySlot(storage, slot))
                    return;

                SharedInventoryUtility.SaveChanges();
                RefreshPanel();
            });
    }

    private static bool UseOrEquip(
        CharacterManager target,
        List<InventorySlotData> storage,
        InventorySlotData slot)
    {
        if (target == null || target.character == null ||
            GameDataRegistry.Instance == null)
        {
            return false;
        }

        ItemDefinitionSO item = GameDataRegistry.Instance.GetItem(slot.itemUid);

        if (item is EquipmentDefinitionSO equipment)
        {
            int slotIndex = equipment.equipType == EquipmentType.Ring
                ? GetPreferredRingSlot(target.character.EquipmentSlots)
                : 1;

            return SharedInventoryUtility.EquipFromStorage(
                target,
                storage,
                slot,
                slotIndex);
        }

        return item is ConsumableDefinitionSO &&
               SharedInventoryUtility.UseItem(target, storage, slot);
    }

    private void RefreshPanel()
    {
        ClearViews();

        PlayerData playerData = PlayerManager.Instance != null
            ? PlayerManager.Instance.GetCurrentPlayerData()
            : null;
        List<InventorySlotData> storage = SharedInventoryUtility.GetStorage(
            playerData,
            SharedInventoryType.ExpeditionStorage);
        int occupied = CountOccupiedSlots(storage) + 1;
        int capacity = SharedInventoryUtility.GetStorageCapacity(
            playerData,
            SharedInventoryType.ExpeditionStorage);
        if (!settledRewardMode && remainingLoot.Count > 0 && occupied >= capacity)
            showingExpeditionStorage = true;
        bool split = !settledRewardMode && showingExpeditionStorage && remainingLoot.Count > 0 && splitLayout != null;
        if (splitLayout != null)
        {
            splitLayout.SetActive(split);
            foreach (var element in singlePaneElements) element.SetActive(!split);
        }
        if (split)
        {
            splitLootTitle.text = $"남은 전리품  {remainingLoot.Count}개" +
                (acquiredGold > 0 ? $"  ·  +{acquiredGold:N0} G" : "");
            splitBagTitle.text = $"원정대 가방  {occupied} / {capacity}칸";
            SetButtonText(splitCloseButton, preparingReturn ? "포기하고 복귀" : "전리품 포기");
        }

        string title = showingExpeditionStorage
            ? $"원정대 보관함 {occupied}/{capacity}  ·  좌클릭 대상 선택  ·  우클릭 메뉴"
            : acquiredGold > 0
                ? $"획득 전리품 {remainingLoot.Count}개  ·  골드 +{acquiredGold:N0} G"
                : $"획득 전리품 {remainingLoot.Count}개  ·  획득할 아이템을 선택하세요";

        if (preparingReturn && showingExpeditionStorage)
        {
            string goldText = acquiredGold > 0
                ? $" · 이번 전투 골드 +{acquiredGold:N0} G"
                : string.Empty;
            title = $"복귀 준비 · 원정대 보관함 {occupied}/{capacity}{goldText}\n정수를 사용할 수 있습니다. 마을로 복귀하면 남은 정수는 빛을 잃습니다.";
        }

        SetTitle(title);

        if (collectAllButton != null)
        {
            collectAllButton.gameObject.SetActive(true);
            collectAllButton.interactable = true;
            SetButtonText(
                collectAllButton,
                showingExpeditionStorage
                    ? preparingReturn && remainingLoot.Count == 0
                        ? "마을로 복귀"
                        : "전리품으로 돌아가기"
                    : remainingLoot.Count > 0
                        ? "모두 획득"
                        : "확인");
        }

        if (closeButton != null)
        {
            closeButton.interactable = true;
            SetButtonText(
                closeButton,
                settledRewardMode ? "확인하고 닫기" : preparingReturn
                    ? remainingLoot.Count > 0 ? "남은 전리품 포기하고 복귀" : "마을로 복귀"
                    : remainingLoot.Count > 0 ? "남은 전리품 포기" : "닫기");
        }

        BuildViews();
    }

    private void SetTitle(string value)
    {
        if (titleText != null)
            titleText.text = value;
        if (legacyTitleText != null)
            legacyTitleText.text = value;
    }

    private static int CountOccupiedSlots(List<InventorySlotData> storage)
    {
        int count = 0;

        foreach (InventorySlotData slot in storage ?? new List<InventorySlotData>())
        {
            if (slot != null && slot.itemUid > 0 && slot.count > 0)
                count++;
        }

        return count;
    }

    private static void SetButtonText(Button button, string value)
    {
        if (button == null)
            return;

        TMP_Text tmp = button.GetComponentInChildren<TMP_Text>(true);
        if (tmp != null)
            tmp.text = value;

        Text legacy = button.GetComponentInChildren<Text>(true);
        if (legacy != null)
            legacy.text = value;
    }

    private bool Collect(InventorySlotData slot)
    {
        if (settledRewardMode) return true;
        PlayerData playerData = PlayerManager.Instance != null
            ? PlayerManager.Instance.GetCurrentPlayerData()
            : null;
        List<InventorySlotData> storage = SharedInventoryUtility.GetStorage(
            playerData,
            SharedInventoryType.ExpeditionStorage);

        if (!SharedInventoryUtility.AddInventorySlot(storage, slot))
            return false;

        if (slot.IsGeneratedEquipment())
            EquipmentInstanceRepository.PromoteRuntimeToPlayer(slot.equipmentInstanceId);

        if (GreedDungeon.IsActive)
            QuestManager.Instance.active.greed.pendingLoot.RemoveAll(s => s.equipmentInstanceId == slot.equipmentInstanceId);
        return true;
    }

    private static int GetPreferredRingSlot(EquipmentSlotData slots)
    {
        if (slots == null || slots.ring1Uid <= 0)
            return 1;

        return slots.ring2Uid <= 0 ? 2 : 1;
    }

    private void Finish(bool confirmReturn = false)
    {
        if (finishing)
            return;

        if (returnToTownAfterLoot && (!preparingReturn || !confirmReturn))
        {
            preparingReturn = true;
            showingExpeditionStorage = true;
            InventoryItemTooltipUI.Instance?.Hide();
            UIManager.Instance?.CloseInventoryItemActionMenu();
            SharedInventoryUtility.SaveChanges();
            RefreshPanel();
            return;
        }

        finishing = true;

        foreach (InventorySlotData slot in remainingLoot)
        {
            if (!settledRewardMode && slot != null && slot.IsGeneratedEquipment())
                EquipmentInstanceRepository.RemoveRuntime(slot.equipmentInstanceId);
        }

        remainingLoot.Clear();
        if (GreedDungeon.IsActive)
        {
            QuestManager.Instance.active.greed.pendingLoot.Clear();
            QuestManager.Instance.CompleteCurrentRouteNode();
        }
        InventoryItemTooltipUI.Instance?.Hide();
        UIManager.Instance?.CloseInventoryItemActionMenu();
        if (!settledRewardMode) SharedInventoryUtility.SaveChanges();

        Action callback = completed;
        completed = null;
        gameObject.SetActive(false);
        Destroy(gameObject);
        callback?.Invoke();
    }

    private void ClearViews()
    {
        foreach (InventoryItemSlotUI view in itemViews)
        {
            if (view == null) continue;
            view.gameObject.SetActive(false);
            Destroy(view.gameObject);
        }

        itemViews.Clear();
    }
}
