using System.Collections.Generic;
using SoftKitty.InventoryEngine;
using UnityEngine;
using UnityEngine.EventSystems;
using static SoftKitty.InventoryEngine.InventoryHolder;

public class CharacterTargeting : MonoBehaviour
{
    public LineRenderer lineRenderer;
    [Range(0f, 1f)] public float dottedLineAlpha = 0.45f;
    [Range(0f, 1f)] public float enemyTargetLineAlpha = 0.45f;
    [Min(0.1f)] public float dottedPatternLength = 1.2f;

    private Camera mainCamera;
    internal Camera BattleCamera => mainCamera != null && mainCamera.isActiveAndEnabled ? mainCamera : Camera.main;
    private CharacterManager selectedCharacter;
    private CharacterManager selectedTarget;

    private bool terrainTooltip;
    public SkillDefinitionSO selectedSkill;
    private bool selectedSkillConcealed;

    private bool isTargeting = false;
    public bool isDefenseSkillTargeting = false;
    private bool isDefenseCharacterTargeting = false;
    private readonly Dictionary<int, List<(CharacterManager ward, int cost, int bonus)>> protectionTiles = new();
    private readonly Dictionary<int, string> unavailableProtectionTiles = new();
    private int hoveredProtectionCell = -1;
    private int protectionChoice;
    private bool showingProtectionCost;
    private bool showingAttackCost;
    [SerializeField] private Canvas skillAreaPrefab;
    private Canvas skillArea;
    [SerializeField] private Canvas protectionAreaPrefab;
    private Canvas protectionArea;

    public int curveResolution = 50;

    public Color hoverOutlineColor = Color.red;
    public Color selectedOutlineColor = Color.white;

    private Outline currentHoverOutline;
    private Outline selectedCharacterOutline;
    private CharacterManager portraitHoverCharacter;
    private PointerEventData hoverPointer;
    private readonly List<RaycastResult> hoverHits = new();
    private bool presentationOutlinesSuppressed;
    private readonly List<Outline> presentationOutlines = new();
    private SkillQueueData highlightedAction;
    private CharacterManager highlightedProtector;
    private bool highlightedImpactPending;

    private readonly List<LineRenderer> confirmedLineRenderers = new();
    private LineRenderer previewLineRenderer;
    private Material dottedLineMaterial;
    private Texture2D dottedLineTexture;
    private Gradient solidLineGradient;
    private Material[] solidLineMaterials;
    private LineTextureMode solidLineTextureMode;
    private Vector2 solidLineTextureScale;

    void Start()
    {
        mainCamera = Camera.main;
        InitializeLineRenderers();
    }

