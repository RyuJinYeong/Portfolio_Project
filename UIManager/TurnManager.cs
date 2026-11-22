using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

public class TurnManager : MonoBehaviour
{
    public static TurnManager Instance { get; private set; }

    private Queue<CharacterManager> turnQueue = new Queue<CharacterManager>();
    private List<CharacterManager> turnOrderList = new List<CharacterManager>(); // 턴 순서 리스트 (큐 복사본)
    public CharacterManager currentCharacter; // 공격자
    public CharacterManager defenseCharacter; // 방어자
    public CharacterManager defenseTarget;    // 방어대상
    public bool returnToTownAfterBattle = true;
    [SerializeField] private bool enableTurnTimeLimit;
    public bool IsTurnTimeLimitEnabled => enableTurnTimeLimit;
    public bool IsBattleInProgress => _stageStarted && !battleEnded;
    private GameManager gameManager;
    private List<CharacterManager> allCharacters; // 전투에 참여한 모든 캐릭터들을 관리하는 리스트

    private bool _stageStarted; // 중복 시작 방지 플래그
    private bool battleEnded;
    private bool formationMovementAllowed;
    internal bool IsAttackPhase => formationMovementAllowed;
    private int formationMovesInProgress;
    internal int stepsThisTurn;
    internal int movementThisTurn = 2;
    private bool finishTurnAfterFormationMove;
    internal bool FormationMoveInProgress => formationMovesInProgress > 0;
    internal bool PotionUsedThisTurn { get; private set; }

    internal bool CanDrinkBattlePotion(CharacterManager actor)
    {
        var session = MultiplayerSession.Instance;
        return IsBattleInProgress && !FormationMoveInProgress && actor != null && actor == currentCharacter &&
            actor.isPlayerTurn && actor.character.IsAlive && actor.character.CurrentStamina >= 1 &&
            actor.GetSkillQueue().Count == 0 && !PotionUsedThisTurn && session?.IsFriendlyMatch != true &&
            (session?.IsBattleReplica == true ? session.Battle?.phase == MultiplayerSession.SharedBattlePhase.Attack : formationMovementAllowed);
    }

    internal bool DrinkBattlePotion(CharacterManager actor, List<InventorySlotData> storage, InventorySlotData slot)
    {
        if (!CanDrinkBattlePotion(actor) || MultiplayerSession.Instance?.IsBattleReplica == true ||
            !SharedInventoryUtility.DrinkBattlePotion(actor, storage, slot)) return false;
        PotionUsedThisTurn = true;
        return true;
    }

    internal void FinishFatalPotion(CharacterManager actor)
    {
        if (actor.character.IsAlive) return;
        actor.battlePresentationHandler?.SetDeadState(true);
        if (!CheckBattleEnd()) StartCounterTurn();
    }

    internal int FormationCost(CharacterManager actor, List<int> path)
    {
        var board = SpawnPointManager.Instance;
        if (path.Count == 1 && board.retreatActor == actor.character.ID &&
            !board.terrain.Exists(p => p.lit && Mathf.Abs(p.cell / 4 - path[0] / 4) <= 1 && Mathf.Abs(p.cell % 4 - path[0] % 4) <= 1)) return 0;
        int movement = Mathf.Max(1, actor.character.FinalSpecialStats.Movement);
        int remainder = movementThisTurn == movement ? stepsThisTurn % movement : 0;
        int paidStepsLeft = remainder == 0 ? 0 : movement - remainder;
        return (Mathf.Max(0, path.Count - paidStepsLeft) + movement - 1) / movement;
    }

    public bool CanMoveFormation(CharacterManager actor, int slot)
    {
        if (!IsBattleInProgress || FormationMoveInProgress || actor == null || actor != currentCharacter ||
            actor.character == null || !actor.character.IsAlive || !actor.isPlayerTurn ||
            actor.GetSkillQueue().Count != 0 ||
            actor.isInMeleeCombat || slot < 0 || slot >= FormationUtility.CellCount)
            return false;
        var session = MultiplayerSession.Instance;
        if (session != null && session.IsSharedBattle)
        {
            if (session.IsBattleReplica)
            {
                if (session.Battle?.phase != MultiplayerSession.SharedBattlePhase.Attack) return false;
            }
            else if (!formationMovementAllowed) return false;
        }
        else if (!formationMovementAllowed) return false;
        var board = SpawnPointManager.Instance;
        if (board == null || actor.BattleCell == slot || board.IsOccupied(slot, actor)) return false;
        var path = board.FindPath(actor, actor.BattleCell, slot, 0, false);
        return path != null && FormationCost(actor, path) <= actor.character.CurrentStamina;
    }

    public void MoveFormation(CharacterManager actor, int slot)
    {
        if (!CanMoveFormation(actor, slot)) return;
        var session = MultiplayerSession.Instance;
        if (session != null && session.RouteBattleCommand("moveFormation", actor, index: slot)) return;
        if (session != null && session.IsBattleReplica) return;
        var path = SpawnPointManager.Instance.FindPath(actor, actor.BattleCell, slot, 0, false);
        actor.character.CurrentStamina -= FormationCost(actor, path);
        SpawnPointManager.Instance.retreatActor = null;
        int movement = Mathf.Max(1, actor.character.FinalSpecialStats.Movement);
        if (movementThisTurn != movement) stepsThisTurn = 0;
        movementThisTurn = movement;
        stepsThisTurn += path.Count;
        actor.battleCell = slot;
        StartCoroutine(WalkBattlePath(actor, path));
        actor.UpdateCharacterUI();
        UIManager.Instance?.characterTargeting?.StopTargetingAndClearConfirmedLines();
    }

