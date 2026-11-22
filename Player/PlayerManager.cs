using Newtonsoft.Json;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

public class PlayerManager : MonoBehaviour
{
    // 싱글톤 인스턴스
    public static PlayerManager _instance;

    // 현재 로그인한 플레이어 정보
    private PlayerData currentPlayerData;
    private readonly HashSet<string> livingCharacterIds = new();
    private LocalPlayerSaveDTO localSave;
    private bool localSaveLoaded;
    private bool recoveredFromBackup;

    public string LocalSavePath => Path.Combine(Application.persistentDataPath, "Saves", "local-player.json");

    public bool HasLivingCharacter => livingCharacterIds.Count > 0;

    [NonSerialized]
    public bool suppressRemotePersistence;

    public List<CharacterManager> Characters = new List<CharacterManager>();

    private void Awake()
    {
        if (_instance != null && _instance != this)
        {
            Destroy(gameObject);
            return;
        }

        _instance = this;
        DontDestroyOnLoad(gameObject);
    }

    // 싱글톤 인스턴스를 반환하는 프로퍼티
    public static PlayerManager Instance
    {
        get
        {
            // 인스턴스가 없는 경우에만 생성
            if (_instance == null)
            {
                // 씬에서 PlayerManager 오브젝트를 찾음
                _instance = FindFirstObjectByType<PlayerManager>();

                // 씬에 PlayerManager 오브젝트가 없는 경우에는 새로 생성
                if (_instance == null)
                {
                    GameObject obj = new GameObject("PlayerManager");
                    _instance = obj.AddComponent<PlayerManager>();
                }
            }
            return _instance;
        }
    }

    // 플레이어 로그인 후 데이터를 불러오는 메서드
    public void LoadPlayerDataFromPlayFab()
    {
        LoadPlayerDataFromPlayFab(null);
    }

    public void LoadPlayerDataFromPlayFab(Action onDataLoaded)
    {
        LoadLocalPlayerData(onDataLoaded);
    }

    public void LoadLocalPlayerData(Action onDataLoaded, Action<string> onError = null)
    {
        try
        {
            if (!localSaveLoaded || suppressRemotePersistence)
            {
                localSaveLoaded = false;
                recoveredFromBackup = false;
                string path = LocalSavePath;
                bool hasSave = File.Exists(path) || File.Exists(path + ".bak");
                if (hasSave)
                {
                    try
                    {
                        localSave = ReadLocalSave(path);
                    }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is JsonException)
                    {
                        if (!File.Exists(path + ".bak"))
                            throw;

                        localSave = ReadLocalSave(path + ".bak");
                        recoveredFromBackup = true;
                        Debug.LogWarning($"Local save recovered from backup: {e.Message}");
                    }

                    currentPlayerData = SaveMapper.FromDto(localSave.player);
                    if (string.IsNullOrEmpty(localSave.player.profileId))
                    {
                        localSave.player.profileId = currentPlayerData.profileId;
                        WriteLocalSave();
                    }
                }
                else
                {
                    localSave = new LocalPlayerSaveDTO();
                    currentPlayerData = new PlayerData { playerName = "나의 용병단" };
                    SaveMapper.FromDto((QuestStateDTO)null);
                    localSave.player = SaveMapper.ToDto(currentPlayerData);
                    WriteLocalSave();
                }

                livingCharacterIds.Clear();
                foreach (string id in currentPlayerData.characterIds)
                {
                    if (localSave.characters.TryGetValue(id, out CharacterSaveDTO character) && character.isAlive)
                        livingCharacterIds.Add(id);
                }

                suppressRemotePersistence = false;
                localSaveLoaded = true;
                Debug.Log($"Local player data loaded: {path}");
            }
        }
        catch (Exception e)
        {
            Debug.LogError($"Local player data load failed. Existing save was not replaced: {e}");
            onError?.Invoke(e.Message);
            return;
        }

