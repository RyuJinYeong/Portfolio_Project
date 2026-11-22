using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public partial class TownShopPanel : MonoBehaviour
{
    [Serializable]
    public class Product
    {
        public MaterialDefinitionSO item;
        [Min(1)] public int stock = 20;
        [Min(1)] public int price = 10;
    }

    public Product[] products;
    public Button[] storageButtons, productButtons;
    public RawImage[] storageIcons, productIcons;
    public Image[] storageRarityFrames, productRarityFrames;
    public TMP_Text[] storageAmounts, productAmounts;
    public TMP_Text[] storageNames, productNames;
    public GameObject[] storageSelections, productSelections;
    public Button productPreviousButton, productNextButton;
    public TMP_Text productPageText;
    public Button tradeButton, cancelButton, closeButton, headerCloseButton, previousButton, nextButton;
    public Button minusButton, plusButton, maxButton, clearSearchButton;
    public TMP_InputField quantityInput, searchInput;
    public TMP_Text goldText, stockText, pageText, selectionText, totalText, feedbackText, tradeText;
    private List<InventorySlotData> displayed = new();
    private InventorySlotData selected;
    private int productIndex = -1;
    private int page;
    private int productPage;
    private readonly List<InventorySlotData> shopItems = new();
    private readonly List<int> shopPrices = new();
    private InventorySlotData hovered;

    private void Awake()
    {
        for (int i = 0; i < storageButtons.Length; i++)
        {
            int index = i;
            storageButtons[i].onClick.AddListener(() =>
            {
                int position = page * storageButtons.Length + index;
                if (position >= displayed.Count) return;
                selected = displayed[position]; productIndex = -1;
                quantityInput.SetTextWithoutNotify("1"); feedbackText.text = ""; Refresh();
            });
        }
        for (int i = 0; i < productButtons.Length; i++)
        {
            int index = i;
            productButtons[i].onClick.AddListener(() =>
            {
                int position = productPage * productButtons.Length + index;
                if (position >= shopItems.Count) return;
                selected = shopItems[position]; productIndex = position;
                quantityInput.SetTextWithoutNotify("1"); feedbackText.text = ""; Refresh();
            });
        }
        tradeButton.onClick.AddListener(() => { TryTrade(out string message); feedbackText.text = message; Refresh(); });
        cancelButton.onClick.AddListener(() => { selected = null; productIndex = -1; feedbackText.text = ""; Refresh(); });
        closeButton.onClick.AddListener(Close); headerCloseButton.onClick.AddListener(Close);
        previousButton.onClick.AddListener(() => { page--; Refresh(); });
        nextButton.onClick.AddListener(() => { page++; Refresh(); });
        productPreviousButton.onClick.AddListener(() => { productPage--; Refresh(); });
        productNextButton.onClick.AddListener(() => { productPage++; Refresh(); });
        minusButton.onClick.AddListener(() => { quantityInput.text = Mathf.Max(1, Quantity - 1).ToString(); });
        plusButton.onClick.AddListener(() => { quantityInput.text = Mathf.Min(selected?.count ?? 1, Quantity + 1).ToString(); });
        maxButton.onClick.AddListener(() => { quantityInput.text = Mathf.Max(1, selected?.count ?? 1).ToString(); });
        quantityInput.onValueChanged.AddListener(_ => Refresh());
        searchInput.onValueChanged.AddListener(_ => { page = 0; Refresh(); });
        clearSearchButton.onClick.AddListener(() => searchInput.text = "");
    }

    private int Quantity => int.TryParse(quantityInput.text, out int count) ? count : 0;

    public void Open()
    {
        var manager = PlayerManager.Instance;
        var player = manager?.GetCurrentPlayerData();
        if (player == null) return;
        var runtime = QuestManager.Instance?.active;
        if (runtime != null)
        {
            if (player.currentStage == "Town" || runtime.status != QuestStatus.Active) return;
            var shop = expeditionShop ? this : UIManager.Instance?.wanderingShopPanel;
            if (shop != null && shop.expeditionShop)
                shop.OpenMerchant(runtime, QuestManager.Instance.GetCurrentRouteNode());
            return;
        }
        if (!manager.CanManageCompany) return;
        if (expeditionShop)
        {
            var shop = UIManager.Instance?.settingsPanel?.shopPanel;
            if (shop != null && !shop.expeditionShop) shop.Open();
            return;
        }
        feedbackText.text = "";
        if (player.townShopStock == null)
        {
            player.townShopStock = products.Select(product => new InventorySlotData
            {
                itemUid = product.item.uid, count = product.stock,
                material = MaterialInstanceData.Create(product.item)
            }).ToList();
            var settings = CompanyFacilitySettings.Current;
            foreach (var supply in settings?.institutionSupplies ?? Array.Empty<CompanyFacilitySettings.InstitutionSupply>())
            {
                var item = supply == null ? null : GameDataRegistry.Instance.GetItem(supply.itemUid);
                if (item == null || supply.stock < 1 || supply.price < 1 ||
                    settings.GetReputation(supply.issuer, out _, out _) < supply.level ||
                    (supply.skillUid != 0 && GameDataRegistry.Instance.GetSkill(supply.skillUid) == null)) continue;
                player.townShopStock.Add(new InventorySlotData
                {
                    itemUid = supply.itemUid, skillBookSkillUid = supply.skillUid,
                    count = supply.skillUid != 0 ? 1 : supply.stock,
                    material = item is MaterialDefinitionSO material ? MaterialInstanceData.Create(material) : null
                });
            }
            if (!manager.TrySavePlayerData())
            {
                player.townShopStock = null;
                feedbackText.text = "상점 재고를 저장하지 못했습니다. 닫았다가 다시 열어 주세요.";
            }
        }
        player.townShopBuyback ??= new List<TownShopBuybackItem>();
        selected = null; productIndex = -1; page = 0; productPage = 0;
        searchInput.SetTextWithoutNotify(""); quantityInput.SetTextWithoutNotify("1");
        gameObject.SetActive(true); transform.SetAsLastSibling(); Refresh();
    }

    public void Close()
    {
        gameObject.SetActive(false);
        if (!expeditionShop) UIManager.Instance?.ReturnFromFacility();
    }

    private void OnDisable()
    {
        selected = null; productIndex = -1; HideItemTooltip();
        if (merchantSession != null) merchantSession.ExpeditionChanged -= RefreshMerchant;
        merchantQuestId = null; merchantNodeId = -1;
    }

    public void RightClickItem(bool buying, int index, bool wholeSlot = false)
    {
        var list = buying ? shopItems : displayed;
        int position = (buying ? productPage * productButtons.Length : page * storageButtons.Length) + index;
        if (position < 0 || position >= list.Count) return;
        selected = list[position]; productIndex = buying ? position : -1;
        quantityInput.SetTextWithoutNotify(wholeSlot ? selected.count.ToString() : "1");
        TryTrade(out string message); feedbackText.text = message; Refresh();
    }

    public void ShowItemTooltip(bool buying, int index)
    {
        var list = buying ? shopItems : displayed;
        int position = (buying ? productPage * productButtons.Length : page * storageButtons.Length) + index;
        if (position < 0 || position >= list.Count) { HideItemTooltip(); return; }
        hovered = list[position];
        var unit = SharedInventoryUtility.CloneInventorySlot(hovered); unit.count = 1;
        int price = buying ? shopPrices[position] : SharedInventoryUtility.GetSalePrice(unit);
        var item = GameDataRegistry.Instance.GetItem(hovered.itemUid);
        string restriction = hovered.craftingLocked || (!item.tradeable && !(buying && (expeditionShop ||
            CompanyFacilitySettings.Current?.GetSupply(hovered) != null))) ||
            MultiplayerSession.Instance?.IsFriendlyStakeLocked(hovered) == true ? "거래 불가" :
            hovered.count <= 0 ? "품절" : "";
        InventoryItemTooltipUI.Instance?.ShowShop(hovered, (RectTransform)transform, buying, price, restriction);
    }

    public void HideItemTooltip()
    {
        if (hovered != null) InventoryItemTooltipUI.Instance?.Hide();
        hovered = null;
    }

    private string ItemName(InventorySlotData slot)
    {
        var item = GameDataRegistry.Instance.GetItem(slot.itemUid);
        if (slot.IsGeneratedEquipment()) return EquipmentInstanceRepository.Get(slot.equipmentInstanceId)?.generatedName ?? item.itemName;
        if (slot.IsSkillBook()) return $"{GameDataRegistry.Instance.GetSkill(slot.skillBookSkillUid)?.skillName} 기술서";
        if (slot.IsMonsterEssence()) return $"{slot.essenceMonsterName}의 정수";
        if (slot.potion != null) return slot.potion.generatedName;
        if (item is MaterialDefinitionSO material) return material.GetDisplayName(slot);
        return item.itemName;
    }

    private string Description(InventorySlotData slot)
    {
        var item = GameDataRegistry.Instance.GetItem(slot.itemUid);
        return ItemName(slot) + "\n" + (item is MaterialDefinitionSO ? TooltipManager.MaterialDescription(slot) : item.description);
    }

    private void Refresh()
    {
        var player = PlayerManager.Instance.GetCurrentPlayerData();
        if (player == null) return;
        HideItemTooltip();
        shopItems.Clear(); shopPrices.Clear();
        if (expeditionShop)
        {
            foreach (var entry in MerchantProducts ?? new List<TownShopBuybackItem>())
            {
                if (entry?.slot == null || GameDataRegistry.Instance.GetItem(entry.slot.itemUid) == null) continue;
                if (entry.equipment != null) EquipmentInstanceRepository.AddRuntime(entry.equipment);
                shopItems.Add(entry.slot); shopPrices.Add(entry.unitPrice);
            }
        }
        if (!expeditionShop && player.townShopStock != null)
            for (int i = 0; i < player.townShopStock.Count; i++)
            {
                var slot = player.townShopStock[i];
                if (slot == null) continue;
                if (i < products.Length && products[i].item != null && slot.itemUid == products[i].item.uid)
                { shopItems.Add(slot); shopPrices.Add(products[i].price); }
                else if (i >= products.Length && CompanyFacilitySettings.Current?.GetSupply(slot) is { } supply)
                { shopItems.Add(slot); shopPrices.Add(supply.price); }
            }
        if (!expeditionShop && player.townShopBuyback != null)
            foreach (var entry in player.townShopBuyback)
                if (entry?.slot?.count > 0 && GameDataRegistry.Instance.GetItem(entry.slot.itemUid) != null)
                { shopItems.Add(entry.slot); shopPrices.Add(entry.unitPrice); }
        if (productIndex >= 0)
        {
            productIndex = shopItems.IndexOf(selected);
            if (productIndex < 0) selected = null;
        }
        displayed = (expeditionShop ? player.expeditionStorage : player.accountStorage).Where(slot => slot != null && slot.count > 0 &&
            (!expeditionShop || string.IsNullOrEmpty(slot.ownerId) || slot.ownerId == MerchantOwner) &&
            GameDataRegistry.Instance.GetItem(slot.itemUid) != null &&
            (string.IsNullOrWhiteSpace(searchInput.text) || ItemName(slot).IndexOf(searchInput.text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
        int pages = Mathf.Max(1, Mathf.CeilToInt(displayed.Count / (float)storageButtons.Length));
        page = Mathf.Clamp(page, 0, pages - 1);
        for (int i = 0; i < storageButtons.Length; i++)
        {
            int index = page * storageButtons.Length + i;
            storageButtons[i].gameObject.SetActive(index < displayed.Count);
            if (index >= displayed.Count) continue;
            var slot = displayed[index]; var item = GameDataRegistry.Instance.GetItem(slot.itemUid);
            if (storageRarityFrames != null && i < storageRarityFrames.Length && storageRarityFrames[i] != null)
                storageRarityFrames[i].color = InventoryItemSlotUI.GetFrameColor(slot, item);
            storageIcons[i].texture = item.icon; storageIcons[i].enabled = item.icon != null;
            storageNames[i].text = ItemName(slot); storageNames[i].gameObject.SetActive(item.icon == null);
            storageAmounts[i].text = $"{slot.count}";
            storageSelections[i].SetActive(selected == slot && productIndex < 0);
        }
        int productPages = Mathf.Max(1, Mathf.CeilToInt(shopItems.Count / (float)productButtons.Length));
        productPage = Mathf.Clamp(productPage, 0, productPages - 1);
        for (int i = 0; i < productButtons.Length; i++)
        {
            int index = productPage * productButtons.Length + i;
            bool exists = index < shopItems.Count;
            productButtons[i].gameObject.SetActive(exists);
            if (!exists) continue;
            var slot = shopItems[index]; var item = GameDataRegistry.Instance.GetItem(slot.itemUid);
            if (productRarityFrames != null && i < productRarityFrames.Length && productRarityFrames[i] != null)
                productRarityFrames[i].color = InventoryItemSlotUI.GetFrameColor(slot, item);
            productIcons[i].texture = item.icon; productIcons[i].enabled = item.icon != null;
            productNames[i].text = ItemName(slot); productNames[i].gameObject.SetActive(item.icon == null);
            productAmounts[i].text = slot.count > 0 ? slot.count.ToString() : "품절";
            productSelections[i].SetActive(productIndex == index && selected == slot);
        }
        productPageText.text = $"{productPage + 1} / {productPages}";
        productPreviousButton.interactable = productPage > 0;
        productNextButton.interactable = productPage + 1 < productPages;
        goldText.text = $"{(expeditionShop ? player.expeditionGold : player.gold):N0} G";
        stockText.text = expeditionShop ? "내 원정 자금 · 재입고 없음" : "의뢰 귀환 시 재입고";
        pageText.text = $"{page + 1} / {pages}";
        previousButton.interactable = page > 0; nextButton.interactable = page + 1 < pages;
        clearSearchButton.gameObject.SetActive(!string.IsNullOrEmpty(searchInput.text));
        tradeButton.interactable = Preview(out long total, out string reason);
        tradeText.text = productIndex >= 0 ? "구매" : "판매";
        selectionText.text = selected == null ? (expeditionShop ? "왼쪽 인벤토리에서 판매할 물품, 오른쪽 상점에서 구매할 물품을 선택하세요." : "왼쪽 창고에서 판매할 물품, 오른쪽 상점에서 구매할 물품을 선택하세요.") : Description(selected);
        totalText.text = selected == null ? "" : $"{(productIndex >= 0 ? "구매" : "판매")} {Quantity}개 · {total:N0} G\n{reason}";
        quantityInput.interactable = selected != null && selected.count > 0;
        minusButton.interactable = selected != null && Quantity > 1;
        plusButton.interactable = selected != null && Quantity < selected.count;
        maxButton.interactable = selected != null && selected.count > 0;
    }

    private bool Preview(out long total, out string message)
    {
        if (expeditionShop) return TradeAtEncounter(true, out total, out message);
        total = 0; message = "";
        var manager = PlayerManager.Instance; var player = manager.GetCurrentPlayerData();
        if (!manager.CanManageCompany) { message = "마을에서만 거래할 수 있습니다."; return false; }
        if (selected == null) return false;
        int count = Quantity;
        if (count < 1 || count > selected.count) { message = "수량 또는 재고를 확인해 주세요."; return false; }
        var item = GameDataRegistry.Instance.GetItem(selected.itemUid);
        var supply = CompanyFacilitySettings.Current?.GetSupply(selected);
        if (item == null || (!item.tradeable && !(productIndex >= 0 && supply != null)) || selected.craftingLocked)
        { message = "판매 불가 또는 잠긴 물품입니다."; return false; }
        if (productIndex >= 0)
        {
            var buyback = player.townShopBuyback?.Find(entry => entry?.slot == selected);
            int stockIndex = player.townShopStock?.IndexOf(selected) ?? -1;
            if (productIndex >= shopItems.Count || shopItems[productIndex] != selected || shopPrices[productIndex] < 1 ||
                (buyback == null && (stockIndex < 0 || (stockIndex < products.Length ?
                    products[stockIndex].item != item || products[stockIndex].price != shopPrices[productIndex] :
                    supply == null || supply.price != shopPrices[productIndex]))) ||
                (buyback != null && buyback.unitPrice != shopPrices[productIndex]))
            { message = "상점 재고가 변경되었습니다. 다시 열어 주세요."; return false; }
            if (selected.IsGeneratedEquipment() && (count != 1 || buyback?.equipment == null))
            { message = "장비 정보를 확인할 수 없습니다."; return false; }
            total = (long)shopPrices[productIndex] * count;
            if (total > player.gold) { message = "골드가 부족합니다."; return false; }
            var copy = SharedInventoryUtility.CloneInventorySlot(selected); copy.count = count;
            var storage = player.accountStorage.Select(SharedInventoryUtility.CloneInventorySlot).ToList();
            bool special = copy.IsGeneratedEquipment() || copy.IsMonsterEssence() || copy.IsSkillBook();
            if (special) storage.Add(copy);
            if ((special ? count != 1 : !SharedInventoryUtility.AddCraftedSlot(storage, copy)) || storage.Count(s => s != null && s.count > 0) > player.CompanyStorageCapacity)
            { message = "용병단 창고 공간이 부족합니다."; return false; }
        }
        else
        {
            if (!player.accountStorage.Contains(selected) || (selected.IsGeneratedEquipment() && count != 1) ||
                MultiplayerSession.Instance?.IsFriendlyStakeLocked(selected) == true)
            { message = "판매 가능한 창고 물품이 아닙니다."; return false; }
            var copy = SharedInventoryUtility.CloneInventorySlot(selected); copy.count = 1;
            if ((long)Mathf.Max(0, item.price) * count * 1024 > int.MaxValue)
            { message = "판매 수량을 줄여 주세요."; return false; }
            total = (long)SharedInventoryUtility.GetSalePrice(copy) * count;
            if (selected.IsGeneratedEquipment() && EquipmentInstanceRepository.Get(selected.equipmentInstanceId) == null)
            { message = "장비 정보를 확인할 수 없습니다."; return false; }
            if (total <= 0 || total + player.gold > int.MaxValue) { message = "판매 금액을 처리할 수 없습니다."; return false; }
        }
        return true;
    }

    private bool TryTrade(out string message)
    {
        if (expeditionShop) return TradeAtEncounter(false, out _, out message);
        if (!Preview(out long total, out message)) return false;
        var player = PlayerManager.Instance.GetCurrentPlayerData();
        var storage = player.accountStorage.ToArray();
        var counts = storage.Where(s => s != null).Distinct().ToDictionary(s => s, s => s.count);
        var equipment = player.generatedEquipments.ToArray();
        player.townShopBuyback ??= new List<TownShopBuybackItem>();
        var buybackBefore = player.townShopBuyback.ToArray();
        int gold = player.gold, stock = selected.count, quantity = Quantity;
        string name = ItemName(selected);
        bool buying = productIndex >= 0;
        bool changed;
        if (buying)
        {
            var copy = SharedInventoryUtility.CloneInventorySlot(selected); copy.count = quantity;
            var entry = player.townShopBuyback.Find(e => e?.slot == selected);
            bool special = copy.IsGeneratedEquipment() || copy.IsMonsterEssence() || copy.IsSkillBook();
            if (special) player.accountStorage.Add(copy);
            changed = special || SharedInventoryUtility.AddCraftedSlot(player.accountStorage, copy);
            if (changed)
            {
                if (entry?.equipment != null) EquipmentInstanceRepository.AddToPlayer(entry.equipment);
                selected.count -= quantity; player.gold -= (int)total;
                if (entry != null && selected.count == 0) player.townShopBuyback.Remove(entry);
            }
        }
        else
        {
            var sold = SharedInventoryUtility.CloneInventorySlot(selected); sold.count = quantity;
            var instance = selected.IsGeneratedEquipment() ? EquipmentInstanceRepository.Get(selected.equipmentInstanceId) : null;
            player.townShopBuyback.Insert(0, new TownShopBuybackItem { slot = sold, unitPrice = (int)(total / quantity), equipment = instance });
            selected.count -= quantity;
            if (selected.count == 0) player.accountStorage.Remove(selected);
            if (instance != null) EquipmentInstanceRepository.RemoveFromPlayer(instance.instanceId);
            player.gold += (int)total;
            changed = true;
        }
        if (!changed || !PlayerManager.Instance.TrySavePlayerData())
        {
            player.gold = gold; selected.count = stock;
            player.accountStorage.Clear(); player.accountStorage.AddRange(storage);
            foreach (var entry in counts) entry.Key.count = entry.Value;
            player.generatedEquipments.Clear(); player.generatedEquipments.AddRange(equipment);
            player.townShopBuyback.Clear(); player.townShopBuyback.AddRange(buybackBefore);
            message = "거래를 저장하지 못해 물품·골드·재고를 복원했습니다.";
            return false;
        }
        message = $"{name} {quantity}개 {(buying ? "구매" : "판매")} 완료 · {total:N0} G";
        selected = null; productIndex = -1;
        SharedInventoryUtility.NotifyInventoryChanged();
        return true;
    }
}