    internal Coroutine StartTerrainStrike(CharacterManager actor, List<int> path, SkillDefinitionSO skill, Transform target, Action impact)
    {
        MultiplayerSession.Instance?.BroadcastTerrainStrike(actor, skill, path, SpawnPointManager.Instance.HitTerrain(target)?.cell ?? -1);
        return StartCoroutine(Strike());
        IEnumerator Strike()
        {
            bool interrupted = false;
            int visited = 0;
            int speed = Mathf.Max(1, actor.character.FinalSpecialStats.Movement);
            int paidApproach = skill.GetApproachStamina(path.Count, actor);
            formationMovesInProgress++;
            try
            {
                if (path.Count > 0)
                {
                    actor.battleCell = path[path.Count - 1];
                    var points = new List<Vector3>();
                    foreach (int cell in path)
                        if (SpawnPointManager.Instance.TryCellPosition(cell, out var at)) points.Add(at);
                    yield return actor.battlePresentationHandler.MoveAlongPath(points, onArrival: i =>
                    {
                        visited = i + 1;
                        bool proceed = ArriveAtCell(actor, path[i]);
                        interrupted = !proceed;
                        return proceed;
                    });
                    actor.battlePresentationHandler.CaptureHomePose();
                }
                if (interrupted && MultiplayerSession.Instance?.IsBattleReplica != true)
                {
                    int used = Mathf.Max(0, visited - skill.approachTiles);
                    actor.character.CurrentStamina += skill.staminaCost + Mathf.Max(0, paidApproach - (used + speed - 1) / speed);
                    actor.character.CurrentMentality += skill.mentalCost;
                    finishTurnAfterFormationMove = false;
                    actor.UpdateCharacterUI();
                }
                if (!interrupted && IsBattleInProgress && actor && actor.character.IsAlive && target)
                {
                    actor.battlePresentationHandler.FaceTarget(target);
                    actor.battlePresentationHandler.PlaySkill(skill,target);
                    yield return actor.battlePresentationHandler.WaitForSkillImpact();
                    if (actor.battlePresentationHandler.TryGetSkillVisualImpactLeadTime(skill, out float delay) && delay > 0)
                        yield return new WaitForSeconds(delay);
                    if (actor.battlePresentationHandler.HasFlyingSpell) yield return actor.battlePresentationHandler.WaitForSpellArrival();
                    if (IsBattleInProgress && actor && actor.character.IsAlive && target) impact?.Invoke();
                    yield return actor.battlePresentationHandler.WaitForSkill();
                }
            }
            finally { formationMovesInProgress = Mathf.Max(0, formationMovesInProgress - 1); }
            UIManager.Instance?.RefreshCharacterInfo(actor);
            if (MultiplayerSession.Instance?.IsBattleReplica == true || !IsBattleInProgress || CheckBattleEnd()) yield break;
            if (finishTurnAfterFormationMove || !actor.character.IsAlive)
            {
                finishTurnAfterFormationMove = false;
                StartCounterTurn();
            }
            else MultiplayerSession.Instance?.PublishBattleState(MultiplayerSession.SharedBattlePhase.Attack);
            MultiplayerSession.Instance?.RefreshBattleControls();
        }
    }

    private bool ArriveAtCell(CharacterManager actor, int cell)
    {
        if (MultiplayerSession.Instance?.IsBattleReplica == true) return true;
        actor.battleCell = cell;
        bool triggered = SpawnPointManager.Instance.EnterTerrain(actor, cell);
        return actor.character.IsAlive && !triggered;
    }

    internal IEnumerator WalkBattlePath(CharacterManager actor, List<int> path)
    {
        formationMovesInProgress++;
        var rotation = actor.transform.rotation;
        IEnumerator movement = null;
        int visited = 0;
        bool interrupted = false;
        int reservedSteps = stepsThisTurn;
        int movementAtStart = Mathf.Max(1, movementThisTurn);
        try
        {
            var points = new List<Vector3>(path.Count);
            foreach (int cell in path)
            {
                if (!IsBattleInProgress || actor == null || !SpawnPointManager.Instance.TryCellPosition(cell, out var p)) yield break;
                points.Add(p);
            }
            movement = actor.battlePresentationHandler?.MoveAlongPath(points, onArrival: i =>
            {
                visited = i + 1;
                bool proceed = ArriveAtCell(actor, path[i]);
                interrupted = !proceed;
                return proceed;
            });
            while (movement != null && movement.MoveNext())
            {
                yield return movement.Current;
                if (!IsBattleInProgress || actor == null || !actor.gameObject.activeInHierarchy) yield break;
            }
            if (interrupted && MultiplayerSession.Instance?.IsBattleReplica != true)
            {
                int actualSteps = Mathf.Max(0, reservedSteps - path.Count + visited);
                int refund = (reservedSteps + movementAtStart - 1) / movementAtStart - (actualSteps + movementAtStart - 1) / movementAtStart;
                actor.character.CurrentStamina += Mathf.Max(0, refund);
                stepsThisTurn = actualSteps;
                finishTurnAfterFormationMove = false;
                actor.UpdateCharacterUI();
            }
            if (!interrupted && points.Count > 0 && actor.character.IsAlive) actor.transform.position = points[points.Count - 1];
            if (actor.battlePresentationHandler != null && BattlePresentationDirector.Instance != null)
            {
                actor.battlePresentationHandler.SetBattleHome(actor.transform.position);
                BattlePresentationDirector.Instance.RefreshIdleFacing(GameManager.Instance.GetAllCharacters());
            }
            else
            {
                actor.transform.rotation = rotation;
                actor.battlePresentationHandler?.CaptureHomePose();
            }
        }
        finally
        {
            (movement as IDisposable)?.Dispose();
            formationMovesInProgress--;
        }
        UIManager.Instance?.RefreshCharacterInfo(actor);
        MultiplayerSession.Instance?.RefreshBattleControls();
        if (actor && !actor.character.IsAlive && currentCharacter == actor && MultiplayerSession.Instance?.IsBattleReplica != true)
        {
            finishTurnAfterFormationMove = false;
            if (!CheckBattleEnd()) EndTurn();
            yield break;
        }
        if (MultiplayerSession.Instance?.IsHost == true && IsBattleInProgress && IsAttackPhase)
            MultiplayerSession.Instance.PublishBattleState(MultiplayerSession.SharedBattlePhase.Attack);
        if (finishTurnAfterFormationMove && currentCharacter == actor)
        {
            finishTurnAfterFormationMove = false;
            StartCounterTurn();
        }
    }