        onDataLoaded?.Invoke();
    }

    private LocalPlayerSaveDTO ReadLocalSave(string path)
    {
        LocalPlayerSaveDTO save = JsonConvert.DeserializeObject<LocalPlayerSaveDTO>(File.ReadAllText(path));
        if (save == null || save.v != 1 || save.player == null || save.characters == null)
            throw new JsonSerializationException("Invalid or unsupported local save.");

        foreach (var entry in save.characters)
        {
            if (entry.Value == null || entry.Value.id != entry.Key)
                throw new JsonSerializationException($"Invalid character record: {entry.Key}");
        }

        if (save.player.characterIds != null)
        {
            foreach (string id in save.player.characterIds)
            {
                if (string.IsNullOrEmpty(id) || !save.characters.ContainsKey(id))
                    throw new JsonSerializationException($"Missing character record: {id}");
            }
        }

        return save;
    }

    private void WriteLocalSave()
    {
        string path = LocalSavePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string temporaryPath = path + ".tmp";
        string json = JsonConvert.SerializeObject(localSave);
        using (var stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            using (var writer = new StreamWriter(stream, System.Text.Encoding.UTF8, 1024, true))
            {
                writer.Write(json);
                writer.Flush();
            }
            stream.Flush(true);
        }

        if (File.Exists(path))
            File.Replace(temporaryPath, path, recoveredFromBackup ? null : path + ".bak");
        else
            File.Move(temporaryPath, path);

        recoveredFromBackup = false;
    }

    public void SavePlayerDataToPlayFab()
    {
        TrySavePlayerData();
    }

    internal bool TrySaveInventoryChange(CharacterData character)
    {
        if (character == null || string.IsNullOrEmpty(character.ID) || MultiplayerSession.Instance?.InExpedition == true)
            return TrySavePlayerData();
        if (!localSaveLoaded || localSave?.characters == null || suppressRemotePersistence) return false;
        bool existed = localSave.characters.TryGetValue(character.ID, out var before);
        localSave.characters[character.ID] = SaveMapper.ToDto(character);
        if (!TrySavePlayerData())
        {
            if (existed) localSave.characters[character.ID] = before;
            else localSave.characters.Remove(character.ID);
            return false;
        }
        if (character.IsAlive) livingCharacterIds.Add(character.ID);
        else livingCharacterIds.Remove(character.ID);
        MultiplayerSession.Instance?.RefreshSavedCharacter(character);
        return true;
    }

    internal bool TrySavePlayerData()
    {
        if (suppressRemotePersistence)
            return false;

        if (!localSaveLoaded || localSave == null || currentPlayerData == null)
        {
            Debug.LogError("Local player data must be loaded before saving.");
            return false;
        }

        PlayerSaveDTO previousSave = localSave.player;
        try
        {
            localSave.player = SaveMapper.ToDto(currentPlayerData);
            WriteLocalSave();
            return true;
        }
        catch (Exception e)
        {
            localSave.player = previousSave;
            Debug.LogError($"Local player data save failed: {e}");
            return false;
        }
    }

    public void SetCurrentPlayerData(PlayerData playerData)
    {
        _instance.currentPlayerData = playerData;
    }

    public bool CanManageCompany => localSaveLoaded && !suppressRemotePersistence &&
        currentPlayerData != null && currentPlayerData.currentStage == "Town" &&
        QuestManager.Instance?.active == null && MultiplayerSession.Instance?.Connected != true &&
        MultiplayerSession.Instance?.InExpedition != true;

    public bool PreviewDispatch(string missionId, int tier, int difficultyIndex, List<string> ids,
        out float expertise, out int cost, out string message)
    {
        expertise = 0;
        cost = 0;
        message = "파견은 마을에서 편성할 수 있습니다.";
        if (!CanManageCompany) return false;
        var settings = DispatchSettings.Current;
        var mission = settings?.missions.Find(m => m.id == missionId);
        message = "파견 의뢰를 선택해 주세요.";
        if (mission == null || difficultyIndex < 0 || difficultyIndex >= settings.difficulties.Count) return false;
        var difficulty = settings.difficulties[difficultyIndex];
        cost = Mathf.Max(0, difficulty.supplyCostPerTier) * tier;
        int level = currentPlayerData.GetFacilityLevel(CompanyFacilityType.Dispatch);
        message = "아직 개방되지 않은 파견입니다.";
        if (level < mission.facilityLevel || level < difficulty.facilityLevel || tier < 1 || tier > 5 ||
            tier > (QuestManager.Instance?.GetMaximumAvailableQuestTier() ?? 1)) return false;
        message = "진행 또는 보상 수령 대기 중인 파견이 한도에 도달했습니다.";
        if ((currentPlayerData.dispatches?.Count ?? 0) >= currentPlayerData.DispatchCapacity) return false;
        message = $"1~{mission.maximumMembers}명의 단원을 선택해 주세요.";
        if (ids == null || ids.Count == 0 || ids.Count > mission.maximumMembers || ids.Distinct().Count() != ids.Count) return false;
        foreach (string id in ids)
        {
            var character = CharacterPoolManager.Instance?.Get(id)?.character;
            message = "파견·원정·실종·부활 대기 중인 단원은 선택할 수 없습니다.";
            if (!DispatchSettings.IsAvailable(currentPlayerData, character)) return false;
            expertise += settings.Expertise(character, mission);
            cost += Mathf.CeilToInt(MercenaryGenerator.CalculateSortiePay(character) * 0.5f);
        }
        message = "출전 가능한 단원을 최소 1명 남겨 주세요.";
        if (!currentPlayerData.characterIds.Any(id => !ids.Contains(id) &&
            DispatchSettings.IsAvailable(currentPlayerData, CharacterPoolManager.Instance?.Get(id)?.character))) return false;
        float required = difficulty.expertisePerTier * tier * Mathf.Max(1f, mission.expertiseMultiplier);
        message = $"전문성이 부족합니다. {expertise:0.0} / {required:0.0}";
        if (expertise < required) return false;
        message = "파견 비용이 부족합니다.";
        if (currentPlayerData.gold < cost) return false;
        message = "파견 가능";
        return true;
    }

    public bool TryStartDispatch(string missionId, int tier, int difficultyIndex, List<string> ids, out string message, bool repeat = false)
    {
        if (!PreviewDispatch(missionId, tier, difficultyIndex, ids, out float expertise, out int cost, out message)) return false;
        var settings = DispatchSettings.Current;
        var mission = settings.missions.Find(m => m.id == missionId);
        var difficulty = settings.difficulties[difficultyIndex];
        float required = difficulty.expertisePerTier * tier * Mathf.Max(1f, mission.expertiseMultiplier);
        var previous = localSave;
        var previousDispatches = currentPlayerData.dispatches;
        int gold = currentPlayerData.gold;
        try
        {
            var record = new DispatchData
            {
                id = Guid.NewGuid().ToString("N"), missionId = mission.id, title = mission.title, tier = tier, difficulty = difficultyIndex,
                characterIds = new List<string>(ids),
                characterNames = ids.Select(id => CharacterPoolManager.Instance.Get(id).character.Name).ToList(),
                expertise = expertise, requirement = required, cost = cost, repeat = repeat,
                requiredNodes = Mathf.Max(1, settings.requiredNodes),
                creditedNodes = DispatchSettings.CompletedKeys(SharedCheckpoint?.runtime).ToList(),
                bonusChance = DispatchSettings.BonusChance(expertise, required)
            };
            record.rewards = settings.RollRewards(mission, difficulty, tier, record.bonusChance);
            currentPlayerData.dispatches = new List<DispatchData>(previousDispatches ?? new List<DispatchData>()) { record };
            currentPlayerData.gold -= cost;
            localSave = GreedDungeon.Copy(previous);
            localSave.player = SaveMapper.ToDto(currentPlayerData);
            WriteLocalSave();
        }
        catch (Exception e)
        {
            localSave = previous;
            currentPlayerData.gold = gold;
            currentPlayerData.dispatches = previousDispatches;
            Debug.LogError($"파견 출발 저장 실패: {e}");
            message = "파견을 저장하지 못했습니다. 비용은 차감되지 않았습니다.";
            return false;
        }
        message = "파견을 시작했습니다. 원정 노드를 완료하면 진행됩니다.";
        return true;
    }

    public bool TryResolveDispatch(string id, DispatchAction action, out string message)
    {
        message = "파견 관리는 마을에서 가능합니다.";
        if (!CanManageCompany) return false;
        var record = currentPlayerData.dispatches?.Find(d => d.id == id);
        message = "파견 상태가 변경되었습니다.";
        if (!Enum.IsDefined(typeof(DispatchAction), action) || record == null || (action == DispatchAction.Return && (!record.Complete || record.returned)) ||
            (action == DispatchAction.Claim && !record.returned) ||
            (action == DispatchAction.StopRepeat && (!record.repeat || record.Complete)) ||
            (action == DispatchAction.Cancel && record.Complete)) return false;
        var previous = localSave;
        var previousRecords = currentPlayerData.dispatches;
        var previousStorage = currentPlayerData.accountStorage;
        var changed = new List<CharacterData>();
        var belonging = new List<(CharacterData character, int value, float remainder, string missionId)>();
        try
        {
            currentPlayerData.dispatches = GreedDungeon.Copy(previousRecords);
            record = currentPlayerData.dispatches.Find(d => d.id == id);
            if (action == DispatchAction.Return)
            {
                foreach (var characterId in record.characterIds)
                {
                    var character = CharacterPoolManager.Instance?.Get(characterId)?.character;
                    if (character == null) throw new InvalidOperationException("단원 정보를 불러오지 못했습니다.");
                    belonging.Add((character, character.Belonging, character.BelongingRemainder, character.LastBelongingMissionId));
                    int runs = Mathf.Max(1, record.completedRuns);
                    for (int run = 0; run < runs && character.Belonging < 100; run++)
                        ProgressionRules.GrantMissionBelonging(character, true, true, missionId: run == 0 ? record.id : $"{record.id}:{run}");
                    changed.Add(character);
                }
                record.returned = true;
            }
            else if (action == DispatchAction.Claim)
            {
                var storage = (previousStorage ?? new List<InventorySlotData>()).Select(SharedInventoryUtility.CloneInventorySlot).ToList();
                currentPlayerData.accountStorage = storage;
                int received = 0;
                foreach (var rewards in new[] { record.bankedRewards, record.rewards })
                {
                    if (rewards == null) continue;
                    for (int i = 0; i < rewards.Count;)
                    {
                        if (SharedInventoryUtility.AddCraftedSlot(storage, rewards[i]))
                        {
                            rewards.RemoveAt(i);
                            received++;
                        }
                        else i++;
                    }
                }
                if (received == 0 || (record.completedRuns <= 1 && record.rewards.Count > 0))
                {
                    currentPlayerData.accountStorage = previousStorage;
                    currentPlayerData.dispatches = previousRecords;
                    message = "창고 공간을 확보한 뒤 보상을 수령해 주세요.";
                    return false;
                }
                if ((record.bankedRewards?.Count ?? 0) == 0 && record.rewards.Count == 0)
                    currentPlayerData.dispatches.Remove(record);
            }
            else if (action == DispatchAction.StopRepeat)
                record.repeat = false;
            else if (record.completedRuns > 0)
            {
                record.repeat = false;
                record.progress = record.requiredNodes;
                record.rewards.Clear();
            }
            else currentPlayerData.dispatches.Remove(record);
            localSave = GreedDungeon.Copy(previous);
            localSave.player = SaveMapper.ToDto(currentPlayerData);
            foreach (var character in changed) localSave.characters[character.ID] = SaveMapper.ToDto(character);
            WriteLocalSave();
        }
        catch (Exception e)
        {
            localSave = previous;
            currentPlayerData.dispatches = previousRecords;
            currentPlayerData.accountStorage = previousStorage;
            foreach (var entry in belonging)
            {
                entry.character.Belonging = entry.value;
                entry.character.BelongingRemainder = entry.remainder;
                entry.character.LastBelongingMissionId = entry.missionId;
            }
            Debug.LogError($"파견 처리 저장 실패: {e}");
            message = "저장에 실패했습니다. 처리 전 상태를 유지합니다.";
            return false;
        }
        SharedInventoryUtility.NotifyInventoryChanged();
        message = action == DispatchAction.Return ? "단원이 귀환했습니다. 보상을 수령해 주세요." :
            action == DispatchAction.StopRepeat ? "이번 회차가 끝나면 귀환 대기로 전환됩니다." :
            action == DispatchAction.Claim ? (currentPlayerData.dispatches.Contains(record)
                ? "창고에 들어가는 보상을 수령했습니다. 남은 보상은 보관됩니다." : "보상을 창고에 넣었습니다.") :
            "현재 회차를 취소했습니다. 비용은 반환되지 않습니다.";
        return true;
    }

    internal bool AdvanceDispatches(ActiveQuestRuntime runtime, out int repeatCost, bool shared = false)
    {
        repeatCost = 0;
        if (!localSaveLoaded || localSave?.player == null) return false;
        var source = shared ? localSave.player.dispatches : currentPlayerData?.dispatches;
        if (source == null || !source.Any(d => d != null && !d.Complete)) return true;
        var previous = localSave.player;
        var records = GreedDungeon.Copy(source);
        int spent = 0;
        int availableGold = currentPlayerData.gold;
        if (shared) availableGold = Mathf.Min(availableGold, previous.gold);
        bool changed = false;
        try
        {
            foreach (string key in DispatchSettings.CompletedKeys(runtime))
            {
                foreach (var record in records)
                {
                    if (record == null || record.Complete || record.creditedNodes.Contains(key)) continue;
                    record.creditedNodes.Add(key);
                    record.progress++;
                    changed = true;
                    if (!record.Complete) continue;
                    record.completedRuns++;
                    if (!record.repeat) continue;
                    var settings = DispatchSettings.Current;
                    var mission = settings?.missions.Find(m => m.id == record.missionId);
                    if (record.cost < 0 || record.cost > availableGold - spent || mission == null ||
                        record.difficulty < 0 || record.difficulty >= settings.difficulties.Count)
                    {
                        record.repeat = false;
                        record.repeatStopReason = record.cost > availableGold - spent ? "반복 중지 · 금고 부족" : "반복 중지 · 의뢰 변경";
                        continue;
                    }
                    var nextRewards = settings.RollRewards(mission, settings.difficulties[record.difficulty], record.tier, record.bonusChance);
                    (record.bankedRewards ??= new()).AddRange(record.rewards);
                    record.rewards = nextRewards;
                    record.progress = 0;
                    spent += record.cost;
                }
            }
            if (!changed) return true;
            localSave.player = GreedDungeon.Copy(previous);
            localSave.player.dispatches = records;
            if (spent > 0) localSave.player.gold = (shared ? previous.gold : currentPlayerData.gold) - spent;
            WriteLocalSave();
        }
        catch (Exception e)
        {
            localSave.player = previous;
            Debug.LogError($"파견 진행 저장 실패: {e}");
            return false;
        }
        currentPlayerData.dispatches = GreedDungeon.Copy(records);
        currentPlayerData.gold -= spent;
        repeatCost = spent;
        return true;
    }

    internal void RestoreDispatchProgress(PlayerData player)
    {
        if (player != null && localSave?.player != null)
            player.dispatches = GreedDungeon.Copy(localSave.player.dispatches ?? new List<DispatchData>());
    }

    public bool TryUpgradeFacility(CompanyFacilityType type, out string message)
    {
        message = "시설 강화는 원정 및 멀티플레이 대기방을 나간 뒤 마을에서 가능합니다.";
        if (!CanManageCompany || (int)type < 0 || (int)type >= CompanyFacilitySettings.Current.facilities.Length) return false;
        if (type == CompanyFacilityType.SupplyPouch && SharedCheckpoint?.friendly == null && SharedCheckpoint != null)
        {
            message = "보관 중인 원정을 마무리한 뒤 보급품 주머니를 강화할 수 있습니다.";
            return false;
        }
        PlayerData player = currentPlayerData;
        CompanyFacilitySettings settings = CompanyFacilitySettings.Current;
        int level = player.GetFacilityLevel(type);
        message = "최고 레벨 시설입니다.";
        if (level >= settings.facilities[(int)type].levels.Length) return false;
        CompanyFacilitySettings.Level next = settings.GetLevel(type, level + 1);
        message = "업그레이드에 필요한 골드가 부족합니다.";
        if (next.goldCost < 0 || player.gold < next.goldCost) return false;
        var materials = new Dictionary<InventorySlotData, int>();
        long available = 0;
        if (next.materialCount > 0 && player.accountStorage != null)
            foreach (InventorySlotData slot in player.accountStorage)
                if (slot != null && slot.itemUid == next.materialUid && slot.count > 0 && !slot.craftingLocked &&
                    (slot.material?.properties == null || slot.material.properties.Count == 0) &&
                    MultiplayerSession.Instance?.IsFriendlyStakeLocked(slot) != true)
                {
                    materials[slot] = slot.count;
                    available += slot.count;
                }
        message = "용병단 창고의 강화 재료가 부족합니다.";
        if (next.materialCount < 0 || available < next.materialCount) return false;

        int previousGold = player.gold;
        int[] previousLevels = player.facilityLevels;
        var previousStorage = player.accountStorage == null ? null : new List<InventorySlotData>(player.accountStorage);
        PlayerSaveDTO previousSave = localSave.player;
        try
        {
            player.facilityLevels = new[] { player.GetFacilityLevel(CompanyFacilityType.Storage),
                player.GetFacilityLevel(CompanyFacilityType.Quarters), player.GetFacilityLevel(CompanyFacilityType.QuestOffice),
                player.GetFacilityLevel(CompanyFacilityType.Recruitment), player.GetFacilityLevel(CompanyFacilityType.Dispatch),
                player.GetFacilityLevel(CompanyFacilityType.SupplyPouch), player.GetFacilityLevel(CompanyFacilityType.ExpeditionBag) };
            player.facilityLevels[(int)type] = level + 1;
            player.gold -= next.goldCost;
            int remaining = next.materialCount;
            foreach (var entry in materials)
            {
                int amount = Mathf.Min(remaining, entry.Key.count);
                entry.Key.count -= amount;
                remaining -= amount;
                if (entry.Key.count == 0) player.accountStorage.Remove(entry.Key);
                if (remaining == 0) break;
            }
            localSave.player = SaveMapper.ToDto(player);
            WriteLocalSave();
        }
        catch (Exception e)
        {
            player.gold = previousGold;
            player.facilityLevels = previousLevels;
            if (previousStorage != null)
            {
                player.accountStorage.Clear();
                player.accountStorage.AddRange(previousStorage);
            }
            foreach (var entry in materials) entry.Key.count = entry.Value;
            localSave.player = previousSave;
            message = "저장에 실패하여 강화 비용과 시설 레벨을 복원했습니다.";
            Debug.LogError($"시설 강화 저장 실패: {e}");
            return false;
        }
        SharedInventoryUtility.NotifyInventoryChanged();
        message = $"{settings.facilities[(int)type].title} Lv.{level + 1} 강화 완료";
        return true;
    }

    public bool TryRenameCompany(string value, out string message)
    {
        message = "용병단 이름은 마을에서 변경할 수 있습니다.";
        if (!CanManageCompany) return false;
        value = value?.Trim();
        message = "이름은 1~16자로 입력해 주세요. 줄바꿈과 < > 문자는 사용할 수 없습니다.";
        if (string.IsNullOrWhiteSpace(value) || value.Length > 16 || value.IndexOfAny(new[] { '<', '>', '\n', '\r', '\t' }) >= 0)
            return false;
        string previousName = currentPlayerData.playerName;
        PlayerSaveDTO previousSave = localSave.player;
        try
        {
            currentPlayerData.playerName = value;
            localSave.player = SaveMapper.ToDto(currentPlayerData);
            WriteLocalSave();
        }
        catch (Exception e)
        {
            currentPlayerData.playerName = previousName;
            localSave.player = previousSave;
            message = "이름을 저장하지 못했습니다. 다시 시도해 주세요.";
            Debug.LogError($"용병단 이름 저장 실패: {e}");
            return false;
        }
        message = "용병단 이름을 변경했습니다.";
        return true;
    }

    public bool TryReserveRecruitment(string candidateId, out string message)
    {
        message = "예약은 마을에서 변경할 수 있습니다.";
        if (!CanManageCompany) return false;
        if (candidateId != null && currentPlayerData.recruitmentCandidates?.Exists(
            candidate => candidate != null && candidate.ID == candidateId) != true)
        {
            message = "목록에 없는 용병입니다.";
            return false;
        }
        string previous = currentPlayerData.reservedRecruitmentCandidateId;
        if (candidateId != null && !string.IsNullOrEmpty(previous) && previous != candidateId)
        {
            message = "고용 예약이 가득 찼습니다.";
            return false;
        }
        PlayerSaveDTO previousSave = localSave.player;
        try
        {
            currentPlayerData.reservedRecruitmentCandidateId = candidateId;
            localSave.player = SaveMapper.ToDto(currentPlayerData);
            WriteLocalSave();
        }
        catch (Exception e)
        {
            currentPlayerData.reservedRecruitmentCandidateId = previous;
            localSave.player = previousSave;
            message = "예약을 저장하지 못했습니다.";
            Debug.LogError($"고용 예약 저장 실패: {e}");
            return false;
        }
        message = candidateId == null ? "예약을 해제했습니다." : "고용 후보를 예약했습니다.";
        return true;
    }

    public bool TryDismissCharacter(CharacterData character, bool confirm, out string message)
    {
        PlayerData player = currentPlayerData;
        bool isMissing = character != null && player?.missingCharacterIds?.Contains(character.ID) == true;
        message = "마을에서 보유 단원을 선택해 주세요.";
        if (!CanManageCompany || character == null || (!isMissing && player.characterIds?.Contains(character.ID) != true))
            return false;
        message = "용병단에는 최소 1명의 캐릭터가 남아 있어야 합니다. 마지막 단원은 해고할 수 없습니다.";
        if (!player.characterIds.Exists(id => !string.IsNullOrEmpty(id) && id != character.ID) &&
            !(isMissing && player.missingCharacterIds.Exists(id => !string.IsNullOrEmpty(id) && id != character.ID)))
            return false;
        if (player.dispatches?.Any(d => !d.returned) == true && DispatchSettings.IsAvailable(player, character) &&
            !player.characterIds.Any(id => id != character.ID && DispatchSettings.IsAvailable(player, CharacterPoolManager.Instance?.Get(id)?.character)))
        {
            message = "파견 중에는 출전 가능한 단원을 최소 1명 남겨야 합니다.";
            return false;
        }
        message = "파견·보관 원정 참가 중인 단원은 해고할 수 없습니다.";
        if (DispatchSettings.IsDispatched(character.ID) ||
            MultiplayerSession.Instance?.IsExpeditionCharacterLocked(character.ID) == true)
            return false;
        var equipment = new List<InventorySlotData>();
        foreach (EquipmentType type in new[] { EquipmentType.Helmet, EquipmentType.Armor, EquipmentType.Gloves,
            EquipmentType.Shoes, EquipmentType.Ring, EquipmentType.Necklace, EquipmentType.Weapon, EquipmentType.SubWeapon })
        {
            var slot = SharedInventoryUtility.GetEquippedSlot(character.EquipmentSlots, type);
            if (slot != null) equipment.Add(slot);
        }
        var secondRing = SharedInventoryUtility.GetEquippedSlot(character.EquipmentSlots, EquipmentType.Ring, 2);
        if (secondRing != null) equipment.Add(secondRing);
        if (isMissing) equipment.Clear();
        int occupied = player.accountStorage?.FindAll(slot => slot != null && slot.itemUid > 0 && slot.count > 0).Count ?? 0;
        message = $"장착 장비 {equipment.Count}개를 회수할 창고 공간이 부족합니다.\n빈 공간 {Mathf.Max(0, player.CompanyStorageCapacity - occupied)}칸 / 필요 {equipment.Count}칸";
        if (equipment.Count > 0 && occupied + equipment.Count > player.CompanyStorageCapacity) return false;
        var names = new System.Text.StringBuilder();
        foreach (var slot in equipment)
        {
            ItemDefinitionSO item = GameDataRegistry.Instance.GetItem(slot.itemUid);
            var generated = EquipmentInstanceRepository.Get(slot.equipmentInstanceId);
            if (item == null || (slot.IsGeneratedEquipment() && generated == null) ||
                MultiplayerSession.Instance?.IsFriendlyStakeLocked(slot) == true)
            {
                message = "회수할 장비 정보를 확인할 수 없거나 잠긴 장비가 있습니다.";
                return false;
            }
            names.AppendLine($"• {generated?.generatedName ?? item.itemName}");
        }
        message = $"{character.Name}을(를) 해고하시겠습니까?\n해고한 단원은 되돌릴 수 없습니다.\n\n창고로 회수할 장비 {equipment.Count}개\n" +
            (equipment.Count == 0 ? "장착 장비 없음" : names.ToString());
        if (isMissing)
            message = $"실종된 {character.Name}을(를) 해고하시겠습니까?\n해고한 단원은 구출할 수 없으며 장착 장비도 회수되지 않습니다.\n마지막 구출 대상을 해고하면 해당 구출 의뢰와 미회수 전리품·골드도 사라집니다.";
        if (!confirm) return true;
        LocalPlayerSaveDTO previous = localSave;
        var removedRescueQuestIds = new HashSet<string>();
        var discardedExpeditionIds = new HashSet<string>();
        try
        {
            var updated = JsonConvert.DeserializeObject<LocalPlayerSaveDTO>(JsonConvert.SerializeObject(previous));
            updated.player = GreedDungeon.Copy(SaveMapper.ToDto(player));
            updated.player.accountStorage.AddRange(equipment);
            updated.player.characterIds.RemoveAll(id => id == character.ID);
            updated.player.missingCharacterIds?.RemoveAll(id => id == character.ID);
            updated.player.revivalRequiredCharacterIds?.RemoveAll(id => id == character.ID);
            var rescueQuests = updated.player.questState?.board?
                .Where(entry => entry?.def != null).Select(entry => entry.def).ToList() ?? new List<QuestDef>();
            if (updated.player.acceptedQuest != null) rescueQuests.Add(updated.player.acceptedQuest);
            foreach (var quest in rescueQuests)
            {
                if (!quest.isRescueQuest || quest.rescueCharacterIds == null ||
                    quest.rescueCharacterIds.RemoveAll(id => id == character.ID) == 0)
                    continue;
                if (quest.rescueCharacterIds.Count > 0) continue;
                removedRescueQuestIds.Add(quest.id);
                if (!string.IsNullOrEmpty(quest.sourceQuestId)) discardedExpeditionIds.Add(quest.sourceQuestId);
            }
            updated.player.questState?.board?.RemoveAll(entry => entry?.def != null && removedRescueQuestIds.Contains(entry.def.id));
            if (updated.player.acceptedQuest != null && removedRescueQuestIds.Contains(updated.player.acceptedQuest.id))
                updated.player.acceptedQuest = null;
            foreach (var lost in updated.player.lostExpeditionInventories ?? new List<LostExpeditionInventoryData>())
            {
                if (lost == null) continue;
                lost.characterIds?.RemoveAll(id => id == character.ID);
                if (!discardedExpeditionIds.Contains(lost.sourceQuestId)) continue;
                foreach (var slot in lost.items ?? new List<InventorySlotData>())
                    if (slot != null && slot.IsGeneratedEquipment())
                        updated.player.generatedEquipments?.RemoveAll(item => item != null && item.instanceId == slot.equipmentInstanceId);
            }
            updated.player.lostExpeditionInventories?.RemoveAll(lost => lost != null && discardedExpeditionIds.Contains(lost.sourceQuestId));
            updated.player.activeCharacterIds.RemoveAll(id => id == character.ID);
            updated.player.positions.RemoveAll(position => position.characterId == character.ID);
            updated.characters.Remove(character.ID);
            localSave = updated;
            WriteLocalSave();
        }
        catch (Exception e)
        {
            localSave = previous;
            message = "저장에 실패했습니다. 단원과 장비는 그대로 유지됩니다.";
            Debug.LogError($"단원 해고 저장 실패: {e}");
            return false;
        }
        player.accountStorage ??= new List<InventorySlotData>();
        player.accountStorage.AddRange(equipment);
        player.characterIds.RemoveAll(id => id == character.ID);
        player.missingCharacterIds?.RemoveAll(id => id == character.ID);
        player.revivalRequiredCharacterIds?.RemoveAll(id => id == character.ID);
        player.acceptedQuest?.rescueCharacterIds?.RemoveAll(id => id == character.ID);
        if (player.acceptedQuest != null && removedRescueQuestIds.Contains(player.acceptedQuest.id))
            player.acceptedQuest = null;
        foreach (var lost in player.lostExpeditionInventories ?? new List<LostExpeditionInventoryData>())
            lost?.characterIds?.RemoveAll(id => id == character.ID);
        foreach (string sourceQuestId in discardedExpeditionIds)
            SharedInventoryUtility.DiscardDefeatedExpedition(player, sourceQuestId);
        if (isMissing) QuestManager.Instance?.RemoveDismissedRescueTarget(character.ID, removedRescueQuestIds);
        player.activeCharacterIds?.RemoveAll(id => id == character.ID);
        player.RemovePosition(character.ID);
        character.EquipmentSlots = new EquipmentSlotData();
        character.IsMine = false;
        livingCharacterIds.Remove(character.ID);
        if (CharacterPoolManager.Instance != null && CharacterPoolManager.Instance._pool.Remove(character.ID, out var manager))
            Destroy(manager.gameObject);
        foreach (var unit in new List<CharacterManager>(Characters))
            if (unit != null && unit.character?.ID == character.ID) { Characters.Remove(unit); Destroy(unit.gameObject); }
        if (GameManager.Instance != null)
            foreach (var unit in new List<CharacterManager>(GameManager.Instance.allCharacters))
                if (unit != null && unit.character?.ID == character.ID)
                {
                    GameManager.Instance.UnregisterCharacter(unit);
                    Destroy(unit.gameObject);
                }
        SharedInventoryUtility.NotifyInventoryChanged();
        message = $"{character.Name} 해고 완료 · 장비 {equipment.Count}개를 창고로 회수했습니다.";
        return true;
    }

    public PlayerData GetCurrentPlayerData()
    {
        return _instance.currentPlayerData;
    }

    public void AddCharacterID(string characterID)
    {
        if (_instance.currentPlayerData != null)
        {
            currentPlayerData.characterIds.Add(characterID);
            SavePlayerDataToPlayFab();
        }
    }

    //캐릭터 생성 (고유 ID 발급 후 저장)
    public void CreateCharacter(CharacterData character)
    {
        // 고유 ID 생성
        character.ID = System.Guid.NewGuid().ToString();
        SaveCharacter(character);
    }

    // 캐릭터 데이터를 ID를 키로 저장
    public void SaveCharacter(CharacterData characterData)
    {
        if (MultiplayerSession.Instance != null && MultiplayerSession.Instance.InExpedition) return;
        if (characterData != null && !string.IsNullOrEmpty(characterData.ID))
        {
            if (characterData.IsAlive)
                livingCharacterIds.Add(characterData.ID);
            else
                livingCharacterIds.Remove(characterData.ID);
        }

        if (suppressRemotePersistence)
            return;

        if (!localSaveLoaded)
        {
            Debug.LogError("Local player data must be loaded before saving characters.");
            return;
        }

        try
        {
            localSave.characters[characterData.ID] = SaveMapper.ToDto(characterData);
            WriteLocalSave();
            MultiplayerSession.Instance?.RefreshSavedCharacter(characterData);
        }
        catch (Exception e)
        {
            Debug.LogError($"Local character save failed: {e}");
        }
    }

    public bool TryReviveCharacter(CharacterData character, int goldCost, int essenceCost)
    {
        PlayerData player = currentPlayerData;
        if (!localSaveLoaded || suppressRemotePersistence || character == null || goldCost < 0 || essenceCost < 1 ||
            MultiplayerSession.Instance?.InExpedition == true || QuestManager.Instance?.active != null ||
            player?.characterIds?.Contains(character.ID) != true ||
            player.revivalRequiredCharacterIds?.Contains(character.ID) != true ||
            player.missingCharacterIds?.Contains(character.ID) == true || player.gold < goldCost)
            return false;

        var materials = new List<InventorySlotData>();
        long available = 0;
        if (player.accountStorage != null)
            foreach (InventorySlotData slot in player.accountStorage)
                if (slot != null && slot.itemUid == SharedInventoryUtility.FadedEssenceItemUid && slot.count > 0 &&
                    MultiplayerSession.Instance?.IsFriendlyStakeLocked(slot) != true)
                {
                    materials.Add(slot);
                    available += slot.count;
                }
        if (available < essenceCost) return false;

        LocalPlayerSaveDTO previousSave = localSave;
        var previousStorage = new List<InventorySlotData>(player.accountStorage);
        var previousCounts = new Dictionary<InventorySlotData, int>();
        foreach (InventorySlotData slot in materials) previousCounts[slot] = slot.count;
        var previousRevivalIds = new List<string>(player.revivalRequiredCharacterIds);
        int previousGold = player.gold;
        bool previousAlive = character.IsAlive;
        int previousHp = character.CurrentHp;
        int previousStamina = character.CurrentStamina;
        int previousMentality = character.CurrentMentality;
        try
        {
            character.UpdateFinalStats();
            int remaining = essenceCost;
            foreach (InventorySlotData slot in materials)
            {
                int amount = Mathf.Min(remaining, slot.count);
                slot.count -= amount;
                remaining -= amount;
                if (slot.count == 0) player.accountStorage.Remove(slot);
                if (remaining == 0) break;
            }
            player.gold -= goldCost;
            player.revivalRequiredCharacterIds.RemoveAll(id => id == character.ID);
            character.IsAlive = true;
            character.CurrentHp = Mathf.Max(1, character.FinalStats.MaxHp);
            character.CurrentStamina = character.FinalStats.MaxStamina;
            character.CurrentMentality = character.FinalStats.MaxMentality;
            localSave = JsonConvert.DeserializeObject<LocalPlayerSaveDTO>(JsonConvert.SerializeObject(previousSave));
            localSave.player = SaveMapper.ToDto(player);
            localSave.characters[character.ID] = SaveMapper.ToDto(character);
            WriteLocalSave();
        }
        catch (Exception e)
        {
            localSave = previousSave;
            player.gold = previousGold;
            player.accountStorage.Clear();
            player.accountStorage.AddRange(previousStorage);
            foreach (var entry in previousCounts) entry.Key.count = entry.Value;
            player.revivalRequiredCharacterIds.Clear();
            player.revivalRequiredCharacterIds.AddRange(previousRevivalIds);
            character.IsAlive = previousAlive;
            character.CurrentHp = previousHp;
            character.CurrentStamina = previousStamina;
            character.CurrentMentality = previousMentality;
            Debug.LogError($"부활 저장 실패. 자원과 캐릭터 상태를 복원했습니다: {e}");
            return false;
        }
        livingCharacterIds.Add(character.ID);
        MultiplayerSession.Instance?.RefreshSavedCharacter(character);
        return true;
    }

    // 캐릭터 데이터를 로드하는 메서드
    public void LoadCharacter(string characterId, Action<CharacterData> onCharacterLoaded)
    {
        StartCoroutine(LoadLocalCharacter(characterId, onCharacterLoaded));
    }

    public MultiplayerSession.ExpeditionState SharedCheckpoint => localSave?.sharedCheckpoint;

    public bool HasSharedReceipt(string id) => localSave?.sharedReceipts?.Contains(id) == true;

    public bool SaveSharedCheckpoint(MultiplayerSession.ExpeditionState state)
    {
        if (!localSaveLoaded || localSave?.player == null) return false;
        var previous = localSave;
        try
        {
            localSave = GreedDungeon.Copy(previous);
            var player = localSave.player;
            if (state?.friendly == null && state?.runtime != null && player.reservedExpeditionId != state.id)
            {
                state.travelGold.TryGetValue(player.profileId, out int travel);
                state.sortiePay.TryGetValue(player.profileId, out int pay);
                state.supplyCosts.TryGetValue(player.profileId, out int supplyCost);
                int localCapacity = CompanyFacilitySettings.Current.GetLevel(CompanyFacilityType.SupplyPouch,
                    player.facilityLevels != null && player.facilityLevels.Length > (int)CompanyFacilityType.SupplyPouch ? player.facilityLevels[(int)CompanyFacilityType.SupplyPouch] : 1).capacity;
                bool hasSupply = state.supplyCapacities.TryGetValue(player.profileId, out int capacity);
                if ((hasSupply && (capacity != localCapacity || !state.supplies.ContainsKey(player.profileId) ||
                    supplyCost != CompanyFacilitySettings.Current.CalculateSupplyRefillCost(player.supplies, localCapacity))) ||
                    (!hasSupply && supplyCost != 0))
                    throw new InvalidOperationException("공동 원정 보급 충전 정보를 확인할 수 없습니다.");
                if (!string.IsNullOrEmpty(player.reservedExpeditionId) || travel < 0 ||
                    travel > QuestManager.Instance.GetTravelGoldLimit(state.runtime.def) || supplyCost < 0 || (long)player.gold < (long)travel + pay + supplyCost)
                    throw new InvalidOperationException("공동 원정 반입 여비를 확보할 수 없습니다.");
                player.gold -= travel + supplyCost;
                player.reservedSupplyCost = supplyCost;
                player.reservedTravelGold = travel;
                player.reservedExpeditionId = state.id;
            }
            if (state?.friendly == null && state?.runtime != null && state.supplies.TryGetValue(player.profileId, out int remaining))
            {
                if (!state.supplyCapacities.TryGetValue(player.profileId, out int capacity) || remaining < 0 || remaining > capacity)
                    throw new InvalidOperationException("공동 원정 잔여 보급량이 유효하지 않습니다.");
                player.supplies = remaining;
            }
            if (state == null && previous.sharedCheckpoint?.id == player.reservedExpeditionId &&
                !string.IsNullOrEmpty(player.reservedExpeditionId))
            {
                int spent = previous.sharedCheckpoint.merchantGold?.GetValueOrDefault(player.profileId) ?? 0;
                int earned = previous.sharedCheckpoint.battleGold?.GetValueOrDefault(player.profileId) ?? 0;
                player.gold += Mathf.Clamp(player.reservedTravelGold + Math.Min(0, spent + earned), 0, player.reservedTravelGold);
                player.reservedTravelGold = 0;
                player.reservedSupplyCost = 0;
                player.reservedExpeditionId = null;
            }
            localSave.sharedCheckpoint = GreedDungeon.Copy(state);
            WriteLocalSave();
            if (state == null && currentPlayerData != null)
            {
                currentPlayerData.gold = player.gold;
                currentPlayerData.reservedTravelGold = player.reservedTravelGold;
                currentPlayerData.reservedSupplyCost = player.reservedSupplyCost;
                currentPlayerData.supplies = player.supplies;
                currentPlayerData.reservedExpeditionId = player.reservedExpeditionId;
            }
            return true;
        }
        catch (Exception e)
        {
            localSave = previous;
            Debug.LogError($"공동 원정 체크포인트 저장 실패: {e}");
            return false;
        }
    }

    internal bool SaveGreedDeparture(PlayerSaveDTO player, MultiplayerSession.ExpeditionState state)
    {
        if (!localSaveLoaded || localSave == null || state?.runtime?.greed == null) return false;
        var previous = localSave;
        try
        {
            localSave = GreedDungeon.Copy(previous);
            localSave.player = GreedDungeon.Copy(player);
            localSave.sharedCheckpoint = GreedDungeon.Copy(state);
            WriteLocalSave();
            return true;
        }
        catch (Exception e)
        {
            localSave = previous;
            Debug.LogError($"탐욕던전 출발 저장 실패: {e}");
            return false;
        }
    }

    internal bool SaveGreedProgress(List<CharacterData> characters = null)
    {
        if (!localSaveLoaded || localSave == null || suppressRemotePersistence || currentPlayerData == null ||
            QuestManager.Instance?.active == null ||
            (!GreedDungeon.IsActive && QuestManager.Instance.GetCurrentRouteNode()?.type != QuestRouteNodeType.Rest &&
             QuestManager.Instance.GetCurrentRouteNode()?.encounterId != "wandering_merchant")) return false;
        if (characters == null)
        {
            characters = new List<CharacterData>();
            foreach (string id in QuestManager.Instance.active.partyCharacterIds)
            {
                var manager = GameManager.Instance?.GetAllCharacters().Find(m => m != null && m.character?.ID == id)
                    ?? CharacterPoolManager.Instance?.Get(id);
                if (manager?.character == null) return false;
                characters.Add(manager.character);
            }
        }
        foreach (string id in QuestManager.Instance.active.partyCharacterIds)
            if (!characters.Exists(c => c != null && c.ID == id)) return false;
        var previous = localSave;
        try
        {
            localSave = GreedDungeon.Copy(previous);
            localSave.player = SaveMapper.ToDto(currentPlayerData);
            foreach (var character in characters)
            {
                if (!currentPlayerData.characterIds.Contains(character.ID))
                    throw new InvalidOperationException("원정 참가자 소유권을 확인할 수 없습니다.");
                localSave.characters[character.ID] = SaveMapper.ToDto(character);
            }
            WriteLocalSave();
            foreach (var character in characters)
            {
                if (character.IsAlive) livingCharacterIds.Add(character.ID);
                else livingCharacterIds.Remove(character.ID);
            }
            return true;
        }
        catch (Exception e)
        {
            localSave = previous;
            Debug.LogError($"원정 진행 저장 실패: {e}");
            return false;
        }
    }

    public bool CommitSharedResult(string id, PlayerSaveDTO player, List<CharacterSaveDTO> characters)
    {
        if (!localSaveLoaded) return false;
        if (HasSharedReceipt(id)) return true;
        var previous = localSave;
        try
        {
            localSave = JsonConvert.DeserializeObject<LocalPlayerSaveDTO>(JsonConvert.SerializeObject(previous));
            localSave.player = player;
            foreach (var character in characters)
            {
                if (!player.characterIds.Contains(character.id)) throw new InvalidOperationException("다른 참가자의 캐릭터는 저장할 수 없습니다.");
                localSave.characters[character.id] = character;
            }
            localSave.sharedReceipts ??= new List<string>();
            localSave.sharedReceipts.Add(id);
            localSave.sharedCheckpoint = null;
            WriteLocalSave();
            return true;
        }
        catch (Exception e)
        {
            localSave = previous;
            Debug.LogError($"공동 원정 결과 저장 실패: {e}");
            return false;
        }
    }

    private IEnumerator LoadLocalCharacter(string characterId, Action<CharacterData> onCharacterLoaded)
    {
        string sharedExpeditionId = MultiplayerSession.Instance?.Expedition?.id;
        yield return null;
        if (sharedExpeditionId != null && MultiplayerSession.Instance?.Expedition?.id != sharedExpeditionId)
        {
            onCharacterLoaded?.Invoke(null);
            yield break;
        }
        if (MultiplayerSession.Instance != null && MultiplayerSession.Instance.InExpedition)
        {
            onCharacterLoaded?.Invoke(MultiplayerSession.Instance.LoadExpeditionCharacter(characterId));
            yield break;
        }
        CharacterData character = null;
        try
        {
            if (localSaveLoaded && localSave.characters.TryGetValue(characterId, out CharacterSaveDTO dto))
                character = SaveMapper.FromDto(dto);
            else
                Debug.LogError("Local character data not found for ID: " + characterId);
        }
        catch (Exception e)
        {
            Debug.LogError($"Local character load failed ({characterId}): {e}");
        }
        onCharacterLoaded?.Invoke(character);
    }

    public void SaveCharacterPosition(string characterID, bool isFrontRow)
    {
        if (_instance.currentPlayerData == null)
            return;

        _instance.currentPlayerData.SetPosition(characterID, isFrontRow);
        SavePlayerDataToPlayFab();
    }
}
