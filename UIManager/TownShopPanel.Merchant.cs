using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public partial class TownShopPanel
{
    public bool expeditionShop;
    private MultiplayerSession merchantSession;
    private string merchantQuestId;
    private int merchantNodeId = -1;
    private QuestRouteNode MerchantNode
    {
        get
        {
            var runtime = QuestManager.Instance?.active;
            return runtime?.def != null && runtime.def.id == merchantQuestId && runtime.currentRouteNodeId == merchantNodeId
                ? runtime.routeNodes?.Find(n => n.id == merchantNodeId) : null;
        }
    }
    private string MerchantOwner => MultiplayerSession.Instance?.InExpedition == true
        ? MultiplayerSession.Instance.LocalProfileId : PlayerManager.Instance.GetCurrentPlayerData().profileId;
    private List<TownShopBuybackItem> MerchantProducts => MerchantNode?.merchantInventories?.GetValueOrDefault(MerchantOwner);

    internal static void EnsureMerchantStock(ActiveQuestRuntime runtime, QuestRouteNode node, string owner)
    {
        if (runtime?.def == null || runtime.greed != null || node?.encounterId != "wandering_merchant" ||
            node.cleared || node.encounterResolved || string.IsNullOrEmpty(owner) || GameDataRegistry.Instance == null) return;
        if (node.merchantStock == null)
        {
            var registry = GameDataRegistry.Instance;
            var random = new System.Random(runtime.def.seed ^ (node.id * 397) ^ 0x4D455243);
            var savedRandom = UnityEngine.Random.state;
            UnityEngine.Random.InitState(runtime.def.seed ^ (node.id * 7919) ^ 0x53484F50);
            try
            {
                var gear = registry.GetEquipmentsByTier(runtime.def.tier).Where(e => e != null && e.canDrop && !e.isUnique).OrderBy(e => e.uid).ToList();
                var skills = registry.GetRewardSkills().Where(s => s.CanAppearInRewardPool(runtime.def.tier)).OrderBy(s => s.uid).ToList();
                var recipes = registry.items.OfType<ConsumableDefinitionSO>().Where(c => c.consumableType == ConsumableType.LearnEquipmentRecipe &&
                    c.recipeEquipment != null && c.recipeEquipment.canCraft && !c.recipeEquipment.isUnique && c.recipeEquipment.tier == runtime.def.tier).OrderBy(c => c.uid).ToList();
                var materials = registry.items.OfType<MaterialDefinitionSO>().Where(m => m.tier == runtime.def.tier &&
                    (m.defaultProperties.Count > 0 || m.generateAlchemyProperties || m.generateForgeProperties)).OrderBy(m => m.uid).ToList();
                var alchemy = registry.alchemyRecipes.FirstOrDefault(a => a != null && a.isFreeAlchemy && a.result != null &&
                    a.result.consumableType == ConsumableType.Potion && registry.GetItem(a.result.uid) == a.result);
                var potions = alchemy == null ? new List<int>() : new List<int> { 0, 1, 2 };
                var monsters = (runtime.def.enemyPool ?? new List<MonsterSpawn>()).Where(m => m != null && m.monsterUid != runtime.def.bossUid &&
                    registry.GetMonsterRole(m.monsterUid) is { characterType: CharacterType.Normal or CharacterType.Elite })
                    .Select(m => m.monsterUid).Distinct().OrderBy(id => id).ToList();
                int roll = random.Next(100), target = roll < 20 ? 4 : roll < 60 ? 5 : roll < 90 ? 6 : 7;
                int[] counts = new int[5], weights = { 30, 20, 15, 20, 15 }, limits = { 3, 2, 1, 2, 2 };
                var stock = new List<TownShopBuybackItem>();
                var usedGear = new HashSet<EquipmentType>();
                int budget = QuestManager.Instance.GetTravelGoldLimit(runtime.def);
                for (int attempts = 0; stock.Count < target && attempts < 150; attempts++)
                {
                    var types = Enumerable.Range(0, 5).Where(t => counts[t] < limits[t] && (t switch
                    {
                        0 => gear.Count > 0, 1 => skills.Count > 0, 2 => monsters.Count > 0,
                        3 => recipes.Count > 0 || materials.Count > 0, 4 => potions.Count > 0, _ => false
                    })).ToList();
                    if (types.Count == 0) break;
                    int type;
                    if (stock.Count == 0 && types.Contains(0)) type = 0;
                    else if (stock.Count == 1 && types.Any(t => t == 1 || t == 2 || (t == 3 && recipes.Count > 0)))
                    {
                        var growth = types.Where(t => t == 1 || t == 2 || (t == 3 && recipes.Count > 0)).ToList();
                        type = growth[random.Next(growth.Count)];
                    }
                    else
                    {
                        int draw = random.Next(types.Sum(t => weights[t]));
                        type = types[0];
                        foreach (int candidate in types) { draw -= weights[candidate]; if (draw < 0) { type = candidate; break; } }
                    }
                    InventorySlotData slot = null;
                    GeneratedEquipmentData equipment = null;
                    int min = 45, max = 75;
                    if (type == 0)
                    {
                        var pool = gear.Where(g => !usedGear.Contains(g.equipType)).ToList();
                        if (pool.Count == 0) pool = gear;
                        var definition = pool[random.Next(pool.Count)];
                        var rarity = counts[0] == 0 ? (random.Next(100) < 85 ? EquipmentRarity.Rare : EquipmentRarity.Epic) :
                            (random.Next(100) < 60 ? EquipmentRarity.Uncommon : EquipmentRarity.Rare);
                        equipment = EquipmentGenerator.Generate(definition, rarity);
                        equipment.instanceId = $"merchant-{runtime.def.id}-{node.id}-{stock.Count}";
                        slot = new InventorySlotData { itemUid = definition.uid, count = 1, equipmentInstanceId = equipment.instanceId };
                        EquipmentInstanceRepository.AddRuntime(equipment);
                        usedGear.Add(definition.equipType);
                        min = rarity == EquipmentRarity.Epic ? 85 : rarity == EquipmentRarity.Rare ? 50 : 30;
                        max = rarity == EquipmentRarity.Epic ? 100 : rarity == EquipmentRarity.Rare ? 75 : 45;
                    }
                    else if (type == 1)
                    {
                        int index = random.Next(skills.Count);
                        slot = new InventorySlotData { itemUid = SharedInventoryUtility.SkillBookItemUid, skillBookSkillUid = skills[index].uid, count = 1 };
                        skills.RemoveAt(index);
                    }
                    else if (type == 2)
                    {
                        int role = monsters[random.Next(monsters.Count)];
                        for (int attempt = 0; attempt < 8 && slot == null; attempt++)
                        {
                            var monster = QuestManager.Instance.GenerateMonster(role, runtime.def.recommendedLevel, random.Next(1, int.MaxValue));
                            slot = SharedInventoryUtility.CreateMonsterEssence(runtime.def.id, monster);
                        }
                        monsters.Remove(role);
                        min = 35; max = 55;
                    }
                    else if (type == 3 && recipes.Count > 0 && (stock.Count == 1 || materials.Count == 0 || random.Next(2) == 0))
                    {
                        int index = random.Next(recipes.Count);
                        slot = new InventorySlotData { itemUid = recipes[index].uid, count = 1 };
                        recipes.RemoveAt(index);
                    }
                    else if (type == 3)
                    {
                        int index = random.Next(materials.Count);
                        var definition = materials[index];
                        var material = MaterialInstanceData.Create(definition, externalReward: true, rarity: EquipmentRarity.Rare);
                        materials.RemoveAt(index);
                        if (material.properties.Count == 0) continue;
                        slot = new InventorySlotData { itemUid = definition.uid, count = random.Next(1, 4), material = material };
                        min = 20; max = 35;
                    }
                    else if (type == 4)
                    {
                        int index = random.Next(potions.Count);
                        int grade = Mathf.Clamp(runtime.def.tier + 2 + random.Next(2), 0, 6);
                        int quality = random.Next(60, 101);
                        int strength = 1 << grade;
                        float scale = potions[index] == 0 ? alchemy.hpPerStrength : potions[index] == 1 ? alchemy.staminaPerStrength : alchemy.mentalityPerStrength;
                        int low = Mathf.FloorToInt(strength * scale * alchemy.minimumEffectMultiplier);
                        int high = Mathf.Max(low, Mathf.FloorToInt(strength * scale * alchemy.maximumEffectMultiplier));
                        int amount = Mathf.Min(high, low + Mathf.CeilToInt(quality / 100f * (high - low)));
                        quality = high == low ? 100 : Mathf.RoundToInt((amount - low) * 100f / (high - low));
                        int toleranceGrade = Mathf.Clamp(5 - runtime.def.tier, 0, 6);
                        var potion = new GeneratedPotionData
                        {
                            version = 3, grade = (TraitGrade)grade, hasQuality = true, qualityPercent = quality,
                            hpRecovery = potions[index] == 0 ? amount : 0,
                            staminaRecovery = potions[index] == 1 ? amount : 0,
                            mentalityRecovery = potions[index] == 2 ? amount : 0,
                            toleranceGain = alchemy.toleranceByGrade != null && alchemy.toleranceByGrade.Length > toleranceGrade
                                ? Mathf.Max(0, alchemy.toleranceByGrade[toleranceGrade]) : 9
                        };
                        potion.generatedName = potion.EffectName;
                        slot = new InventorySlotData { itemUid = alchemy.result.uid, count = random.Next(1, 4), potion = potion };
                        potions.RemoveAt(index);
                        min = 10; max = 20;
                    }
                    if (slot == null || registry.GetItem(slot.itemUid) == null) continue;
                    var unit = SharedInventoryUtility.CloneInventorySlot(slot); unit.count = 1;
                    int price = Mathf.Max(SharedInventoryUtility.GetSalePrice(unit) + 1,
                        Mathf.CeilToInt(budget * random.Next(min, max + 1) / (100f * (type == 3 && slot.material != null ? slot.count : 1))));
                    stock.Add(new TownShopBuybackItem { slot = slot, equipment = equipment, unitPrice = price });
                    counts[type]++;
                }
                node.merchantStock = stock;
            }
            finally { UnityEngine.Random.state = savedRandom; }
        }
        node.merchantInventories ??= new();
        if (!node.merchantInventories.ContainsKey(owner)) node.merchantInventories[owner] = GreedDungeon.Copy(node.merchantStock);
    }

    internal static bool TradeMerchant(QuestRouteNode node, string owner, List<InventorySlotData> storage,
        ref int wallet, bool buying, int index, int quantity, bool preview, out long total, out string message)
    {
        total = 0; message = "";
        if (storage == null || string.IsNullOrEmpty(owner) || node?.encounterId != "wandering_merchant" || node.cleared || node.encounterResolved ||
            node.merchantInventories == null || !node.merchantInventories.TryGetValue(owner, out var stock))
        { message = "거래 가능한 상점이 아닙니다."; return false; }
        var selected = buying ? (index >= 0 && index < stock.Count ? stock[index]?.slot : null) :
            (index >= 0 && index < storage.Count ? storage[index] : null);
        if (selected == null || quantity < 1 || quantity > selected.count ||
            (!string.IsNullOrEmpty(selected.ownerId) && selected.ownerId != owner))
        { message = "재고·수량·물품 소유권을 확인해 주세요."; return false; }
        var definition = GameDataRegistry.Instance.GetItem(selected.itemUid);
        if (definition == null || selected.craftingLocked || (!buying && !definition.tradeable))
        { message = "거래할 수 없는 물품입니다."; return false; }
        if ((selected.IsGeneratedEquipment() || selected.IsMonsterEssence() || selected.IsSkillBook()) && quantity != 1) return false;
        var unit = SharedInventoryUtility.CloneInventorySlot(selected); unit.count = 1;
        if ((long)Mathf.Max(0, definition.price) * quantity * 1024 > int.MaxValue) return false;
        int price = buying ? stock[index].unitPrice : SharedInventoryUtility.GetSalePrice(unit);
        total = (long)price * quantity;
        long nextWallet = buying ? wallet - total : wallet + total;
        if (price <= 0 || total > int.MaxValue || nextWallet < 0 || nextWallet > int.MaxValue)
        { message = buying ? "원정 자금이 부족합니다." : "판매 금액을 처리할 수 없습니다."; return false; }
        var nextInventory = storage.Select(SharedInventoryUtility.CloneInventorySlot).ToList();
        var moved = SharedInventoryUtility.CloneInventorySlot(selected); moved.count = quantity;
        GeneratedEquipmentData equipment = selected.IsGeneratedEquipment() ?
            (buying ? stock[index].equipment : EquipmentInstanceRepository.Get(selected.equipmentInstanceId)) : null;
        if (selected.IsGeneratedEquipment() && equipment == null) { message = "장비 정보가 없습니다."; return false; }
        if (buying)
        {
            moved.ownerId = MultiplayerSession.Instance?.InExpedition == true ? owner : null;
            if (moved.IsGeneratedEquipment() || moved.IsMonsterEssence() || moved.IsSkillBook()) nextInventory.Add(moved);
            else if (!SharedInventoryUtility.AddCraftedSlot(nextInventory, moved)) return false;
            var multiplayer = MultiplayerSession.Instance;
            int capacity = multiplayer?.InExpedition == true ? multiplayer.GetExpeditionBagCapacity(owner) :
                SharedInventoryUtility.GetStorageCapacity(PlayerManager.Instance.GetCurrentPlayerData(), SharedInventoryType.ExpeditionStorage);
            if (nextInventory.Count(s => s != null && s.count > 0 &&
                (multiplayer?.InExpedition != true || string.IsNullOrEmpty(s.ownerId) || s.ownerId == owner)) > capacity - 1)
            { message = "원정대 인벤토리 공간이 부족합니다."; return false; }
        }
        if (preview) return true;
        if (buying)
        {
            if (equipment != null)
            {
                equipment = GreedDungeon.Copy(equipment);
                equipment.instanceId = Guid.NewGuid().ToString("N");
                moved.equipmentInstanceId = equipment.instanceId;
                EquipmentInstanceRepository.AddRuntime(equipment);
            }
            selected.count -= quantity;
            storage.Clear(); storage.AddRange(nextInventory);
        }
        else
        {
            moved.ownerId = null;
            int buybackPrice = (int)Math.Min(int.MaxValue, Math.Max(price + 1L, (long)Math.Ceiling(price * 1.25d)));
            stock.Add(new TownShopBuybackItem { slot = moved, equipment = GreedDungeon.Copy(equipment), unitPrice = buybackPrice });
            selected.count -= quantity;
            if (selected.count == 0) storage.Remove(selected);
        }
        wallet = (int)nextWallet;
        message = $"{quantity}개 {(buying ? "구매" : "판매")} 완료 · {total:N0} G";
        return true;
    }

    private void OpenMerchant(ActiveQuestRuntime runtime, QuestRouteNode node)
    {
        if (!expeditionShop || runtime?.def == null || runtime.greed != null ||
            runtime.def.id != QuestManager.Instance?.active?.def?.id ||
            runtime.currentRouteNodeId != node?.id || node.encounterId != "wandering_merchant" ||
            node.cleared || node.encounterResolved) return;
        merchantQuestId = runtime.def.id;
        merchantNodeId = node.id;
        node = MerchantNode;
        if (node == null || node.encounterId != "wandering_merchant" || node.cleared || node.encounterResolved) return;
        merchantSession = MultiplayerSession.Instance;
        if (merchantSession?.InExpedition == true &&
            (merchantSession.Expedition?.phase != MultiplayerSession.ExpeditionPhase.Encounter ||
             merchantSession.Expedition.decision?.kind != "merchant" ||
             merchantSession.Expedition.decision.winner != null ||
             merchantSession.Expedition.decision.ballots.Any(b => b.ownerId == MerchantOwner && b.optionId == "leave"))) return;
        if (merchantSession?.InExpedition != true)
        {
            EnsureMerchantStock(runtime, node, MerchantOwner);
            if (!PlayerManager.Instance.SaveGreedProgress()) return;
        }
        if (MerchantProducts == null) return;
        selected = null; productIndex = -1; page = productPage = 0;
        searchInput.SetTextWithoutNotify(""); quantityInput.SetTextWithoutNotify("1"); feedbackText.text = "";
        gameObject.SetActive(true); transform.SetAsLastSibling();
        if (merchantSession != null) { merchantSession.ExpeditionChanged -= RefreshMerchant; merchantSession.ExpeditionChanged += RefreshMerchant; }
        Refresh();
    }

    private void RefreshMerchant()
    {
        if (!gameObject.activeSelf) return;
        if (merchantSession?.Expedition?.decision?.kind != "merchant" || MerchantNode?.cleared != false ||
            merchantSession.Expedition.decision.winner != null ||
            merchantSession.Expedition.decision.ballots.Any(b => b.ownerId == MerchantOwner && b.optionId == "leave"))
        { Close(); return; }
        selected = null; productIndex = -1;
        transform.SetAsLastSibling();
        feedbackText.text = merchantSession.Expedition.text;
        Refresh();
    }

    private bool TradeAtEncounter(bool preview, out long total, out string message)
    {
        var player = PlayerManager.Instance.GetCurrentPlayerData();
        var session = MultiplayerSession.Instance;
        bool buying = productIndex >= 0;
        int index = buying ? MerchantProducts?.FindIndex(e => ReferenceEquals(e.slot, selected)) ?? -1 : player.expeditionStorage.IndexOf(selected);
        total = 0; message = "";
        if (MerchantNode == null) { message = "상점이 있는 의뢰와 위치를 확인해 주세요."; return false; }
        if (selected == null) return false;
        int wallet = player.expeditionGold;
        if (session?.InExpedition == true)
        {
            if (session.Expedition?.decision?.kind != "merchant" || session.Expedition.decision.winner != null ||
                session.Expedition.decision.ballots.Any(b => b.ownerId == MerchantOwner && b.optionId == "leave"))
            { message = "떠나기를 선택한 뒤에는 거래할 수 없습니다."; return false; }
            if (!TradeMerchant(MerchantNode, MerchantOwner, player.expeditionStorage, ref wallet, buying, index, Quantity, true, out total, out message)) return false;
            if (!preview) { session.RequestMerchantTrade(buying, index, Quantity); message = "거래 결과를 기다립니다."; }
            return true;
        }
        if (preview) return TradeMerchant(MerchantNode, MerchantOwner, player.expeditionStorage, ref wallet, buying, index, Quantity, true, out total, out message);
        var before = GreedDungeon.Copy(player.expeditionStorage);
        var stockBefore = GreedDungeon.Copy(MerchantProducts);
        var equipmentBefore = player.generatedEquipments.ToList();
        string soldEquipment = !buying ? selected?.equipmentInstanceId : null;
        int beforeGold = player.expeditionGold;
        if (!TradeMerchant(MerchantNode, MerchantOwner, player.expeditionStorage, ref wallet, buying, index, Quantity, false, out total, out message)) return false;
        player.expeditionGold = wallet;
        if (!string.IsNullOrEmpty(soldEquipment)) EquipmentInstanceRepository.RemoveFromPlayer(soldEquipment);
        foreach (var slot in player.expeditionStorage.Where(s => s.IsGeneratedEquipment()))
        {
            var equipment = EquipmentInstanceRepository.Get(slot.equipmentInstanceId);
            if (equipment != null) EquipmentInstanceRepository.AddToPlayer(equipment);
        }
        if (!PlayerManager.Instance.SaveGreedProgress())
        {
            player.expeditionStorage = before; player.expeditionGold = beforeGold;
            MerchantNode.merchantInventories[MerchantOwner] = stockBefore;
            player.generatedEquipments = equipmentBefore;
            message = "거래 저장 실패로 재고와 원정 자금을 복원했습니다.";
            selected = null; productIndex = -1;
            return false;
        }
        selected = null; productIndex = -1;
        SharedInventoryUtility.NotifyInventoryChanged();
        return true;
    }
}
