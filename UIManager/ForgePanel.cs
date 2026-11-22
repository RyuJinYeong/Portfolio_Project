using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class ForgePanel : MonoBehaviour
{
    public CraftingWindowUI window;
    public RawImage[] recipeIcons, materialIcons, requirementIcons;
    public TMP_Text[] requirementCounts;
    public Button[] requirementButtons;
    public RawImage resultIcon;
    public TMP_Text recipeEmptyText;
    public TMP_InputField recipeSearch;
    public Button clearSearchButton;
    public IconTooltipHandler[] materialTooltips;
    public TMP_Text[] materialAmounts;
    public GameObject[] recipeSelection, requirementSelection, requirementPlus;
    public Button[] recipeButtons;
    public TMP_Text[] recipeTexts;
    public Button[] materialButtons;
    public TMP_Text[] materialTexts;
    public Button recipePreviousButton, recipeNextButton, materialPreviousButton, materialNextButton;
    public Button requirementButton, clearButton, crafterButton, learnButton, craftButton, closeButton;
    public TMP_Text recipePageText, materialPageText, requirementText, crafterText, resultText, feedbackText, goldText;
    public GameObject crafterSelection;
    public Button[] crafterButtons;
    public TMP_Text[] crafterTexts;
    public Button crafterPreviousButton, crafterNextButton, crafterCloseButton;
    public TMP_Text crafterPageText, crafterEmptyText;
    private readonly List<List<InventorySlotData>> selected = new();
    private List<EquipmentDefinitionSO> recipes = new();
    private List<InventorySlotData> materials = new();
    private EquipmentDefinitionSO recipe;
    private CharacterData crafter;
    private List<CharacterData> crafters = new();
    private int crafterPage;
    private int recipePage, materialPage, requirementIndex;
    private bool initialized;

    private void Awake()
    {
        recipeSearch?.onValueChanged.AddListener(_ => { recipePage = 0; Refresh(); });
        clearSearchButton?.onClick.AddListener(() => recipeSearch.text = "");
        for (int i = 0; i < recipeButtons.Length; i++)
        {
            int index = i;
            recipeButtons[i].onClick.AddListener(() => SelectRecipe(recipePage * recipeButtons.Length + index));
        }
        for (int i = 0; i < materialButtons.Length; i++)
        {
            int index = i;
            materialButtons[i].onClick.AddListener(() => SelectMaterial(materialPage * materialButtons.Length + index));
        }
        recipePreviousButton.onClick.AddListener(() => { recipePage--; Refresh(); });
        recipeNextButton.onClick.AddListener(() => { recipePage++; Refresh(); });
        materialPreviousButton.onClick.AddListener(() => { materialPage--; Refresh(); });
        materialNextButton.onClick.AddListener(() => { materialPage++; Refresh(); });
        requirementButton.onClick.AddListener(() =>
        {
            if (selected.Count == 0) return;
            requirementIndex = (requirementIndex + 1) % selected.Count;
            materialPage = 0;
            Refresh();
        });
        clearButton.onClick.AddListener(() => { if (selected.Count > 0) selected[requirementIndex].Clear(); Refresh(); });
        crafterButton.onClick.AddListener(() => { crafterPage = 0; crafterSelection.SetActive(true); Refresh(); });
        for (int i = 0; i < crafterButtons.Length; i++)
        {
            int index = i;
            crafterButtons[i].onClick.AddListener(() => SelectCrafter(crafterPage * crafterButtons.Length + index));
        }
        crafterPreviousButton.onClick.AddListener(() => { crafterPage--; Refresh(); });
        crafterNextButton.onClick.AddListener(() => { crafterPage++; Refresh(); });
        crafterCloseButton.onClick.AddListener(() => crafterSelection.SetActive(false));
        learnButton?.onClick.AddListener(Learn);
        for (int i = 0; i < (requirementButtons?.Length ?? 0); i++)
        {
            int index = i;
            requirementButtons[i].onClick.AddListener(() => { if (index < selected.Count) { requirementIndex = index; materialPage = 0; Refresh(); } });
        }
        craftButton.onClick.AddListener(Craft);
        if (window == null) closeButton.onClick.AddListener(Close);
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
            window.Show(false);
            Refresh();
            return;
        }
        if (window == null || !window.gameObject.activeSelf) UIManager.Instance.CloseManagedWindows();
        initialized = true;
        recipeSearch?.SetTextWithoutNotify("");
        recipes = GameDataRegistry.Instance.items.OfType<EquipmentDefinitionSO>()
            .Where(e => e.canCraft && !e.isUnique && PlayerManager.Instance.GetCurrentPlayerData().learnedEquipmentRecipes?.Contains(e.uid) == true)
            .OrderBy(e => e.tier).ThenBy(e => e.uid).ToList();
        recipePage = 0;
        crafter = null;
        recipe = null;
        selected.Clear();
        crafterSelection.SetActive(false);
        if (window != null) window.Show(false);
        else { gameObject.SetActive(true); transform.SetAsLastSibling(); }
        feedbackText.text = "재료 슬롯 선택 후 창고 재료를 눌러 배정합니다. 재료에 마우스를 올리면 성질을 확인합니다.";
        SelectRecipe(0);
    }

    public void Close()
    {
        if (window != null) { window.Close(); return; }
        gameObject.SetActive(false);
        UIManager.Instance?.ReturnFromFacility();
    }

    private void SelectRecipe(int index)
    {
        recipe = index >= 0 && index < recipes.Count ? recipes[index] : null;
        selected.Clear();
        if (recipe?.craftingMaterials != null)
            foreach (var requirement in recipe.craftingMaterials) selected.Add(new List<InventorySlotData>());
        requirementIndex = materialPage = 0;
        Refresh();
    }

    private void SelectMaterial(int index)
    {
        if (recipe == null || selected.Count == 0 || index < 0 || index >= materials.Count) return;
        var slot = materials[index];
        if (selected[requirementIndex].Count < recipe.craftingMaterials[requirementIndex].count &&
            selected.Sum(batch => batch.Count(s => ReferenceEquals(s, slot))) < slot.count)
            selected[requirementIndex].Add(slot);
        Refresh();
    }

    private void SelectCrafter(int index)
    {
        if (index < 0 || index >= crafters.Count) return;
        crafter = crafters[index];
        crafterSelection.SetActive(false);
        Refresh();
    }

    private InventorySlotData RecipeBook(PlayerData player) => recipe == null ? null : player.accountStorage.FirstOrDefault(slot =>
        slot != null && slot.count > 0 && !slot.craftingLocked && MultiplayerSession.Instance?.IsFriendlyStakeLocked(slot) != true &&
        GameDataRegistry.Instance.GetItem(slot.itemUid) is ConsumableDefinitionSO item &&
        item.consumableType == ConsumableType.LearnEquipmentRecipe && item.recipeEquipment == recipe);

    private void Learn()
    {
        var player = PlayerManager.Instance.GetCurrentPlayerData();
        ForgeCrafting.TryLearnRecipe(player, player.accountStorage, RecipeBook(player), out string message);
        feedbackText.text = message;
        Refresh();
    }

    private void Craft()
    {
        if (ForgeCrafting.TryCraft(PlayerManager.Instance.GetCurrentPlayerData(), crafter, recipe, selected, out string message))
            foreach (var batch in selected) batch.Clear();
        feedbackText.text = message;
        Refresh();
    }

    private void Refresh()
    {
        string RequirementName(CraftingMaterialRequirement entry) => entry?.material != null ? entry.material.itemName : entry?.allowedCategories switch
        {
            MaterialCategory.Metal => "금속",
            MaterialCategory.Wood => "목재",
            MaterialCategory.Hide => "가죽",
            MaterialCategory.Fiber => "섬유",
            MaterialCategory.Tendon => "힘줄",
            MaterialCategory.Crystal => "결정",
            MaterialCategory.Blood => "혈액",
            MaterialCategory.Herb => "약초",
            MaterialCategory.Catalyst => "촉매",
            MaterialCategory.Stone => "석재",
            _ => entry?.allowedCategories.ToString() ?? "재료"
        };
        var player = PlayerManager.Instance?.GetCurrentPlayerData();
        if (player == null) return;
        recipes = GameDataRegistry.Instance.items.OfType<EquipmentDefinitionSO>()
            .Where(e => e.canCraft && !e.isUnique && player.learnedEquipmentRecipes?.Contains(e.uid) == true)
            .Where(e => recipeSearch == null || string.IsNullOrWhiteSpace(recipeSearch.text) ||
                e.itemName.IndexOf(recipeSearch.text.Trim(), System.StringComparison.OrdinalIgnoreCase) >= 0)
            .OrderBy(e => e.tier).ThenBy(e => e.uid).ToList();
        if (clearSearchButton != null) clearSearchButton.gameObject.SetActive(!string.IsNullOrEmpty(recipeSearch?.text));
        if (recipe != null && !recipes.Contains(recipe))
        {
            recipe = null;
            selected.Clear();
            requirementIndex = materialPage = 0;
        }
        if (recipeEmptyText != null)
        {
            recipeEmptyText.gameObject.SetActive(recipes.Count == 0);
            recipeEmptyText.text = string.IsNullOrWhiteSpace(recipeSearch?.text) ? "습득한 제작법이 없습니다.\n창고에서 레시피를 사용하세요." : "검색 결과가 없습니다.";
        }
        bool allowed = PlayerManager.Instance.CanManageCompany;
        crafters = (player.characterIds ?? new List<string>()).Distinct()
            .Select(id => CharacterPoolManager.Instance?.Get(id)?.character)
            .Where(c => c?.FinalStats != null && DispatchSettings.IsAvailable(player, c))
            .OrderByDescending(c => ForgeCrafting.GetQualityBias(c, recipe?.tier ?? 1))
            .ThenBy(c => c.Name).ThenBy(c => c.ID).ToList();
        if (crafter != null && !crafters.Contains(crafter)) crafter = null;
        int crafterPages = Mathf.Max(1, Mathf.CeilToInt(crafters.Count / (float)crafterButtons.Length));
        crafterPage = Mathf.Clamp(crafterPage, 0, crafterPages - 1);
        crafterPageText.text = $"{crafterPage + 1} / {crafterPages}";
        crafterEmptyText.gameObject.SetActive(crafters.Count == 0);
        crafterPreviousButton.interactable = allowed && crafterPage > 0;
        crafterNextButton.interactable = allowed && crafterPage + 1 < crafterPages;
        crafterButton.interactable = allowed;
        for (int i = 0; i < crafterButtons.Length; i++)
        {
            int index = crafterPage * crafterButtons.Length + i;
            var entry = index < crafters.Count ? crafters[index] : null;
            crafterButtons[i].gameObject.SetActive(entry != null);
            if (entry == null) continue;
            crafterTexts[i].text = $"{entry.Name} · 제작 적합도 {ForgeCrafting.GetQualityBias(entry, recipe?.tier ?? 1) * 100f:0.0}\n" +
                $"{(entry.HasTraitFlag(TraitSpecialFlag.Blacksmith) ? "대장장이" : "대장장이 특성 없음")}{(entry == crafter ? " · 선택됨" : "")}";
            crafterButtons[i].interactable = allowed;
        }
        int recipePages = Mathf.Max(1, Mathf.CeilToInt(recipes.Count / (float)recipeButtons.Length));
        recipePage = Mathf.Clamp(recipePage, 0, recipePages - 1);
        recipePageText.text = $"{recipePage + 1} / {recipePages}";
        recipePreviousButton.interactable = recipePage > 0;
        recipeNextButton.interactable = recipePage + 1 < recipePages;
        for (int i = 0; i < recipeButtons.Length; i++)
        {
            int index = recipePage * recipeButtons.Length + i;
            var entry = index < recipes.Count ? recipes[index] : null;
            recipeButtons[i].gameObject.SetActive(entry != null);
            if (entry == null) continue;
            recipeTexts[i].text = $"{entry.itemName}\nT{entry.tier} · {entry.craftingGoldCost:N0} G";
            if (recipeIcons != null && i < recipeIcons.Length) { recipeIcons[i].texture = entry.icon; recipeIcons[i].enabled = entry.icon != null; }
            recipeButtons[i].interactable = entry != recipe;
            if (recipeSelection != null && i < recipeSelection.Length) recipeSelection[i].SetActive(entry == recipe);
        }
        goldText.text = $"보유 골드 {player.gold:N0} G";
        crafterText.text = crafter == null ? "제작자 선택\n보유 단원 목록 열기" : $"제작자: {crafter.Name}\n" +
            $"{(crafter.HasTraitFlag(TraitSpecialFlag.Blacksmith) ? "대장장이 · " : "")}클릭하여 변경";
        if (learnButton != null) learnButton.gameObject.SetActive(false);
        if (resultIcon != null) { resultIcon.texture = recipe?.icon; resultIcon.enabled = resultIcon.texture != null; }
        for (int i = 0; i < (requirementButtons?.Length ?? 0); i++)
        {
            bool exists = i < selected.Count;
            requirementButtons[i].gameObject.SetActive(exists);
            if (!exists) continue;
            var needed = recipe.craftingMaterials[i];
            requirementButtons[i].interactable = i != requirementIndex;
            if (requirementSelection != null && i < requirementSelection.Length) requirementSelection[i].SetActive(i == requirementIndex);
            if (requirementPlus != null && i < requirementPlus.Length && requirementPlus[i] != null) requirementPlus[i].SetActive(i + 1 < Mathf.Min(selected.Count, requirementButtons.Length));
            requirementCounts[i].text = $"{RequirementName(needed)}\n{selected[i].Count}/{needed.count}";
            requirementIcons[i].texture = needed.material?.icon;
            requirementIcons[i].enabled = requirementIcons[i].texture != null;
        }
        var requirement = selected.Count > 0 ? recipe.craftingMaterials[requirementIndex] : null;
        requirementButton.interactable = selected.Count > 1;
        clearButton.interactable = selected.Count > 0 && selected[requirementIndex].Count > 0;
        requirementText.text = requirement == null ? "필요 재료 없음" :
            $"재료 {requirementIndex + 1}/{selected.Count} · {RequirementName(requirement)}\n" +
            $"최소 T{requirement.minTier} · {requirement.minRarity} · {selected[requirementIndex].Count}/{requirement.count}개" +
            (window == null ? "\n클릭하여 다음 재료 항목" : "");
        materials = requirement == null ? new List<InventorySlotData>() : player.accountStorage.Where(slot => slot != null &&
            !slot.craftingLocked && MultiplayerSession.Instance?.IsFriendlyStakeLocked(slot) != true && AlchemyCrafting.Matches(slot, requirement)).ToList();
        int materialPages = Mathf.Max(1, Mathf.CeilToInt(materials.Count / (float)materialButtons.Length));
        materialPage = Mathf.Clamp(materialPage, 0, materialPages - 1);
        materialPageText.text = $"{materialPage + 1} / {materialPages}";
        materialPreviousButton.interactable = materialPage > 0;
        materialNextButton.interactable = materialPage + 1 < materialPages;
        for (int i = 0; i < materialButtons.Length; i++)
        {
            int index = materialPage * materialButtons.Length + i;
            var slot = index < materials.Count ? materials[index] : null;
            materialButtons[i].gameObject.SetActive(slot != null);
            if (slot == null) continue;
            int used = selected.Sum(batch => batch.Count(s => ReferenceEquals(s, slot)));
            materialTexts[i].text = $"{((MaterialDefinitionSO)GameDataRegistry.Instance.GetItem(slot.itemUid)).GetDisplayName(slot)} · 배정 {used}/{slot.count}\n" + TooltipManager.MaterialDescription(slot, false);
            if (materialTooltips != null && i < materialTooltips.Length)
            {
                materialTooltips[i].tooltipDescription = TooltipManager.MaterialDescription(slot, false);
                materialTexts[i].text = ((MaterialDefinitionSO)GameDataRegistry.Instance.GetItem(slot.itemUid)).GetDisplayName(slot);
                materialAmounts[i].text = $"{used}/{slot.count}";
            }
            if (materialIcons != null && i < materialIcons.Length) { materialIcons[i].texture = GameDataRegistry.Instance.GetItem(slot.itemUid).icon; materialIcons[i].enabled = materialIcons[i].texture != null; }
            materialButtons[i].interactable = allowed && used < slot.count && selected[requirementIndex].Count < requirement.count;
        }
        bool valid = ForgeCrafting.Preview(player, crafter, recipe, selected, out string message);
        string assignment = recipe == null ? "제작 가능한 장비가 없습니다." : string.Join("\n", selected.Select((batch, i) =>
            $"{i + 1}. {RequirementName(recipe.craftingMaterials[i])} · T{recipe.craftingMaterials[i]?.minTier}/{recipe.craftingMaterials[i]?.minRarity} 이상 " +
            $"{batch.Count}/{recipe.craftingMaterials[i]?.count}개"));
        resultText.text = $"{recipe?.itemName ?? "장비 선택"}\n{assignment}\n\n{message}";
        craftButton.interactable = allowed && valid;
    }
}
