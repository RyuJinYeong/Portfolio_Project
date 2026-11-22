using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class InventoryItemActionMenuUI : MonoBehaviour
{
    public RectTransform actionPanel;
    public RectTransform targetPanel;
    public RectTransform targetContent;
    public Button useOrEquipButton;
    public TMP_Text useOrEquipButtonText;
    public Button appraiseButton;
    public Button sellButton;
    public Button discardButton;
    public Button dismissButton;
    public Button targetButtonTemplate;
    public Button craftingLockButton;
    public GameObject craftingLockLabel;
    public GameObject craftingUnlockLabel;
    public GameObject craftingLockError;

    private readonly List<Button> targetButtons = new();
    private readonly List<CharacterManager> targets = new();
    private Action<CharacterManager> useOrEquipRequested;
    private Action<CharacterManager> appraiseRequested;
    private Action<CharacterManager> activeTargetAction;
    private Action sellRequested;
    private Action discardRequested;
    private Vector2 pointerLocalPosition;
    private bool actionPanelOpensRight;
    private InventorySlotData selectedSlot;

    private void Awake()
    {
        if (dismissButton != null)
            dismissButton.onClick.AddListener(Close);

        if (useOrEquipButton != null)
            useOrEquipButton.onClick.AddListener(ShowTargetPanel);

        if (appraiseButton != null)
            appraiseButton.onClick.AddListener(ShowAppraisalTargetPanel);

        if (sellButton != null)
            sellButton.onClick.AddListener(Sell);

        if (discardButton != null)
            discardButton.onClick.AddListener(Discard);
        if (craftingLockButton != null)
            craftingLockButton.onClick.AddListener(ToggleCraftingLock);
    }

    public void Open(
        InventorySlotData slot,
        IReadOnlyList<CharacterManager> availableTargets,
        bool directTargetSelection,
        bool allowSell,
        Action<CharacterManager> onUseOrEquip,
        Action<CharacterManager> onAppraise,
        Action onSell,
        Action onDiscard)
    {
        if (GreedDungeon.GetTicketTier(slot?.itemUid ?? 0) > 0 && directTargetSelection)
        {
            Close();
            GreedDungeon.OpenTicket(slot);
            return;
        }
        var session = MultiplayerSession.Instance;
        if (session?.InExpedition == true && !string.IsNullOrEmpty(slot?.ownerId) && slot.ownerId != session.LocalProfileId)
        { Close(); return; }
        ClearTargets();
        selectedSlot = slot;

        if (slot != null && slot.IsMonsterEssence() && !slot.essenceAppraised)
            directTargetSelection = false;

        if (MultiplayerSession.Instance?.IsFriendlyMatch == true ||
            MultiplayerSession.Instance?.IsFriendlyStakeLocked(slot) == true)
        {
            Close();
            return;
        }
        useOrEquipRequested = onUseOrEquip;
        appraiseRequested = onAppraise;
        activeTargetAction = null;
        sellRequested = onSell;
        discardRequested = onDiscard;

        if (availableTargets != null)
        {
            foreach (CharacterManager target in availableTargets)
            {
                if (target != null && target.character != null &&
                    (session?.InExpedition != true || string.IsNullOrEmpty(slot?.ownerId) ||
                     session.Expedition.party.Exists(p => p.ownerId == session.LocalProfileId && p.character.id == target.character.ID)))
                    targets.Add(target);
            }
        }

        ItemDefinitionSO item = slot != null && GameDataRegistry.Instance != null
            ? GameDataRegistry.Instance.GetItem(slot.itemUid)
            : null;
        bool canUseOrEquip = item is EquipmentDefinitionSO ||
                             item is ConsumableDefinitionSO;
        bool canAppraise = slot != null &&
                           slot.IsMonsterEssence() &&
                           !slot.essenceAppraised &&
                           appraiseRequested != null;
        bool canSell = allowSell && item != null && item.tradeable;
        bool canDiscard = item != null && item.deletable;
        bool protectedMaterial = item is MaterialDefinitionSO && slot.craftingLocked;
        bool canLock = item is MaterialDefinitionSO && PlayerManager.Instance?.CanManageCompany == true &&
            PlayerManager.Instance.GetCurrentPlayerData().accountStorage?.Contains(slot) == true;
        if (craftingLockButton != null) craftingLockButton.gameObject.SetActive(canLock);
        if (craftingLockLabel != null) craftingLockLabel.SetActive(!protectedMaterial);
        if (craftingUnlockLabel != null) craftingUnlockLabel.SetActive(protectedMaterial);
        if (craftingLockError != null) craftingLockError.SetActive(false);

        if (!directTargetSelection &&
            !canUseOrEquip &&
            !canAppraise &&
            !canSell &&
            !canDiscard && !canLock)
        {
            Close();
            return;
        }

        if (appraiseButton != null)
        {
            appraiseButton.gameObject.SetActive(canAppraise);
            appraiseButton.interactable = canAppraise && targets.Exists(target => target.character.IsAlive);
        }

        if (useOrEquipButton != null)
        {
            useOrEquipButton.gameObject.SetActive(canUseOrEquip);
            useOrEquipButton.interactable = canUseOrEquip && targets.Count > 0;
        }

        if (useOrEquipButtonText != null)
        {
            useOrEquipButtonText.text = item is EquipmentDefinitionSO
                ? "장착"
                : "사용";
        }

        if (sellButton != null)
        {
            sellButton.gameObject.SetActive(canSell);
            sellButton.interactable = !protectedMaterial;
        }

        if (discardButton != null)
        {
            discardButton.gameObject.SetActive(canDiscard);
            discardButton.interactable = !protectedMaterial;
        }

        gameObject.SetActive(true);
        transform.SetAsLastSibling();

        if (actionPanel != null)
            actionPanel.gameObject.SetActive(!directTargetSelection);

        if (targetPanel != null)
            targetPanel.gameObject.SetActive(false);

        Canvas.ForceUpdateCanvases();
        CachePointerPosition();

        if (directTargetSelection)
        {
            PrepareTargetButtons(
                item is EquipmentDefinitionSO ? "장착" : "사용",
                useOrEquipRequested);
            ShowTargetPanelAtPointer();
        }
        else
            PositionActionPanel();
    }

    public void Close()
    {
        ClearTargets();
        useOrEquipRequested = null;
        appraiseRequested = null;
        activeTargetAction = null;
        sellRequested = null;
        discardRequested = null;
        gameObject.SetActive(false);
    }

    private void PrepareTargetButtons(
        string actionName,
        Action<CharacterManager> targetAction)
    {
        ClearTargetButtons();
        activeTargetAction = targetAction;

        if (targetButtonTemplate == null || targetContent == null)
            return;

        foreach (CharacterManager target in targets)
        {
            if (targetAction == appraiseRequested && !target.character.IsAlive)
                continue;
            Button button = Instantiate(targetButtonTemplate, targetContent);
            button.gameObject.SetActive(true);

            TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
                label.text = $"{target.character.Name}에게 {actionName}";

            var preview = button.GetComponent<PotionTargetPreview>();
            if (preview != null)
            {
                preview.slot = targetAction == useOrEquipRequested ? selectedSlot : null;
                preview.target = target;
            }
            if (targetAction == useOrEquipRequested && selectedSlot != null &&
                GameDataRegistry.Instance.GetItem(selectedSlot.itemUid) is ConsumableDefinitionSO definition)
            {
                var potion = PotionEffects.Resolve(selectedSlot, definition);
                if (selectedSlot.IsMonsterEssence())
                {
                    button.interactable = SharedInventoryUtility.CanUseMonsterEssence(target.character, selectedSlot, out string reason);
                    if (!button.interactable && label != null)
                        label.text = $"{target.character.Name} · {reason}";
                }
                if (potion != null)
                    button.interactable = PotionEffects.CanUse(target.character, potion) &&
                        TurnManager.Instance?.IsBattleInProgress != true &&
                        (MultiplayerSession.Instance?.InExpedition != true ||
                         MultiplayerSession.Instance.Expedition?.phase == MultiplayerSession.ExpeditionPhase.Map);
            }
            CharacterManager capturedTarget = target;
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(() => InvokeTargetAction(capturedTarget));
            targetButtons.Add(button);
        }

        if (targetPanel != null)
        {
            float height = Mathf.Clamp(44f + targetButtons.Count * 36f, 80f, 300f);
            targetPanel.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
        }
    }

    private void ClearTargets()
    {
        ClearTargetButtons();
        targets.Clear();
    }

    private void ClearTargetButtons()
    {
        foreach (Button button in targetButtons)
        {
            if (button != null)
                Destroy(button.gameObject);
        }

        targetButtons.Clear();
    }

    private void ShowTargetPanel()
    {
        if (GreedDungeon.GetTicketTier(selectedSlot?.itemUid ?? 0) > 0)
        {
            var ticket = selectedSlot;
            Close();
            GreedDungeon.OpenTicket(ticket);
            return;
        }
        if (targetPanel == null || targets.Count == 0)
            return;

        PrepareTargetButtons(
            useOrEquipButtonText != null ? useOrEquipButtonText.text : "사용",
            useOrEquipRequested);
        targetPanel.gameObject.SetActive(true);
        Canvas.ForceUpdateCanvases();
        PositionTargetPanelBesideActions();
    }

    private void ShowAppraisalTargetPanel()
    {
        if (targetPanel == null || targets.Count == 0)
            return;

        PrepareTargetButtons("감정", appraiseRequested);
        targetPanel.gameObject.SetActive(true);
        Canvas.ForceUpdateCanvases();
        PositionTargetPanelBesideActions();
    }

    private void ShowTargetPanelAtPointer()
    {
        if (targetPanel == null || targets.Count == 0)
        {
            Close();
            return;
        }

        targetPanel.gameObject.SetActive(true);
        Canvas.ForceUpdateCanvases();
        PositionPanelAtPointer(targetPanel, out _);
    }

    private void InvokeTargetAction(CharacterManager target)
    {
        Action<CharacterManager> callback = activeTargetAction;
        Close();
        callback?.Invoke(target);
    }

    private void Sell()
    {
        Action callback = sellRequested;
        Close();
        callback?.Invoke();
    }

    private void ToggleCraftingLock()
    {
        var manager = PlayerManager.Instance;
        var player = manager?.GetCurrentPlayerData();
        if (manager?.CanManageCompany != true || selectedSlot == null ||
            player.accountStorage?.Contains(selectedSlot) != true ||
            GameDataRegistry.Instance?.GetItem(selectedSlot.itemUid) is not MaterialDefinitionSO ||
            MultiplayerSession.Instance?.IsFriendlyStakeLocked(selectedSlot) == true) return;
        selectedSlot.craftingLocked = !selectedSlot.craftingLocked;
        if (!manager.TrySavePlayerData())
        {
            selectedSlot.craftingLocked = !selectedSlot.craftingLocked;
            if (craftingLockLabel != null) craftingLockLabel.SetActive(false);
            if (craftingUnlockLabel != null) craftingUnlockLabel.SetActive(false);
            if (craftingLockError != null) craftingLockError.SetActive(true);
            return;
        }
        Close();
        SharedInventoryUtility.NotifyInventoryChanged();
    }

    private void Discard()
    {
        Action callback = discardRequested;
        Close();
        callback?.Invoke();
    }

    private void CachePointerPosition()
    {
        RectTransform root = transform as RectTransform;
        Canvas canvas = GetComponentInParent<Canvas>()?.rootCanvas;
        Camera eventCamera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
            ? canvas.worldCamera
            : null;

        if (root == null ||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(
                root,
                Input.mousePosition,
                eventCamera,
                out pointerLocalPosition))
        {
            pointerLocalPosition = Vector2.zero;
        }
    }

    private void PositionActionPanel()
    {
        if (actionPanel == null)
            return;

        PositionPanelAtPointer(actionPanel, out actionPanelOpensRight);
    }

    private void PositionPanelAtPointer(RectTransform panel, out bool opensRight)
    {
        RectTransform root = transform as RectTransform;

        if (root == null || panel == null)
        {
            opensRight = true;
            return;
        }

        float width = panel.rect.width;
        float height = panel.rect.height;
        Rect bounds = root.rect;
        opensRight = pointerLocalPosition.x + width <= bounds.xMax;

        panel.pivot = new Vector2(opensRight ? 0f : 1f, 1f);

        float x = Mathf.Clamp(pointerLocalPosition.x, bounds.xMin, bounds.xMax);
        float y = pointerLocalPosition.y;

        if (y - height < bounds.yMin)
            y = Mathf.Min(bounds.yMax, bounds.yMin + height);
        else
            y = Mathf.Min(y, bounds.yMax);

        panel.anchoredPosition = new Vector2(x, y);
    }

    private void PositionTargetPanelBesideActions()
    {
        RectTransform root = transform as RectTransform;

        if (root == null || actionPanel == null || targetPanel == null)
            return;

        Rect bounds = root.rect;
        float actionWidth = actionPanel.rect.width;
        float targetWidth = targetPanel.rect.width;
        float actionLeft = actionPanelOpensRight
            ? pointerLocalPosition.x
            : pointerLocalPosition.x - actionWidth;
        float actionRight = actionLeft + actionWidth;
        bool placeRight = actionRight + targetWidth <= bounds.xMax;

        targetPanel.pivot = new Vector2(placeRight ? 0f : 1f, 1f);
        float x = placeRight ? actionRight : actionLeft;
        float y = actionPanel.anchoredPosition.y;

        if (y - targetPanel.rect.height < bounds.yMin)
            y = Mathf.Min(bounds.yMax, bounds.yMin + targetPanel.rect.height);

        targetPanel.anchoredPosition = new Vector2(x, y);
    }
}