    internal IEnumerator MoveFormationTo(CharacterManager actor, Vector3 destination, Quaternion rotation)
    {
        formationMovesInProgress++;
        var handler = actor.battlePresentationHandler;
        IEnumerator movement = handler != null ? handler.MoveTo(destination) : null;
        try
        {
            while (IsBattleInProgress && isActiveAndEnabled && actor != null && actor.gameObject.activeInHierarchy && movement != null && movement.MoveNext())
                yield return movement.Current;
        }
        finally
        {
            (movement as IDisposable)?.Dispose();
            if (actor != null)
            {
                actor.transform.SetPositionAndRotation(destination, rotation);
                handler?.CaptureHomePose();
            }
            formationMovesInProgress = Mathf.Max(0, formationMovesInProgress - 1);
        }
        UIManager.Instance?.RefreshCharacterInfo(actor);
        MultiplayerSession.Instance?.RefreshBattleControls();
        if (!FormationMoveInProgress && finishTurnAfterFormationMove)
        {
            finishTurnAfterFormationMove = false;
            if (IsBattleInProgress && currentCharacter == actor) StartCounterTurn();
        }
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
        }
        else
        {
            Instance = this;
        }
    }

    private void OnEnable()
    {
        // GameManager 이벤트 구독
        gameManager = GameManager.Instance;
        if (gameManager != null)
        {
            gameManager.RosterReady -= OnRosterReady;
            gameManager.RosterReady += OnRosterReady;
        }
    }

    private void OnDisable()
    {
        formationMovesInProgress = 0;
        finishTurnAfterFormationMove = false;
        if (gameManager != null)
            gameManager.RosterReady -= OnRosterReady;
    }

    private void Start()
    {
        gameManager = GameManager.Instance;

        if (gameManager != null)
        {
            gameManager.RosterReady -= OnRosterReady;
            gameManager.RosterReady += OnRosterReady;
        }

        // 혹시 이미 참가자 등록이 끝나 있었다면 한 번 더 체크
        StartCoroutine(WaitAndMaybeStart());
    }

    private IEnumerator WaitAndMaybeStart()
    {
        yield return null; // 한 프레임 유예
        if (_stageStarted) yield break;

        var list = gameManager?.GetAllCharacters();
        if (HasBothBattleSides(list))
            OnRosterReady();
    }

    // GameManager의 로스터 준비 이벤트 핸들러
    private void OnRosterReady()
    {
        if (_stageStarted) return;
        List<CharacterManager> roster = gameManager?.GetAllCharacters();

        if (!HasBothBattleSides(roster))
            return;

        var count = roster.Count;
        Debug.Log($"[TurnManager] RosterReady 수신, 참가자 {count}명");
        _stageStarted = true;
        InitializeTurnOrder();
    }

    public void ForceRebuildAndRestart() // 수동 강제 시작 기능 (디버깅/테스트용)
    {
        _stageStarted = true;
        InitializeTurnOrder();
    }

    public void InitializeTurnOrder()
    {
        if (MultiplayerSession.Instance != null && MultiplayerSession.Instance.InExpedition &&
            (!MultiplayerSession.Instance.IsSharedBattle || !MultiplayerSession.Instance.IsHost)) return;
        _stageStarted = true;
        allCharacters = gameManager.GetAllCharacters(); // 모든 캐릭터들을 가져와서 리스트에 저장
        battleEnded = false;
        currentCharacter = null;
        defenseCharacter = null;
        defenseTarget = null;

        if (UIManager.Instance != null && UIManager.Instance.partyManagementPanel != null)
            UIManager.Instance.partyManagementPanel.gameObject.SetActive(false);

        if (UIManager.Instance != null && UIManager.Instance.turnTimerText != null)
            UIManager.Instance.turnTimerText.gameObject.SetActive(enableTurnTimeLimit);

        foreach (CharacterManager character in allCharacters)
        {
            if (character == null)
                continue;

            character.isPlayerTurn = false;
            character.hasExtraTurn = false;
            character.battleCell = -1;
            character.lastEvadedFrom = -1;
            character.pendingEvadeCell = -1;
            character.character?.StatusEffects?.RemoveAll(s => s?.statusEffectId == StatusEffectProcessor.WatchingStatusId ||
                s?.statusEffectId == StatusEffectProcessor.LegInjuryStatusId);
            character.character?.UpdateFinalSpecialStats();
            character.isInMeleeCombat = false;
            character.meleeTarget = null;

            if (character.combatHandler != null)
            {
                character.combatHandler.isDefenseCharacter = false;
                character.combatHandler.isDefenseTarget = false;
                character.combatHandler.ResetAIHistory();
            }

            character.battlePresentationHandler?.SetDeadState(
                character.character != null && !character.character.IsAlive);
            character.UpdateCharacterUI();
        }

        BattlePresentationDirector.Instance?.PrepareBattle(allCharacters);

        foreach (CharacterManager character in allCharacters)
        {
            Debug.Log("리소스 회복");
            character.RecoverResources();
        }

        SpawnPointManager.Instance?.GenerateTerrain(allCharacters);
        UpdateTurnQueue();
        Debug.Log("turn queue : "+turnQueue.Count);
        StartCoroutine(PrepareBattleWeapons(true));
    }

    public IEnumerator PrepareBattleWeapons(bool startTurn)
    {
        List<CharacterManager> battleCharacters = allCharacters ?? gameManager?.GetAllCharacters();
        if (battleCharacters == null)
            yield break;

        List<Coroutine> drawRoutines = new();
        foreach (CharacterManager character in battleCharacters)
        {
            if (character == null || character.character == null ||
                !character.character.IsAlive)
                continue;

            CharacterCustomization customization = character.battlePresentationHandler?.Animator != null
                ? character.battlePresentationHandler.Animator.GetComponentInParent<CharacterCustomization>()
                : character.GetComponentInChildren<CharacterCustomization>(true);
            if (customization != null)
                drawRoutines.Add(StartCoroutine(customization.DrawWeapons(
                    character.character, character.battlePresentationHandler)));
        }

        foreach (Coroutine routine in drawRoutines)
            yield return routine;

        if (battleEnded)
            yield break;

        if (startTurn)
            StartNextTurn();
    }

    public void StartNextTurn()
    {
        DisableDefenseButtons(allCharacters);

        // 추가 턴은 같은 라운드 안에서 이어지므로 라운드 종료 회복보다 먼저 처리한다.
        if (currentCharacter != null && currentCharacter.character.IsAlive && currentCharacter.hasExtraTurn)
        {
            currentCharacter.hasExtraTurn = false;
            Debug.Log($"{currentCharacter.character.Name}이 추가 턴을 획득했습니다.");

            StartCoroutine(StartExtraTurnAfterNotification(currentCharacter));
            return;
        }

        if (turnQueue.Count == 0)
        {
            // 상태이상 처리, 리소스 회복
            ApplyStatusEffectsToAll();
            foreach (CharacterManager character in allCharacters)
            {
                Debug.Log("리소스 회복");
                character.RecoverResources();
            }

            // 승리 혹은 패배 조건 체크
            if (CheckBattleEnd())
            {
                return;
            }

            SpawnPointManager.Instance?.EndTerrainRound();
            if (CheckBattleEnd()) return;
            UpdateTurnQueue(); // 큐 갱신
        }

        currentCharacter = turnQueue.Dequeue();

        BeginCurrentTurn();
    }

    private IEnumerator StartExtraTurnAfterNotification(CharacterManager extraTurnCharacter)
    {
        if (UIManager.Instance != null)
            yield return UIManager.Instance.ShowExtraTurnNotification();

        if (battleEnded || currentCharacter != extraTurnCharacter)
            yield break;

        BeginCurrentTurn();
    }

    private void BeginCurrentTurn()
    {
        BattlePresentationDirector.Instance?.RefreshIdleFacing(allCharacters);
        formationMovementAllowed = true;
        stepsThisTurn = 0;
        if (SpawnPointManager.Instance) SpawnPointManager.Instance.retreatActor = null;
        PotionUsedThisTurn = false;

        Debug.Log("현재 Turn Queue.Count : " + turnQueue.Count + " 현재 턴 캐릭터 :" + currentCharacter.character.Name);

        foreach (CharacterManager character in allCharacters)
        {
            if (character != null)
                character.UpdateCharacterUI();
        }

        if (UIManager.Instance != null)
            UIManager.Instance.UpdateTurnOrder(turnOrderList, currentCharacter);

        // 캐릭터가 살아있으면 턴 시작, 그렇지 않으면 턴을 넘김
        if (currentCharacter.character.IsAlive)
        {
            currentCharacter.StartTurn(OnTurnEnd);

            if (currentCharacter.character.IsMine)
            {
                // 턴 종료 버튼 설정
                SetEndTurnButtonAction();
            }
            else
            {
                UIManager.Instance.turnEndButton.gameObject.SetActive(false);
            }
            MultiplayerSession.Instance?.PublishBattleState(MultiplayerSession.SharedBattlePhase.Attack);
        }
        else
        {
            StartNextTurn(); // 사망한 캐릭터는 바로 턴을 넘김
        }
    }

    public void StartCounterTurn()
    {
        var multiplayer = MultiplayerSession.Instance;
        if (multiplayer != null && multiplayer.IsBattleReplica) return;
        if (FormationMoveInProgress)
        {
            finishTurnAfterFormationMove = true;
            return;
        }
        formationMovementAllowed = false;
        if (currentCharacter.combatHandler.turnTimerCoroutine != null)
        {
            currentCharacter.combatHandler.StopCoroutine(
                currentCharacter.combatHandler.turnTimerCoroutine);
            currentCharacter.combatHandler.turnTimerCoroutine = null;
        }

        if (currentCharacter.GetSkillQueue().Count > 0)
        {
            ClearCounterSkillQueues();
            currentCharacter.combatHandler.ResolveConcealForSkillQueue();
            currentCharacter.combatHandler.AutoAssignDefaultCounterSkills();
            if (currentCharacter.GetSkillQueue().All(entry => entry.skill.allowedCounters == SkillCounterKinds.None ||
                (!entry.skill.allowSelfCounter && (!entry.skill.allowAllyProtection || entry.skill.deliveryType == SkillDeliveryType.Ground)) || entry.GetTargets().All(victim =>
                victim.character.IsMine == currentCharacter.character.IsMine)))
            {
                EndTurn();
                return;
            }
            Debug.Log("CounterTurn Start");
            if (enableTurnTimeLimit && !(multiplayer != null && multiplayer.IsSharedBattle))
            {
                currentCharacter.combatHandler.turnTimerCoroutine =
                    currentCharacter.combatHandler.StartCoroutine(
                        currentCharacter.combatHandler.TurnTimer(30f, EndTurn));
            }

            if (!currentCharacter.character.IsMine || (multiplayer != null && multiplayer.IsFriendlyMatch))
            {
                SetCounterTurnButtonAction(); // 대응 턴 버튼 설정

                EnableDefenseCharacterButtons();
                multiplayer?.PublishBattleState(MultiplayerSession.SharedBattlePhase.Counter);
            }
            else
            {
                TryAssignMonsterDefense();
                foreach (CharacterManager monster in allCharacters)
                    if (monster != null && monster.character != null && monster.character.IsAlive && !monster.character.IsMine)
                        monster.combatHandler?.ChooseAICounters();
                UIManager.Instance.turnEndButton.gameObject.SetActive(false);
                UIManager.Instance.counterTurnEndButton.gameObject.SetActive(false);

                EndTurn();
                return;
            }
        }
        else
        {
            EndTurn(); // 현재 턴이 온 캐릭터가 선택한 스킬이 없을 경우 EndTurn() 호출
        }
    }

    internal void ReopenCounterTurn()
    {
        ClearDefenseSelection();
        if (!CheckBattleEnd()) StartCounterTurn();
    }

    private void DisableDefenseButtons(List<CharacterManager> manager)
    {
        if (manager == null)
            return;

        foreach (CharacterManager enemy in manager)
        {
            if (enemy != null && enemy.characterUIHandler != null &&
                enemy.characterUIHandler.CounterButton != null)
            {
                enemy.characterUIHandler.CounterButton.SetActive(false);
            }
        }
    }

    private void TryAssignMonsterDefense()
    {
        if (currentCharacter == null || currentCharacter.character == null ||
            !currentCharacter.character.IsMine || allCharacters == null)
        {
            return;
        }

        List<CharacterManager> monsters = allCharacters
            .Where(monster => monster != null && monster.character != null &&
                              monster.character.IsAlive && !monster.character.IsMine)
            .ToList();

        if (monsters.Count < 2)
            return;

        CharacterManager selectedProtector = null;
        CharacterManager selectedTarget = null;
        int selectedScore = 0;
        var counters = monsters.ToDictionary(m => m, m => m.combatHandler.GetAvailableSkillDefinitions()
            .Where(s => s.isCounterSkill && s.counterActionType != CounterActionType.Evade && s.CanBeUsedBy(m.character)).ToList());

        int selectedCell = -1;
        foreach (var incomingAttack in currentCharacter.GetSkillQueue())
        foreach (var target in incomingAttack.GetTargets())
        {
            foreach (CharacterManager protector in monsters)
            {
                if (protector == target || !incomingAttack.CanProtect(protector, target)) continue;
                bool rangedWard = target.combatHandler.PrefersRangedAttacks();
                var hidden = incomingAttack.isConcealed && incomingAttack.revealLevel != RevealLevel.Full;
                var cells = hidden ? null : SkillQueueData.PreviewRoute(currentCharacter, incomingAttack.skill,
                    incomingAttack.targetCell, incomingAttack);
                var options = cells != null ? new HashSet<int>(cells) : new HashSet<int>();
                options.Add(target.BattleCell);
                foreach (var counter in counters[protector])
                {
                    float utility = protector.combatHandler.GetAICounterUtility(incomingAttack, counter, target);
                    if (float.IsNegativeInfinity(utility)) continue;
                    foreach (int cell in options)
                    {
                        if (!protector.combatHandler.CanSelectProtectionCell(incomingAttack, target, cell, out int cost, counter)) continue;
                        int score = Mathf.RoundToInt(utility) - cost * (protector.character.personality == Personality.Aggressive ? 7 : 4);
                        if (rangedWard && cell == protector.BattleCell) score += 10;
                        if (target.character.Type == CharacterType.Boss) score += 20;
                        else if (target.character.Type == CharacterType.Elite) score += 10;
                        if (!rangedWard && !ShouldMonsterProtectAlly(protector, target)) score -= 12;
                        score += Mathf.RoundToInt((GetHealthRatio(protector) - GetHealthRatio(target)) * 30f);
                        if (score <= selectedScore) continue;
                        selectedScore = score;
                        selectedCell = cell;
                        selectedProtector = protector;
                        selectedTarget = target;
                    }
                }
            }
        }

        if (selectedProtector == null || selectedTarget == null)
            return;

        defenseCharacter = selectedProtector;
        selectedProtector.combatHandler.isDefenseCharacter = true;
        selectedProtector.combatHandler.SetDefenseTarget(selectedTarget, selectedCell);
        Debug.Log($"{selectedProtector.character.Name}가 {selectedTarget.character.Name} 보호를 선택했습니다.");
    }

    private static bool ShouldMonsterProtectAlly(
        CharacterManager protector,
        CharacterManager target)
    {
        if (target.character.Type == CharacterType.Boss ||
            target.character.Type == CharacterType.Elite)
        {
            return true;
        }

        float targetHealthRatio = GetHealthRatio(target);

        return protector.character.personality switch
        {
            Personality.Cautious => targetHealthRatio <= 0.9f,
            Personality.Cunning => targetHealthRatio <= 0.7f,
            Personality.Simple => targetHealthRatio <= 0.5f,
            Personality.Aggressive => targetHealthRatio <= 0.35f,
            _ => false
        };
    }

    private static float GetHealthRatio(CharacterManager character)
    {
        if (character == null || character.character == null)
            return 1f;

        return character.character.FinalStats.MaxHp > 0
            ? (float)character.character.CurrentHp / character.character.FinalStats.MaxHp
            : 1f;
    }

    public void RefreshTurnOrderUI()
    {
        UIManager.Instance?.UpdateTurnOrder(turnOrderList, currentCharacter);
    }

    private void EnableDefenseCharacterButtons()
    {
        if (MultiplayerSession.Instance != null && MultiplayerSession.Instance.IsSharedBattle)
        {
            DisableDefenseButtons(allCharacters);
            return;
        }
        if (currentCharacter == null || allCharacters == null)
            return;

        List<CharacterManager> defenders = allCharacters
            .Where(character =>
                character != null &&
                character.character != null &&
                character.character.IsMine != currentCharacter.character.IsMine &&
                character.character.IsAlive)
            .ToList();

        foreach (CharacterManager defender in defenders)
        {
            if (defender.characterUIHandler == null ||
                defender.characterUIHandler.CounterButton == null)
            {
                continue;
            }

            GameObject counterButtonObject = defender.characterUIHandler.CounterButton;
            Button counterButton = counterButtonObject.GetComponent<Button>();

            if (counterButton == null)
                continue;

            counterButtonObject.SetActive(true);
            counterButton.onClick.RemoveAllListeners();
            counterButton.onClick.AddListener(() =>
            {
                UIManager.Instance?.PlayBattleButtonClickSound();
                defenseCharacter = defender;
                defender.combatHandler.SetDefenseCharacter(defender);
                DisableDefenseButtons(defenders);
                defender.UpdateCharacterUI();
                UIManager.Instance.characterTargeting.StartDefenseCharacterTargeting(
                    defenseCharacter);
            });
        }
    }

    public void CancelDefenseCharacterSelection()
    {
        if (MultiplayerSession.Instance != null && MultiplayerSession.Instance.RouteBattleCommand(
            "cancelDefender", defenseCharacter)) return;
        if (defenseTarget != null)
            return;

        CharacterManager canceledDefender = defenseCharacter;
        defenseCharacter = null;

        if (canceledDefender != null && canceledDefender.combatHandler != null)
        {
            canceledDefender.combatHandler.isDefenseCharacter = false;
            canceledDefender.UpdateCharacterUI();
            UIManager.Instance?.UpdateHotbarSkills(canceledDefender);
        }

        UIManager.Instance?.ClearCounterSkillPanel();
        EnableDefenseCharacterButtons();
    }

    private void EndTurn()
    {
        if (battleEnded)
            return;

        DisableDefenseButtons(allCharacters);
        UIManager.Instance.characterTargeting.StopTargetingAndClearConfirmedLines();
        UIManager.Instance.ClearCounterSkillPanel(); // 카운터 스킬 패널 초기화
        CombatHandler combatHandler = null;
        bool hasQueuedSkills = false;

        if (currentCharacter != null)
        {
            if (currentCharacter.combatHandler.turnTimerCoroutine != null)
            {
                currentCharacter.combatHandler.StopCoroutine(
                    currentCharacter.combatHandler.turnTimerCoroutine);
                currentCharacter.combatHandler.turnTimerCoroutine = null;
            }

            combatHandler = currentCharacter.GetComponent<CombatHandler>();
            hasQueuedSkills = currentCharacter.GetSkillQueue().Count > 0;
        }

        if (currentCharacter != null)
        {
            currentCharacter.isPlayerTurn = false;
            currentCharacter.UpdateCharacterUI();
        }

        MultiplayerSession.Instance?.PublishBattleState(MultiplayerSession.SharedBattlePhase.Resolving);

        if (combatHandler != null)
        {
            combatHandler.ExecuteSkillQueue(FinishTurn);
            if (hasQueuedSkills)
                CheckBattleEnd();
        }
        else
            FinishTurn();
    }

    private void FinishTurn()
    {
        ClearDefenseSelection();

        if (battleEnded)
            return;

        StartCoroutine(FinishTurnPresentation());
    }

    private IEnumerator FinishTurnPresentation()
    {
        foreach (CharacterManager character in allCharacters)
        {
            if (character == null)
                continue;

            character.isInMeleeCombat = false;
            character.meleeTarget = null;
        }

        if (BattlePresentationDirector.Instance != null)
        {
            MultiplayerSession.Instance?.BroadcastBattleHome();
            yield return BattlePresentationDirector.Instance.ReturnCharactersHome(allCharacters);
            if (MultiplayerSession.Instance != null)
                yield return MultiplayerSession.Instance.WaitForBattlePresentation();
        }

        if (battleEnded)
            yield break;

        if (currentCharacter?.character?.IsAlive == true && currentCharacter.combatHandler.resumeAfterDisplacement)
        {
            currentCharacter.combatHandler.resumeAfterDisplacement = false;
            if (CheckBattleEnd()) yield break;
            formationMovementAllowed = true;
            currentCharacter.StartTurn(OnTurnEnd);
            if (currentCharacter.character.IsMine) SetEndTurnButtonAction();
            MultiplayerSession.Instance?.PublishBattleState(MultiplayerSession.SharedBattlePhase.Attack);
            yield break;
        }

        var watched = currentCharacter?.combatHandler?.lastMeleeRecipient;
        if (watched != null && MultiplayerSession.Instance?.IsBattleReplica != true)
        {
            foreach (var unit in allCharacters)
                if (unit?.character?.StatusEffects?.RemoveAll(s => s?.statusEffectId == StatusEffectProcessor.WatchingStatusId &&
                    s.sourceCharacterId == currentCharacter.character.ID) > 0) unit.UpdateCharacterUI();
            if (currentCharacter.character.IsAlive && watched.character?.IsAlive == true &&
                SpawnPointManager.Instance?.IsInMeleeRange(currentCharacter.BattleCell, watched.BattleCell, 1) == true)
            {
                StatusEffectProcessor.ApplyStatus(watched.character, new StatusEffectApplyData
                    { statusEffectId = StatusEffectProcessor.WatchingStatusId, stackAmount = 1 }, currentCharacter.character.ID);
                watched.UpdateCharacterUI();
            }
        }

        if (currentCharacter != null && currentCharacter.character.IsAlive)
        {
            int previousHp = currentCharacter.character.CurrentHp;
            StatusEffectProcessor.ApplyTurnEffects(currentCharacter);
            int damage = previousHp - currentCharacter.character.CurrentHp;
            foreach (var effect in currentCharacter.character.StatusEffects?.ToList() ?? new List<StatusEffectRuntimeData>())
            {
                if (effect != null && GameDataRegistry.Instance.GetStatusEffect(effect.statusEffectId)?.effectType == StatusEffectType.TurnDamage)
                    StatusEffectProcessor.ConsumeStatusStack(currentCharacter.character, effect.statusEffectId, 1, false);
            }
            currentCharacter.UpdateCharacterUI();
            if (damage > 0)
            {
                UIManager.Instance?.ShowDamage(damage, currentCharacter.transform.position);
                if (currentCharacter.character.IsAlive)
                    currentCharacter.battlePresentationHandler?.PlayHit();
                else
                    currentCharacter.battlePresentationHandler?.PlayDeath();
                MultiplayerSession.Instance?.BroadcastStatusDamage(currentCharacter, damage);
                yield return new WaitForSeconds(currentCharacter.character.IsAlive ? 0.6f : 1.5f);
                if (MultiplayerSession.Instance != null)
                    yield return MultiplayerSession.Instance.WaitForBattlePresentation();
            }
        }

        if (battleEnded)
            yield break;

        if (currentCharacter != null && currentCharacter.character.IsAlive &&
            currentCharacter.character.CurrentHp > 0 &&
            currentCharacter.character.HasTraitFlag(TraitSpecialFlag.Regeneration) &&
            MultiplayerSession.Instance?.IsBattleReplica != true)
        {
            CharacterData regenerating = currentCharacter.character;
            int healing = Mathf.CeilToInt(regenerating.FinalStats.MaxHp * 0.02f);
            healing = healing * StatusEffectProcessor.ExpeditionRecoveryPercent(regenerating, false, true) / 100;
            regenerating.CurrentHp = Mathf.Min(regenerating.FinalStats.MaxHp,
                regenerating.CurrentHp + healing);
            currentCharacter.UpdateCharacterUI();
        }

        // 스킬 및 대응 스킬 적용이 끝난 뒤 승리/패배 조건 체크
        if (!CheckBattleEnd())
            StartNextTurn();
    }

    private void ApplyStatusEffectsToAll()
    {
        foreach (var characterManager in allCharacters)
        {
            if (characterManager == null || characterManager.character == null)
                continue;

            StatusEffectProcessor.ReduceDurations(characterManager.character);

            characterManager.UpdateCharacterUI();
        }
    }

    public bool CheckBattleEnd()
    {
        if (battleEnded || allCharacters == null)
            return battleEnded;

        List<CharacterManager> allies = allCharacters
            .Where(c => c != null && c.character != null && c.character.IsMine)
            .ToList();
        List<CharacterManager> enemies = allCharacters
            .Where(c => c != null && c.character != null && !c.character.IsMine)
            .ToList();
        bool allAlliesDead = allies.Count > 0 && allies.All(c => !c.character.IsAlive);
        bool allEnemiesDead = enemies.Count > 0 && enemies.All(c => !c.character.IsAlive);
        bool reinforcementObjectRemains = SpawnPointManager.Instance != null &&
            SpawnPointManager.Instance.terrain.Any(p => p.kind == SpawnPointManager.TerrainKind.Nest && p.hp > 0);

        if (allEnemiesDead && !reinforcementObjectRemains)
        {
            HandleVictory();
            return true;
        }
        else if (allAlliesDead)
        {
            HandleDefeat();
            return true;
        }

        return false;
    }

    private void HandleVictory()
    {
        if (battleEnded)
            return;

        battleEnded = true;
        _stageStarted = false;
        StopBattleActions();
        if (MultiplayerSession.Instance != null && MultiplayerSession.Instance.IsSharedBattle)
        {
            MultiplayerSession.Instance.FinishSharedBattle(true);
            return;
        }
        int grantedExperience = ProgressionRules.SettleVictoryExperience(allCharacters);
        int droppedGold = ProgressionRules.SettleVictoryGold(allCharacters);
        List<InventorySlotData> droppedLoot = ProgressionRules.RollVictoryLoot(allCharacters);
        if (GreedDungeon.IsActive)
        {
            QuestManager.Instance.active.greed.pendingLoot = droppedLoot.ToList();
            QuestManager.Instance.CompleteCurrentRouteNode();
            if (!PlayerManager.Instance.SaveGreedProgress(allCharacters.Where(m => m?.character?.IsMine == true)
                .Select(m => m.character).ToList()))
            {
                UIManager.Instance?.greedDungeonPanel?.Open();
                return;
            }
        }
        Debug.Log($"승리! 파티 경험치 총 지급량: {grantedExperience}");

        if (droppedGold > 0)
            Debug.Log($"몬스터 전리품 골드: +{droppedGold:N0} G");

        if (droppedLoot.Count > 0)
            Debug.Log($"전리품 발견: {droppedLoot.Count}개");

        System.Action continueAfterGrowth = () =>
        {
            PlayerManager.Instance?.SavePlayerDataToPlayFab();

            if (QuestManager.Instance != null && QuestManager.Instance.active != null)
                UIManager.Instance?.OpenQuestNodeMap();
            else if (returnToTownAfterBattle)
                GameManager.Instance?.SwitchStage("Town");
        };

        System.Action completeNodeAndOfferGrowth = () =>
        {
            QuestManager.Instance?.CompleteCurrentRouteNode();

            bool openedGrowth = UIManager.Instance != null &&
                UIManager.Instance.OpenPendingLevelUps(
                    allCharacters,
                    continueAfterGrowth);

            if (!openedGrowth)
                continueAfterGrowth();
        };

        bool openedLoot = UIManager.Instance != null &&
            UIManager.Instance.OpenBattleLoot(
                droppedLoot,
                droppedGold,
                completeNodeAndOfferGrowth);

        if (!openedLoot)
        {
            List<InventorySlotData> overflowLoot = CollectLootWithoutPanel(droppedLoot);
            DiscardUncollectedRuntimeLoot(overflowLoot);
            if (GreedDungeon.IsActive) QuestManager.Instance.active.greed.pendingLoot.Clear();
            SharedInventoryUtility.SaveChanges();
            completeNodeAndOfferGrowth();
        }
    }

    private static List<InventorySlotData> CollectLootWithoutPanel(
        List<InventorySlotData> loot)
    {
        List<InventorySlotData> overflow = new List<InventorySlotData>();
        PlayerData playerData = PlayerManager.Instance != null
            ? PlayerManager.Instance.GetCurrentPlayerData()
            : null;
        List<InventorySlotData> storage = SharedInventoryUtility.GetStorage(
            playerData,
            SharedInventoryType.ExpeditionStorage);

        if (loot == null || storage == null)
            return overflow;

        foreach (InventorySlotData slot in loot)
        {
            if (!SharedInventoryUtility.AddInventorySlot(storage, slot))
            {
                overflow.Add(slot);
                continue;
            }

            if (slot.IsGeneratedEquipment())
                EquipmentInstanceRepository.PromoteRuntimeToPlayer(slot.equipmentInstanceId);
        }

        SharedInventoryUtility.SaveChanges();
        return overflow;
    }

    private static void DiscardUncollectedRuntimeLoot(
        List<InventorySlotData> loot)
    {
        foreach (InventorySlotData slot in loot ?? new List<InventorySlotData>())
        {
            if (slot != null && slot.IsGeneratedEquipment())
                EquipmentInstanceRepository.RemoveRuntime(slot.equipmentInstanceId);
        }
    }

    private void HandleDefeat()
    {
        if (battleEnded)
            return;

        battleEnded = true;
        _stageStarted = false;
        StopBattleActions();
        if (MultiplayerSession.Instance != null && MultiplayerSession.Instance.IsSharedBattle)
        {
            MultiplayerSession.Instance.FinishSharedBattle(false);
            return;
        }
        if (GreedDungeon.IsActive) { GreedDungeon.FinishSolo(true); return; }
        RegisterExpeditionDefeat();
        Debug.Log("패배!");
        var report = PlayerManager.Instance.GetCurrentPlayerData()?.expeditionReport;
        if (report != null && !report.finished) report.outcome = "전멸 후 귀환 · 잃어버린 물품은 구출 의뢰로 회수";

        bool opened = UIManager.Instance != null &&
            UIManager.Instance.OpenBattleDefeat(ReturnToTownAfterDefeat);

        if (!opened)
            ReturnToTownAfterDefeat();
    }

    public void AbandonExpedition()
    {
        if (MultiplayerSession.Instance != null && MultiplayerSession.Instance.InExpedition)
        {
            MultiplayerSession.Instance.LeaveExpedition();
            return;
        }
        if (QuestManager.Instance == null || QuestManager.Instance.active?.def == null)
            return;

        battleEnded = true;
        _stageStarted = false;
        StopBattleActions();
        if (GreedDungeon.IsActive) { GreedDungeon.FinishSolo(true); return; }
        RegisterExpeditionDefeat();
        QuestManager.Instance.AbandonActive();
        var report = PlayerManager.Instance.GetCurrentPlayerData()?.expeditionReport;
        if (report != null && !report.finished) report.outcome = "원정 포기 · 잃어버린 물품은 구출 의뢰로 회수";
        GameManager.Instance?.ReturnToTownAfterQuestAbandon();
    }

    private void ReturnToTownAfterDefeat()
    {
        PlayerData playerData = PlayerManager.Instance != null
            ? PlayerManager.Instance.GetCurrentPlayerData()
            : null;

        if (playerData != null)
            playerData.currentStage = "Town";

        QuestManager.Instance?.AbandonActive();
        if (returnToTownAfterBattle)
            GameManager.Instance?.SwitchStage("Town");
        PlayerManager.Instance?.SavePlayerDataToPlayFab();
    }

    private void RegisterExpeditionDefeat()
    {
        QuestManager questManager = QuestManager.Instance;
        ActiveQuestRuntime failedExpedition = questManager != null
            ? questManager.active
            : null;

        if (failedExpedition?.def == null)
            return;

        List<string> defeatedCharacterIds = new List<string>();

        if (failedExpedition.partyCharacterIds != null)
        {
            foreach (string characterId in failedExpedition.partyCharacterIds)
            {
                if (!string.IsNullOrEmpty(characterId) &&
                    !defeatedCharacterIds.Contains(characterId))
                {
                    defeatedCharacterIds.Add(characterId);
                }
            }
        }

        if (defeatedCharacterIds.Count == 0 && allCharacters != null)
        {
            foreach (CharacterManager characterManager in allCharacters)
            {
                CharacterData character = characterManager != null
                    ? characterManager.character
                    : null;

                if (character != null &&
                    character.IsMine &&
                    !string.IsNullOrEmpty(character.ID) &&
                    !defeatedCharacterIds.Contains(character.ID))
                {
                    defeatedCharacterIds.Add(character.ID);
                }
            }
        }

        if (defeatedCharacterIds.Count == 0)
            return;

        PlayerManager playerManager = PlayerManager.Instance;
        PlayerData playerData = playerManager != null
            ? playerManager.GetCurrentPlayerData()
            : null;

        if (playerData == null)
            return;

        if (playerData.missingCharacterIds == null)
            playerData.missingCharacterIds = new List<string>();

        if (playerData.revivalRequiredCharacterIds == null)
            playerData.revivalRequiredCharacterIds = new List<string>();

        List<InventorySlotData> expeditionStorage = SharedInventoryUtility.GetStorage(
            playerData,
            SharedInventoryType.ExpeditionStorage);
        SharedInventoryUtility.ExpireMonsterEssences(
            expeditionStorage,
            failedExpedition.def.id);
        SharedInventoryUtility.ArchiveDefeatedExpedition(
            playerData,
            failedExpedition.def.id,
            defeatedCharacterIds);

        foreach (string characterId in defeatedCharacterIds)
        {
            CharacterManager battleCharacter = allCharacters?.Find(character =>
                character != null &&
                character.character != null &&
                character.character.ID == characterId);
            CharacterManager pooledCharacter = CharacterPoolManager.Instance != null
                ? CharacterPoolManager.Instance.Get(characterId)
                : null;

            SetCharacterDead(battleCharacter?.character);
            SetCharacterDead(pooledCharacter?.character);

            CharacterData characterToSave = battleCharacter?.character ?? pooledCharacter?.character;

            if (characterToSave != null)
            {
                playerManager.SaveCharacter(characterToSave);
            }
            else
            {
                string missingCharacterId = characterId;

                playerManager.LoadCharacter(
                    missingCharacterId,
                    character =>
                    {
                        if (character == null)
                            return;

                        SetCharacterDead(character);
                        playerManager.SaveCharacter(character);
                    });
            }

            playerData.characterIds?.RemoveAll(id => id == characterId);
            playerData.activeCharacterIds?.RemoveAll(id => id == characterId);
            playerData.revivalRequiredCharacterIds.RemoveAll(id => id == characterId);
            playerData.RemovePosition(characterId);

            if (!playerData.missingCharacterIds.Contains(characterId))
                playerData.missingCharacterIds.Add(characterId);
        }

        playerData.currentStage = "Town";
        playerData.townShopStock = null;
        playerData.townShopBuyback?.Clear();

        questManager.IssueRescueQuest(
            failedExpedition.def,
            defeatedCharacterIds);
        questManager.AbandonActive();
        playerManager.SavePlayerDataToPlayFab();
    }

    private static void SetCharacterDead(CharacterData character)
    {
        if (character == null)
            return;

        character.CurrentHp = 0;
        character.IsAlive = false;
    }

    private void StopBattleActions()
    {
        SpawnPointManager.Instance?.ClearTerrain();
        finishTurnAfterFormationMove = false;
        TooltipManager.Instance?.HideTooltip();
        turnQueue.Clear();
        DisableDefenseButtons(allCharacters);
        ClearDefenseSelection();
        BattlePresentationDirector.Instance?.CancelAndRestore();

        if (allCharacters == null)
            return;

        foreach (CharacterManager character in allCharacters)
        {
            if (character == null)
                continue;

            character.isPlayerTurn = false;
            character.combatHandler?.StopAllCoroutines();
            character.character?.StatusEffects?.RemoveAll(effect => effect != null &&
                (effect.statusEffectId == StatusEffectProcessor.WatchingStatusId ||
                effect.statusEffectId == StatusEffectProcessor.LegInjuryStatusId ||
                GameDataRegistry.Instance?.GetStatusEffect(effect.statusEffectId) is BuffDefinitionSO buff &&
                StatusEffectProcessor.IsCounterImmunity(buff.effectType)));
            character.character?.UpdateFinalSpecialStats();
            character.UpdateCharacterUI();
        }
    }

    private void ClearDefenseSelection()
    {
        ClearCounterSkillQueues();
        defenseCharacter = null;
        defenseTarget = null;

        if (allCharacters != null)
        {
            foreach (CharacterManager character in allCharacters)
            {
                if (character != null && character.combatHandler != null)
                {
                    character.combatHandler.reservedProtectionStamina = 0;
                    character.combatHandler.protectionApproachUsed = false;
                    character.combatHandler.protectionStepsUsed = 0;
                    character.combatHandler.isDefenseCharacter = false;
                    character.combatHandler.isDefenseTarget = false;
                    character.UpdateCharacterUI();
                }
            }
        }

    }

    private void ClearCounterSkillQueues()
    {
        if (allCharacters == null)
            return;

        foreach (CharacterManager character in allCharacters)
        {
            if (character == null || character.combatHandler == null)
                continue;

            character.combatHandler.ClearCounterQueue();
            character.characterUIHandler?.ClearCounterSkillQueueUI();
        }
    }

    private static bool HasBothBattleSides(List<CharacterManager> roster)
    {
        if (roster == null)
            return false;

        bool hasAlly = roster.Any(c =>
            c != null && c.character != null && c.character.IsMine);
        bool hasEnemy = roster.Any(c =>
            c != null && c.character != null && !c.character.IsMine);
        return hasAlly && hasEnemy;
    }

    private void UpdateTurnQueue()
    {
        turnQueue = new Queue<CharacterManager>(
            allCharacters.Where(c => c.character.IsAlive).OrderByDescending(c => Mathf.Max(c.character.FinalStats.AttackSpeed, c.character.FinalStats.CastSpeed))
            .ThenByDescending(c => Mathf.Max(c.character.FinalStats.Speed, c.character.FinalStats.Wisdom))
            .ThenByDescending(c => c.character.Type)
        );
        turnOrderList = turnQueue.ToList();
    }

    // 턴 종료 콜백 - StartCounterTurn을 콜백으로 호출해서 현재 턴인 캐릭터의 스킬 큐 카운트 후 0일경우 EndTurn 호출
    public void OnTurnEnd()
    {
        StartCounterTurn();
    }

    public void FinishSharedCounterTurn() => EndTurn();

    public List<string> GetSharedTurnOrder() => turnOrderList.Where(cm => cm != null).Select(cm => cm.character.ID).ToList();

    public void ApplySharedTurnState(MultiplayerSession.SharedBattleState state)
    {
        stepsThisTurn = state.stepsThisTurn;
        movementThisTurn = Mathf.Max(1, state.movementThisTurn);
        PotionUsedThisTurn = state.potionUsed;
        var session = MultiplayerSession.Instance;
        allCharacters = GameManager.Instance.GetAllCharacters();
        currentCharacter = session.FindBattleCharacter(state.attacker);
        defenseCharacter = session.FindBattleCharacter(state.defender);
        defenseTarget = session.FindBattleCharacter(state.protectedTarget);
        turnOrderList = state.turnOrder.Select(session.FindBattleCharacter).Where(cm => cm != null).ToList();
        battleEnded = state.phase == MultiplayerSession.SharedBattlePhase.Finished;
        if (battleEnded) TooltipManager.Instance?.HideTooltip();
        _stageStarted = !battleEnded;
        RefreshTurnOrderUI();
    }

    public void StopSharedBattle()
    {
        battleEnded = true;
        _stageStarted = false;
        StopAllCoroutines();
        StopBattleActions();
        currentCharacter = null;
        turnOrderList.Clear();
    }

    // 턴 종료 버튼 설정
    private void SetEndTurnButtonAction()
    {        
        if (UIManager.Instance != null && UIManager.Instance.turnEndButton != null)
        {
            UIManager.Instance.counterTurnEndButton.gameObject.SetActive(false);
            UIManager.Instance.turnEndButton.gameObject.SetActive(true);
            UIManager.Instance.turnEndButton.interactable = true;
            // 버튼에 새로운 리스너 추가
            UIManager.Instance.turnEndButton.onClick.RemoveAllListeners();
            UIManager.Instance.turnEndButton.onClick.AddListener(() =>
            {
                UIManager.Instance.PlayBattleButtonClickSound();
                if (currentCharacter != null)
                {
                    if (currentCharacter != null)
                    {
                        StartCounterTurn(); // 대응 턴 시작 (이후 대응턴 종료 버튼에서 스킬 큐 실행)
                    }
                }
            });
        }
    }

    // 자동대응 버튼 설정
    private void SetCounterTurnButtonAction()
    {
        if (UIManager.Instance != null && UIManager.Instance.counterTurnEndButton != null)
        {
            UIManager.Instance.counterTurnEndButton.gameObject.SetActive(true);
            UIManager.Instance.counterTurnEndButton.interactable = true;
            UIManager.Instance.turnEndButton.gameObject.SetActive(false);
            // 버튼에 새로운 리스너 추가
            UIManager.Instance.counterTurnEndButton.onClick.RemoveAllListeners();
            UIManager.Instance.counterTurnEndButton.onClick.AddListener(() =>
            {
                UIManager.Instance.PlayBattleButtonClickSound();
                UIManager.Instance.counterTurnEndButton.gameObject.SetActive(false);
                if (currentCharacter != null)
                {
                    CombatHandler combatHandler = currentCharacter.GetComponent<CombatHandler>();
                    if (combatHandler != null)
                    {
                        EndTurn();                        
                    }
                }
            });
        }
    }
}
