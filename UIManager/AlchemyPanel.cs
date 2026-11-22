using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class AlchemyPanel : MonoBehaviour
{
    public CraftingWindowUI window;
    public RawImage[] ingredientIcons;
    public IconTooltipHandler[] ingredientTooltips;
    public TMP_Text[] categoryCounts;
    public Button[] recipeButtons;
    public TMP_Text[] recipeTexts;
    public Button[] ingredientButtons;
    public TMP_Text[] ingredientTexts;
    public Button crafterButton;
    public TMP_Text crafterText;
    public GameObject crafterSelection;
    public Button[] crafterButtons;
    public TMP_Text[] crafterTexts;
    public Button crafterPreviousButton, crafterNextButton, crafterCloseButton;
    public TMP_Text crafterPageText, crafterEmptyText;
    public TMP_Text resultText;
    public TMP_Text feedbackText;
    public TMP_Text goldText;
    public Button craftButton;
    public Button closeButton;
    public Button[] removeButtons;
    public TMP_InputField[] quantityInputs;
    public Button previousButton, nextButton, clearButton;
    public TMP_Text pageText, propertyText, capacityText;
    private AlchemyRecipeSO recipe;
    private CharacterData crafter;
    private List<CharacterData> crafters = new();
    private int crafterPage;
    private readonly Dictionary<InventorySlotData, int> selected = new();
    private List<InventorySlotData> materials = new();
    private int page;
    private bool initialized;

    private void Awake()
    {
        for (int i = 0; i < ingredientButtons.Length; i++)
        {
            int index = i;
            ingredientButtons[i].onClick.AddListener(() => ChangeAmount(index, 1));
            if (removeButtons != null && i < removeButtons.Length) removeButtons[i].onClick.AddListener(() => ChangeAmount(index, -1));
            if (quantityInputs != null && i < quantityInputs.Length) quantityInputs[i].onEndEdit.AddListener(value => SetAmount(index, value));
        }
        previousButton?.onClick.AddListener(() => { page--; Refresh(); });
        nextButton?.onClick.AddListener(() => { page++; Refresh(); });
        clearButton?.onClick.AddListener(() => { selected.Clear(); Refresh(); });
        crafterButton.onClick.AddListener(CycleCrafter);
        for (int i = 0; i < (crafterButtons?.Length ?? 0); i++)
        {
            int index = i;
            crafterButtons[i].onClick.AddListener(() =>
            {
                int selectedIndex = crafterPage * crafterButtons.Length + index;
                if (selectedIndex >= crafters.Count) return;
                crafter = crafters[selectedIndex];
                crafterSelection.SetActive(false);
                Refresh();
            });
        }
        crafterPreviousButton?.onClick.AddListener(() => { crafterPage--; Refresh(); });
        crafterNextButton?.onClick.AddListener(() => { crafterPage++; Refresh(); });
        crafterCloseButton?.onClick.AddListener(() => crafterSelection.SetActive(false));
        if (window == null) closeButton.onClick.AddListener(Close);
        craftButton.onClick.AddListener(Craft);
    }

    private void OnEnable() => SharedInventoryUtility.InventoryChanged += Refresh;
    private void OnDisable()
    {
        SharedInventoryUtility.InventoryChanged -= Refresh;
        if (crafterSelection != null) crafterSelection.SetActive(false);
    }

    public void Open()
    {
        if (PlayerManager.Instance?.CanManageCompany != true) return;
        if (window != null && window.gameObject.activeSelf && initialized)
        {
            window.Show(true);
            Refresh();
            return;
        }
        if (window == null || !window.gameObject.activeSelf) UIManager.Instance.CloseManagedWindows();
        initialized = true;
        recipe = GameDataRegistry.Instance.alchemyRecipes.Find(r => r != null && r.isFreeAlchemy);
        selected.Clear(); page = 0; crafter = null;
        if (window != null) window.Show(true);
        else { gameObject.SetActive(true); transform.SetAsLastSibling(); }
        feedbackText.text = "재료 클릭 +1 / 화살표 -1 / 수량 직접 입력. 재료에 마우스를 올리면 성질을 확인합니다.";
        if (crafterSelection != null) crafterSelection.SetActive(false);
        Refresh();
    }

    public void Close()
    {
        if (window != null) { window.Close(); return; }
        gameObject.SetActive(false);
        UIManager.Instance?.ReturnFromFacility();
    }

    private void CycleCrafter()
    {
        crafterPage = 0;
        if (crafterSelection != null) crafterSelection.SetActive(true);
        Refresh();
    }

    private void ChangeAmount(int row, int difference)
    {
        int index = page * ingredientButtons.Length + row;
        if (index < 0 || index >= materials.Count) return;
        selected.TryGetValue(materials[index], out int amount);
        SetAmount(row, ((long)amount + difference).ToString());
    }

    private void SetAmount(int row, string value)
    {
        int index = page * ingredientButtons.Length + row;
        if (index < 0 || index >= materials.Count || !long.TryParse(value, out long number)) { Refresh(); return; }
        var slot = materials[index];
        int amount = (int)System.Math.Max(0, System.Math.Min(slot.count, number));
        if (amount == 0) selected.Remove(slot); else selected[slot] = amount;
        Refresh();
    }

    private void Craft()
    {
        if (AlchemyCrafting.TryCraft(PlayerManager.Instance.GetCurrentPlayerData(), crafter, recipe, selected, out string message)) selected.Clear();
        feedbackText.text = message;
        Refresh();
    }

    private void Refresh()
    {
        var player = PlayerManager.Instance?.GetCurrentPlayerData();
        if (player == null || GameDataRegistry.Instance == null) return;
        bool Allowed(InventorySlotData slot) => slot != null && slot.count > 0 && !slot.craftingLocked &&
            MultiplayerSession.Instance?.IsFriendlyStakeLocked(slot) != true &&
            GameDataRegistry.Instance.GetItem(slot.itemUid) is MaterialDefinitionSO material &&
            (material.materialCategory == MaterialCategory.Blood || material.materialCategory == MaterialCategory.Herb ||
             material.materialCategory == MaterialCategory.Catalyst || material.materialCategory == MaterialCategory.Solvent);
        materials = player.accountStorage.Where(Allowed).OrderByDescending(s =>
            ((MaterialDefinitionSO)GameDataRegistry.Instance.GetItem(s.itemUid)).materialCategory).ThenBy(s => s.itemUid).ToList();
        foreach (var slot in selected.Keys.ToList())
            if (!materials.Contains(slot)) selected.Remove(slot);
            else selected[slot] = Mathf.Min(selected[slot], slot.count);
        int qualityGrade = 0;
        crafters = (player.characterIds ?? new List<string>()).Distinct()
            .Select(id => CharacterPoolManager.Instance?.Get(id)?.character)
            .Where(c => c?.OriginBaseStats != null && DispatchSettings.IsAvailable(player, c)).ToList();
        if (crafters.Count > 0 && AlchemyCrafting.Preview(recipe, selected, crafters[0], out var minimum, out _, out _, out _, out _))
            qualityGrade = (int)minimum.grade;
        crafters = crafters.OrderByDescending(c => AlchemyCrafting.GetQualityBias(c, qualityGrade))
            .ThenBy(c => c.Name).ThenBy(c => c.ID).ToList();
        if (crafter == null || !crafters.Contains(crafter)) crafter = crafters.FirstOrDefault();
        if (crafterSelection != null && crafterButtons?.Length > 0)
        {
            int crafterPages = Mathf.Max(1, Mathf.CeilToInt(crafters.Count / (float)crafterButtons.Length));
            crafterPage = Mathf.Clamp(crafterPage, 0, crafterPages - 1);
            crafterPageText.text = $"{crafterPage + 1} / {crafterPages}";
            crafterEmptyText.gameObject.SetActive(crafters.Count == 0);
            crafterPreviousButton.interactable = crafterPage > 0;
            crafterNextButton.interactable = crafterPage + 1 < crafterPages;
            for (int i = 0; i < crafterButtons.Length; i++)
            {
                int index = crafterPage * crafterButtons.Length + i;
                var entry = index < crafters.Count ? crafters[index] : null;
                crafterButtons[i].gameObject.SetActive(entry != null);
                if (entry == null) continue;
                crafterTexts[i].text = $"{entry.Name} · 제작 적합도 {AlchemyCrafting.GetQualityBias(entry, qualityGrade) * 100f:0.0}\n" +
                    $"{(entry.HasTraitFlag(TraitSpecialFlag.Alchemist) ? "연금술사" : "연금술사 특성 없음")}{(entry == crafter ? " · 선택됨" : "")}";
                crafterButtons[i].interactable = PlayerManager.Instance.CanManageCompany;
            }
        }
        crafterButton.interactable = PlayerManager.Instance.CanManageCompany;
        int pages = Mathf.Max(1, Mathf.CeilToInt(materials.Count / (float)ingredientButtons.Length));
        page = Mathf.Clamp(page, 0, pages - 1);
        if (pageText != null) pageText.text = $"창고 재료 {page + 1}/{pages}";
        if (previousButton != null) previousButton.interactable = page > 0;
        if (nextButton != null) nextButton.interactable = page + 1 < pages;
        for (int i = 0; i < ingredientButtons.Length; i++)
        {
            int index = page * ingredientButtons.Length + i;
            var slot = index < materials.Count ? materials[index] : null;
            ingredientButtons[i].gameObject.SetActive(slot != null);
            if (removeButtons != null && i < removeButtons.Length) removeButtons[i].gameObject.SetActive(slot != null);
            if (quantityInputs != null && i < quantityInputs.Length) quantityInputs[i].gameObject.SetActive(slot != null);
            if (slot == null) continue;
            selected.TryGetValue(slot, out int amount);
            ingredientTexts[i].text = $"{((MaterialDefinitionSO)GameDataRegistry.Instance.GetItem(slot.itemUid)).GetDisplayName(slot)} · {amount}/{slot.count}개\n" + TooltipManager.MaterialDescription(slot, false);
            if (ingredientTooltips != null && i < ingredientTooltips.Length)
            {
                ingredientTooltips[i].tooltipDescription = TooltipManager.MaterialDescription(slot, false);
                ingredientTexts[i].text = ((MaterialDefinitionSO)GameDataRegistry.Instance.GetItem(slot.itemUid)).GetDisplayName(slot);
            }
            if (ingredientIcons != null && i < ingredientIcons.Length) { ingredientIcons[i].texture = GameDataRegistry.Instance.GetItem(slot.itemUid).icon; ingredientIcons[i].enabled = ingredientIcons[i].texture != null; }
            ingredientButtons[i].interactable = PlayerManager.Instance.CanManageCompany && amount < slot.count;
            if (removeButtons != null && i < removeButtons.Length) removeButtons[i].interactable = amount > 0;
            if (quantityInputs != null && i < quantityInputs.Length) quantityInputs[i].SetTextWithoutNotify(amount.ToString());
        }
        long Count(MaterialCategory category) => selected.Where(e => ((MaterialDefinitionSO)GameDataRegistry.Instance.GetItem(e.Key.itemUid)).materialCategory == category).Sum(e => (long)e.Value);
        long water = Count(MaterialCategory.Solvent);
        var categories = new[] { MaterialCategory.Solvent, MaterialCategory.Catalyst, MaterialCategory.Blood, MaterialCategory.Herb };
        var names = new[] { "용매", "촉매", "혈액", "약초" };
        for (int i = 0; i < (categoryCounts?.Length ?? 0) && i < categories.Length; i++)
            categoryCounts[i].text = $"{names[i]}\n{Count(categories[i])}개";
        if (capacityText != null) capacityText.text = $"용매 {water}병 → 생산 {water}개\n혈액 {Count(MaterialCategory.Blood)}/{water} · 약초 {Count(MaterialCategory.Herb)}/{water} · 촉매 {Count(MaterialCategory.Catalyst)}/{water} (최소 1)";
        goldText.text = $"보유 골드 {player.gold:N0} G";
        crafterText.text = crafter == null ? "제작자 없음" : $"{crafter.Name} · {(crafter.HasTraitFlag(TraitSpecialFlag.Alchemist) ? "연금술사" : "일반 단원")}\n기본 지능 {crafter.OriginBaseStats.Intelligence} · 지혜 {crafter.OriginBaseStats.Wisdom} · 클릭하여 변경";
        bool valid = AlchemyCrafting.Preview(recipe, selected, crafter, out _, out _, out int bottles, out string report, out string message);
        if (propertyText != null) propertyText.text = report;
        resultText.text = message;
        craftButton.interactable = valid && PlayerManager.Instance.CanManageCompany && player.gold >= (long)recipe.goldCost * bottles;
    }
}
