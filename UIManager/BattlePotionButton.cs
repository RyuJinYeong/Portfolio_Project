using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class BattlePotionButton : Button
{
    public RawImage potionIcon;
    public TMP_Text countLabel;
    public TMP_Text hint;
    public GameObject picker;
    public Button optionTemplate;
    public Button closeButton;
    private string selectedKey;
    private InventorySlotData selected;
    private List<InventorySlotData> lastBag;
    private int lastCount;
    private CharacterManager pressedActor;
    private CharacterManager pickerActor;
    private string pressedKey;
    private float holdUntil;
    private bool held;
    private bool refresh = true;
    private bool hovering;

    private static List<InventorySlotData> Bag => PlayerManager.Instance?.GetCurrentPlayerData()?.expeditionStorage;
    private static bool Eligible(InventorySlotData slot)
    {
        var session = MultiplayerSession.Instance;
        if (slot == null || slot.count < 1 || (session?.IsSharedBattle == true && !string.IsNullOrEmpty(slot.ownerId) && slot.ownerId != session.LocalProfileId)) return false;
        var def = GameDataRegistry.Instance?.GetItem(slot.itemUid) as ConsumableDefinitionSO;
        return def != null && (def.consumableType == ConsumableType.Potion ? slot.potion != null : def.isRecoveryPotion);
    }

    protected override void Awake()
    {
        base.Awake();
        if (!Application.isPlaying) return;
        if (closeButton != null) closeButton.onClick.AddListener(() => picker.SetActive(false));
    }
    protected override void OnEnable()
    {
        base.OnEnable();
        if (!Application.isPlaying) return;
        SharedInventoryUtility.InventoryChanged += Changed;
        refresh = true;
    }
    protected override void OnDisable()
    {
        SharedInventoryUtility.InventoryChanged -= Changed;
        if (Application.isPlaying && picker != null) picker.SetActive(false);
        pressedActor = null;
        hovering = false;
        if (Application.isPlaying && hint != null) hint.gameObject.SetActive(false);
        base.OnDisable();
    }
    private void Changed() => refresh = true;

    private void Update()
    {
        if (!Application.isPlaying) return;
        var bag = Bag;
        if (picker.activeSelf && pickerActor != TurnManager.Instance?.currentCharacter) picker.SetActive(false);
        if (refresh || bag != lastBag || (bag?.Count ?? 0) != lastCount || selected?.count == 0)
        {
            lastBag = bag;
            lastCount = bag?.Count ?? 0;
            selected = bag?.Find(s => Eligible(s) && PotionEffects.SlotKey(s) == selectedKey) ?? bag?.Find(Eligible);
            selectedKey = selected == null ? null : PotionEffects.SlotKey(selected);
            var def = selected == null ? null : GameDataRegistry.Instance.GetItem(selected.itemUid);
            potionIcon.texture = def?.icon;
            potionIcon.enabled = potionIcon.texture != null;
            countLabel.text = selected == null ? "–" : selected.count.ToString();
            refresh = false;
            if (picker.activeSelf) Populate();
        }
        if (pressedActor != null && !held && Time.unscaledTime >= holdUntil)
        {
            held = true;
            if (pressedActor == TurnManager.Instance?.currentCharacter && selected != null)
            {
                Populate();
                pickerActor = pressedActor;
                picker.SetActive(true);
            }
        }
        if (hovering && hint != null)
        {
            var actor = TurnManager.Instance?.currentCharacter;
            string message = selected == null ? "가방에 포션 없음" : TurnManager.Instance.PotionUsedThisTurn ? "이번 턴 복용 완료" :
                actor?.character.CurrentStamina < 1 ? "지구력 부족" : actor?.GetSkillQueue().Count > 0 ? "공격 예약 전 복용 가능" :
                "짧게 눌러 복용 · 지구력 1";
            hint.text = selected == null ? message : message + "  /  길게 눌러 교체";
        }
    }

    public override void OnPointerDown(PointerEventData e)
    {
        base.OnPointerDown(e);
        if (e.button != PointerEventData.InputButton.Left || !IsInteractable()) return;
        pressedActor = TurnManager.Instance?.currentCharacter;
        pressedKey = selectedKey;
        holdUntil = Time.unscaledTime + .45f;
        held = false;
    }
    public override void OnPointerExit(PointerEventData e)
    {
        base.OnPointerExit(e);
        pressedActor = null;
        hovering = false;
        if (hint != null) hint.gameObject.SetActive(false);
    }
    public override void OnPointerEnter(PointerEventData e)
    {
        base.OnPointerEnter(e);
        hovering = true;
        if (hint != null) hint.gameObject.SetActive(true);
    }
    public override void OnPointerUp(PointerEventData e)
    {
        base.OnPointerUp(e);
        var turn = TurnManager.Instance;
        var actor = pressedActor;
        pressedActor = null;
        if (!held && actor != null && Time.unscaledTime >= holdUntil && actor == turn?.currentCharacter && selected != null)
        {
            held = true;
            Populate();
            pickerActor = actor;
            picker.SetActive(true);
        }
        if (e.button != PointerEventData.InputButton.Left || held || actor == null || selected == null ||
            !IsInteractable() || !turn.CanDrinkBattlePotion(actor) || pressedKey != PotionEffects.SlotKey(selected)) return;
        var bag = Bag;
        int index = bag?.IndexOf(selected) ?? -1;
        if (index < 0 || !Eligible(selected)) return;
        var session = MultiplayerSession.Instance;
        if (session?.IsSharedBattle == true)
            session.RouteBattleCommand("drinkPotion", actor, index: index, potionKey: pressedKey);
        else if (turn.DrinkBattlePotion(actor, bag, selected)) turn.FinishFatalPotion(actor);
    }

    private void Populate()
    {
        var parent = optionTemplate.transform.parent;
        for (int i = parent.childCount - 1; i >= 0; i--)
        {
            var item = parent.GetChild(i).gameObject;
            if (item == optionTemplate.gameObject) continue;
            item.SetActive(false);
            Destroy(item);
        }
        if (Bag == null) return;
        foreach (var slot in Bag)
        {
            if (!Eligible(slot)) continue;
            var def = (ConsumableDefinitionSO)GameDataRegistry.Instance.GetItem(slot.itemUid);
            var option = Instantiate(optionTemplate, parent);
            var potion = PotionEffects.Resolve(slot, def);
            option.GetComponentInChildren<TMP_Text>(true).text =
                $"{(slot.potion?.generatedName ?? def.itemName)}  ×{slot.count}" +
                (slot.potion == null ? "" : $" · {potion.grade} · {potion.QualityText}") + "\n" + PotionEffects.Describe(potion);
            option.GetComponentInChildren<RawImage>(true).texture = def.icon;
            string key = PotionEffects.SlotKey(slot);
            option.onClick.AddListener(() => { selectedKey = key; refresh = true; picker.SetActive(false); });
            option.gameObject.SetActive(true);
        }
    }
}