    void Update()
    {
        if (!isDefenseCharacterTargeting && skillArea != null) skillArea.gameObject.SetActive(false);
        if (!isDefenseCharacterTargeting && protectionArea != null) protectionArea.gameObject.SetActive(false);
        if (UIManager.Instance?.ChoosingFormation == true || UIManager.Instance?.FormationClickFrame == Time.frameCount) return;
        bool selectedCharacterIsAlive = selectedCharacter != null &&
                                        selectedCharacter.character != null &&
                                        selectedCharacter.character.IsAlive;

        if (!selectedCharacterIsAlive && selectedCharacterOutline != null)
            selectedCharacterOutline.enabled = false;

        bool isPresenting = BattlePresentationDirector.Instance != null &&
            BattlePresentationDirector.Instance.IsPresenting;

        if (isPresenting)
        {
            if (!presentationOutlinesSuppressed)
            {
                if (currentHoverOutline != null)
                {
                    currentHoverOutline.enabled = false;
                    currentHoverOutline = null;
                }

                if (selectedCharacterOutline != null)
                    selectedCharacterOutline.enabled = false;

                presentationOutlinesSuppressed = true;
            }

            var director = BattlePresentationDirector.Instance;
            UpdatePresentationHighlights(director.PresentingAction, director.IsImpactPending);
            if (director.IsImpactPending && director.PresentingAction != null)
                RefreshSkillArea(director.PresentingAction.target, director.PresentingAction);

            return;
        }

        if (presentationOutlinesSuppressed)
        {
            UpdatePresentationHighlights(null, false);
            presentationOutlinesSuppressed = false;

            if (selectedCharacterOutline != null && selectedCharacterIsAlive)
            {
                selectedCharacterOutline.OutlineColor = selectedOutlineColor;
                selectedCharacterOutline.enabled = true;
            }
        }

        if (mainCamera == null || !mainCamera.isActiveAndEnabled)
        {
            GameObject mainCameraObject = GameObject.Find("MainCamera");
            mainCamera = mainCameraObject != null
                ? mainCameraObject.GetComponent<Camera>()
                : Camera.main;
        }

        if (mainCamera == null)
            return;

        RaycastHit terrainHit = default;
        bool hoverTerrain = !(isTargeting && selectedSkill?.aimType == SkillAimType.Tile) && !isDefenseCharacterTargeting && !isDefenseSkillTargeting &&
            EventSystem.current?.IsPointerOverGameObject() != true &&
            Physics.Raycast(mainCamera.ScreenPointToRay(Input.mousePosition), out terrainHit, Mathf.Infinity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
        var board = SpawnPointManager.Instance;
        if (hoverTerrain && board != null && board.HitTerrain(terrainHit.transform) is SpawnPointManager.TerrainPiece piece)
        {
            TooltipManager.Instance?.ShowTooltip(board.Describe(piece), Input.mousePosition);
            terrainTooltip = true;
            RefreshTerrainArea(board, piece);
            if (isTargeting && Input.GetMouseButtonDown(0) && board.TryStrikeTerrain(selectedCharacter,selectedSkill,piece.cell))
                StopTargeting();
            if (isTargeting && Input.GetMouseButtonDown(1)) CancelTargeting();
            return;
        }
        if (terrainTooltip) { terrainTooltip = false; TooltipManager.Instance?.HideTooltip(); }
        HandleHoverOutline();

        if (!isTargeting &&
            !isDefenseCharacterTargeting &&
            Input.GetMouseButtonDown(0) &&
            !EventSystem.current.IsPointerOverGameObject())
        {
            Ray ray = mainCamera.ScreenPointToRay(Input.mousePosition);

            if (Physics.Raycast(ray, out RaycastHit hit))
            {
                CharacterManager characterManager = hit.transform.GetComponentInParent<CharacterManager>();

                if (characterManager != null)
                {
                    SelectCharacter(characterManager);
                }
            }
        }

        if (isTargeting)
        {
            HandleSkillTargeting();
        }

        if (isDefenseCharacterTargeting)
        {
            HandleDefenseTargeting();
        }
        if (!isTargeting && !isDefenseCharacterTargeting)
        {
            var hovered = TooltipManager.Instance?.hoveredBattleIcon?.GetComponent<SkillButton>();
            var queued = hovered?.pairedAttackQueueData ?? hovered?.queueData;
            if (queued != null && !queued.skill.isCounterSkill) RefreshSkillArea(queued.target, queued);
        }
    }

    private void HandleSkillTargeting()
    {
        if (!isDefenseSkillTargeting && selectedSkill?.aimType == SkillAimType.Tile)
        {
            if (skillArea != null) skillArea.gameObject.SetActive(false);
            if (Input.GetMouseButtonDown(1)) { CancelTargeting(); return; }
            var board = SpawnPointManager.Instance;
            if (EventSystem.current?.IsPointerOverGameObject() == true || board == null ||
                !board.TryCellPosition(0, out var origin) || !board.TryCellPosition(1, out var across) ||
                !board.TryCellPosition(FormationUtility.LaneCount, out var forward)) return;
            Vector3 x = across - origin, y = forward - origin;
            var plane = new Plane(Vector3.Cross(x, y).normalized, origin);
            Ray ray = mainCamera.ScreenPointToRay(Input.mousePosition);
            if (!plane.Raycast(ray, out float distance)) return;
            Vector3 offset = ray.GetPoint(distance) - origin;
            float cross = Vector3.Dot(x, y);
            float determinant = x.sqrMagnitude * y.sqrMagnitude - cross * cross;
            if (Mathf.Abs(determinant) < .0001f) return;
            int lane = Mathf.RoundToInt((Vector3.Dot(offset, x) * y.sqrMagnitude - Vector3.Dot(offset, y) * cross) / determinant);
            int depth = Mathf.RoundToInt((Vector3.Dot(offset, y) * x.sqrMagnitude - Vector3.Dot(offset, x) * cross) / determinant);
            if (lane < 0 || lane >= FormationUtility.LaneCount || depth < 0 || depth >= FormationUtility.Depth) return;
            int cell = depth * FormationUtility.LaneCount + lane;
            RefreshSkillArea(null, cellOverride: cell);
            if (Input.GetMouseButtonDown(0))
            {
                selectedCharacter.combatHandler.SelectSkill(selectedSkill, null, selectedSkillConcealed, cell);
                StopTargeting();
            }
            return;
        }
        bool hadCost = showingAttackCost;
        showingAttackCost = false;
        CharacterManager hover = portraitHoverCharacter;
        bool overUI = EventSystem.current?.IsPointerOverGameObject() == true;
        if (hover == null && overUI && !isDefenseSkillTargeting)
        {
            if (hoverPointer == null || hoverPointer.currentInputModule != EventSystem.current.currentInputModule)
                hoverPointer = new PointerEventData(EventSystem.current);
            hoverPointer.position = Input.mousePosition;
            EventSystem.current.RaycastAll(hoverPointer, hoverHits);
            if (hoverHits.Count > 0)
                hover = hoverHits[0].gameObject.GetComponentInParent<CharacterManager>();
            hoverHits.Clear();
        }
        if (hover == null && !overUI && Physics.Raycast(mainCamera.ScreenPointToRay(Input.mousePosition), out RaycastHit aimHit))
            hover = aimHit.transform.GetComponentInParent<CharacterManager>();
        RefreshSkillArea(hover);
        if (hadCost && !showingAttackCost && !overUI) TooltipManager.Instance?.HideTooltip();
        if (Input.GetMouseButtonDown(0) && !EventSystem.current.IsPointerOverGameObject())
        {
            Ray ray = mainCamera.ScreenPointToRay(Input.mousePosition);

            if (Physics.Raycast(ray, out RaycastHit hit))
            {
                CharacterManager targetCharacter = hit.transform.GetComponentInParent<CharacterManager>();

                if (targetCharacter != null)
                {
                    SelectTarget(targetCharacter);
                }
            }
        }
        else
        {
            UpdateBezierCurve();
        }
    }

    private void UpdatePresentationHighlights(SkillQueueData action, bool pending)
    {
        var combat = action?.user?.combatHandler;
        var protector = combat?.LastProtectionSucceeded == true ? combat.LastResolvedTarget : null;
        if (highlightedAction == action && highlightedProtector == protector && highlightedImpactPending == pending)
            return;

        foreach (var outline in presentationOutlines)
            if (outline != null) outline.enabled = false;
        presentationOutlines.Clear();
        highlightedAction = action;
        highlightedProtector = protector;
        highlightedImpactPending = pending;
        if (action == null) return;

        var characters = GameManager.Instance?.GetAllCharacters();
        if (characters == null) return;
        foreach (var character in characters)
        {
            if (character?.character?.IsAlive != true) continue;
            bool actor = character == action.user;
            bool protects = pending && protector != null && protector != action.target && character == protector;
            bool target = pending && action.Affects(character);
            if (!actor && !protects && !target) continue;
            var outline = character.GetComponentInChildren<Outline>(true);
            if (outline == null) continue;
            outline.OutlineColor = actor ? new Color(1f, 0.8f, 0.35f) :
                protects ? new Color(0.25f, 0.8f, 1f) : hoverOutlineColor;
            outline.enabled = true;
            presentationOutlines.Add(outline);
        }
    }

    private void RefreshSkillArea(CharacterManager target, SkillQueueData presentation = null, int cellOverride = -1)
    {
        if (skillArea != null) skillArea.gameObject.SetActive(false);
        var skill = presentation != null ? presentation.skill : selectedSkill;
        if (TurnManager.Instance?.IsBattleInProgress != true || skill == null ||
            skillAreaPrefab == null || (skill.aimType != SkillAimType.Tile && target?.character == null)) return;
        if (presentation == null && (!isTargeting || isDefenseSkillTargeting || selectedCharacter?.character == null || !selectedCharacter.character.IsAlive ||
            !selectedCharacter.isPlayerTurn || (skill.aimType != SkillAimType.Tile && (target?.character == null || !target.character.IsAlive)) ||
            (skill.aimType != SkillAimType.Tile && !skill.CanAimAt(selectedCharacter, target)) ||
            MultiplayerSession.Instance?.CanControlBattleCharacter(selectedCharacter) == false ||
            (selectedCharacter.isInMeleeCombat && (selectedSkill.isRangedSkill ||
                (selectedCharacter.meleeTarget != null && selectedCharacter.meleeTarget != target))))) return;
        if (presentation != null && SkillConcealUtility.ShouldHideFromLocalPlayer(presentation) && presentation.revealLevel != RevealLevel.Full) return;
        var area = skill.targetArea;
        if (presentation == null && (skill.aimType != SkillAimType.Tile && !skill.CanAimAt(selectedCharacter, target))) return;
        int center = cellOverride >= 0 ? cellOverride : presentation != null && presentation.targetCell >= 0
            ? presentation.targetCell : target?.BattleCell ?? -1;
        if (center < 0) return;
        var spawns = SpawnPointManager.Instance;
        if (spawns == null) return;
        var source = presentation != null ? presentation.user : selectedCharacter;
        if (source == null) return;
        var route = skill.deliveryType == SkillDeliveryType.Ground ? null : SkillQueueData.PreviewRoute(source, skill, center, presentation);
        int aimSource = presentation != null && presentation.aimSourceCell >= 0 ? presentation.aimSourceCell : source.BattleCell;
        var orientation = presentation ?? new SkillQueueData(skill, source, target, false, 0);
        var aimFacing = new Vector2Int(orientation.aimForwardX, orientation.aimForwardY);
        int settlement = -1;
        int impactSource = presentation != null ? source.BattleCell : aimSource;
        if (!skill.isRangedSkill && route != null && BattlePresentationDirector.Instance?.IsPresenting != true)
        {
            int arrival = route.Count > 0 ? route[route.Count - 1] : source.BattleCell;
            if (route.Count == 0)
            {
                foreach (var earlier in source.GetSkillQueue())
                {
                    if (presentation != null && earlier.order >= presentation.order) break;
                    if (earlier.skill == null || earlier.skill.isRangedSkill || earlier.target == null) continue;
                    var earlierPath = spawns.FindPath(source, arrival, earlier.target.BattleCell,
                        Mathf.Max(1, earlier.skill.meleeTileRange), true);
                    if (earlierPath?.Count > 0) arrival = earlierPath[earlierPath.Count - 1];
                }
            }
            impactSource = arrival;
            var endPath = spawns.SettlementPath(source, arrival, center, center, route, true);
            if (endPath != null) settlement = endPath.Count > 0 ? endPath[endPath.Count - 1] : arrival;
        }
        var pushedCells = new HashSet<int>();
        var collisionCells = new HashSet<int>();
        string pushPreview = "";
        bool hasKnockback = skill.statusEffects != null && skill.statusEffects.Exists(effect => effect != null &&
            GameDataRegistry.Instance.GetStatusEffect(effect.statusEffectId)?.effectType == StatusEffectType.Knockback);
        if (hasKnockback && (skill.isRangedSkill || route != null))
        {
            foreach (var victim in GameManager.Instance.GetAllCharacters())
            {
                if (victim?.character?.IsAlive != true || !skill.CanAffect(source, victim) ||
                    !skill.CoversBattleCell(center, victim.BattleCell, victim.character.IsMine, aimSource, aimFacing)) continue;
                if (spawns.TryKnockbackCell(impactSource, victim, out int destination, out bool collision, out var other))
                {
                    pushedCells.Add(destination);
                    pushPreview += $"\n{victim.character.Name}: 밀치기 성공 시 표시된 칸으로 이동";
                }
                else if (collision)
                {
                    collisionCells.Add(victim.BattleCell);
                    if (other != null) collisionCells.Add(other.BattleCell);
                    pushPreview += other != null
                        ? $"\n{victim.character.Name} ↔ {other.character.Name}: 충돌 시 각각 흐트러짐 1중첩"
                        : $"\n{victim.character.Name}: 벽·오브젝트 충돌 시 흐트러짐 1중첩";
                }
            }
            if (pushPreview.Length > 0) pushPreview = "\n현재 배치 기준 · 상태이상 저항/면역 적용" + pushPreview;
        }
        if (presentation == null && !skill.isRangedSkill &&
            EventSystem.current?.IsPointerOverGameObject() != true)
        {
            string cost;
            if (route == null) cost = "근접 공격 공간 없음 · 도달 가능한 빈 공격 칸이 필요합니다.";
            else
            {
                bool paidApproach = false;
                foreach (var earlier in source.GetSkillQueue())
                {
                    if (earlier?.skill == null) continue;
                    if (earlier.skill.actionCategory == SkillActionCategory.Displacement) paidApproach = false;
                    else if (!earlier.skill.isRangedSkill) paidApproach = true;
                }
                int approach = paidApproach ? 0 : skill.GetApproachStamina(route.Count, selectedCharacter);
                int skillCost = skill.staminaCost + (selectedSkillConcealed ? SkillConcealUtility.GetAdditionalStaminaCost(skill) : 0);
                cost = $"접근 {route.Count}칸 · 지구력 {skillCost + approach} (기술 {skillCost} + 접근 {approach})";
            }
            TooltipManager.Instance?.ShowTooltip(cost + pushPreview, Input.mousePosition);
            showingAttackCost = true;
        }
        else if (presentation == null && pushPreview.Length > 0 && EventSystem.current?.IsPointerOverGameObject() != true)
        {
            TooltipManager.Instance?.ShowTooltip(pushPreview.TrimStart('\n'), Input.mousePosition);
            showingAttackCost = true;
        }
        if (!skill.isRangedSkill && route == null) return;
        if (skillArea == null) skillArea = Instantiate(skillAreaPrefab);
        skillArea.gameObject.SetActive(true);
        for (int i = 0; i < skillArea.transform.childCount; i++)
        {
            var tile = (RectTransform)skillArea.transform.GetChild(i);
            bool affected = skill.CoversBattleCell(center, i, target?.character?.IsMine ?? false, aimSource, aimFacing);
            bool pathCell = route != null && route.Contains(i);
            bool pushed = pushedCells.Contains(i), collided = collisionCells.Contains(i);
            bool visible = (affected || pathCell || i == settlement || pushed || collided) && spawns.PlaceBattleTile(tile, i);
            tile.gameObject.SetActive(visible);
            if (!visible) continue;
            bool occupied = spawns.IsOccupied(i, null);
            bool primary = i == center;
            int style = !occupied ? 2 : primary ? 0 : 1;
            for (int child = 0; child < tile.childCount; child++)
            {
                var layer = tile.GetChild(child);
                bool showPath = pathCell && (i != center || !affected);
                layer.gameObject.SetActive(collided ? child == 0 : child == 4 ? i == settlement || pushed : child == 3 ? showPath : affected && child == style);
                if (child == 3 && showPath)
                    for (int edge = 0; edge < layer.childCount; edge++)
                        layer.GetChild(edge).gameObject.SetActive(!affected);
            }
        }
    }

    private void RefreshTerrainArea(SpawnPointManager board, SpawnPointManager.TerrainPiece piece)
    {
        var definition = board.Definition(piece);
        if (TurnManager.Instance?.IsBattleInProgress != true || skillAreaPrefab == null || definition == null ||
            (definition.hidePlacement && !piece.identified)) return;
        if (skillArea == null) skillArea = Instantiate(skillAreaPrefab);
        skillArea.gameObject.SetActive(true);
        var occupied = new HashSet<int>(board.TerrainCells(piece));
        var chain = board.BlastChain(piece);
        bool explosion = piece.kind == SpawnPointManager.TerrainKind.Barrel || piece.kind == SpawnPointManager.TerrainKind.Crystal;
        for (int cell = 0; cell < skillArea.transform.childCount; cell++)
        {
            bool area = false;
            if (explosion) area = chain.Exists(p => board.TerrainAffectsCell(p, cell));
            else if (piece.kind == SpawnPointManager.TerrainKind.Nest)
            {
                foreach (int origin in occupied)
                    if (FormationUtility.Distance(origin, cell) == 1) { area = true; break; }
                area &= !occupied.Contains(cell);
            }
            else if (definition.enemyDamageBonus > 0) area = true;
            else area = occupied.Contains(cell);
            var tile = (RectTransform)skillArea.transform.GetChild(cell);
            tile.gameObject.SetActive((area || occupied.Contains(cell)) && board.PlaceBattleTile(tile, cell));
            if (!tile.gameObject.activeSelf) continue;
            int style = occupied.Contains(cell) ? 3 : piece.kind == SpawnPointManager.TerrainKind.Nest
                ? board.IsOpenCell(cell) && !board.IsOccupied(cell, null) ? 4 : 0 : 1;
            for (int child = 0; child < tile.childCount; child++)
            {
                var layer = tile.GetChild(child);
                layer.gameObject.SetActive(child == style);
                if (child == 3)
                    for (int edge = 0; edge < layer.childCount; edge++) layer.GetChild(edge).gameObject.SetActive(true);
            }
        }
    }

    private void HandleDefenseTargeting()
    {
        var turn = TurnManager.Instance;
        if (turn == null || turn.defenseCharacter != selectedCharacter || turn.defenseTarget != null ||
            selectedCharacter?.character?.IsAlive != true || !turn.IsBattleInProgress)
        {
            StopTargeting();
            return;
        }
        if (Input.GetMouseButtonDown(1)) { CancelTargeting(); return; }
        bool hovered = false;
        if (protectionArea != null)
        for (int cell = 0; cell < protectionArea.transform.childCount; cell++)
        {
            var tile = (RectTransform)protectionArea.transform.GetChild(cell);
            if (!tile.gameObject.activeSelf) continue;
            if (BattleCamera != null) tile.GetChild(2).rotation = BattleCamera.transform.rotation;
            if (hovered || EventSystem.current?.IsPointerOverGameObject() == true ||
                !RectTransformUtility.RectangleContainsScreenPoint(tile, Input.mousePosition, BattleCamera)) continue;
            hovered = true;
            if (!protectionTiles.TryGetValue(cell, out var options))
            {
                TooltipManager.Instance?.ShowTooltip(unavailableProtectionTiles[cell], Input.mousePosition);
                showingProtectionCost = true;
                continue;
            }
            if (hoveredProtectionCell != cell) protectionChoice = 0;
            hoveredProtectionCell = cell;
            if (options.Count > 1 && Input.mouseScrollDelta.y != 0f)
                protectionChoice = (protectionChoice + (Input.mouseScrollDelta.y > 0 ? 1 : options.Count - 1)) % options.Count;
            var option = options[protectionChoice];
            tile.GetChild(2).GetComponent<TMPro.TMP_Text>().text = $"+{option.bonus}%";
            string label = option.ward == selectedCharacter ? "자기 대응" : $"보호 · {option.ward.character.Name}";
            TooltipManager.Instance?.ShowTooltip($"{label}\n접근 지구력 {option.cost}\n선착 추가 성공률 +{option.bonus}%p\n(차단 가능한 공격 중 최소 보너스)" +
                (options.Count > 1 ? "\n휠로 보호 대상 변경" : ""), Input.mousePosition);
            showingProtectionCost = true;
            if (Input.GetMouseButtonDown(0))
            {
                selectedCharacter.combatHandler.SetDefenseTarget(option.ward, cell);
                if (turn.defenseTarget != null)
                {
                    StopTargeting();
                    UIManager.Instance.UpdateHotbarSkills(selectedCharacter);
                }
            }
        }
        if (!hovered && protectionTiles.Count == 0)
        {
            TooltipManager.Instance?.ShowTooltip("현재 차단할 수 있는 경로가 없습니다.\n붉은 칸에 커서를 올리면 이유를 확인할 수 있습니다.\n우클릭으로 방어자 선택 취소", Input.mousePosition);
            showingProtectionCost = true;
            return;
        }
        if (!hovered && showingProtectionCost)
        {
            hoveredProtectionCell = -1;
            TooltipManager.Instance?.HideTooltip();
            showingProtectionCost = false;
        }
    }
    public void OpenPlayerInventory()
    {
        //CharacterInventory.OpenWindow();

        Debug.Log("원정대 창고 열람");
    }

    public void OpenPlayerEquipment()
    {
        /*
        if (selectedCharacter != null && selectedCharacter.character.IsMine)
            selectedCharacter.character.CharacterEquipment.OpenWindow();
        */
    }

    public void OpenSkills()
    {
        if (selectedCharacter != null && selectedCharacter.character.IsMine)
            ItemManager.PlayerInventoryHolder.OpenWindowByName("Skills", "Skills");
    }

    private void HandleHoverOutline()
    {
        if (portraitHoverCharacter != null &&
            portraitHoverCharacter.character != null &&
            portraitHoverCharacter.character.IsAlive)
        {
            if (portraitHoverCharacter == selectedCharacter)
            {
                if (currentHoverOutline != null &&
                    currentHoverOutline != selectedCharacterOutline)
                {
                    currentHoverOutline.enabled = false;
                }

                currentHoverOutline = null;
                return;
            }

            Outline portraitOutline = portraitHoverCharacter.GetComponentInChildren<Outline>(true);

            if (currentHoverOutline != null && currentHoverOutline != portraitOutline)
                currentHoverOutline.enabled = false;

            currentHoverOutline = portraitOutline;

            if (currentHoverOutline != null)
            {
                currentHoverOutline.OutlineColor = hoverOutlineColor;
                currentHoverOutline.enabled = true;
            }

            return;
        }

        Ray ray = mainCamera.ScreenPointToRay(Input.mousePosition);

        if (Physics.Raycast(ray, out RaycastHit hit))
        {
            CharacterManager characterManager = hit.transform.GetComponentInParent<CharacterManager>();

            if (characterManager != null &&
                characterManager.character != null &&
                characterManager.character.IsAlive)
            {
                if (selectedCharacter == characterManager)
                {
                    if (currentHoverOutline != null)
                    {
                        currentHoverOutline.enabled = false;
                        currentHoverOutline = null;
                    }

                    return;
                }

                Outline hoveredOutline = characterManager.GetComponentInChildren<Outline>(true);

                if (currentHoverOutline != null &&
                    currentHoverOutline != hoveredOutline)
                {
                    currentHoverOutline.enabled = false;
                }

                currentHoverOutline = hoveredOutline;

                if (currentHoverOutline != null)
                {
                    currentHoverOutline.OutlineColor = hoverOutlineColor;
                    currentHoverOutline.enabled = true;
                }
            }
            else
            {
                if (currentHoverOutline != null)
                {
                    currentHoverOutline.enabled = false;
                    currentHoverOutline = null;
                }
            }
        }
        else if (currentHoverOutline != null)
        {
            currentHoverOutline.enabled = false;
            currentHoverOutline = null;
        }
    }

    private void ChangeCursor(string cursorType)
    {
        Texture2D cursorTexture = Resources.Load<Texture2D>($"Cursor/Cursor_{cursorType}");

        if (cursorTexture == null)
            return;

        Vector2 cursorHotspot = new Vector2(cursorTexture.width * 0.3f, 0);
        Cursor.SetCursor(cursorTexture, cursorHotspot, CursorMode.Auto);
    }

    public void SelectCharacter(CharacterManager characterManager)
    {
        if (characterManager == null ||
            characterManager.character == null ||
            !characterManager.character.IsAlive)
        {
            return;
        }

        if (isTargeting || isDefenseCharacterTargeting)
        {
            ChangeCursor("Basic");
            return;
        }

        if (selectedCharacterOutline != null)
        {
            selectedCharacterOutline.enabled = false;
        }

        selectedCharacter = characterManager;
        UIManager.Instance.DisplayCharacterInfo(characterManager);

        if (selectedCharacter.character.IsMine)
        {
            /*
            ItemManager.PlayerEquipmentHolder = selectedCharacter.character.CharacterEquipment;
            HoverInformation.SetCompareHolder(selectedCharacter.character.CharacterEquipment);
            */
        }

        selectedCharacterOutline = selectedCharacter.GetComponentInChildren<Outline>(true);

        if (selectedCharacterOutline != null)
        {
            selectedCharacterOutline.OutlineColor = selectedOutlineColor;
            selectedCharacterOutline.enabled =
                BattlePresentationDirector.Instance == null ||
                !BattlePresentationDirector.Instance.IsPresenting;
        }

        RefreshConfirmedTargetLines();

        if (currentHoverOutline == selectedCharacterOutline)
        {
            currentHoverOutline = null;
        }
    }

    public void StartTargeting(SkillDefinitionSO skill)
    {
        if (MultiplayerSession.Instance != null && !MultiplayerSession.Instance.CanControlBattleCharacter(selectedCharacter)) return;
        if (selectedCharacter == null ||
            selectedCharacter.character == null ||
            !selectedCharacter.character.IsAlive ||
            skill == null)
            return;

        bool isDefenseTurn = TurnManager.Instance != null &&
                             TurnManager.Instance.defenseCharacter == selectedCharacter;

        if (!selectedCharacter.isPlayerTurn && !(skill.isCounterSkill && isDefenseTurn))
            return;

        if (isDefenseTurn &&
            skill.counterActionType == CounterActionType.Evade &&
            TurnManager.Instance.defenseTarget != selectedCharacter &&
            !selectedCharacter.combatHandler.GetCounterSkillQueue().Exists(slot => slot.protectedTarget == selectedCharacter))
        {
            return;
        }

        if (skill.installedObject != null)
        {
            StopTargeting();
            UIManager.Instance.ChooseSnarePlacement(selectedCharacter, skill);
            return;
        }
        selectedSkill = skill;
        selectedSkillConcealed = !skill.isCounterSkill &&
            UIManager.Instance != null &&
            UIManager.Instance.IsSkillConcealEnabled;
        RefreshConfirmedTargetLines();
        SetLineRendererVisible(previewLineRenderer, true);

        if (selectedSkill.isCounterSkill)
        {
            ChangeCursor("Deff");
            isTargeting = true;
            isDefenseSkillTargeting = true;
        }
        else if (selectedSkill.isRangedSkill)
        {
            ChangeCursor("Shoot");
            isTargeting = true;
            isDefenseSkillTargeting = false;
        }
        else
        {
            ChangeCursor("Attack");
            isTargeting = true;
            isDefenseSkillTargeting = false;
        }
    }

    public void PreviewCharacter(CharacterManager characterManager)
    {
        if (characterManager == null ||
            characterManager.character == null ||
            !characterManager.character.IsAlive ||
            (BattlePresentationDirector.Instance != null &&
             BattlePresentationDirector.Instance.IsPresenting))
        {
            return;
        }

        portraitHoverCharacter = characterManager;
        HandleHoverOutline();
    }

    public void ClearCharacterPreview(CharacterManager characterManager)
    {
        if (portraitHoverCharacter != characterManager)
            return;

        portraitHoverCharacter = null;

        if (currentHoverOutline != null)
        {
            currentHoverOutline.enabled = false;
            currentHoverOutline = null;
        }

        if (selectedCharacterOutline != null &&
            selectedCharacter != null &&
            selectedCharacter.character != null &&
            selectedCharacter.character.IsAlive)
        {
            selectedCharacterOutline.OutlineColor = selectedOutlineColor;
            selectedCharacterOutline.enabled =
                BattlePresentationDirector.Instance == null ||
                !BattlePresentationDirector.Instance.IsPresenting;
        }
    }

    void UpdateBezierCurve()
    {
        if (selectedCharacter == null || previewLineRenderer == null || mainCamera == null)
            return;

        Vector3 startPosition = ActionBlock_BattleProjectileVfx.ResolveTargetPosition(selectedCharacter.transform);

        Vector3 mousePosition = mainCamera.ScreenToWorldPoint(
            new Vector3(
                Input.mousePosition.x,
                Input.mousePosition.y,
                mainCamera.transform.position.y - selectedCharacter.transform.position.y));

        Vector3 controlPoint = (startPosition + mousePosition) / 2;
        controlPoint.y += 2.0f;

        DrawBezierCurve(previewLineRenderer, startPosition, controlPoint, mousePosition, true);
    }

    public void SelectTarget(CharacterManager target)
    {
        if (selectedCharacter == null ||
            selectedSkill == null ||
            target == null ||
            target.character == null ||
            !target.character.IsAlive)
            return;

        if (!selectedSkill.isCounterSkill &&
            !selectedSkill.CanAimAt(selectedCharacter, target))
            return;

        if (!selectedSkill.isCounterSkill &&
            !selectedSkill.isRangedSkill &&
            selectedCharacter.isInMeleeCombat &&
            selectedCharacter.meleeTarget != null &&
            selectedCharacter.meleeTarget != target)
        {
            Debug.Log("경합 상태에서는 확정된 상대에게만 근접 스킬을 사용할 수 있습니다.");
            return;
        }

        if (!selectedSkill.isCounterSkill && !selectedSkill.isRangedSkill &&
            SkillQueueData.PreviewRoute(selectedCharacter, selectedSkill, target.BattleCell) == null)
        {
            TooltipManager.Instance?.ShowTooltip("근접 공격 공간 없음 · 도달 가능한 빈 공격 칸이 필요합니다.", Input.mousePosition);
            showingAttackCost = true;
            return;
        }
        selectedTarget = target;
        isTargeting = false;
        if (skillArea != null) skillArea.gameObject.SetActive(false);
        SetLineRendererVisible(previewLineRenderer, false);

        if (selectedSkill.isCounterSkill)
            selectedCharacter.SelectCounterSkill(selectedSkill, target);
        else
            selectedCharacter.SelectSkill(selectedSkill, target, selectedSkillConcealed);

        RefreshConfirmedTargetLines();

        ChangeCursor("Basic");
    }

    public void StartDefenseCharacterTargeting(CharacterManager defenseCharacter)
    {
        if (MultiplayerSession.Instance != null && !MultiplayerSession.Instance.CanControlBattleCharacter(defenseCharacter)) return;
        if (defenseCharacter == null ||
            defenseCharacter.character == null ||
            !defenseCharacter.character.IsAlive)
            return;

        InitializeLineRenderers();
        RefreshConfirmedTargetLines();
        isDefenseCharacterTargeting = true;
        SetLineRendererVisible(previewLineRenderer, false);
        selectedCharacter = defenseCharacter;
        ChangeCursor("Deff");
        protectionTiles.Clear();
        unavailableProtectionTiles.Clear();
        hoveredProtectionCell = -1;
        var board = SpawnPointManager.Instance;
        if (protectionAreaPrefab == null || board == null) return;
        if (skillArea != null) skillArea.gameObject.SetActive(false);
        if (protectionArea == null) protectionArea = Instantiate(protectionAreaPrefab);
        foreach (var attack in TurnManager.Instance.currentCharacter.GetSkillQueue())
        foreach (var ward in attack.GetTargets())
        {
            var route = ward == defenseCharacter || attack.skill.deliveryType == SkillDeliveryType.Ground || !attack.skill.allowAllyProtection || (attack.isConcealed && attack.revealLevel != RevealLevel.Full)
                ? null : SkillQueueData.PreviewRoute(attack.user, attack.skill, attack.skill.deliveryType == SkillDeliveryType.Projectile ? ward.BattleCell : attack.targetCell, attack);
            var cells = route != null ? new HashSet<int>(route) : new HashSet<int>();
            cells.Add(ward.BattleCell);
            foreach (int cell in cells)
            {
                if (cell < 0 || cell >= protectionArea.transform.childCount) continue;
                int bonus = 0;
                bool onPath = cell != ward.BattleCell;
                bool timely = !onPath || defenseCharacter.combatHandler.CanIntercept(attack, cell, out bonus);
                if (!defenseCharacter.combatHandler.CanSelectProtectionCell(attack, ward, cell, out int cost))
                {
                    if (onPath && !protectionTiles.ContainsKey(cell))
                    {
                        string reason = "대응 가능한 스킬 또는 자원이 부족합니다.";
                        if (board.IsOccupied(cell, defenseCharacter)) reason = "다른 캐릭터가 점유한 칸입니다.";
                        else if (board.FindPath(defenseCharacter, defenseCharacter.BattleCell, cell, 0, false) == null)
                            reason = "이 칸까지 이동할 수 있는 경로가 없습니다.";
                        else if (!timely) reason = "선착 불가 · 상대 공격보다 먼저 도착할 수 없습니다.";
                        unavailableProtectionTiles[cell] = reason;
                    }
                    continue;
                }
                unavailableProtectionTiles.Remove(cell);
                if (!protectionTiles.TryGetValue(cell, out var options))
                    protectionTiles[cell] = options = new List<(CharacterManager ward, int cost, int bonus)>();
                int index = options.FindIndex(o => o.ward == ward);
                if (index < 0) options.Add((ward, cost, bonus));
                else options[index] = (ward, Mathf.Min(cost, options[index].cost), Mathf.Min(bonus, options[index].bonus));
            }
        }
        for (int cell = 0; cell < protectionArea.transform.childCount; cell++)
        {
            var tile = (RectTransform)protectionArea.transform.GetChild(cell);
            bool available = protectionTiles.TryGetValue(cell, out var options);
            bool visible = (available || unavailableProtectionTiles.ContainsKey(cell)) && board.PlaceBattleTile(tile, cell);
            tile.gameObject.SetActive(visible);
            if (!visible) continue;
            tile.GetChild(0).gameObject.SetActive(available);
            tile.GetChild(1).gameObject.SetActive(!available);
            var label = tile.GetChild(2).GetComponent<TMPro.TMP_Text>();
            label.text = available ? $"+{options[0].bonus}%" : "불가";
            if (BattleCamera != null) label.transform.rotation = BattleCamera.transform.rotation;
        }
        protectionArea.gameObject.SetActive(true);
    }
    public void StopTargeting()
    {
        if (skillArea != null) skillArea.gameObject.SetActive(false);
        if (protectionArea != null) protectionArea.gameObject.SetActive(false);
        if (showingProtectionCost || showingAttackCost)
        {
            TooltipManager.Instance?.HideTooltip();
            showingProtectionCost = false;
            showingAttackCost = false;
        }
        isTargeting = false;
        isDefenseSkillTargeting = false;
        isDefenseCharacterTargeting = false;
        selectedSkill = null;
        selectedSkillConcealed = false;
        selectedTarget = null;

        SetLineRendererVisible(previewLineRenderer, false);
        RefreshConfirmedTargetLines();

        ChangeCursor("Basic");
    }

    public bool TryReplaceQueuedAttack(CharacterManager caster, int queueIndex)
    {
        if (!isTargeting || isDefenseSkillTargeting || selectedSkill == null)
            return false;

        if (selectedSkill.isCounterSkill || selectedCharacter != caster)
            return true;

        if (caster != null &&
            caster.combatHandler != null &&
            caster.combatHandler.ReplaceSkillInQueue(queueIndex, selectedSkill, selectedSkillConcealed))
        {
            StopTargeting();
        }

        return true;
    }

    public void StopTargetingAndClearConfirmedLines()
    {
        StopTargeting();
        ClearConfirmedTargetLines();
    }

    public bool CancelTargeting()
    {
        if (!isTargeting && !isDefenseCharacterTargeting)
            return false;

        bool cancelDefenseCharacterSelection = isDefenseCharacterTargeting;
        StopTargeting();

        if (cancelDefenseCharacterSelection)
            TurnManager.Instance?.CancelDefenseCharacterSelection();

        return true;
    }

    public void RefreshConfirmedTargetLines()
    {
        InitializeLineRenderers();

        int lineIndex = 0;

        if (selectedCharacter != null && selectedCharacter.combatHandler != null)
        {
            Dictionary<CharacterManager, bool> targetStyles = new();
            AddQueuedTargets(selectedCharacter.combatHandler.GetSkillQueue(), targetStyles);
            AddQueuedTargets(
                selectedCharacter.combatHandler.GetCounterSkillQueue(),
                targetStyles,
                true,
                selectedCharacter);
            lineIndex = DrawConfirmedTargetLines(
                selectedCharacter,
                targetStyles,
                selectedCharacter.character != null && selectedCharacter.character.IsMine
                    ? 1f
                    : enemyTargetLineAlpha,
                lineIndex);
        }

        List<CharacterManager> allCharacters = GameManager.Instance != null
            ? GameManager.Instance.GetAllCharacters()
            : null;

        if (allCharacters != null)
        {
            foreach (CharacterManager enemy in allCharacters)
            {
                if (enemy == null || enemy == selectedCharacter ||
                    enemy.character == null || enemy.character.IsMine ||
                    !enemy.character.IsAlive || enemy.combatHandler == null)
                {
                    continue;
                }

                Dictionary<CharacterManager, bool> enemyTargetStyles = new();
                AddQueuedTargets(enemy.combatHandler.GetSkillQueue(), enemyTargetStyles);
                lineIndex = DrawConfirmedTargetLines(
                    enemy,
                    enemyTargetStyles,
                    enemyTargetLineAlpha,
                    lineIndex);
            }
        }

        for (int i = lineIndex; i < confirmedLineRenderers.Count; i++)
            SetLineRendererVisible(confirmedLineRenderers[i], false);
    }

    private int DrawConfirmedTargetLines(
        CharacterManager source,
        Dictionary<CharacterManager, bool> targetStyles,
        float alphaMultiplier,
        int lineIndex)
    {
        if (source == null || targetStyles == null)
            return lineIndex;

        foreach (KeyValuePair<CharacterManager, bool> targetStyle in targetStyles)
        {
            if (targetStyle.Key == null ||
                targetStyle.Key.character == null ||
                !targetStyle.Key.character.IsAlive)
            {
                continue;
            }

            LineRenderer targetLine = GetConfirmedLineRenderer(lineIndex++);
            Vector3 startPosition = ActionBlock_BattleProjectileVfx.ResolveTargetPosition(source.transform);
            Vector3 targetPosition = ActionBlock_BattleProjectileVfx.ResolveTargetPosition(targetStyle.Key.transform);
            Vector3 controlPoint = (startPosition + targetPosition) / 2f;
            controlPoint.y += 2f;

            SetLineRendererVisible(targetLine, true);
            DrawBezierCurve(
                targetLine,
                startPosition,
                controlPoint,
                targetPosition,
                !targetStyle.Value,
                alphaMultiplier);
        }

        return lineIndex;
    }

    private void AddQueuedTargets(
        List<SkillQueueData> queue,
        Dictionary<CharacterManager, bool> targetStyles,
        bool useProtectedTarget = false,
        CharacterManager source = null)
    {
        if (queue == null)
            return;

        foreach (SkillQueueData queuedSkill in queue)
        {
            CharacterManager queuedTarget = useProtectedTarget
                ? queuedSkill?.protectedTarget
                : queuedSkill?.target;

            if (queuedSkill == null ||
                queuedSkill.skill == null ||
                (queuedTarget == null && (useProtectedTarget || queuedSkill.skill.aimType != SkillAimType.Tile)) ||
                (useProtectedTarget && queuedTarget == source))
                continue;

            bool containsMeleeSkill = useProtectedTarget || !queuedSkill.skill.isRangedSkill;

            var targets = useProtectedTarget ? new List<CharacterManager> { queuedTarget } : queuedSkill.GetTargets();
            foreach (var affected in targets)
            {
                if (targetStyles.TryGetValue(affected, out bool existingContainsMelee))
                    targetStyles[affected] = existingContainsMelee || containsMeleeSkill;
                else targetStyles.Add(affected, containsMeleeSkill);
            }
        }
    }

    private void InitializeLineRenderers()
    {
        if (lineRenderer == null || previewLineRenderer != null)
            return;

        solidLineGradient = CopyGradient(lineRenderer.colorGradient, 1f);
        solidLineMaterials = lineRenderer.sharedMaterials;
        solidLineTextureMode = lineRenderer.textureMode;
        solidLineTextureScale = lineRenderer.textureScale;
        lineRenderer.enabled = false;
        confirmedLineRenderers.Add(lineRenderer);

        dottedLineTexture = new Texture2D(16, 1, TextureFormat.RGBA32, false, true)
        {
            name = "TargetingDottedLineTexture",
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear
        };

        Color[] pixels = new Color[16];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = i < 9 ? Color.white : Color.clear;

        dottedLineTexture.SetPixels(pixels);
        dottedLineTexture.Apply();

        if (solidLineMaterials.Length > 0 && solidLineMaterials[0] != null)
        {
            dottedLineMaterial = new Material(solidLineMaterials[0])
            {
                name = "TargetingDottedLineMaterial",
                mainTexture = dottedLineTexture
            };
        }

        previewLineRenderer = CreateLineRenderer("TargetingPreviewLine");
        SetLineRendererVisible(previewLineRenderer, false);
    }

    private LineRenderer GetConfirmedLineRenderer(int index)
    {
        while (confirmedLineRenderers.Count <= index)
            confirmedLineRenderers.Add(CreateLineRenderer($"ConfirmedTargetLine_{confirmedLineRenderers.Count}"));

        return confirmedLineRenderers[index];
    }

    private LineRenderer CreateLineRenderer(string objectName)
    {
        GameObject lineObject = new GameObject(objectName);
        lineObject.layer = lineRenderer.gameObject.layer;
        lineObject.transform.SetParent(lineRenderer.transform.parent, false);

        LineRenderer createdLine = lineObject.AddComponent<LineRenderer>();
        createdLine.sharedMaterials = solidLineMaterials;
        createdLine.widthMultiplier = lineRenderer.widthMultiplier;
        createdLine.widthCurve = lineRenderer.widthCurve;
        createdLine.colorGradient = solidLineGradient;
        createdLine.numCornerVertices = lineRenderer.numCornerVertices;
        createdLine.numCapVertices = lineRenderer.numCapVertices;
        createdLine.alignment = lineRenderer.alignment;
        createdLine.useWorldSpace = lineRenderer.useWorldSpace;
        createdLine.loop = false;
        createdLine.sortingLayerID = lineRenderer.sortingLayerID;
        createdLine.sortingOrder = lineRenderer.sortingOrder;
        createdLine.enabled = false;
        return createdLine;
    }

    private void DrawBezierCurve(
        LineRenderer targetLine,
        Vector3 startPosition,
        Vector3 controlPoint,
        Vector3 endPosition,
        bool dotted,
        float alphaMultiplier = 1f)
    {
        if (targetLine == null)
            return;

        if (dotted && dottedLineMaterial != null)
            targetLine.sharedMaterial = dottedLineMaterial;
        else
            targetLine.sharedMaterials = solidLineMaterials;

        targetLine.colorGradient = CopyGradient(
            solidLineGradient,
            (dotted ? dottedLineAlpha : 1f) * alphaMultiplier);
        targetLine.textureMode = dotted
            ? LineTextureMode.Stretch
            : solidLineTextureMode;
        targetLine.textureScale = dotted
            ? new Vector2(
                Mathf.Max(1f, Vector3.Distance(startPosition, endPosition) / dottedPatternLength),
                1f)
            : solidLineTextureScale;
        targetLine.positionCount = curveResolution;

        for (int i = 0; i < curveResolution; i++)
        {
            float t = i / (float)(curveResolution - 1);
            targetLine.SetPosition(
                i,
                CalculateBezierPoint(t, startPosition, controlPoint, endPosition));
        }
    }

    private void ClearConfirmedTargetLines()
    {
        foreach (LineRenderer confirmedLine in confirmedLineRenderers)
            SetLineRendererVisible(confirmedLine, false);
    }

    private static void SetLineRendererVisible(LineRenderer targetLine, bool visible)
    {
        if (targetLine == null)
            return;

        targetLine.enabled = visible;

        if (!visible)
            targetLine.positionCount = 0;
    }

    private static Gradient CopyGradient(Gradient source, float alphaMultiplier)
    {
        Gradient gradient = new Gradient();

        if (source == null)
            return gradient;

        GradientAlphaKey[] alphaKeys = source.alphaKeys;
        for (int i = 0; i < alphaKeys.Length; i++)
            alphaKeys[i].alpha *= alphaMultiplier;

        gradient.SetKeys(source.colorKeys, alphaKeys);
        return gradient;
    }

    private void OnDestroy()
    {
        if (skillArea != null) Destroy(skillArea.gameObject);
        if (protectionArea != null) Destroy(protectionArea.gameObject);
        if (dottedLineMaterial != null)
            Destroy(dottedLineMaterial);

        if (dottedLineTexture != null)
            Destroy(dottedLineTexture);
    }

    private void OnDisable()
    {
        UpdatePresentationHighlights(null, false);
        if (skillArea != null) skillArea.gameObject.SetActive(false);
        if (protectionArea != null) protectionArea.gameObject.SetActive(false);
    }

    Vector3 CalculateBezierPoint(float t, Vector3 p0, Vector3 p1, Vector3 p2)
    {
        float u = 1 - t;
        float tt = t * t;
        float uu = u * u;

        Vector3 point = uu * p0;
        point += 2 * u * t * p1;
        point += tt * p2;

        return point;
    }
}
