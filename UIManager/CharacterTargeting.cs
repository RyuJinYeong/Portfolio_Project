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
    private CharacterManager selectedCharacter;
    private CharacterManager selectedTarget;

    public SkillDefinitionSO selectedSkill;
    private bool selectedSkillConcealed;

    private bool isTargeting = false;
    public bool isDefenseSkillTargeting = false;
    private bool isDefenseCharacterTargeting = false;
    private bool showingProtectionCost;

    public int curveResolution = 50;

    public Color hoverOutlineColor = Color.red;
    public Color selectedOutlineColor = Color.white;

    private Outline currentHoverOutline;
    private Outline selectedCharacterOutline;
    private CharacterManager portraitHoverCharacter;
    private bool presentationOutlinesSuppressed;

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

            return;
        }

        if (presentationOutlinesSuppressed)
        {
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
    }

    private void HandleSkillTargeting()
    {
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

    private void HandleDefenseTargeting()
    {
        CharacterManager target = null;
        if (!EventSystem.current.IsPointerOverGameObject())
        {
            Ray ray = mainCamera.ScreenPointToRay(Input.mousePosition);
            if (Physics.Raycast(ray, out RaycastHit hit)) target = hit.transform.GetComponentInParent<CharacterManager>();
        }
        if (target?.character != null && target.character.IsAlive && selectedCharacter != null &&
            target.character.IsMine == selectedCharacter.character.IsMine &&
            TurnManager.Instance?.currentCharacter?.GetSkillQueue().Exists(entry => entry != null && entry.target == target) == true)
        {
            int cost = selectedCharacter.combatHandler.GetProtectionSelectionCost(target);
            TooltipManager.Instance?.ShowTooltip($"보호 접근 지구력 {cost} (이번 공격 묶음에 1회)\n대응 스킬은 각 기술의 기본 비용을 사용합니다.", Input.mousePosition);
            showingProtectionCost = true;
        }
        else if (showingProtectionCost)
        {
            TooltipManager.Instance?.HideTooltip();
            showingProtectionCost = false;
        }
        if (Input.GetMouseButtonDown(0) && target != null) SelectDefenseTarget(target);
        else UpdateBezierCurve();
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
            TurnManager.Instance.defenseTarget != selectedCharacter)
        {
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

        Vector3 startPosition = selectedCharacter.transform.position + Vector3.up * 1;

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
            !selectedSkill.isRangedSkill &&
            selectedCharacter.isInMeleeCombat &&
            selectedCharacter.meleeTarget != null &&
            selectedCharacter.meleeTarget != target)
        {
            Debug.Log("경합 상태에서는 확정된 상대에게만 근접 스킬을 사용할 수 있습니다.");
            return;
        }

        selectedTarget = target;
        isTargeting = false;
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
        SetLineRendererVisible(previewLineRenderer, true);

        selectedCharacter = defenseCharacter;
        ChangeCursor("Deff");

        Debug.Log($"{defenseCharacter.character.Name}의 방어 대상 타겟팅을 시작합니다.");

        UpdateBezierCurve();
    }

    private void SelectDefenseTarget(CharacterManager target)
    {
        if (target == null ||
            target.character == null ||
            !target.character.IsAlive ||
            selectedCharacter == null ||
            selectedCharacter.character == null ||
            !selectedCharacter.character.IsAlive)
            return;

        if (target != selectedCharacter && selectedCharacter.character.IsSelfPreservationActive)
        {
            Debug.Log("자기보신: 체력이 50% 이하일 때 다른 아군을 보호할 수 없습니다.");
            return;
        }

        CharacterManager attacker = TurnManager.Instance != null
            ? TurnManager.Instance.currentCharacter
            : null;
        bool isAttackedTarget = attacker != null &&
                                attacker.GetSkillQueue().Exists(entry =>
                                    entry != null && entry.target == target);

        if (!isAttackedTarget)
        {
            Debug.Log("현재 공격받는 캐릭터만 대응 대상으로 지정할 수 있습니다.");
            return;
        }

        if (target.character.IsMine == selectedCharacter.character.IsMine)
        {
            int approachCost = selectedCharacter.combatHandler.GetProtectionSelectionCost(target);
            int available = selectedCharacter.character.CurrentStamina;
            foreach (var entry in selectedCharacter.combatHandler.GetCounterSkillQueue())
                if (entry != null && entry.resourcesConsumed)
                    available += entry.paidStaminaCost >= 0 ? entry.paidStaminaCost : entry.skill?.staminaCost ?? 0;
            if (available < approachCost)
            {
                TooltipManager.Instance?.ShowTooltip($"보호 접근 지구력 {approachCost} 필요\n지구력이 부족합니다.", Input.mousePosition);
                return;
            }
            selectedCharacter.combatHandler.SetDefenseTarget(target);
            if (MultiplayerSession.Instance?.IsBattleReplica == true || TurnManager.Instance.defenseTarget != target) return;
            selectedTarget = target;
            isDefenseCharacterTargeting = false;

            UpdateBezierCurve();

            Debug.Log($"{selectedCharacter.character.Name}가 {target.character.Name}을 방어합니다.");

            StopTargeting();

            UIManager.Instance.UpdateHotbarSkills(selectedCharacter);
        }
    }

    public void StopTargeting()
    {
        if (showingProtectionCost)
        {
            TooltipManager.Instance?.HideTooltip();
            showingProtectionCost = false;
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
            Vector3 startPosition = source.transform.position + Vector3.up;
            Vector3 targetPosition = targetStyle.Key.transform.position + Vector3.up;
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
                queuedTarget == null ||
                (useProtectedTarget && queuedTarget == source))
                continue;

            bool containsMeleeSkill = useProtectedTarget || !queuedSkill.skill.isRangedSkill;

            if (targetStyles.TryGetValue(queuedTarget, out bool existingContainsMelee))
                targetStyles[queuedTarget] = existingContainsMelee || containsMeleeSkill;
            else
                targetStyles.Add(queuedTarget, containsMeleeSkill);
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
        if (dottedLineMaterial != null)
            Destroy(dottedLineMaterial);

        if (dottedLineTexture != null)
            Destroy(dottedLineTexture);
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
