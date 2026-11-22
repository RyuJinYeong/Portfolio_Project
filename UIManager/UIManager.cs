using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class UIManager : MonoBehaviour
{
    public static UIManager Instance { get; private set; }
    private BattleLootPickupMessageUI activeItemNotice;

    internal void ShowItemPickup(InventorySlotData slot)
    {
        if (slot == null || battleLootPanelPrefab?.pickupMessagePrefab == null) return;
        if (activeItemNotice == null)
        {
            var canvas = GetComponentInParent<Canvas>()?.rootCanvas;
            activeItemNotice = Instantiate(battleLootPanelPrefab.pickupMessagePrefab, canvas != null ? canvas.transform : transform);
            var rect = (RectTransform)activeItemNotice.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }
        activeItemNotice.ShowItem(SharedInventoryUtility.CloneInventorySlot(slot));
    }

    [Header("Roots")]
    public GameObject battleUiRoot; // 전투 UI 루트
    public GameObject townUiRoot;   // 마을 UI 루트
    public GameObject TownMenuCanvas; // 마을 UI - 월드 스페이스 메뉴 캔버스

    [Header("Town Buttons")]
    public Button storageButton;
    public Button characterManagementButton;
    public Button questButton;
    public Button recruitButton;
    public Button friendlyMatchButton;

    [Header("Town Windows")]
    public TownCharacterManagementPanel characterManagementPanel;
    public TownCharacterManagementPanel partyManagementPanel;
    public InventoryUIController inventoryUIController;
    public GameObject questPanel;
    public GameObject recruitPanel;
    public PartyFormationPanel partyFormationPanel;
    public QuestNodeMapPanel questNodeMapPanel;
    public ExpeditionMapPanel expeditionMapPanel;
    public GameObject friendlyWagerWindow;

    [Header("Global Windows")]
    public LevelGrowthPanel levelGrowthPanel;
    public GreedDungeonPanel greedDungeonPanel;
    public GameSettingsPanel settingsPanel;
    public TownShopPanel wanderingShopPanel;
    public ExpeditionReportPanel expeditionReportPanel;
    public Button settingsButton;
    [SerializeField] private GameObject battleDefeatDialog;
    [SerializeField] private Button battleDefeatContinueButton;
    [SerializeField] private GameObject questAbandonDialog;
    [SerializeField] private Button questAbandonCancelButton;
    [SerializeField] private Button questAbandonConfirmButton;
    [SerializeField] private TMP_Text questAbandonDescription;
    private string questAbandonDefaultDescription;
    [SerializeField] private BattleLootPanel battleLootPanelPrefab;
    [SerializeField] private InventoryItemActionMenuUI inventoryItemActionMenu;

    [Header("Expedition Buttons")]
    public GameObject expeditionButtonRoot;
    public GameObject expeditionInventoryButton;
    public GameObject expeditionPartyManagementButton;
    public GameObject expeditionMapButton;

    private System.Action battleDefeatContinue;
    private float questAbandonPreviousTimeScale = 1f;

    [Header("Camera Focus")]
    public string storageFocusKey = "Storage";
    public string characterManagementFocusKey = "CharacterManage";
    public string questFocusKey = "Quest";
    public string recruitFocusKey = "Employ";

    // 외부(파티편성/게임매니저)로 이벤트 넘겨줄 훅
    public System.Action<QuestDef> onQuestAcceptRequest;

    QuestPanel _questPanel;
    private bool townWindowSession;
    private bool facilityOpenedFromTown;
    private bool facilityReturnToCharacters;

    public GameObject turnOrderPanel;  // 상단 턴 큐 패널
    public GameObject characterPortraitPrefab;  // 캐릭터 초상화 프리팹

    public TextMeshProUGUI turnTimerText; // 남은 턴 시간을 표시하는 텍스트

    public GameObject damageTextPrefab;  // 데미지 텍스트 프리팹
    public GameObject traitAcquisitionPrefab;
    [SerializeField] private RectTransform combatPopupRoot;
    private readonly List<TextMeshProUGUI> activeDamageTexts = new();

    public Button turnEndButton; // 턴 종료 버튼 추가
    public Button counterTurnEndButton; // 자동 대응 버튼 추가
    [Header("Battle Formation")]
    [SerializeField] private Button formationMoveButton;
    [SerializeField] private Canvas formationFloorPrefab;
    [SerializeField] private BattlePotionButton battlePotionButton;
    private Canvas formationFloor;
    private CharacterManager formationMoveActor;
    internal bool ChoosingFormation => formationFloor != null && formationFloor.gameObject.activeSelf;
    internal int FormationClickFrame { get; private set; } = -1;

    public GameObject synergyInfoPanel; // 시너지 정보가 표시되는 패널

    public GameObject skillQueueFramePrefab; // 스킬 큐를 표시할 프레임 Prefab
    public GameObject skillIconPrefab; // 스킬 아이콘 Prefab
    public GameObject counterTargetEntryPrefab;
    private GameObject counterQueueView;
    private int selectedCounterOrder = -1;
    private CharacterManager counterPanelDefender;
    private CharacterManager counterPanelAttacker;
    private CharacterManager counterPanelTarget;
    public Texture2D emptyCounterSlotBackground;
    public Transform counterSkillPanel; // 하단부의 방어자, 방어 대상 스킬 정보 패널    

    public RawImage characterPortrait;
    public Image characterHpImage;
    public Image characterStaminaImage;
    public Image characterMentalityImage;
    public TextMeshProUGUI characterName;

    public TextMeshProUGUI currentHP;
    public TextMeshProUGUI currentStamina;
    public TextMeshProUGUI currentMental;

    public TextMeshProUGUI characterHP;
    public TextMeshProUGUI characterStamina;
    public TextMeshProUGUI characterMental;

    public TextMeshProUGUI characterPhysicalAttack;
    public TextMeshProUGUI characterMagicAttack;
    public TextMeshProUGUI characterPhysicalDefense;
    public TextMeshProUGUI characterMagicDefense;

    public GameObject skillBar;
    public GameObject infoPanel;
    
    // 핫바 버튼 연결을 위한 배열
    public GameObject[] hotbarButtons = new GameObject[12]; // 12개의 핫바 버튼을 위한 GameObject 배열

    public CharacterTargeting characterTargeting;
    public Button skillConcealButton;
    public RawImage skillConcealButtonImage;
    public Texture2D concealEnabledIcon;
    public Texture2D concealDisabledIcon;

    public bool IsSkillConcealEnabled { get; private set; }

    private CharacterManager displayedCharacter;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        if (formationMoveButton != null) formationMoveButton.onClick.AddListener(OpenFormationMove);
        if (storageButton != null &&
            characterManagementPanel != null &&
            storageButton.transform.IsChildOf(characterManagementPanel.transform))
        {
            GameObject townMenuCanvas = GameObject.Find("TownMenuCanvas");
            Transform townStorageButton = townMenuCanvas != null
                ? townMenuCanvas.transform.Find("StorageButton")
                : null;

            if (townStorageButton != null)
                storageButton = townStorageButton.GetComponent<Button>();
        }

        if (characterManagementPanel != null)
            characterManagementPanel.uiManager = this;

        if (partyManagementPanel != null)
            partyManagementPanel.uiManager = this;

        _questPanel = questPanel != null ? questPanel.GetComponent<QuestPanel>() : null;

        if (partyFormationPanel == null)
            partyFormationPanel = GetComponentInChildren<PartyFormationPanel>(true);

        if (questNodeMapPanel == null)
            questNodeMapPanel = GetComponentInChildren<QuestNodeMapPanel>(true);

        if (expeditionMapPanel == null)
            expeditionMapPanel = GetComponentInChildren<ExpeditionMapPanel>(true);

        if (levelGrowthPanel == null)
            levelGrowthPanel = GetComponentInChildren<LevelGrowthPanel>(true);

        if (inventoryItemActionMenu == null)
            inventoryItemActionMenu = GetComponentInChildren<InventoryItemActionMenuUI>(true);

        WireQuestPanel();
        WireInventoryButtons();
    }

    private void OnEnable()
    {
        if (settingsButton != null && settingsPanel != null)
            settingsButton.onClick.AddListener(settingsPanel.Open);
        if (Instance == null)
            Instance = this;

        if (storageButton != null)
            storageButton.onClick.AddListener(OpenCompanyStorage);

        if (characterManagementButton != null)
            characterManagementButton.onClick.AddListener(OpenCharacterManagement);

        if (questButton != null)
            questButton.onClick.AddListener(OpenQuest);

        if (friendlyMatchButton != null)
            friendlyMatchButton.onClick.AddListener(OpenFriendlyMatch);

        if (recruitButton != null)
            recruitButton.onClick.AddListener(OpenRecruit);

        if (skillConcealButton != null)
            skillConcealButton.onClick.AddListener(ToggleSkillConceal);

        UpdateSkillConcealButton();
    }

    private void OnDisable()
    {
        if (ChoosingFormation) formationFloor.gameObject.SetActive(false);
        if (settingsButton != null && settingsPanel != null)
            settingsButton.onClick.RemoveListener(settingsPanel.Open);
        if (storageButton != null)
            storageButton.onClick.RemoveListener(OpenCompanyStorage);

        if (characterManagementButton != null)
            characterManagementButton.onClick.RemoveListener(OpenCharacterManagement);

        if (questButton != null)
            questButton.onClick.RemoveListener(OpenQuest);

        if (friendlyMatchButton != null)
            friendlyMatchButton.onClick.RemoveListener(OpenFriendlyMatch);

        if (recruitButton != null)
            recruitButton.onClick.RemoveListener(OpenRecruit);

        if (skillConcealButton != null)
            skillConcealButton.onClick.RemoveListener(ToggleSkillConceal);

        battleDefeatDialog?.SetActive(false);
        battleDefeatContinue = null;
        if (questAbandonDialog != null && questAbandonDialog.activeSelf)
            Time.timeScale = questAbandonPreviousTimeScale;
        questAbandonDialog?.SetActive(false);
    }

    public void OpenFriendlyMatch()
    {
        MultiplayerRoomPanel roomPanel = GetComponent<MultiplayerRoomPanel>();
        if (roomPanel != null)
            roomPanel.OpenFriendly();
        else
            MultiplayerSession.Instance.OpenFriendlyRoom();
    }

    private void WireQuestPanel()
    {
        if (_questPanel == null) return;

        // 퀘스트 카드에서 "수락" 눌렀을 때 → 상층으로 이벤트 전달(파티 편성 화면이 받게)
        _questPanel.OnAcceptRequest = def =>
        {
            CloseManagedWindows();

            if (partyFormationPanel != null)
                partyFormationPanel.Open(def);
            else
                ReturnCameraWhenAllWindowsClosed();

            onQuestAcceptRequest?.Invoke(def);
        };
    }

    public void Update()
    {
        RefreshFormationMove();
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            if (EscapeWindow.TryCloseTop()) return;
            if (ChoosingFormation) { formationFloor.gameObject.SetActive(false); return; }
            if (characterTargeting != null && characterTargeting.CancelTargeting()) return;
            if (settingsPanel != null) settingsPanel.Open();
            else if (!IsInTown() && (QuestManager.Instance?.active != null || MultiplayerSession.Instance?.InExpedition == true))
                OpenQuestPauseMenu();
            else if (CameraFocusRig.Instance != null && CameraFocusRig.Instance.isFocused)
                CameraFocusRig.Instance.FocusHome();
        }

        if (townWindowSession)
            ReturnCameraWhenAllWindowsClosed();
    }

    private int responseIndex = -1;
    private SkillDefinitionSO responseSkill;
    private bool placementTooltipVisible;

    internal void ChooseCounterPlacement(CharacterManager actor, int index, SkillDefinitionSO skill)
    {
        if (actor == null || skill == null) return;
        var queue = actor.combatHandler.GetCounterSkillQueue();
        if (index < 0 || index >= queue.Count) return;
        bool choose = skill.counterActionType == CounterActionType.Evade ||
            (!skill.isRangedSkill && queue[index].protectedTarget != actor && queue[index].protectedTarget != null);
        if (!choose || formationFloorPrefab == null) { actor.combatHandler.SetOrResetCounterSkill(index, skill); return; }
        formationMoveActor = actor;
        responseIndex = index;
        responseSkill = skill;
        if (formationFloor == null) formationFloor = Instantiate(formationFloorPrefab);
        formationFloor.gameObject.SetActive(true);
    }

    internal void ChooseSnarePlacement(CharacterManager actor, SkillDefinitionSO skill)
    {
        if (formationFloorPrefab == null || actor == null || skill == null) return;
        formationMoveActor = actor;
        responseIndex = -2;
        responseSkill = skill;
        if (formationFloor == null) formationFloor = Instantiate(formationFloorPrefab);
        formationFloor.gameObject.SetActive(true);
    }

    private void OpenFormationMove()
    {
        if (formationFloorPrefab == null || !formationMoveButton.interactable) return;
        if (ChoosingFormation) { formationFloor.gameObject.SetActive(false); return; }
        responseIndex = -1;
        formationMoveActor = TurnManager.Instance.currentCharacter;
        characterTargeting?.StopTargeting();
        if (formationFloor == null) formationFloor = Instantiate(formationFloorPrefab);
        formationFloor.gameObject.SetActive(true);
    }

    private void OnDestroy()
    {
        if (formationFloor != null) Destroy(formationFloor.gameObject);
    }

    private void RefreshFormationMove()
    {
        if (formationMoveButton == null) return;
        var turn = TurnManager.Instance;
        var actor = turn?.currentCharacter;
        var session = MultiplayerSession.Instance;
        bool shared = session != null && session.IsSharedBattle;
        bool visible = turn != null && turn.IsBattleInProgress && actor?.character != null && actor.character.IsAlive &&
            (shared ? session.Battle?.phase == MultiplayerSession.SharedBattlePhase.Attack && session.OwnsBattleCharacter(actor)
                    : actor.character.IsMine && actor.isPlayerTurn && turnEndButton != null && turnEndButton.gameObject.activeSelf);
        formationMoveButton.gameObject.SetActive(visible);
        bool controllable = visible && !turn.FormationMoveInProgress && (!shared || session.CanControlBattleCharacter(actor));
        if (visible && turnEndButton != null) turnEndButton.interactable = controllable;
        if (battlePotionButton != null)
        {
            battlePotionButton.gameObject.SetActive(visible && session?.IsFriendlyMatch != true);
            battlePotionButton.interactable = controllable;
        }
        bool available = false;
        for (int i = 0; controllable && !available && i < FormationUtility.CellCount; i++)
            available = turn.CanMoveFormation(actor, i);
        formationMoveButton.interactable = available;
        if (!ChoosingFormation)
        {
            if (placementTooltipVisible) TooltipManager.Instance?.HideTooltip();
            placementTooltipVisible = false;
            return;
        }
        bool responding = responseIndex >= 0;
        bool placingSnare = responseIndex == -2;
        bool closed = responding
            ? turn == null || !turn.IsBattleInProgress || formationMoveActor?.character?.IsAlive != true ||
              BattlePresentationDirector.Instance?.IsPresenting == true || counterTurnEndButton?.gameObject.activeInHierarchy != true ||
              (shared && !session.CanControlBattleCharacter(formationMoveActor))
            : (placingSnare ? !controllable || actor.GetSkillQueue().Count != 0 : !available) || formationMoveActor != actor || characterTargeting?.selectedSkill != null || !formationMoveButton.gameObject.activeInHierarchy;
        if (closed || Input.GetMouseButtonDown(1) || battlePotionButton?.picker?.activeInHierarchy == true)
        { formationFloor.gameObject.SetActive(false); return; }

        Camera cam = characterTargeting != null ? characterTargeting.BattleCamera : Camera.main;
        if (cam == null) return;
        bool overUI = UnityEngine.EventSystems.EventSystem.current?.IsPointerOverGameObject() == true;
        var spawns = SpawnPointManager.Instance;
        if (spawns == null) return;
        bool hoveredTile = false;
        for (int i = 0; i < formationFloor.transform.childCount; i++)
        {
            var tile = (RectTransform)formationFloor.transform.GetChild(i);
            if (!spawns.PlaceBattleTile(tile, i)) { tile.gameObject.SetActive(false); continue; }
            tile.gameObject.SetActive(true);
            int lead = 0;
            bool canMove = responding ? formationMoveActor.combatHandler.CanReserveResponse(responseIndex, responseSkill, i, out lead)
                : placingSnare ? spawns.CanPlaceSnare(actor, responseSkill, i) : turn.CanMoveFormation(actor, i);
            bool current = formationMoveActor.BattleCell == i;
            bool hover = canMove && !overUI && RectTransformUtility.RectangleContainsScreenPoint(tile, Input.mousePosition, cam);
            Color tint = current ? new Color(1f,.71f,.19f,.95f) :
                hover ? Color.white : canMove ? new Color(.28f,.91f,.81f,.9f) : new Color(.65f,.65f,.65f,.4f);
            for (int edge = 0; edge < tile.childCount; edge++)
                tile.GetChild(edge).GetComponent<Image>().color = tint;
            tint.a = hover ? .6f : current ? .32f : canMove ? .24f : .07f;
            tile.GetComponent<Image>().color = tint;
            if (hover)
            {
                hoveredTile = true;
                string info;
                if (responding)
                {
                    var slot = formationMoveActor.combatHandler.GetCounterSkillQueue()[responseIndex];
                    int chance = formationMoveActor.combatHandler.GetCounterSuccessChancePreview(
                        slot.incomingSkill, actor, slot.protectedTarget ?? formationMoveActor, responseSkill, slot.revealLevel);
                    int reserve = formationMoveActor.combatHandler.GetProtectionReservation(
                        responseSkill, slot.protectedTarget, responseIndex, i);
                    if (reserve == CombatHandler.UnreachableProtectionCost) info = "예약 경로로 접근 불가";
                    else
                    {
                        info = chance > 0 ? $"대응 성공률 {Mathf.Min(95, chance + lead)}%" : "대응 불가";
                        if (lead > 0 && chance > 0) info += $" · 먼저 도착 +{lead}%p";
                        info += $"\n보호 접근 총 지구력 {reserve}";
                        if (responseSkill.counterActionType == CounterActionType.Evade && i != formationMoveActor.BattleCell)
                            info += "\n성공 시 선택한 칸으로 이동";
                    }
                }
                else if (placingSnare) info = $"덫 설치 · 지구력 {responseSkill.staminaCost}";
                else
                {
                    var route = spawns.FindPath(actor, actor.BattleCell, i, 0, false);
                    int cost = turn.FormationCost(actor, route);
                    info = $"이동 {route.Count}칸 · 지구력 {cost}";
                }
                TooltipManager.Instance?.ShowTooltip(info, Input.mousePosition);
                placementTooltipVisible = true;
            }
            if (hover && Input.GetMouseButtonDown(0))
            {
                FormationClickFrame = Time.frameCount;
                if (responding) formationMoveActor.combatHandler.SetOrResetCounterSkill(responseIndex, responseSkill, i);
                else if (placingSnare) spawns.PlaceSnare(actor, responseSkill, i);
                else turn.MoveFormation(actor, i);
                formationFloor.gameObject.SetActive(false);
                return;
            }
        }
        if (!hoveredTile && placementTooltipVisible)
        {
            TooltipManager.Instance?.HideTooltip();
            placementTooltipVisible = false;
        }
    }

    public void UISwitch(UIMode mode)
    {
        bool isTown = (mode == UIMode.Town);

        // 루트 토글
        if (townUiRoot) townUiRoot.SetActive(isTown);
        if (TownMenuCanvas) TownMenuCanvas.SetActive(isTown);
        if (battleUiRoot) battleUiRoot.SetActive(!isTown);

        // 타운 진입 시엔 모든 서브 패널 닫고 기본 상태로
        if (isTown)
        {
            CloseManagedWindows();
            townWindowSession = false;
            CameraFocusRig.Instance?.FocusHome();
        }

        SetExpeditionButtonState(false, !isTown);
    }

    #region 마을내 UI 버튼 조작

    public void OpenCompanyStorage()
    {
        bool keepCharacterManagement = characterManagementPanel != null &&
                                       characterManagementPanel.gameObject.activeInHierarchy;

        BeginTownWindowSession(
            keepCharacterManagement ? characterManagementFocusKey : storageFocusKey);

        if (keepCharacterManagement)
            inventoryUIController?.CloseAll();
        else
            CloseManagedWindows();

        if (inventoryUIController == null)
            return;

        inventoryUIController.SetSelectedCharacter(null);
        SetWindowPosition(inventoryUIController.companyStorageWindow, Vector2.zero);
        inventoryUIController.OpenCompanyStorage();

        if (keepCharacterManagement && inventoryUIController.companyStorageWindow != null)
            inventoryUIController.companyStorageWindow.transform.SetAsLastSibling();
    }

    public void OpenCharacterManagement()
    {
        BeginTownWindowSession(characterManagementFocusKey);
        CloseManagedWindows();

        if (characterManagementPanel != null)
            characterManagementPanel.OpenAndBuild();
    }

    public void OpenQuest()
    {
        BeginTownWindowSession(questFocusKey);
        CloseManagedWindows();

        var accepted = PlayerManager.Instance?.GetCurrentPlayerData()?.acceptedQuest;
        if (accepted != null && QuestManager.Instance?.active == null && partyFormationPanel != null)
        {
            var session = MultiplayerSession.Instance;
            if (PlayerManager.Instance.SharedCheckpoint?.runtime?.def?.id == accepted.id)
            {
                session?.Open();
                return;
            }
            if (session?.Connected == true && (!session.IsHost || session.Formation.savedExpeditionId != null))
                partyFormationPanel.Open(session.Formation.quest ?? accepted);
            else partyFormationPanel.Open(accepted);
            return;
        }

        if (questPanel != null)
            questPanel.SetActive(true);
    }

    public void OpenRecruit()
    {
        BeginTownWindowSession(recruitFocusKey);
        CloseManagedWindows();

        if (recruitPanel != null)
            recruitPanel.SetActive(true);
    }

    public void OpenExpeditionMap()
    {
        if (expeditionMapPanel == null || !IsInTown() || QuestManager.Instance?.active != null ||
            MultiplayerSession.Instance?.InExpedition == true) return;
        var session = MultiplayerSession.Instance;
        if (session?.Connected == true && (!session.IsHost || session.HasOtherParticipants)) return;
        CloseManagedWindows();
        if (!PlayerManager.Instance.CanManageCompany) return;
        expeditionMapPanel.Open();
    }

    public void OpenTownFacility(int facility)
    {
        if (!IsInTown() || PlayerManager.Instance?.CanManageCompany != true || settingsPanel == null) return;
        bool fromCharacters = facility == 3 && characterManagementPanel != null && characterManagementPanel.gameObject.activeInHierarchy;
        CloseManagedWindows();
        switch (facility)
        {
            case 0: settingsPanel.forgePanel.Open(); break;
            case 1: settingsPanel.shopPanel.Open(); break;
            case 2: settingsPanel.dispatchPanel.Open(); break;
            case 3: settingsPanel.companyPanel.Open(); break;
            case 4:
                inventoryUIController.SetSelectedCharacter(null);
                SetWindowPosition(inventoryUIController.companyStorageWindow, Vector2.zero);
                inventoryUIController.OpenCompanyStorage();
                break;
            default: return;
        }
        facilityOpenedFromTown = facility != 4;
        facilityReturnToCharacters = fromCharacters;
    }

    public void ReturnFromFacility()
    {
        if (facilityOpenedFromTown)
        {
            facilityOpenedFromTown = false;
            if (facilityReturnToCharacters) { facilityReturnToCharacters = false; OpenCharacterManagement(); }
            else ReturnToTownCameraWhenIdle();
        }
        else settingsPanel.Open();
    }

    public void OpenCharacterEquipment(CharacterManager characterManager)
    {
        if (characterManager == null || inventoryUIController == null)
            return;

        if (IsInTown())
            BeginTownWindowSession(characterManagementFocusKey);
        inventoryUIController.SetSelectedCharacter(characterManager);
        inventoryUIController.CloseAttachedStorage();
        SetWindowPosition(inventoryUIController.equipmentWindow, Vector2.zero);
        inventoryUIController.OpenEquipment();

        if (inventoryUIController.equipmentWindow != null)
            inventoryUIController.equipmentWindow.transform.SetAsLastSibling();
    }

    public void OpenCharacterEquipment(CharacterData character)
    {
        if (character == null || inventoryUIController == null)
            return;

        inventoryUIController.SetSelectedCharacterData(character);
        inventoryUIController.CloseAttachedStorage();
        SetWindowPosition(inventoryUIController.equipmentWindow, Vector2.zero);
        inventoryUIController.OpenEquipment();

        if (inventoryUIController.equipmentWindow != null)
            inventoryUIController.equipmentWindow.transform.SetAsLastSibling();
    }

    public void OpenCharacterSkills(CharacterManager characterManager)
    {
        if (characterManager == null || inventoryUIController == null)
            return;

        if (IsInTown())
            BeginTownWindowSession(characterManagementFocusKey);
        inventoryUIController.SetSelectedCharacter(characterManager);
        inventoryUIController.OpenSkills();

        if (inventoryUIController.skillWindow != null)
            inventoryUIController.skillWindow.transform.SetAsLastSibling();
    }

    public void OpenCharacterSkills(CharacterData character)
    {
        if (character == null || inventoryUIController == null)
            return;

        inventoryUIController.SetSelectedCharacterData(character);
        inventoryUIController.OpenSkills();

        if (inventoryUIController.skillWindow != null)
            inventoryUIController.skillWindow.transform.SetAsLastSibling();
    }

    public void CloseCharacterManagement()
    {
        if (characterManagementPanel != null)
            characterManagementPanel.gameObject.SetActive(false);

        if (partyManagementPanel != null)
            partyManagementPanel.gameObject.SetActive(false);

        if (IsInTown())
            ReturnCameraWhenAllWindowsClosed();
    }

    public void ReturnToTownCameraWhenIdle()
    {
        ReturnCameraWhenAllWindowsClosed();
    }

    public void CloseTopWindow()
    {
        EscapeWindow.TryCloseTop();
    }

    public void CloseManagedWindows()
    {
        facilityOpenedFromTown = false;
        facilityReturnToCharacters = false;
        if (expeditionMapPanel != null) expeditionMapPanel.gameObject.SetActive(false);
        if (settingsPanel?.dispatchPanel?.window != null) settingsPanel.dispatchPanel.window.SetActive(false);
        if (settingsPanel != null) settingsPanel.gameObject.SetActive(false);
        if (settingsPanel?.companyPanel != null) settingsPanel.companyPanel.gameObject.SetActive(false);
        if (expeditionReportPanel?.window != null) expeditionReportPanel.window.SetActive(false);
        if (settingsPanel?.shopPanel != null) settingsPanel.shopPanel.gameObject.SetActive(false);
        if (wanderingShopPanel != null) wanderingShopPanel.gameObject.SetActive(false);
        if (settingsPanel?.forgePanel?.window != null) settingsPanel.forgePanel.window.gameObject.SetActive(false);
        if (settingsPanel?.forgePanel != null) settingsPanel.forgePanel.gameObject.SetActive(false);
        if (settingsPanel?.alchemyPanel != null) settingsPanel.alchemyPanel.gameObject.SetActive(false);
        if (friendlyWagerWindow != null) friendlyWagerWindow.SetActive(false);
        TooltipManager.Instance?.HideTooltip();
        GetComponent<MultiplayerRoomPanel>()?.Close();

        inventoryItemActionMenu?.Close();

        if (inventoryUIController != null)
            inventoryUIController.CloseAll();

        if (characterManagementPanel != null)
            characterManagementPanel.gameObject.SetActive(false);

        if (partyManagementPanel != null)
            partyManagementPanel.gameObject.SetActive(false);

        if (recruitPanel != null)
            recruitPanel.SetActive(false);

        if (questPanel != null)
            questPanel.SetActive(false);

        if (partyFormationPanel != null)
            partyFormationPanel.Close();

        if (questNodeMapPanel != null)
            questNodeMapPanel.Close();
    }

    public void ReturnToQuestBoardFromPartyFormation()
    {
        if (partyFormationPanel != null)
            partyFormationPanel.Close();

        if (questPanel != null)
            questPanel.SetActive(true);
    }

    public void OpenQuestNodeMap()
    {
        if (questNodeMapPanel != null)
            questNodeMapPanel.Open();
    }

    public void OpenExpeditionPartyManagement()
    {
        if (TurnManager.Instance != null && TurnManager.Instance.IsBattleInProgress)
            return;

        if (partyManagementPanel != null)
        {
            partyManagementPanel.OpenAndBuildExpeditionParty();
        }

        BringExpeditionButtonsToFront();
    }

    public void OpenExpeditionInventory()
    {
        if (inventoryUIController == null)
            return;

        CharacterManager selectedCharacter = partyManagementPanel != null
            ? partyManagementPanel.SelectedCharacter
            : null;

        if (selectedCharacter != null)
            inventoryUIController.SetSelectedCharacter(selectedCharacter);

        SetWindowPosition(inventoryUIController.expeditionInventoryWindow, Vector2.zero);
        inventoryUIController.OpenExpeditionInventory();

        if (inventoryUIController.expeditionInventoryWindow != null)
            inventoryUIController.expeditionInventoryWindow.transform.SetAsLastSibling();
    }

    public void OpenCompanyStorageFromPartyFormation()
    {
        if (inventoryUIController == null)
            return;

        SetWindowPosition(inventoryUIController.companyStorageWindow, Vector2.zero);
        inventoryUIController.OpenCompanyStorage();

        if (inventoryUIController.companyStorageWindow != null)
            inventoryUIController.companyStorageWindow.transform.SetAsLastSibling();
    }

    public void SetExpeditionMapButtonVisible(bool visible)
    {
        if (expeditionMapButton != null)
            expeditionMapButton.SetActive(visible);
    }

    public void SetExpeditionButtonState(bool utilityButtonsVisible, bool mapButtonVisible)
    {
        if (expeditionButtonRoot != null)
            expeditionButtonRoot.SetActive(utilityButtonsVisible || mapButtonVisible);

        if (expeditionInventoryButton != null)
            expeditionInventoryButton.SetActive(utilityButtonsVisible);

        if (expeditionPartyManagementButton != null)
            expeditionPartyManagementButton.SetActive(utilityButtonsVisible);

        SetExpeditionMapButtonVisible(mapButtonVisible);
    }

    public void BringExpeditionButtonsToFront()
    {
        if (partyManagementPanel != null &&
            partyManagementPanel.gameObject.activeInHierarchy)
        {
            partyManagementPanel.transform.SetAsLastSibling();
        }

        if (inventoryUIController != null)
        {
            if (IsOpen(inventoryUIController.companyStorageWindow))
                inventoryUIController.companyStorageWindow.transform.SetAsLastSibling();

            if (IsOpen(inventoryUIController.expeditionInventoryWindow))
                inventoryUIController.expeditionInventoryWindow.transform.SetAsLastSibling();

            if (IsOpen(inventoryUIController.equipmentWindow))
                inventoryUIController.equipmentWindow.transform.SetAsLastSibling();

            if (IsOpen(inventoryUIController.skillWindow))
                inventoryUIController.skillWindow.transform.SetAsLastSibling();
        }

        if (expeditionButtonRoot != null && expeditionButtonRoot.activeInHierarchy)
            expeditionButtonRoot.transform.SetAsLastSibling();
    }

    public void OpenQuestEncounter()
    {
        if (battleUiRoot != null)
            battleUiRoot.SetActive(false);

        if (questNodeMapPanel != null)
            questNodeMapPanel.OpenEncounter();
    }

    public bool OpenPendingLevelUps(System.Action onCompleted = null)
    {
        IEnumerable<CharacterManager> characters = CharacterPoolManager.Instance != null
            ? CharacterPoolManager.Instance.All()
            : Enumerable.Empty<CharacterManager>();

        return OpenPendingLevelUps(characters, onCompleted);
    }

    public bool OpenPendingLevelUps(
        IEnumerable<CharacterManager> characters,
        System.Action onCompleted = null)
    {
        if (levelGrowthPanel == null)
            return false;

        return levelGrowthPanel.Open(
            characters,
            onCompleted);
    }

    public bool OpenBattleDefeat(System.Action onContinue)
    {
        if (battleDefeatDialog == null || battleDefeatContinueButton == null)
        {
            Debug.LogError("[UIManager] Battle defeat dialog is not assigned.");
            return false;
        }

        if (turnEndButton != null)
            turnEndButton.gameObject.SetActive(false);
        if (counterTurnEndButton != null)
            counterTurnEndButton.gameObject.SetActive(false);

        characterTargeting?.StopTargetingAndClearConfirmedLines();
        ClearHotbarButtons();

        battleDefeatContinue = onContinue;
        battleDefeatContinueButton.interactable = true;
        Transform alertRoot = battleDefeatDialog.transform.parent;
        alertRoot.SetAsLastSibling();
        Canvas alertCanvas = alertRoot.GetComponent<Canvas>();
        alertCanvas.overrideSorting = true;
        alertCanvas.sortingOrder = 90;
        battleDefeatDialog.SetActive(true);
        battleDefeatDialog.transform.SetAsLastSibling();

        return true;
    }

    public void ContinueAfterBattleDefeat()
    {
        if (battleDefeatDialog == null || !battleDefeatDialog.activeSelf)
            return;

        battleDefeatContinueButton.interactable = false;
        battleDefeatDialog.SetActive(false);
        System.Action callback = battleDefeatContinue;
        battleDefeatContinue = null;
        callback?.Invoke();
    }

    public void ShowQuestPauseMenu()
    {
        OpenQuestPauseMenu();
    }

    private bool OpenQuestPauseMenu()
    {
        if (questAbandonDialog == null || questAbandonCancelButton == null ||
            questAbandonConfirmButton == null)
        {
            Debug.LogError("[UIManager] Quest abandon dialog is not assigned.");
            return false;
        }

        if (questAbandonDialog.activeSelf)
            return true;

        if (questAbandonDescription != null)
        {
            questAbandonDefaultDescription ??= questAbandonDescription.text;
            questAbandonDescription.text = GreedDungeon.IsActive
                ? $"탐욕던전을 포기하면 전원 생환합니다.\n이번 원정에서 획득한 장비마다 {GreedDungeon.LossChance(QuestManager.Instance.active.greed.floor)}% 확률로 소실됩니다.\n열쇠과 사용한 소모품은 반환되지 않습니다.\n\n포기하시겠습니까?"
                : questAbandonDefaultDescription;
        }

        questAbandonPreviousTimeScale = Time.timeScale;
        Time.timeScale = 0f;
        questAbandonCancelButton.interactable = true;
        questAbandonConfirmButton.interactable = true;
        Transform alertRoot = questAbandonDialog.transform.parent;
        alertRoot.SetAsLastSibling();
        Canvas alertCanvas = alertRoot.GetComponent<Canvas>();
        alertCanvas.overrideSorting = true;
        alertCanvas.sortingOrder = 90;
        questAbandonDialog.SetActive(true);
        questAbandonDialog.transform.SetAsLastSibling();
        return true;
    }

    public void CancelQuestAbandon()
    {
        if (questAbandonDialog == null || !questAbandonDialog.activeSelf)
            return;

        Time.timeScale = questAbandonPreviousTimeScale;
        questAbandonDialog.SetActive(false);
    }

    public void ConfirmQuestAbandon()
    {
        if (questAbandonDialog == null || !questAbandonDialog.activeSelf)
            return;

        questAbandonCancelButton.interactable = false;
        questAbandonConfirmButton.interactable = false;
        CancelQuestAbandon();
        TurnManager.Instance.AbandonExpedition();
    }

    public bool OpenBattleLoot(
        IReadOnlyList<InventorySlotData> loot,
        System.Action onCompleted)
    {
        return OpenBattleLoot(loot, 0, onCompleted);
    }

    public bool OpenBattleLoot(
        IReadOnlyList<InventorySlotData> loot,
        int gold,
        System.Action onCompleted,
        bool settledRewards = false)
    {
        bool hasItems = loot != null &&
            loot.Any(slot => slot != null && slot.itemUid > 0 && slot.count > 0);

        if (!hasItems && gold <= 0)
            return false;

        if (battleLootPanelPrefab == null)
        {
            Debug.LogError("[UIManager] Battle loot panel prefab is not assigned.");
            return false;
        }

        BattleLootPanel panel = Instantiate(battleLootPanelPrefab, transform);
        panel.name = "BattleLoot";

        if (panel.transform is RectTransform rectTransform)
            rectTransform.localScale = Vector3.one;

        panel.Open(loot, gold, onCompleted, settledRewards);
        return true;
    }

    public BattleLootPanel OpenSharedBattleLoot(
        InventorySlotData item,
        string title,
        System.Action onNeed,
        System.Action onPass)
    {
        if (battleLootPanelPrefab == null || item == null)
            return null;

        BattleLootPanel panel = Instantiate(battleLootPanelPrefab, transform);
        panel.name = "SharedBattleLoot";
        if (panel.transform is RectTransform rectTransform)
            rectTransform.localScale = Vector3.one;
        panel.OpenSharedDecision(item, title, onNeed, onPass);
        return panel;
    }

    public bool OpenInventoryItemActionMenu(
        InventorySlotData slot,
        bool directTargetSelection,
        bool allowSell,
        System.Action<CharacterManager> onUseOrEquip,
        System.Action<CharacterManager> onAppraise,
        System.Action onSell,
        System.Action onDiscard)
    {
        if (slot == null || inventoryItemActionMenu == null)
            return false;

        inventoryItemActionMenu.Open(
            slot,
            GetInventoryActionTargets(slot.IsMonsterEssence()),
            directTargetSelection,
            allowSell && IsInTown(),
            onUseOrEquip,
            onAppraise,
            onSell,
            onDiscard);
        return true;
    }

    public void CloseInventoryItemActionMenu()
    {
        inventoryItemActionMenu?.Close();
    }

    private List<CharacterManager> GetInventoryActionTargets(bool includeDead)
    {
        bool isInTown = IsInTown();
        IEnumerable<CharacterManager> candidates = CharacterPoolManager.Instance?.All() ?? Enumerable.Empty<CharacterManager>();
        if (!isInTown && GameManager.Instance != null)
            candidates = GameManager.Instance.GetAllCharacters().Concat(candidates);
        PlayerData playerData = PlayerManager.Instance != null
            ? PlayerManager.Instance.GetCurrentPlayerData()
            : null;
        HashSet<string> expeditionIds = !isInTown && playerData?.activeCharacterIds != null
            ? new HashSet<string>(playerData.activeCharacterIds)
            : null;

        return candidates
            .Where(manager => manager != null &&
                              manager.character != null &&
                              manager.character.IsMine &&
                              (expeditionIds == null ||
                               expeditionIds.Contains(manager.character.ID)))
            .GroupBy(manager => manager.character.ID)
            .Select(group => group.First())
            .Where(manager => includeDead || (manager.character.IsAlive && manager.character.CurrentHp > 0))
            .ToList();
    }

    private void WireInventoryButtons()
    {
        ReplaceButtonAction(
            expeditionInventoryButton != null
                ? expeditionInventoryButton.GetComponent<Button>() ??
                  expeditionInventoryButton.GetComponentInChildren<Button>(true)
                : null,
            OpenExpeditionInventory);
        ReplaceButtonAction(
            expeditionPartyManagementButton != null
                ? expeditionPartyManagementButton.GetComponent<Button>() ??
                  expeditionPartyManagementButton.GetComponentInChildren<Button>(true)
                : null,
            OpenExpeditionPartyManagement);

        Transform partyPanel = partyFormationPanel != null
            ? partyFormationPanel.transform
            : transform.Find("PartyFormationPanel");

        ReplaceButtonAction(
            FindButton(partyPanel, "ExpeditionInventory"),
            OpenExpeditionInventory);
        ReplaceButtonAction(
            FindButton(partyPanel, "Crate"),
            OpenCompanyStorageFromPartyFormation);

        Transform companyStorage = inventoryUIController != null &&
                                   inventoryUIController.companyStorageWindow != null
            ? inventoryUIController.companyStorageWindow.transform
            : transform.Find("CompanyStorageWindow");
        Transform expeditionShortcut = FindDescendant(
            companyStorage,
            "ExpeditionInventoryButtons");

        if (expeditionShortcut == null)
        {
            expeditionShortcut = FindDescendant(
                companyStorage,
                "ExpeditionInventory");
        }

        ReplaceButtonAction(
            FindButton(expeditionShortcut, "ExpandBt"),
            OpenExpeditionInventory);
    }

    private static Button FindButton(Transform root, string objectName)
    {
        Transform target = FindDescendant(root, objectName);

        if (target == null)
            return null;

        return target.GetComponent<Button>() ??
               target.GetComponentInChildren<Button>(true);
    }

    private static Transform FindDescendant(Transform root, string objectName)
    {
        if (root == null)
            return null;

        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
        {
            if (child.name == objectName)
                return child;
        }

        return null;
    }

    private static void ReplaceButtonAction(Button button, UnityEngine.Events.UnityAction action)
    {
        if (button == null || action == null)
            return;

        button.onClick = new Button.ButtonClickedEvent();
        button.onClick.AddListener(action);
    }

    private static bool IsInTown()
    {
        PlayerData playerData = PlayerManager.Instance != null
            ? PlayerManager.Instance.GetCurrentPlayerData()
            : null;

        return playerData == null || playerData.currentStage == "Town";
    }

    private void BeginTownWindowSession(string focusKey)
    {
        townWindowSession = true;
        CameraFocusRig.Instance?.Focus(focusKey);
    }

    private void ReturnCameraWhenAllWindowsClosed()
    {
        if (!townWindowSession || EscapeWindow.HasOpenWindow || HasOpenManagedWindow())
            return;

        townWindowSession = false;
        CameraFocusRig.Instance?.FocusHome();
    }

    private bool HasOpenManagedWindow()
    {
        if (characterManagementPanel != null &&
            characterManagementPanel.gameObject.activeInHierarchy)
        {
            return true;
        }

        if (partyManagementPanel != null &&
            partyManagementPanel.gameObject.activeInHierarchy)
        {
            return true;
        }

        if ((recruitPanel != null && recruitPanel.activeInHierarchy) ||
            (expeditionMapPanel != null && expeditionMapPanel.gameObject.activeInHierarchy) ||
            (questPanel != null && questPanel.activeInHierarchy) ||
            (partyFormationPanel != null &&
             partyFormationPanel.gameObject.activeInHierarchy) ||
            (questNodeMapPanel != null &&
             questNodeMapPanel.gameObject.activeInHierarchy))
        {
            return true;
        }

        return inventoryUIController != null &&
               (IsOpen(inventoryUIController.companyStorageWindow) ||
                IsOpen(inventoryUIController.expeditionInventoryWindow) ||
                IsOpen(inventoryUIController.equipmentWindow) ||
                IsOpen(inventoryUIController.skillWindow));
    }

    private static bool IsOpen(MonoBehaviour window)
    {
        return window != null && window.gameObject.activeInHierarchy;
    }

    private static void SetWindowPosition(MonoBehaviour window, Vector2 position)
    {
        if (window != null && window.transform is RectTransform rect)
            rect.anchoredPosition = position;
    }

    #endregion





    // 데미지 팝업 생성
    public void ShowDamage(int damageAmount, Vector3 worldPosition, bool isCritical = false, bool counterSucceeded = false)
    {
        if (counterSucceeded && damageAmount <= 0) return;
        if (damageTextPrefab == null || Camera.main == null) return;

        // 월드 좌표를 스크린 좌표로 변환
        Vector3 screenPosition = Camera.main.WorldToScreenPoint(worldPosition + Vector3.up * 2);  // 캐릭터 위쪽에 표시되도록 위치 조정

        // 데미지 텍스트 인스턴스 생성 및 캔버스의 자식으로 추가
        if (combatPopupRoot != null) combatPopupRoot.SetAsLastSibling();
        GameObject damageTextInstance = Instantiate(damageTextPrefab, combatPopupRoot != null ? combatPopupRoot : transform);
        damageTextInstance.transform.position = screenPosition;

        TextMeshProUGUI damageText = damageTextInstance.GetComponent<TextMeshProUGUI>();

        // 데미지 텍스트 설정 (-n 형식, 빨간색)
        damageText.text = $"-{damageAmount}";
        damageText.color = isCritical ? new Color(1f, 0.6f, 0.2f) : new Color(1f, 0.3f, 0.25f);
        damageText.fontSize *= isCritical ? 1.35f : counterSucceeded ? 0.85f : 1f;

        // 텍스트를 일정 시간 동안 표시 후 사라지게 하는 코루틴 호출
        StartCoroutine(PopDamage(damageTextInstance, true));
    }

    public void ShowCombatResult(string resultText, Vector3 worldPosition)
    {
        if (resultText is "GuardSuccess" or "ParrySuccess" or "EvadeSuccess" or "BreakSuccess" or "Critical") return;
        MultiplayerSession.Instance?.CaptureBattlePopup(0, resultText, worldPosition);
        if (damageTextPrefab == null || Camera.main == null) return;
        Vector3 screenPosition = Camera.main.WorldToScreenPoint(worldPosition + Vector3.up * 2.5f);
        if (combatPopupRoot != null) combatPopupRoot.SetAsLastSibling();
        GameObject resultTextInstance = Instantiate(damageTextPrefab, combatPopupRoot != null ? combatPopupRoot : transform);
        resultTextInstance.transform.position = screenPosition;
        resultTextInstance.transform.SetAsLastSibling();

        TextMeshProUGUI resultLabel = resultTextInstance.GetComponent<TextMeshProUGUI>();
        resultLabel.text = resultText switch
        {
            "Guard" => "방어",
            "Parry" => "패링",
            "Evade" => "회피",
            "Break" => "파훼",
            _ => resultText
        };
        resultLabel.fontStyle = FontStyles.Bold;
        resultLabel.fontSize *= 1.25f;
        resultLabel.color = resultText switch
        {
            "Guard" => new Color(0.4f, 0.8f, 1f),
            "Parry" => new Color(1f, 0.85f, 0.35f),
            "Evade" => new Color(0.45f, 1f, 0.65f),
            _ => new Color(0.85f, 0.65f, 1f)
        };

        StartCoroutine(PopDamage(resultTextInstance, true));
    }

    public IEnumerator ShowExtraTurnNotification()
    {
        if (combatPopupRoot != null) combatPopupRoot.SetAsLastSibling();
        GameObject notification = Instantiate(damageTextPrefab, combatPopupRoot != null ? combatPopupRoot : transform);
        notification.transform.position = new Vector3(
            Screen.width * 0.5f,
            Screen.height * 0.5f,
            0f);
        notification.transform.SetAsLastSibling();

        TextMeshProUGUI label = notification.GetComponent<TextMeshProUGUI>();
        label.text = "추가 턴 획득";
        label.fontStyle = FontStyles.Bold;
        label.fontSize *= 0.8f;
        label.color = new Color(1f, 0.82f, 0.25f);

        yield return PopDamage(notification);
    }

    public void ShowTraitAcquisition(
        TraitDefinitionSO trait,
        TraitGrade grade)
    {
        if (trait == null || traitAcquisitionPrefab == null)
            return;

        if (combatPopupRoot != null) combatPopupRoot.SetAsLastSibling();
        GameObject notification = Instantiate(traitAcquisitionPrefab, combatPopupRoot != null ? combatPopupRoot : transform);
        notification.transform.position = new Vector3(
            Screen.width * 0.5f,
            Screen.height * 0.5f,
            0f);
        notification.transform.SetAsLastSibling();

        TextMeshProUGUI label = notification.GetComponent<TextMeshProUGUI>();
        var acquired = new TraitRuntimeData { traitId = trait.id, point = TraitGradeUtility.GetGradeValue(grade) };
        label.text = $"{grade}급 {trait.traitName} 획득\n<size=75%>{TownTraitPreviewCardUI.BuildDescription(acquired, trait)}</size>";
        label.fontStyle = FontStyles.Bold;
        label.color = trait.polarity switch
        {
            TraitPolarity.Positive => new Color(0.29f, 0.67f, 0.22f, 1f),
            TraitPolarity.Negative => new Color(0.85f, 0.24f, 0.18f, 1f),
            TraitPolarity.Mixed => new Color(0.9f, 0.67f, 0.2f, 1f),
            _ => Color.white
        };

        StartCoroutine(PopDamage(notification, holdSeconds: 5f));
    }

    // 데미지 텍스트 표시 효과 (팝업 후 서서히 사라짐)
    private IEnumerator PopDamage(GameObject damageTextInstance, bool avoidOverlap = false, float holdSeconds = 0.5f)
    {
        TextMeshProUGUI damageText = damageTextInstance.GetComponent<TextMeshProUGUI>();

        if (avoidOverlap)
        {
            Vector3 screenPosition = damageTextInstance.transform.position;
            activeDamageTexts.RemoveAll(text => text == null);
            damageText.ForceMeshUpdate();
            Vector3 textOffset = damageText.transform.TransformPoint(damageText.textBounds.center) - screenPosition;
            screenPosition += textOffset;
            Vector2 size = damageText.textBounds.size;
            size = Vector2.Scale(size, new Vector2(
                Mathf.Abs(damageText.transform.lossyScale.x),
                Mathf.Abs(damageText.transform.lossyScale.y))) * 1.2f;
            float gap = 8f * Mathf.Abs(damageText.transform.lossyScale.x);
            float left = size.x * 0.5f + gap;
            float right = Mathf.Max(left, Screen.width - left);
            screenPosition.x = Mathf.Clamp(screenPosition.x, left, right);
            float initialX = screenPosition.x;
            for (int i = 0; i < activeDamageTexts.Count; i++)
            {
                TextMeshProUGUI other = activeDamageTexts[i];
                other.ForceMeshUpdate();
                Vector2 otherSize = other.textBounds.size;
                otherSize = Vector2.Scale(otherSize, new Vector2(
                    Mathf.Abs(other.transform.lossyScale.x),
                    Mathf.Abs(other.transform.lossyScale.y)));
                otherSize *= 1.2f;
                Vector3 otherPosition = other.transform.TransformPoint(other.textBounds.center);
                float separationX = (size.x + otherSize.x) * 0.5f + gap;
                float separationY = (size.y + otherSize.y) * 0.5f + gap;
                if (Mathf.Abs(screenPosition.x - otherPosition.x) >= separationX ||
                    Mathf.Abs(screenPosition.y - otherPosition.y) >= separationY)
                    continue;

                screenPosition.x = otherPosition.x + separationX + 1f;
                if (screenPosition.x > right)
                {
                    screenPosition.x = initialX;
                    screenPosition.y = otherPosition.y + separationY + 1f;
                }
                i = -1;
            }
            damageTextInstance.transform.position = screenPosition - textOffset;
            activeDamageTexts.Add(damageText);
        }

        // 텍스트 팝업 효과
        float t = 0f;
        Vector3 originalScale = damageText.transform.localScale;

        while (t < 1f)
        {
            t += Time.deltaTime * 5f;  // 빠르게 팝업하는 효과
            damageText.transform.localScale = originalScale * (1f + t * 0.2f); // 스케일 증가
            damageText.transform.position += Vector3.up * Time.deltaTime * 20; // 약간 위로 이동
            yield return null;
        }

        yield return new WaitForSecondsRealtime(holdSeconds);

        // 텍스트가 서서히 사라지며 축소되는 효과
        t = 1f;
        while (t > 0f)
        {
            t -= Time.deltaTime * 3f;  // 서서히 사라지는 속도
            damageText.color = new Color(damageText.color.r, damageText.color.g, damageText.color.b, t); // 알파 값 조정
            damageText.transform.localScale = originalScale * (1f + t * 0.2f);
            yield return null;
        }

        // 텍스트 오브젝트 삭제
        activeDamageTexts.Remove(damageText);
        Destroy(damageTextInstance);
    }


    // 남은 턴 시간을 업데이트하는 메서드
    public void UpdateTurnTimer(float timeRemaining)
    {
        if (turnTimerText != null)
        {
            turnTimerText.text = Mathf.CeilToInt(timeRemaining).ToString();
        }
    }

    public void UpdateSkillTransparency(CharacterManager characterManager)
    {
        if (characterManager == null || characterManager.character == null)
            return;

        if (characterManager != displayedCharacter)
            return;

        foreach (GameObject button in hotbarButtons)
        {
            if (button == null)
                continue;

            SkillButton skillButton = button.GetComponent<SkillButton>();
            if (skillButton == null || skillButton.skill == null)
                continue;

            SkillDefinitionSO linkedSkill = skillButton.skill;

            CharacterManager protectedTarget = characterManager == TurnManager.Instance?.defenseCharacter
                ? TurnManager.Instance.defenseTarget : characterManager;
            int staminaCost = FormationUtility.GetCounterStaminaCost(linkedSkill, characterManager, protectedTarget);
            ApplySkillCostUI(button, linkedSkill);
            int mentalCost = linkedSkill.mentalCost;

            if (IsSkillConcealEnabled && !linkedSkill.isCounterSkill)
            {
                staminaCost += SkillConcealUtility.GetAdditionalStaminaCost(linkedSkill);
                mentalCost += SkillConcealUtility.GetAdditionalMentalCost(linkedSkill);
            }

            bool canUseSkill =
                characterManager.character.CurrentStamina >= staminaCost &&
                characterManager.character.CurrentMentality >= mentalCost;

            if (linkedSkill.isCounterSkill)
            {
                canUseSkill = false;
                var counterQueue = characterManager.combatHandler.GetCounterSkillQueue();
                for (int index = 0; index < counterQueue.Count; index++)
                {
                    var entry = counterQueue[index];
                    if (entry == null) continue;
                    var victim = entry.protectedTarget ?? characterManager;
                    if (victim != characterManager && (characterManager.character.IsSelfPreservationActive ||
                        linkedSkill.counterActionType == CounterActionType.Evade || entry.incomingSkill?.allowAllyProtection == false)) continue;
                    int refundableStamina = entry.resourcesConsumed ? (entry.paidStaminaCost >= 0 ? entry.paidStaminaCost : entry.skill?.staminaCost ?? 0) : 0;
                    int refundableMentality = entry.resourcesConsumed ? (entry.paidMentalCost >= 0 ? entry.paidMentalCost : entry.skill?.mentalCost ?? 0) : 0;
                    int approachDifference = characterManager.combatHandler.GetProtectionReservation(linkedSkill, entry.protectedTarget ?? protectedTarget, index, entry.responseCell)
                        - characterManager.combatHandler.reservedProtectionStamina;
                    if (characterManager.character.CurrentStamina + refundableStamina >= linkedSkill.staminaCost + approachDifference &&
                        characterManager.character.CurrentMentality + refundableMentality >= mentalCost)
                    { canUseSkill = true; break; }
                }
            }
            bool inactive = !characterManager.isPlayerTurn || !canUseSkill;

            if (characterManager == TurnManager.Instance.defenseCharacter)
            {
                inactive = !canUseSkill;
            }
            if (TurnManager.Instance?.FormationMoveInProgress == true) inactive = true;

            if (MultiplayerSession.Instance != null && !MultiplayerSession.Instance.CanControlBattleCharacter(characterManager))
                inactive = true;

            CanvasGroup canvasGroup = button.GetComponent<CanvasGroup>();
            if (canvasGroup == null)
                canvasGroup = button.AddComponent<CanvasGroup>();

            canvasGroup.alpha = inactive ? 0.3f : 1.0f;

            Button uiButton = button.GetComponent<Button>();
            if (uiButton != null)
                uiButton.interactable = !inactive;
        }

        UpdateSkillConcealButton();
    }


    // 턴 큐 이미지 업데이트 메서드
    public void UpdateTurnOrder(List<CharacterManager> turnQueue, CharacterManager currentCharacter)
    {
        // 기존 턴 큐 UI 초기화
        foreach (Transform child in turnOrderPanel.transform)
        {
            Destroy(child.gameObject);  // 기존 초상화 제거
        }

        // 턴 큐에 있는 모든 캐릭터의 초상화 추가
        foreach (var characterManager in turnQueue)
        {
            if (characterManager == null ||
                characterManager.character == null ||
                !characterManager.character.IsAlive)
            {
                continue;
            }

            GameObject portraitObj = Instantiate(characterPortraitPrefab, turnOrderPanel.transform);
            RawImage portraitImage = portraitObj.GetComponent<RawImage>();
            portraitImage.texture = characterManager.character.Portrait;

            TurnOrderPortraitUI portraitUI = portraitObj.GetComponent<TurnOrderPortraitUI>();
            if (portraitUI == null)
                portraitUI = portraitObj.AddComponent<TurnOrderPortraitUI>();

            portraitUI.Bind(characterManager, characterTargeting);

            // 현재 턴인 캐릭터 강조 표시
            if (characterManager == currentCharacter)
            {
                portraitObj.transform.localScale = Vector3.one * 1.15f; // 크기 1.1배 증가
            }
            else
            {
                portraitObj.transform.localScale = Vector3.one; // 기본 크기
            }
        }
    }

    public void DisplayCharacterInfo(CharacterManager characterManager)
    {
        displayedCharacter = characterManager;
        infoPanel.SetActive(true);
        RefreshDisplayedCharacterInfo();

        skillBar.SetActive(MultiplayerSession.Instance != null && MultiplayerSession.Instance.IsSharedBattle
            ? MultiplayerSession.Instance.OwnsBattleCharacter(characterManager) : characterManager.character.IsMine);

        // 핫바 스킬 업데이트
        UpdateHotbarSkills(characterManager);
    }

    public void RefreshCharacterInfo(CharacterManager characterManager)
    {
        if (characterManager == null || characterManager != displayedCharacter)
            return;

        RefreshDisplayedCharacterInfo();
        UpdateSkillTransparency(characterManager);
    }

    private void RefreshDisplayedCharacterInfo()
    {
        if (displayedCharacter == null || displayedCharacter.character == null)
            return;

        CharacterData characterData = displayedCharacter.character;

        characterPortrait.texture = characterData.Portrait;
        characterName.text = characterData.Name;

        currentHP.text = $"{characterData.CurrentHp}";
        characterHP.text = $"{characterData.FinalStats.MaxHp}";

        if (characterHpImage != null)
        {
            characterHpImage.fillAmount = characterData.FinalStats.MaxHp > 0
                ? Mathf.Clamp01((float)characterData.CurrentHp / characterData.FinalStats.MaxHp)
                : 0f;
        }

        currentStamina.text = $"{characterData.CurrentStamina}";
        characterStamina.text = $"{characterData.FinalStats.MaxStamina}";

        if (characterStaminaImage != null)
        {
            characterStaminaImage.fillAmount = characterData.FinalStats.MaxStamina > 0
                ? Mathf.Clamp01((float)characterData.CurrentStamina / characterData.FinalStats.MaxStamina)
                : 0f;
        }

        currentMental.text = $"{characterData.CurrentMentality}";
        characterMental.text = $"{characterData.FinalStats.MaxMentality}";

        if (characterMentalityImage != null)
        {
            characterMentalityImage.fillAmount = characterData.FinalStats.MaxMentality > 0
                ? Mathf.Clamp01((float)characterData.CurrentMentality / characterData.FinalStats.MaxMentality)
                : 0f;
        }

        characterPhysicalAttack.text = $"{characterData.FinalStats.PhysicalAttack}";
        characterMagicAttack.text = $"{characterData.FinalStats.MagicalAttack}";
        characterPhysicalDefense.text = $"{characterData.FinalStats.PhysicalDefense}";
        characterMagicDefense.text = $"{characterData.FinalStats.MagicalDefense}";

        UpdateSkillConcealButton();
    }

    private void ToggleSkillConceal()
    {
        IsSkillConcealEnabled = !IsSkillConcealEnabled;
        PlayBattleButtonClickSound();
        UpdateSkillConcealButton();

        if (displayedCharacter != null)
            UpdateSkillTransparency(displayedCharacter);
    }

    private void UpdateSkillConcealButton()
    {
        if (skillConcealButtonImage != null)
            skillConcealButtonImage.texture = IsSkillConcealEnabled
                ? concealEnabledIcon
                : concealDisabledIcon;

        if (skillConcealButton != null)
        {
            skillConcealButton.interactable = displayedCharacter != null &&
                displayedCharacter.character != null &&
                displayedCharacter.character.IsAlive &&
                displayedCharacter.isPlayerTurn &&
                (MultiplayerSession.Instance == null ||
                 MultiplayerSession.Instance.CanControlBattleCharacter(displayedCharacter));
        }
    }

    // 핫바 스킬 업데이트 메서드
    public void PlayBattleButtonClickSound()
    {
        SoftKitty.SoundManager.Play2D("bt_down", 0.3f);
    }

    public void PlayBattleTargetConfirmSound(bool enemyTargeting)
    {
        SoftKitty.SoundManager.Play2D(enemyTargeting ? "msg" : "bt_up", enemyTargeting ? 0.45f : 0.35f);
    }

    public void UpdateHotbarSkills(CharacterManager characterManager)
    {
        if (characterManager == null || characterManager.character == null)
            return;

        ClearHotbarButtons();

        int hotbarIndex = 0;

        foreach (SkillRuntimeData runtime in characterManager.character.Skills)
        {
            if (runtime == null)
                continue;

            SkillDefinitionSO skill = GameDataRegistry.Instance.GetSkill(runtime.skillUid);

            if (skill == null)
                continue;

            if (!runtime.quickSlot || !runtime.canUse)
                continue;

            bool showAsCounter = characterManager.combatHandler.isDefenseCharacter;

            if (showAsCounter)
            {
                if (!skill.isCounterSkill)
                    continue;
            }
            else
            {
                if (skill.isCounterSkill)
                    continue;
            }

            if (hotbarIndex >= hotbarButtons.Length)
                break;

            BindHotbarButton(hotbarButtons[hotbarIndex], characterManager, skill, showAsCounter);

            hotbarIndex++;
        }

        UpdateSkillTransparency(characterManager);
    }

    private void ClearHotbarButtons()
    {
        foreach (var buttonObj in hotbarButtons)
        {
            if (buttonObj == null)
                continue;

            SkillButton skillButton = buttonObj.GetComponent<SkillButton>();
            if (skillButton != null)
            {
                skillButton.skill = null;
                skillButton.queueData = null;
                skillButton.queueIndex = -1;
                skillButton.isCounterSkill = false;
            }

            Button button = buttonObj.GetComponent<Button>();
            if (button != null)
            {
                button.onClick.RemoveAllListeners();
                button.interactable = false;
            }

            RawImage rawImage = buttonObj.GetComponent<RawImage>();
            if (rawImage != null)
            {
                rawImage.texture = null;
                rawImage.enabled = false;
            }

            TextMeshProUGUI costText = buttonObj.GetComponentInChildren<TextMeshProUGUI>();
            if (costText != null)
                costText.text = "";

            Image[] images = buttonObj.GetComponentsInChildren<Image>();
            if (images != null && images.Length > 1)
            {
                Image costFrameImage = images[1];
                if (costFrameImage != null)
                    costFrameImage.color = new Color(1f, 1f, 1f, 1f);
            }

            CanvasGroup canvasGroup = buttonObj.GetComponent<CanvasGroup>();
            if (canvasGroup != null)
                canvasGroup.alpha = 1f;
        }
    }

    private void BindHotbarButton(
    GameObject buttonObj,
    CharacterManager characterManager,
    SkillDefinitionSO skill,
    bool isCounterSkill)
    {
        if (buttonObj == null || characterManager == null || skill == null)
            return;

        RawImage rawImage = buttonObj.GetComponent<RawImage>();
        if (rawImage != null)
        {
            rawImage.texture = skill.icon;
            rawImage.enabled = true;
        }

        SkillButton skillButton = buttonObj.GetComponent<SkillButton>();
        if (skillButton != null)
        {
            skillButton.skill = skill;
            skillButton.queueData = null;
            skillButton.queueIndex = -1;
            skillButton.isCounterSkill = isCounterSkill;
        }

        Button button = buttonObj.GetComponent<Button>();
        if (button != null)
        {
            button.onClick.RemoveAllListeners();

            button.interactable = true;
            button.onClick.AddListener(() =>
            {
                PlayBattleButtonClickSound();
                characterTargeting.StartTargeting(skill);
            });
        }

        ApplySkillCostUI(buttonObj, skill);
    }

    private void ApplySkillCostUI(GameObject buttonObj, SkillDefinitionSO skill)
    {
        if (buttonObj == null || skill == null)
            return;

        TextMeshProUGUI costText = buttonObj.GetComponentInChildren<TextMeshProUGUI>();
        Image[] images = buttonObj.GetComponentsInChildren<Image>();

        if (costText == null)
            return;

        Image costFrameImage = null;

        if (images != null && images.Length > 1)
            costFrameImage = images[1];

        CharacterManager protector = displayedCharacter;
        CharacterManager target = protector == TurnManager.Instance?.defenseCharacter
            ? TurnManager.Instance.defenseTarget : protector;
        int staminaCost = FormationUtility.GetCounterStaminaCost(skill, protector, target);
        if (skill.type == SkillType.Physical)
        {
            costText.text = $"{staminaCost}";
            costText.color = new Color(1f, 0.5f, 0f);

            if (costFrameImage != null)
                costFrameImage.color = new Color(1f, 0.7f, 0.4f, 1f);
        }
        else if (skill.type == SkillType.Magical)
        {
            costText.text = staminaCost > 0 ? $"{skill.mentalCost} / {staminaCost}" : $"{skill.mentalCost}";
            costText.color = new Color(0f, 0.5f, 1f);

            if (costFrameImage != null)
                costFrameImage.color = new Color(0.4f, 0.6f, 1f, 1f);
        }
    }

    #region 카운터 스킬 패널 조작

    // 방어 대상과 방어자를 기반으로 패널을 초기화 - 방어대상 선택 시 호출
    public void UpdateCounterSkillPanel(CharacterManager defender, CharacterManager target)
    {
        var attacker = TurnManager.Instance?.currentCharacter;
        if (attacker == null || defender == null || target == null) { ClearCounterSkillPanel(); return; }
        bool same = counterPanelDefender == defender && counterPanelAttacker == attacker && counterPanelTarget == target;
        float scroll = same && counterQueueView != null ? counterQueueView.transform.Find("QueueScroll").GetComponent<ScrollRect>().horizontalNormalizedPosition : 0f;
        int selected = same ? selectedCounterOrder : -1;
        ClearCounterSkillPanel();
        counterPanelDefender = defender; counterPanelAttacker = attacker; counterPanelTarget = target;
        selectedCounterOrder = selected;
        attacker.combatHandler.ResolveConcealForSkillQueue();
        var entries = attacker.GetSkillQueue().Where(a => a != null && defender.combatHandler.GetCounterSkillQueue().Any(c => c.incomingOrder == a.order)).ToList();
        if (entries.Count == 0) return;
        if (!entries.Any(a => a.order == selectedCounterOrder)) selectedCounterOrder = entries[0].order;
        AddSkillFrame(target, entries);
        Canvas.ForceUpdateCanvases();
        counterQueueView.transform.Find("QueueScroll").GetComponent<ScrollRect>().horizontalNormalizedPosition = scroll;
    }

    public void ClearCounterSkillPanel()
    {
        if (counterSkillPanel != null)
            foreach (Transform child in counterSkillPanel) { child.gameObject.SetActive(false); Destroy(child.gameObject); }
        counterQueueView = null;
        counterPanelDefender = counterPanelAttacker = counterPanelTarget = null;
        selectedCounterOrder = -1;
    }

    private void AddSkillFrame(CharacterManager owner, List<SkillQueueData> skillQueue)
    {
        counterQueueView = Instantiate(skillQueueFramePrefab, counterSkillPanel);
        var root = counterQueueView.transform;
        root.Find("Title").GetComponent<TextMeshProUGUI>().text = counterPanelDefender.character.Name + " · 대응 예약";
        root.Find("Resources").GetComponent<TextMeshProUGUI>().text = $"잔여 지구력 {counterPanelDefender.character.CurrentStamina} · 정신력 {counterPanelDefender.character.CurrentMentality}";
        var content = root.Find("QueueScroll/Viewport/Content");
        foreach (var entry in skillQueue) AddSkillIcon(content, entry, owner, entry.order);
    }

    private void AddSkillIcon(Transform parent, SkillQueueData attackQueueData, CharacterManager owner, int orderNumber)
    {
        var defender = counterPanelDefender;
        var queue = defender.combatHandler.GetCounterSkillQueue();
        int index = queue.FindIndex(c => c.incomingOrder == attackQueueData.order && c.protectedTarget == owner);
        if (index < 0) index = queue.FindIndex(c => c.incomingOrder == attackQueueData.order);
        if (index < 0) return;
        var counter = queue[index];
        var item = Instantiate(skillIconPrefab, parent).transform;
        var attackIcon = item.Find("Attack").gameObject;
        var counterIcon = item.Find("Counter").gameObject;
        ApplyAttackSkillIcon(attackIcon, attackQueueData);
        ApplyCounterSkillIcon(counterIcon, counter.skill, index);
        BindCounterChanceContext(counterIcon, attackQueueData, counter.skill, defender, counter.protectedTarget);
        bool hidden = SkillConcealUtility.ShouldHideFromLocalPlayer(attackQueueData) && attackQueueData.revealLevel != RevealLevel.Full;
        item.Find("Order").GetComponent<TextMeshProUGUI>().text = orderNumber + " · " + (hidden ? "미식별 공격" : attackQueueData.skill.skillName);
        int cell = counter.responseCell;
        if (cell < 0 && counter.protectedTarget != defender)
        {
            var route = SpawnPointManager.Instance?.BodyguardPath(defender, defender.BattleCell, counter.protectedTarget, attackQueueData);
            if (route != null) cell = route.Count > 0 ? route[route.Count - 1] : defender.BattleCell;
        }
        var victims = attackQueueData.GetTargets().Where(v => v == defender ||
            (counter.protectedTarget != defender && attackQueueData.CrossesProtection(v, counter.protectedTarget, cell))).ToList();
        int hits = Mathf.Max(1, attackQueueData.skill.damageComponents?.Where(c => c != null).Sum(c => Mathf.Max(1,c.hitCount)) ?? 0);
        item.Find("Count").GetComponent<TextMeshProUGUI>().text = hidden ? "차단 정보 미확인" : $"{victims.Count}명 · {victims.Count * hits}타";
        item.Find("Selected").gameObject.SetActive(selectedCounterOrder == attackQueueData.order);
        foreach (var icon in new[] {attackIcon, counterIcon})
        {
            var button = icon.GetComponent<Button>();
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(() => { selectedCounterOrder = attackQueueData.order; UpdateCounterSkillPanel(defender, owner); });
        }
        if (selectedCounterOrder != attackQueueData.order) return;
        var root = counterQueueView.transform;
        root.Find("DetailTitle").GetComponent<TextMeshProUGUI>().text = hidden ? "미식별 공격" : attackQueueData.skill.skillName + $" · {victims.Count * hits}타 개별 판정";
        foreach (var victim in hidden ? new List<CharacterManager>() : victims)
        {
            var entry = Instantiate(counterTargetEntryPrefab, root.Find("Targets/Viewport/Content")).transform;
            entry.Find("Portrait").GetComponent<RawImage>().texture = victim.character.Portrait;
            entry.Find("Name").GetComponent<TextMeshProUGUI>().text = victim.character.Name;
            int chance = defender.combatHandler.GetCounterSuccessChancePreview(attackQueueData.skill, attackQueueData.user,
                victim, counter.skill, attackQueueData.revealLevel);
            if (chance > 0 && victim != defender && counter.skill?.isRangedSkill == false && defender.combatHandler.CanIntercept(attackQueueData, cell, out int bonus))
                chance = Mathf.Min(95, chance + bonus);
            entry.Find("Chance").GetComponent<TextMeshProUGUI>().text = hidden ? "확률 미확인" : counter.skill == null ? "대응 미지정" : $"{hits}타 · {chance}%";
        }
        var detail = root.Find("Counter").gameObject;
        ApplyCounterSkillIcon(detail, counter.skill, index);
        BindCounterChanceContext(detail, attackQueueData, counter.skill, defender, counter.protectedTarget);
        root.Find("CounterName").GetComponent<TextMeshProUGUI>().text = counter.skill != null ? counter.skill.skillName : "대응 미지정";
        root.Find("CounterCost").GetComponent<TextMeshProUGUI>().text = counter.skill != null
            ? $"지구력 {Mathf.Max(0,counter.paidStaminaCost)} · 정신력 {Mathf.Max(0,counter.paidMentalCost)} / 1회" : "";
        var detailButton = detail.GetComponent<Button>();
        detailButton.onClick.RemoveAllListeners();
        detailButton.onClick.AddListener(() =>
        {
            PlayBattleButtonClickSound();
            if (characterTargeting.isDefenseSkillTargeting)
            {
                ChooseCounterPlacement(defender, index, characterTargeting.selectedSkill);
                characterTargeting.StopTargeting();
            }
            else defender.combatHandler.CycleBasicCounterSkill(index);
        });
        detail.GetComponent<SkillButton>().onRightClick = () => { TooltipManager.Instance?.HideTooltip(); defender.combatHandler.ClearCounterSkillAt(index); };
    }

    private void ApplyAttackSkillIcon(GameObject iconObj, SkillQueueData data)
    {
        if (iconObj == null || data == null || data.skill == null)
            return;

        SkillButton skillButton = iconObj.GetComponent<SkillButton>();
        if (skillButton != null)
        {
            skillButton.skill = data.skill;
            skillButton.queueData = data;
            skillButton.queueIndex = data.order - 1;
            skillButton.isCounterSkill = false;
        }

        RawImage rawImage = iconObj.GetComponent<RawImage>();
        if (rawImage != null)
        {
            if (SkillConcealUtility.ShouldHideFromLocalPlayer(data) &&
                data.revealLevel != RevealLevel.Full)
                rawImage.texture = null;
            else
                rawImage.texture = data.skill.icon;
        }
    }

    private void ApplyCounterSkillIcon(GameObject iconObj, SkillDefinitionSO skill, int queueIndex)
    {
        if (iconObj == null)
            return;

        SkillButton skillButton = iconObj.GetComponent<SkillButton>();
        if (skillButton != null)
        {
            skillButton.skill = skill;
            skillButton.queueData = null;
            skillButton.queueIndex = queueIndex;
            skillButton.isCounterSkill = true;
        }

        RawImage rawImage = iconObj.GetComponent<RawImage>();
        if (rawImage != null)
        {
            rawImage.texture = skill != null ? skill.icon : emptyCounterSlotBackground;
        }
    }

    private void BindCounterChanceContext(
        GameObject iconObj,
        SkillQueueData attackQueueData,
        SkillDefinitionSO counterSkill,
        CharacterManager counterUser,
        CharacterManager protectedTarget)
    {
        if (iconObj == null)
            return;

        SkillButton skillButton = iconObj.GetComponent<SkillButton>();
        if (skillButton == null)
            return;

        skillButton.pairedAttackQueueData = attackQueueData;
        skillButton.pairedCounterSkill = counterSkill;
        skillButton.counterUser = counterUser;
        skillButton.protectedTarget = protectedTarget;
    }
    private SkillDefinitionSO GetDefaultCounterSkill(CharacterManager characterManager)
    {
        if (characterManager == null || characterManager.character == null)
            return null;

        if (characterManager.character.DefaultCounterSkill <= 0)
            return null;

        SkillDefinitionSO defaultCounter =
            GameDataRegistry.Instance.GetSkill(characterManager.character.DefaultCounterSkill);

        if (defaultCounter != null &&
            defaultCounter.counterActionType == CounterActionType.Evade &&
            TurnManager.Instance != null &&
            TurnManager.Instance.defenseCharacter == characterManager &&
            TurnManager.Instance.defenseTarget != characterManager)
        {
            return null;
        }

        return defaultCounter;
    }


    #endregion 


    // 시너지 정보를 UI에 표시하는 메서드 - 구현 보류
    public void UpdateSynergyUI()//List<SynergyEffect> activeSynergies, List<SynergyRule> allSynergies)
    {
        // 활성화된 시너지를 UI에 표시
        foreach (Transform child in synergyInfoPanel.transform)
        {
            Destroy(child.gameObject);  // 기존 UI 아이템 삭제
        }
        /*
        foreach (var synergy in allSynergies)
        {
            //string status = activeSynergies.Contains(synergy.Name) ? " (활성화)" : " (비활성)";
            GameObject newSynergyText = new GameObject(synergy.Name + status);
            newSynergyText.transform.SetParent(synergyInfoPanel.transform);
            newSynergyText.AddComponent<Text>().text = synergy.Name + status; // 텍스트 표시
        }*/
    }
}
