using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class BattlePresentationDirector : MonoBehaviour
{
    public static BattlePresentationDirector Instance { get; private set; }
    public bool IsPresenting { get; private set; }
    internal SkillQueueData PresentingAction { get; private set; }
    internal bool IsImpactPending { get; private set; }

    [Header("Camera Timing")]
    [SerializeField] private float cameraMoveTime = 0.35f;
    [SerializeField] private float attackerIntroTime = 0.2f;
    [SerializeField] private float impactDelay = 0.35f;

    [Header("Camera Framing")]
    [SerializeField] private bool enableAttackCloseups = false;
    [SerializeField] private float attackerFocusDistance = 5.5f;
    [SerializeField] private float meleeFocusDistance = 6f;
    [SerializeField] private float attackerFocusFov = 34f;
    [SerializeField] private float meleeFocusFov = 35f;
    [SerializeField] private int cameraFollowFrameDelay = 3;
    [SerializeField] private float cameraFollowSharpness = 8f;

    [Header("Camera Impact")]
    [SerializeField] private float impactShakeDuration = 0.14f;
    [SerializeField] private float impactShakeStrength = 0.08f;
    [SerializeField, Min(0f)] private float heavyHitPauseDuration = 0.05f;
    [SerializeField, Min(0f)] private float heavyHitDamageMultiplier = 1.3f;

    [Header("Combat Impact Sound")]
    [SerializeField] private AudioClip[] unarmedImpactSounds;
    [SerializeField] private AudioClip[] bladeBlockSounds;
    [SerializeField] private AudioClip[] bladeHitSounds;
    [SerializeField] private AudioClip[] bluntBlockSounds;
    [SerializeField] private AudioClip[] bluntHitSounds;
    [SerializeField] private AudioClip[] arrowBlockSounds;
    [SerializeField] private AudioClip[] arrowHitSounds;
    [SerializeField] private AudioClip[] magicBlockSounds;
    [SerializeField] private AudioClip[] magicHitSounds;
    [SerializeField, Range(0f, 1f)] private float impactSoundVolume = 0.68f;
    [SerializeField, Range(0f, 1f)] private float impactSoundSpatialBlend = 0.85f;
    [SerializeField, Range(0f, 0.2f)] private float impactSoundPitchVariation = 0.04f;

    [Header("Movement")]
    [SerializeField] private float meleeStopDistance = 1f;
    [System.Serializable]
    private struct WeaponPresentationDistance
    {
        public WeaponType weaponType;
        [Min(0.1f)] public float distance;
        public WeaponPresentationDistance(WeaponType type, float value) { weaponType = type; distance = value; }
    }
    [SerializeField, Tooltip("표준 체형의 캐릭터 중심 사이 근접 연출 거리(m). 등록되지 않은 무기는 Melee Stop Distance 사용.")]
    private WeaponPresentationDistance[] weaponDistances =
    {
        new(WeaponType.Dagger, 0.75f), new(WeaponType.LongSword, 1f),
        new(WeaponType.Two_HandedSword, 1.15f), new(WeaponType.Greatsword, 1.3f),
        new(WeaponType.Mace, 0.95f), new(WeaponType.Hammer, 1.1f),
        new(WeaponType.Axe, 1f), new(WeaponType.Spear, 1.6f),
        new(WeaponType.Staff, 1.2f), new(WeaponType.Shield, 0.75f)
    };
    [SerializeField, Min(0.1f)] private float unarmedStopDistance = 0.75f;
    [SerializeField, Min(0.01f)] private float comboDistanceAdjustmentDuration = 0.15f;
    [SerializeField] private float protectedTargetRetreatDistance = 0.8f;
    [SerializeField] private float returnJumpDuration = 0.45f;
    [SerializeField] private float returnJumpHeight = 0f;
    [SerializeField] private float returnCameraDelay = 0.5f;
    [SerializeField] private float battleSpeedMultiplier = 2f;
    [SerializeField, Range(0f, 0.5f), Tooltip("같은 대상에게 이어 쓰는 공격의 후딜 생략 비율. 타격/VFX 블록과 마지막 연속 모션은 완료 후 전환합니다.")]
    private float repeatedSkillEndSkipRatio = 0.2f;

    private readonly HashSet<BattlePresentationHandler> movingHandlers = new();
    private readonly HashSet<BattlePresentationHandler> skillHandlers = new();
    private readonly HashSet<BattlePresentationHandler> runBackHandlers = new();
    private Camera battleCamera;
    private Vector3 cameraHomePosition;
    private Quaternion cameraHomeRotation;
    private float cameraHomeFov;
    private bool hasCameraHome;
    private CharacterManager sequenceAttacker;
    private CharacterManager sequenceTarget;
    private CharacterManager lastMeleeAnchor;
    private readonly Dictionary<CharacterManager, CharacterManager> lastAttackTargets = new();
    private readonly Dictionary<CharacterManager, CharacterManager> lastAttackers = new();
    private float nextFacingCheck;
    private BattlePresentationHandler pathRunner;
    private readonly List<int> approachHistory = new();
    private readonly Dictionary<BattlePresentationHandler, Vector3> passageOffsets = new();
    private bool previousWasMelee;
    private bool sequenceRanged;
    private bool cameraZoomed;
    private readonly List<GameObject> hiddenHudObjects = new();
    private readonly List<PendingDamagePopup> pendingDamagePopups = new();
    private GameObject slashImpactVfx;
    private GameObject pierceImpactVfx;
    private GameObject bluntImpactVfx;
    private GameObject guardImpactVfx;
    private Coroutine cameraShakeRoutine;
    private GameObject groundAim;
    private Vector3 cameraShakeBaseLocalPosition;

    private struct PendingDamagePopup
    {
        public int damage;
        public Vector3 position;
        public bool isCritical;
        public bool counterSucceeded;
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }

        Instance = this;
        ResolveBattleCamera();
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    public void PrepareBattle(IList<CharacterManager> characters)
    {
        ResetCameraShake();
        StopAllCoroutines();
        StopTrackedMovement();
        pendingDamagePopups.Clear();
        IsPresenting = false;
        PresentingAction = null;
        IsImpactPending = false;
        sequenceAttacker = null;
        sequenceTarget = null;
        cameraZoomed = false;
        runBackHandlers.Clear();
        lastAttackTargets.Clear();
        lastAttackers.Clear();
        nextFacingCheck = 0f;
        ResolveBattleCamera();
        CaptureCameraHome();

        if (characters == null)
            return;

        foreach (CharacterManager character in characters)
            character?.battlePresentationHandler?.CaptureHomePose();
        RefreshIdleFacing(characters);
    }

    private void Update()
    {
        var turn = TurnManager.Instance;
        if (turn == null || !turn.IsBattleInProgress || Time.time < nextFacingCheck) return;
        nextFacingCheck = Time.time + 0.08f;
        RefreshIdleFacing(GameManager.Instance?.GetAllCharacters());
    }

    internal void RefreshIdleFacing(IList<CharacterManager> characters)
    {
        var board = SpawnPointManager.Instance;
        if (characters == null || board == null || !board.TryCellPosition(0, out var start) ||
            !board.TryCellPosition(1, out var laneStep) ||
            !board.TryCellPosition(FormationUtility.LaneCount, out var depthStep)) return;
        float approachRadius = 2f * Mathf.Max(Vector3.Distance(start, laneStep), Vector3.Distance(start, depthStep));
        foreach (var unit in characters)
        {
            if (unit == null || unit.character?.IsAlive != true || unit.battlePresentationHandler == null ||
                !board.TryCellPosition(unit.BattleCell, out var origin)) continue;

            lastAttackTargets.TryGetValue(unit, out var outgoing);
            lastAttackers.TryGetValue(unit, out var incoming);
            CharacterManager target = null;
            int bestPriority = int.MaxValue;
            float nearest = float.PositiveInfinity;
            foreach (var enemy in characters)
            {
                if (enemy == null || enemy.character?.IsAlive != true || enemy.character.IsMine == unit.character.IsMine ||
                    !board.TryCellPosition(enemy.BattleCell, out var enemyPosition)) continue;
                bool watching = board.IsInMeleeRange(unit.BattleCell, enemy.BattleCell, 1) &&
                    (unit.character.StatusEffects?.Exists(effect => effect?.statusEffectId == StatusEffectProcessor.WatchingStatusId &&
                        effect.stack > 0 && effect.sourceCharacterId == enemy.character.ID) == true ||
                     enemy.character.StatusEffects?.Exists(effect => effect?.statusEffectId == StatusEffectProcessor.WatchingStatusId &&
                        effect.stack > 0 && effect.sourceCharacterId == unit.character.ID) == true);
                Vector3 towardsUnit = Vector3.ProjectOnPlane(unit.transform.position - enemy.transform.position, Vector3.up);
                float distance = towardsUnit.sqrMagnitude;
                var runner = enemy.battlePresentationHandler;
                bool approaching = runner != null && runner.IsMoving && distance <= approachRadius * approachRadius &&
                    Vector3.Dot(runner.TravelDirection, towardsUnit.normalized) > 0.5f;
                int priority = watching ? 0 : approaching ? 1 : enemy == incoming ? 2 : enemy == outgoing ? 3 : 4;
                if (priority < bestPriority || (priority == bestPriority &&
                    (distance < nearest || (distance == nearest && enemy.BattleCell < target.BattleCell))))
                {
                    target = enemy;
                    bestPriority = priority;
                    nearest = distance;
                }
            }

            Vector3 direction;
            if (target != null && board.TryCellPosition(target.BattleCell, out var targetPosition))
                direction = targetPosition - origin;
            else
            {
                int lane = unit.BattleCell % FormationUtility.LaneCount;
                var allySide = board.GetFormationSpawnPoint(true, false, lane);
                var enemySide = board.GetFormationSpawnPoint(false, false, lane);
                if (allySide == null || enemySide == null) continue;
                direction = (enemySide.position - allySide.position) * (unit.character.IsMine ? 1f : -1f);
            }
            var handler = unit.battlePresentationHandler;
            handler.SetIdleFacing(direction);
            bool performing = IsPresenting && (unit == PresentingAction?.user || unit == PresentingAction?.target ||
                unit == TurnManager.Instance?.defenseCharacter || unit == TurnManager.Instance?.defenseTarget ||
                PresentingAction?.impactTargets?.Contains(unit) == true || movingHandlers.Contains(handler) || skillHandlers.Contains(handler));
            handler.IdleFacingTarget = !performing && !handler.IsMoving && !handler.IsPlayingSkill && target != null
                ? target.transform : null;
        }
    }

    public IEnumerator PlaySkill(
        SkillQueueData action,
        Action applyImpact,
        bool repeatsSameSkill = false)
    {
        if (action == null || action.user == null || action.skill == null || (action.target == null && action.skill.aimType != SkillAimType.Tile))
        {
            applyImpact?.Invoke();
            yield break;
        }

        CharacterManager attacker = action.user;
        bool isArea = action.skill.targetArea != SkillTargetArea.Single || action.skill.aimType == SkillAimType.Tile;
        CharacterManager originalTarget = action.target ?? action.GetTargets().FirstOrDefault() ?? attacker;
        if (isArea && originalTarget.character?.IsAlive != true)
            originalTarget = action.GetTargets().FirstOrDefault() ?? action.target ?? attacker;
        bool isRanged = action.skill.isRangedSkill;
        BattlePresentationHandler attackerPresentation = attacker.battlePresentationHandler;
        BattlePresentationHandler targetPresentation = originalTarget.battlePresentationHandler;

        if (attackerPresentation == null || targetPresentation == null)
        {
            applyImpact?.Invoke();
            yield break;
        }

        IsPresenting = true;
        PresentingAction = action;
        IsImpactPending = true;
        pendingDamagePopups.Clear();

        ResolveBattleCamera();

        bool startsSequence = sequenceAttacker != attacker;
        var board = SpawnPointManager.Instance;
        if (startsSequence)
        {
            lastMeleeAnchor = null;
            approachHistory.Clear();
            passageOffsets.Clear();
        }
        if (!isRanged && board != null)
        {
            int reach = Mathf.Max(1, action.skill.meleeTileRange);
            bool pursuing = !startsSequence && previousWasMelee && sequenceTarget == originalTarget &&
                originalTarget.lastEvadedFrom >= 0 && !board.IsInMeleeRange(attacker.BattleCell, originalTarget.BattleCell, reach);
            var path = board.FindPath(attacker, attacker.BattleCell, originalTarget.BattleCell, reach, true);
            if (pursuing && FormationUtility.Distance(attacker.BattleCell, originalTarget.lastEvadedFrom) == 1 &&
                !board.IsOccupied(originalTarget.lastEvadedFrom, attacker) &&
                board.IsInMeleeRange(originalTarget.lastEvadedFrom, originalTarget.BattleCell, reach))
                path = new List<int> { originalTarget.lastEvadedFrom };
            action.pursuit = pursuing && path?.Count == 1;
            action.approachPath = path;
        }
        originalTarget.lastEvadedFrom = -1;
        bool needsFraming = startsSequence || sequenceTarget != originalTarget || sequenceRanged != isRanged;

        if (isRanged && cameraZoomed)
        {
            yield return RestoreCameraHome();
            RestoreBattleHud();
            cameraZoomed = false;
        }

        if (enableAttackCloseups && startsSequence && !isRanged)
        {
            Vector3 attackerFocus = GetFocusPoint(attacker.transform);
            yield return MoveCameraToFocus(
                attackerFocus,
                attackerFocusDistance,
                attackerFocusFov);

            if (attackerIntroTime > 0f)
                yield return new WaitForSeconds(attackerIntroTime / battleSpeedMultiplier);
        }

        CharacterManager ward = isArea ? TurnManager.Instance?.defenseTarget : originalTarget;
        CharacterManager protector = action.skill.deliveryType != SkillDeliveryType.Ground && action.skill.allowAllyProtection && action.Affects(ward) &&
            ward.character.IsMine != attacker.character.IsMine ? GetProtector(ward) : null;
        BattlePresentationHandler wardPresentation = ward != null ? ward.battlePresentationHandler : null;

        BattlePresentationHandler protectorPresentation = protector != null
            ? protector.battlePresentationHandler
            : null;

        MultiplayerSession multiplayer = MultiplayerSession.Instance;
        action.impactTargets = action.GetTargets();
        action.impactCells = action.impactTargets.ToDictionary(unit => unit, unit => unit.BattleCell);
        if (multiplayer == null || !multiplayer.IsBattleReplica)
        {
            attacker.combatHandler?.PrepareProtectionForPresentation(action);
            multiplayer?.BroadcastSkillPreparation(action, repeatsSameSkill);
        }

        List<KeyValuePair<CharacterManager, SkillDefinitionSO>> successfulCounters = new();

        if (attacker.combatHandler != null)
        {
            foreach (KeyValuePair<CharacterManager, SkillDefinitionSO> counter in
                     attacker.combatHandler.LastSuccessfulCounters)
            {
                if (counter.Key != null && counter.Value != null)
                    successfulCounters.Add(counter);
            }
        }

        bool hasInterception =
            protector != null &&
            protector != ward &&
            wardPresentation != null &&
            protectorPresentation != null &&
            attacker.combatHandler != null &&
            attacker.combatHandler.LastProtectionSucceeded &&
            attacker.combatHandler.LastResolvedTarget == protector;

        bool protectionFailed =
            protector != null &&
            protector != ward &&
            wardPresentation != null &&
            protectorPresentation != null &&
            attacker.combatHandler != null &&
            attacker.combatHandler.LastProtectionAttempted &&
            !attacker.combatHandler.LastProtectionSucceeded;

        CharacterManager approachTarget = hasInterception ? protector : originalTarget;
        float approachDistance = GetMeleeStopDistance(attacker, approachTarget, action.skill);

        int interception = attacker.combatHandler != null ? attacker.combatHandler.interceptCell : -1;
        if (board != null && interception >= 0 && protectorPresentation != null && ward != null &&
            attacker.combatHandler.LastProtectionAttempted)
        {
            var guardPath = board.FindPath(protector, protector.BattleCell, interception, 0, false);
            if (guardPath != null)
            {
                IEnumerator MoveProtector()
                {
                    var destinations = new List<Vector3>();
                    var cells = new List<int>();
                    foreach (int cell in guardPath)
                        if (board.TryCellPosition(cell, out var destination))
                        {
                            cells.Add(cell);
                            destinations.Add(destination);
                        }
                    yield return protectorPresentation.MoveAlongPath(destinations, onArrival: index =>
                    {
                        protector.battleCell = cells[index];
                        board.EnterTerrain(protector, cells[index]);
                        protectorPresentation.SetBattleHome(destinations[index]);
                        return protector.character.IsAlive;
                    });
                    if (protector.character.IsAlive)
                        yield return protectorPresentation.TurnToTarget(attacker.transform);
                }
                movingHandlers.Add(protectorPresentation);
                StartCoroutine(TrackMovement(protectorPresentation, MoveProtector()));
            }
        }

        int approachTravelled = 0;
        int approachMovement = Mathf.Max(1, attacker.character.FinalSpecialStats.Movement);
        if (!isRanged && board != null)
        {
            bool stopped = hasInterception || (attacker.combatHandler.LastProtectionSucceeded &&
                attacker.combatHandler.LastSkillWasCancelled && interception >= 0);
            while (true)
            {
                int destinationCell = stopped ? interception : originalTarget.BattleCell;
                int reach = stopped ? 1 : Mathf.Max(1, action.skill.meleeTileRange);
                var route = board.FindPath(attacker, attacker.BattleCell, destinationCell, reach, true);
                action.approachPath = route;
                if (route == null)
                {
                    yield return WaitForTrackedMovement();
                    if (stopped && protector?.character?.IsAlive != true)
                    {
                        stopped = false;
                        continue;
                    }
                    action.impactTargets.Clear();
                    if (multiplayer?.IsBattleReplica == true) yield return multiplayer.WaitForReplicaImpact();
                    IsImpactPending = false;
                    applyImpact?.Invoke();
                    multiplayer?.BroadcastSkillImpact(action);
                    PresentingAction = null;
                    yield break;
                }
                pathRunner = attackerPresentation;
                for (int i = 0; i < route.Count; i++)
                {
                    int cell = route[i];
                    if (!board.TryCellPosition(cell, out var destination)) continue;
                    approachHistory.Add(attacker.BattleCell);
                    yield return MoveThroughCell(attacker, cell, continueRun: i + 1 < route.Count,
                        concurrentMover: protectorPresentation);
                    attacker.battleCell = cell;
                    bool trapTriggered = board.EnterTerrain(attacker, cell);
                    approachTravelled++;
                    attackerPresentation.SetBattleHome(destination);
                    if (trapTriggered)
                    {
                        attackerPresentation.StopMovementAnimation();
                        pathRunner = null;
                        yield return WaitForTrackedMovement();
                        IsImpactPending = false;
                        if (multiplayer?.IsBattleReplica == true)
                        {
                            yield return multiplayer.WaitForReplicaImpact();
                            applyImpact?.Invoke();
                        }
                        else
                        {
                            attacker.combatHandler.InterruptApproach(action, approachTravelled, approachMovement);
                            multiplayer?.BroadcastSkillImpact(action);
                        }
                        PresentingAction = null;
                        yield break;
                    }
                    if (!attacker.character.IsAlive) break;
                }
                if (attackerPresentation.IsMoving) attackerPresentation.StopMovementAnimation();
                pathRunner = null;
                yield return WaitForTrackedMovement();
                if (stopped && protector?.character?.IsAlive != true && attacker.character.IsAlive)
                {
                    stopped = false;
                    continue;
                }
                break;
            }
        }
        else yield return WaitForTrackedMovement();

        if (protector != null && !protector.character.IsAlive)
        {
            hasInterception = false;
            protectionFailed = false;
            successfulCounters.RemoveAll(counter => counter.Key == protector);
            approachTarget = originalTarget;
            approachDistance = GetMeleeStopDistance(attacker, approachTarget, action.skill);
        }

        if (protectionFailed)
            protectorPresentation.FaceTarget(attacker.transform);

        if (hasInterception)
        {
            Vector3 protectedPosition = protector.transform.position;
            Vector3 attackDirection = GetFlatDirection(attacker.transform.position, protectedPosition);
            if (attacker.combatHandler.bodyguardInterception)
            {
                Vector3 wardHome = wardPresentation.HomePosition;
                attackDirection = GetFlatDirection(attacker.transform.position, wardHome);
                protectedPosition = wardHome - attackDirection * 0.45f;
                StartTrackedMove(protectorPresentation, protectedPosition);
                movingHandlers.Add(wardPresentation);
                StartCoroutine(TrackMovement(wardPresentation, wardPresentation.AdjustCombatDistance(
                    wardHome + attackDirection * Mathf.Min(0.4f, protectedTargetRetreatDistance),
                    0.18f / battleSpeedMultiplier, attacker.transform)));
                runBackHandlers.Add(wardPresentation);
            }
            if (!isRanged)
            {
                StartTrackedMove(attackerPresentation, protectedPosition - attackDirection * approachDistance, attackApproach: true);
                if (enableAttackCloseups)
                    yield return FollowTrackedMovement(attackerPresentation, attacker.transform);
            }
            yield return WaitForTrackedMovement();
            protectorPresentation.FaceTarget(attacker.transform);
            wardPresentation.FaceTarget(attacker.transform);
        }

        if (!isRanged && needsFraming)
        {
            if (enableAttackCloseups)
            {
                cameraZoomed = true;
                HideBattleHud();
            }
            Vector3 attackDirection = GetFlatDirection(attacker.transform.position, originalTarget.transform.position);

            if (!hasInterception)
            {
                Vector3 destination = approachTarget.transform.position - attackDirection * approachDistance;
                destination.y = attacker.transform.position.y;
                if (!startsSequence && !sequenceRanged &&
                    (destination - attacker.transform.position).sqrMagnitude <= 0.1225f)
                {
                    movingHandlers.Add(attackerPresentation);
                    yield return attackerPresentation.AdjustCombatDistance(destination,
                        comboDistanceAdjustmentDuration, approachTarget.transform);
                    movingHandlers.Remove(attackerPresentation);
                }
                else
                {
                    StartTrackedMove(attackerPresentation, destination, attackApproach: true);
                    if (enableAttackCloseups)
                        yield return FollowTrackedMovement(attackerPresentation, attacker.transform);
                    yield return WaitForTrackedMovement();
                }
            }

            attackerPresentation.FaceTarget(approachTarget.transform);
            approachTarget.battlePresentationHandler?.FaceTarget(attacker.transform);
            if (hasInterception)
                protectorPresentation.FaceTarget(attacker.transform);

            if (enableAttackCloseups)
                yield return MoveCameraToPair(
                    attacker.transform,
                    approachTarget.transform,
                    meleeFocusDistance,
                    meleeFocusFov);
        }
        else
        {
            if (!isRanged && !hasInterception)
            {
                Vector3 direction = GetFlatDirection(attacker.transform.position, approachTarget.transform.position);
                Vector3 destination = approachTarget.transform.position - direction * approachDistance;
                destination.y = attacker.transform.position.y;
                if ((destination - attacker.transform.position).sqrMagnitude > 0.0025f)
                {
                    movingHandlers.Add(attackerPresentation);
                    if ((destination - attacker.transform.position).sqrMagnitude <= 0.1225f)
                        yield return attackerPresentation.AdjustCombatDistance(destination,
                            comboDistanceAdjustmentDuration, approachTarget.transform);
                    else
                        yield return attackerPresentation.RunToAttack(destination);
                    movingHandlers.Remove(attackerPresentation);
                }
            }
            else if (isRanged && sequenceAttacker == attacker && !sequenceRanged &&
                     (attacker.transform.position - attackerPresentation.HomePosition).sqrMagnitude > 0.0025f)
            {
                movingHandlers.Add(attackerPresentation);
                yield return attackerPresentation.MoveBackToHome();
                movingHandlers.Remove(attackerPresentation);
            }
            attackerPresentation.FaceTarget(approachTarget.transform);
        }

        skillHandlers.Add(attackerPresentation);
        skillHandlers.Add(targetPresentation);
        if (protectorPresentation != null)
            skillHandlers.Add(protectorPresentation);

        CharacterManager effectTarget = attacker.combatHandler != null
            ? attacker.combatHandler.LastResolvedTarget
            : null;
        Transform skillFacing = (effectTarget != null ? effectTarget : approachTarget).transform;
        if (groundAim != null) Destroy(groundAim);
        groundAim = null;
        if (action.skill.aimType == SkillAimType.Tile && board != null && board.TryCellPosition(action.targetCell, out var aimPosition))
        {
            groundAim = new GameObject("Skill Ground Aim");
            groundAim.transform.SetParent(transform);
            groundAim.transform.position = aimPosition;
            skillFacing = groundAim.transform;
        }
        yield return attackerPresentation.TurnToTarget(skillFacing);
        attackerPresentation.PlaySkill(
            action.skill,
            skillFacing,
            isArea ? action : null);

        yield return attackerPresentation.WaitForSkillImpact();
        bool flyingSpell = attackerPresentation.HasFlyingSpell;

        float impactWait = 0f;

        if (impactDelay > 0f)
        {
            float impactDurationScale = Mathf.Clamp(
                2f - action.skill.activationSpeed,
                0.25f,
                2f);
            impactWait = impactDelay /
                         Mathf.Max(0.01f, attackerPresentation.SkillAnimationSpeed) *
                         impactDurationScale;
        }

        if (attackerPresentation.TryGetSkillVisualImpactLeadTime(action.skill, out float authoredImpactTime))
            impactWait = authoredImpactTime;

        foreach (KeyValuePair<CharacterManager, SkillDefinitionSO> counter in successfulCounters)
        {
            BattlePresentationHandler counterPresentation =
                counter.Key != null ? counter.Key.battlePresentationHandler : null;

            if (counterPresentation == null ||
                counter.Key.character == null ||
                !counter.Key.character.IsAlive)
            {
                continue;
            }

            impactWait = Mathf.Max(
                impactWait,
                counterPresentation.GetSkillContactLeadTime(counter.Value));
        }

        foreach (KeyValuePair<CharacterManager, SkillDefinitionSO> counter in successfulCounters)
        {
            BattlePresentationHandler counterPresentation =
                counter.Key != null ? counter.Key.battlePresentationHandler : null;

            if (counterPresentation == null ||
                counter.Key.character == null ||
                !counter.Key.character.IsAlive)
            {
                continue;
            }

            float contactLeadTime = counterPresentation.GetSkillContactLeadTime(counter.Value);
            StartCoroutine(PlayCounterForImpact(
                counter.Key,
                counter.Value,
                attacker.transform,
                Mathf.Max(0f, impactWait - contactLeadTime)));
        }

        if (impactWait > 0f)
            yield return new WaitForSeconds(impactWait);
        if (flyingSpell && attackerPresentation.HasFlyingSpell)
            yield return attackerPresentation.WaitForSpellArrival();

        if (multiplayer != null && multiplayer.IsBattleReplica)
        {
            yield return multiplayer.WaitForReplicaImpact();
            if (!multiplayer.IsBattleReplica)
            {
                PresentingAction = null;
                IsImpactPending = false;
                yield break;
            }
        }

        var beforeDisplacement = GameManager.Instance.GetAllCharacters()
            .Where(unit => unit != null).ToDictionary(unit => unit, unit => unit.transform.position);
        try
        {
            IsImpactPending = false;
            applyImpact?.Invoke();
            foreach (var unit in attacker.combatHandler.displacedTargets)
                if (unit != null && unit.battlePresentationHandler != null && board != null &&
                    board.TryCellPosition(unit.BattleCell, out var destination) && beforeDisplacement.TryGetValue(unit, out var start))
                {
                    unit.transform.position = start;
                    unit.battlePresentationHandler.SetBattleHome(destination);
                    StartCoroutine(TrackMovement(unit.battlePresentationHandler,
                        unit.battlePresentationHandler.AdjustCombatDistance(destination, .22f / battleSpeedMultiplier, attacker.transform)));
                }
            if (multiplayer?.IsBattleReplica != true && board != null)
                foreach (var unit in GameManager.Instance.GetAllCharacters())
                {
                    if (unit == null || unit.pendingEvadeCell < 0) continue;
                    int cell = unit.pendingEvadeCell;
                    unit.pendingEvadeCell = -1;
                    if (unit.character?.IsAlive != true || FormationUtility.Distance(unit.BattleCell, cell) != 1 ||
                        !board.IsOpenCell(cell) || board.IsOccupied(cell, unit) || !board.TryCellPosition(cell, out var at)) continue;
                    unit.lastEvadedFrom = unit.BattleCell;
                    unit.battleCell = cell;
                    board.EnterTerrain(unit, cell);
                    unit.battlePresentationHandler?.SetBattleHome(at);
                }
            multiplayer?.BroadcastSkillImpact(action);
            if ((isArea || flyingSpell) && attacker.combatHandler != null && !attacker.combatHandler.LastSkillWasCancelled)
                attackerPresentation.PlayResolvedImpactEffects(action.skill,
                    attacker.combatHandler.LastResolvedTargets.Where(t => t != null &&
                        (!attacker.combatHandler.LastSuccessfulCounters.TryGetValue(t, out var counter) ||
                         counter == null || counter.counterActionType != CounterActionType.Evade)).ToList());
            if (attacker.combatHandler != null && !attacker.combatHandler.LastSkillWasCancelled)
                foreach (var victim in attacker.combatHandler.LastResolvedTargets.Where(t => t != null).Distinct())
                {
                    attacker.combatHandler.LastSuccessfulCounters.TryGetValue(victim, out var counter);
                    if (counter != null && counter.counterActionType == CounterActionType.Evade) continue;
                    StartCoroutine(PlayPhysicalImpactEffects(action.skill, attacker.transform.position, victim, counter != null));
                }
        }
        catch
        {
            pendingDamagePopups.Clear();
            foreach (BattlePresentationHandler handler in skillHandlers)
                handler?.StopSkill();
            skillHandlers.Clear();
            RestoreBattleHud();
            IsPresenting = false;
            PresentingAction = null;
            IsImpactPending = false;
            throw;
        }

        if (attacker.combatHandler != null && attacker.combatHandler.LastSkillWasCancelled)
            attackerPresentation.StopSkill();

        if (attacker.character != null && !attacker.character.IsAlive)
            attackerPresentation.PlayDeath();

        if (isArea && attacker.combatHandler != null)
        {
            var animatedCounters = successfulCounters.Select(counter => counter.Key).ToList();
            successfulCounters.Clear();
            foreach (var counter in attacker.combatHandler.LastSuccessfulCounters)
            {
                if (counter.Key?.character?.IsAlive != true || counter.Value == null) continue;
                successfulCounters.Add(counter);
                var handler = counter.Key.battlePresentationHandler;
                if (handler == null || animatedCounters.Contains(counter.Key)) continue;
                skillHandlers.Add(handler);
                handler.FaceTarget(attacker.transform);
                handler.PlaySkill(counter.Value, attacker.transform);
            }
        }

        CharacterManager resolvedTarget = attacker.combatHandler != null
            ? attacker.combatHandler.LastResolvedTarget
            : originalTarget;
        if (attacker.combatHandler?.LastSkillWasCancelled != true)
        {
            if (resolvedTarget != null)
            {
                lastAttackTargets[attacker] = isArea && attacker.combatHandler != null &&
                    attacker.combatHandler.LastResolvedTargets.Contains(originalTarget) ? originalTarget : resolvedTarget;
                lastAttackers[resolvedTarget] = attacker;
            }
            if (attacker.combatHandler != null)
                foreach (var victim in attacker.combatHandler.LastResolvedTargets)
                    if (victim != null) lastAttackers[victim] = attacker;
        }

        var contactedTargets = attacker.combatHandler != null
            ? attacker.combatHandler.LastResolvedTargets.Where(t => t != null &&
                (!attacker.combatHandler.LastSuccessfulCounters.TryGetValue(t, out var counter) ||
                 counter == null || counter.counterActionType != CounterActionType.Evade)).ToList()
            : new List<CharacterManager>();

        if (contactedTargets.Count > 0 &&
            (attacker.combatHandler == null || !attacker.combatHandler.LastSkillWasCancelled) &&
            action.skill.GetTotalDamageMultiplier() > 0f)
        {
            float strengthMultiplier = Mathf.Clamp(
                action.skill.GetTotalDamageMultiplier(),
                0.75f,
                1.35f);
            if (contactedTargets.All(t => attacker.combatHandler.LastSuccessfulCounters.ContainsKey(t)))
                strengthMultiplier *= 0.45f;
            StartImpactShake(strengthMultiplier);
        }

        bool counterSucceeded = resolvedTarget != null && attacker.combatHandler != null &&
            attacker.combatHandler.LastSuccessfulCounters.ContainsKey(resolvedTarget);

        if (successfulCounters.Count > 0)
        {
            foreach (KeyValuePair<CharacterManager, SkillDefinitionSO> counter in successfulCounters)
            {
                if (counter.Key == null || counter.Value == null ||
                    counter.Value.counterActionType == CounterActionType.Evade)
                {
                    continue;
                }

                PlayImpactSound(action.skill, true, counter.Key.transform.position,
                    counter.Value.counterActionType == CounterActionType.Parry);
                if (counter.Key.character?.IsAlive == true && !counter.Value.isRangedSkill &&
                    (counter.Value.counterActionType == CounterActionType.Guard ||
                     counter.Value.counterActionType == CounterActionType.Parry))
                    counter.Key.battlePresentationHandler?.PlayCounterImpact(attacker.transform.position,
                        counter.Value.counterActionType == CounterActionType.Parry);
            }
        }

        if (resolvedTarget != null)
        {
            if (resolvedTarget.character != null && resolvedTarget.character.IsAlive)
            {
                if (!counterSucceeded)
                {
                    PlayImpactSound(action.skill, false, resolvedTarget.transform.position);
                    resolvedTarget.battlePresentationHandler?.PlayHit();
                }
            }
            else
            {
                if (!counterSucceeded)
                    PlayImpactSound(action.skill, false, resolvedTarget.transform.position);

                resolvedTarget.battlePresentationHandler?.PlayDeath();
            }
        }

        if (isArea && attacker.combatHandler != null)
            foreach (var target in attacker.combatHandler.LastResolvedTargets)
            {
                if (target == null || target == resolvedTarget) continue;
                bool countered = attacker.combatHandler.LastSuccessfulCounters.ContainsKey(target);
                if (!countered) PlayImpactSound(action.skill, false, target.transform.position);
                if (target.character.IsAlive)
                {
                    if (!countered) target.battlePresentationHandler?.PlayHit();
                }
                else target.battlePresentationHandler?.PlayDeath();
            }

        bool pauseForImpact = false;
        if (heavyHitPauseDuration > 0f && !isRanged && attacker.combatHandler != null &&
            !attacker.combatHandler.LastSkillWasCancelled && action.skill.damageComponents != null &&
            action.skill.damageComponents.Where(c => c != null).Sum(c => Mathf.Max(1, c.hitCount)) == 1 &&
            action.skill.damageComponents.Any(c => c != null &&
                (c.damageType == SkillType.Physical || c.damageType == SkillType.Mixed) &&
                c.damageMultiplier >= heavyHitDamageMultiplier))
        {
            foreach (var victim in attacker.combatHandler.LastResolvedTargets)
            {
                if (victim == null || victim.battlePresentationHandler == null ||
                    attacker.combatHandler.LastSuccessfulCounters.ContainsKey(victim))
                    continue;

                skillHandlers.Add(victim.battlePresentationHandler);
                victim.battlePresentationHandler.PauseForImpact(heavyHitPauseDuration);
                pauseForImpact = true;
            }
            if (pauseForImpact)
                attackerPresentation.PauseForImpact(heavyHitPauseDuration);
        }

        FlushDamagePopups();
        if (pauseForImpact)
            yield return new WaitForSecondsRealtime(heavyHitPauseDuration);

        bool blendIntoRepeatedSkill =
            repeatsSameSkill &&
            !hasInterception &&
            successfulCounters.Count == 0 &&
            attacker.character != null && attacker.character.IsAlive &&
            !attacker.combatHandler.LastSkillWasCancelled &&
            resolvedTarget != null &&
            resolvedTarget.character != null &&
            resolvedTarget.character.IsAlive;

        float endSkipRatio = blendIntoRepeatedSkill ? repeatedSkillEndSkipRatio : 0f;
        if (action.skill.GetHighestSingleHitMultiplier() >= heavyHitDamageMultiplier)
            endSkipRatio = Mathf.Min(endSkipRatio, 0.08f);
        yield return attackerPresentation.WaitForSkill(endSkipRatio);
        if (!blendIntoRepeatedSkill)
            yield return targetPresentation.WaitForSkill();
        if (protectorPresentation != null)
            yield return protectorPresentation.WaitForSkill();
        if (isArea)
            foreach (var counter in successfulCounters)
                if (counter.Key?.battlePresentationHandler != null)
                    yield return counter.Key.battlePresentationHandler.WaitForSkill();
        skillHandlers.Clear();
        PresentingAction = null;
        IsImpactPending = false;

        yield return WaitForTrackedMovement();
        foreach (var unit in attacker.combatHandler.LastSuccessfulCounters.Keys)
            if (unit?.lastEvadedFrom >= 0 && unit.character.IsAlive && unit.battlePresentationHandler != null)
                yield return unit.battlePresentationHandler.MoveBackToHome();
        previousWasMelee = !isRanged;
        if (!isRanged && attacker.combatHandler?.LastSkillWasCancelled != true)
            lastMeleeAnchor = action.interceptedTarget != null ? action.interceptedTarget : action.target;
        sequenceAttacker = attacker;
        if (groundAim != null) Destroy(groundAim);
        groundAim = null;
        sequenceTarget = resolvedTarget != null ? resolvedTarget : originalTarget;
        sequenceRanged = isRanged;
    }

    public bool TryQueueDamagePopup(int damage, Vector3 position, bool isCritical = false, bool counterSucceeded = false)
    {
        if (!IsPresenting)
            return false;

        MultiplayerSession.Instance?.CaptureBattlePopup(damage, null, position, isCritical, counterSucceeded);

        pendingDamagePopups.Add(new PendingDamagePopup
        {
            damage = damage,
            position = position,
            isCritical = isCritical,
            counterSucceeded = counterSucceeded
        });
        return true;
    }

    internal GameObject GetPhysicalImpactPrefab(SkillAttribute attribute)
    {
        if (attribute == SkillAttribute.Slash)
            return slashImpactVfx != null ? slashImpactVfx : slashImpactVfx = Resources.Load<GameObject>("CombatPresentation/VFX_Physical_Slash");
        if (attribute == SkillAttribute.Pierce)
            return pierceImpactVfx != null ? pierceImpactVfx : pierceImpactVfx = Resources.Load<GameObject>("CombatPresentation/VFX_Physical_Pierce");
        return bluntImpactVfx != null ? bluntImpactVfx : bluntImpactVfx = Resources.Load<GameObject>("CombatPresentation/VFX_Physical_Blunt");
    }

    private IEnumerator PlayPhysicalImpactEffects(SkillDefinitionSO skill, Vector3 origin, CharacterManager victim, bool guarded)
    {
        if (skill?.damageComponents == null) yield break;
        foreach (var component in skill.damageComponents)
        {
            if (component == null || component.damageType != SkillType.Physical || component.damageMultiplier <= 0f) continue;
            var prefab = GetPhysicalImpactPrefab(component.attribute);
            if (guarded)
                prefab = guardImpactVfx != null ? guardImpactVfx : guardImpactVfx = Resources.Load<GameObject>("CombatPresentation/VFX_Physical_Guard");
            if (prefab == null) continue;
            for (int hit = 0; hit < component.hitCount; hit++)
            {
                if (victim == null) yield break;
                Vector3 position = ActionBlock_BattleProjectileVfx.ResolveTargetPosition(victim.transform);
                Vector3 direction = position - origin;
                var effect = Instantiate(prefab, position, direction.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(direction.normalized) : Quaternion.identity);
                foreach (var audio in effect.GetComponentsInChildren<AudioSource>(true)) audio.mute = true;
                float effectStartTime = !guarded && component.attribute == SkillAttribute.Slash ? 0.1f : 0.033f;
                var particles = effect.GetComponentsInChildren<ParticleSystem>(true);
                foreach (var particle in particles)
                    particle.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                foreach (var particle in particles)
                {
                    if (!particle.gameObject.activeInHierarchy) continue;
                    particle.Simulate(effectStartTime, false, true, true);
                    particle.Play(false);
                }
                Destroy(effect, 2f);
                if (hit + 1 < component.hitCount) yield return new WaitForSeconds(0.07f / Mathf.Max(0.01f, battleSpeedMultiplier));
            }
        }
    }

    private void FlushDamagePopups()
    {
        if (UIManager.Instance != null)
        {
            foreach (PendingDamagePopup popup in pendingDamagePopups)
                UIManager.Instance.ShowDamage(popup.damage, popup.position, popup.isCritical, popup.counterSucceeded);
        }

        pendingDamagePopups.Clear();
    }

    internal float GetMeleeStopDistance(CharacterManager attacker, CharacterManager target, SkillDefinitionSO skill)
    {
        WeaponDefinitionSO weapon = skill.discipline == SkillDiscipline.MartialArt ? null :
            skill.ShouldUseOffHand(attacker.character) ? attacker.character.GetSubWeapon() : attacker.character.GetMainWeapon();
        float distance = weapon != null ? meleeStopDistance : unarmedStopDistance;
        if (weapon != null && weaponDistances != null)
            foreach (var entry in weaponDistances)
                if (entry.weaponType == weapon.weaponType) { distance = entry.distance; break; }
        if (skill.overrideMeleeDistance) distance = skill.meleeDistance;
        else if (weapon != null) distance += weapon.meleeDistanceOffset;
        float attackerRadius = attacker.battlePresentationHandler != null ? attacker.battlePresentationHandler.PresentationBodyRadius : 0.35f;
        float targetRadius = target.battlePresentationHandler != null ? target.battlePresentationHandler.PresentationBodyRadius : 0.35f;
        float bodyDistance = attackerRadius + targetRadius;
        return Mathf.Max(bodyDistance + 0.05f, distance + skill.meleeDistanceOffset + bodyDistance - 0.7f);
    }

    private IEnumerator MoveThroughCell(CharacterManager actor, int cell, bool walking = false, Transform facing = null,
        bool continueRun = false, BattlePresentationHandler concurrentMover = null)
    {
        var board = SpawnPointManager.Instance;
        if (board == null || !board.TryCellPosition(cell, out var destination)) yield break;
        Vector3 direction = GetFlatDirection(actor.transform.position, destination);
        Vector3 side = Vector3.Cross(Vector3.up, direction).normalized;
        var occupants = GameManager.Instance.GetAllCharacters().Where(c => c != null && c != actor &&
            c.character?.IsAlive == true && c.BattleCell == cell && c.battlePresentationHandler != null &&
            (c.battlePresentationHandler != concurrentMover || !movingHandlers.Contains(concurrentMover))).ToList();
        foreach (var occupant in occupants)
        {
            var handler = occupant.battlePresentationHandler;
            if (!passageOffsets.ContainsKey(handler)) passageOffsets[handler] = handler.transform.position;
            movingHandlers.Add(handler);
            StartCoroutine(TrackMovement(handler, handler.AdjustCombatDistance(passageOffsets[handler] + side * 0.38f,
                0.18f / battleSpeedMultiplier, actor.transform)));
        }
        destination -= occupants.Count > 0 ? side * 0.25f : Vector3.zero;
        yield return walking ? actor.battlePresentationHandler.MoveTo(destination, true, facing)
            : actor.battlePresentationHandler.RunToAttack(destination, continueRun);
        while (movingHandlers.Any(handler => handler != concurrentMover)) yield return null;
        foreach (var handler in passageOffsets.Keys.ToList())
        {
            if (handler == null) { passageOffsets.Remove(handler); continue; }
            if (occupants.Exists(unit => unit.battlePresentationHandler == handler)) continue;
            if (handler.GetComponent<CharacterManager>()?.character?.IsAlive == true)
            {
                movingHandlers.Add(handler);
                StartCoroutine(TrackMovement(handler, handler.AdjustCombatDistance(passageOffsets[handler], 0.18f / battleSpeedMultiplier), true));
            }
            else passageOffsets.Remove(handler);
        }
    }

    public IEnumerator ReturnCharactersHome(IList<CharacterManager> characters)
    {
        yield return WaitForTrackedMovement();
        IsPresenting = true;
        PresentingAction = null;
        IsImpactPending = false;

        var board = SpawnPointManager.Instance;
        if (sequenceAttacker != null && sequenceAttacker.character?.IsAlive == true && board != null &&
            board.IsOccupied(sequenceAttacker.BattleCell, sequenceAttacker))
        {
            var recipient = sequenceAttacker.combatHandler?.lastMeleeRecipient ?? lastMeleeAnchor ?? sequenceTarget;
            var retreat = board.SettlementPath(sequenceAttacker, sequenceAttacker.BattleCell,
                recipient != null ? recipient.BattleCell : sequenceAttacker.BattleCell, lastMeleeAnchor?.BattleCell ?? -1, approachHistory);
            if (retreat != null)
            {
                foreach (int cell in retreat)
                {
                    if (!board.TryCellPosition(cell, out var p)) continue;
                    yield return MoveThroughCell(sequenceAttacker, cell, true, recipient != null ? recipient.transform : null);
                    sequenceAttacker.battleCell = cell;
                    board.EnterTerrain(sequenceAttacker, cell);
                    sequenceAttacker.battlePresentationHandler.SetBattleHome(p);
                    if (!sequenceAttacker.character.IsAlive) break;
                }
            }
        }
        foreach (var passage in passageOffsets)
            if (passage.Key != null && passage.Key.GetComponent<CharacterManager>()?.character?.IsAlive == true)
                yield return passage.Key.AdjustCombatDistance(passage.Value, 0.15f / battleSpeedMultiplier);
        passageOffsets.Clear();
        approachHistory.Clear();
        RefreshIdleFacing(characters);
        foreach (CharacterManager character in characters)
        {
            if (character == null || character.character == null || !character.character.IsAlive)
                continue;

            BattlePresentationHandler handler = character.battlePresentationHandler;
            if (handler != null && handler.HasHomeOffset)
                StartTrackedReturn(handler);
        }

        if (cameraZoomed)
        {
            if (movingHandlers.Count > 0 && returnCameraDelay > 0f)
                yield return new WaitForSeconds(returnCameraDelay);

            yield return RestoreCameraHome();
        }

        yield return WaitForTrackedMovement();
        sequenceAttacker = null;
        sequenceTarget = null;
        cameraZoomed = false;
        runBackHandlers.Clear();
        RestoreBattleHud();
        IsPresenting = false;
    }

    public void CancelAndRestore()
    {
        lastAttackTargets.Clear();
        lastAttackers.Clear();
        var units = GameManager.Instance?.GetAllCharacters();
        if (units != null)
            foreach (var unit in units)
                if (unit != null && unit.battlePresentationHandler != null)
                    unit.battlePresentationHandler.IdleFacingTarget = null;
        foreach (var passage in passageOffsets)
            if (passage.Key != null) passage.Key.transform.position = passage.Value;
        passageOffsets.Clear();
        PresentingAction = null;
        IsImpactPending = false;
        ResetCameraShake();
        StopAllCoroutines();
        StopTrackedMovement();
        RestoreBattleHud();
        IsPresenting = false;
        sequenceAttacker = null;
        sequenceTarget = null;
        cameraZoomed = false;
        runBackHandlers.Clear();

        if (battleCamera != null && hasCameraHome)
        {
            battleCamera.transform.SetPositionAndRotation(
                cameraHomePosition,
                cameraHomeRotation);
            battleCamera.fieldOfView = cameraHomeFov;
        }
    }

    private CharacterManager GetProtector(CharacterManager originalTarget)
    {
        if (originalTarget == null ||
            originalTarget.combatHandler == null ||
            !originalTarget.combatHandler.isDefenseTarget ||
            TurnManager.Instance == null)
        {
            return null;
        }

        return TurnManager.Instance.defenseCharacter;
    }

    private IEnumerator PlayCounterForImpact(
        CharacterManager counterUser,
        SkillDefinitionSO counterSkill,
        Transform attacker,
        float delay)
    {
        if (delay > 0f)
            yield return new WaitForSeconds(delay);

        if (counterUser == null || counterUser.character == null ||
            !counterUser.character.IsAlive || counterSkill == null)
        {
            yield break;
        }

        counterUser.battlePresentationHandler?.FaceTarget(attacker);
        counterUser.battlePresentationHandler?.PlaySkill(counterSkill, attacker);
    }

    private void PlayImpactSound(
        SkillDefinitionSO attackSkill,
        bool wasBlocked,
        Vector3 position,
        bool parried = false)
    {
        AudioClip[] sounds = parried && bladeBlockSounds != null && bladeBlockSounds.Length > 0
            ? bladeBlockSounds : GetImpactSounds(attackSkill, wasBlocked);

        if (sounds == null || sounds.Length == 0)
            return;

        AudioClip clip = sounds[UnityEngine.Random.Range(0, sounds.Length)];

        if (clip == null)
            return;

        GameObject soundObject = new GameObject("OneShot: " + clip.name);
        soundObject.transform.position = position;

        AudioSource source = soundObject.AddComponent<AudioSource>();
        source.clip = clip;
        source.volume = impactSoundVolume;
        source.pitch = (parried ? 1.12f : 1f) + UnityEngine.Random.Range(
            -impactSoundPitchVariation,
            impactSoundPitchVariation);
        source.spatialBlend = impactSoundSpatialBlend;
        source.dopplerLevel = 0f;
        source.playOnAwake = false;
        source.Play();

        Destroy(
            soundObject,
            clip.length / Mathf.Max(0.01f, Mathf.Abs(source.pitch)) + 0.1f);
    }

    private AudioClip[] GetImpactSounds(SkillDefinitionSO attackSkill, bool wasBlocked)
    {
        switch (GetImpactSoundCategory(attackSkill))
        {
            case SkillImpactSoundCategory.Unarmed:
                return unarmedImpactSounds;
            case SkillImpactSoundCategory.Blade:
                return wasBlocked ? bladeBlockSounds : bladeHitSounds;
            case SkillImpactSoundCategory.Blunt:
                return wasBlocked ? bluntBlockSounds : bluntHitSounds;
            case SkillImpactSoundCategory.Arrow:
                return wasBlocked ? arrowBlockSounds : arrowHitSounds;
            case SkillImpactSoundCategory.Magic:
                return wasBlocked ? magicBlockSounds : magicHitSounds;
            default:
                return bluntHitSounds;
        }
    }

    private static SkillImpactSoundCategory GetImpactSoundCategory(
        SkillDefinitionSO attackSkill)
    {
        if (attackSkill == null)
            return SkillImpactSoundCategory.Blunt;

        if (attackSkill.impactSoundCategory != SkillImpactSoundCategory.Auto)
            return attackSkill.impactSoundCategory;

        switch (attackSkill.discipline)
        {
            case SkillDiscipline.MartialArt:
                return SkillImpactSoundCategory.Unarmed;
            case SkillDiscipline.Swordsmanship:
            case SkillDiscipline.DaggerArt:
                return SkillImpactSoundCategory.Blade;
            case SkillDiscipline.ShieldArt:
                return SkillImpactSoundCategory.Blunt;
            case SkillDiscipline.Archery:
                return SkillImpactSoundCategory.Arrow;
            case SkillDiscipline.Magic:
                return SkillImpactSoundCategory.Magic;
        }

        if (attackSkill.type == SkillType.Magical)
            return SkillImpactSoundCategory.Magic;

        if (attackSkill.damageComponents != null)
        {
            foreach (SkillDamageComponentData component in attackSkill.damageComponents)
            {
                if (component == null)
                    continue;

                switch (component.attribute)
                {
                    case SkillAttribute.Fire:
                    case SkillAttribute.Ice:
                    case SkillAttribute.Lightning:
                    case SkillAttribute.Magic:
                        return SkillImpactSoundCategory.Magic;
                    case SkillAttribute.Pierce:
                    case SkillAttribute.Slash:
                        return SkillImpactSoundCategory.Blade;
                    case SkillAttribute.Smash:
                        return SkillImpactSoundCategory.Blunt;
                }
            }
        }

        return SkillImpactSoundCategory.Blunt;
    }

    private void ResolveBattleCamera()
    {
        Camera childCamera = GetComponentInChildren<Camera>(true);

        if (childCamera != null)
        {
            battleCamera = childCamera;
            return;
        }

        if (SpawnPointManager.Instance != null)
            battleCamera = SpawnPointManager.Instance.GetComponentInChildren<Camera>(true);

        if (battleCamera == null)
            battleCamera = Camera.main;
    }

    private void CaptureCameraHome()
    {
        if (battleCamera == null)
            return;

        cameraHomePosition = battleCamera.transform.position;
        cameraHomeRotation = battleCamera.transform.rotation;
        cameraHomeFov = battleCamera.fieldOfView;
        hasCameraHome = true;
    }

    private void StartImpactShake(float strengthMultiplier)
    {
        if (battleCamera == null || !battleCamera.isActiveAndEnabled ||
            impactShakeDuration <= 0f || impactShakeStrength <= 0f)
        {
            return;
        }

        ResetCameraShake();
        cameraShakeBaseLocalPosition = battleCamera.transform.localPosition;
        cameraShakeRoutine = StartCoroutine(ShakeCamera(
            impactShakeDuration,
            impactShakeStrength * Mathf.Max(0f, strengthMultiplier)));
    }

    private IEnumerator ShakeCamera(float duration, float strength)
    {
        for (float elapsed = 0f; elapsed < duration; elapsed += Time.deltaTime)
        {
            float remaining = 1f - elapsed / duration;
            Vector2 offset = UnityEngine.Random.insideUnitCircle * strength * remaining;
            battleCamera.transform.localPosition = cameraShakeBaseLocalPosition +
                                                   battleCamera.transform.localRotation * new Vector3(offset.x, offset.y, 0f);
            yield return null;
        }

        if (battleCamera != null)
            battleCamera.transform.localPosition = cameraShakeBaseLocalPosition;

        cameraShakeRoutine = null;
    }

    private void ResetCameraShake()
    {
        if (cameraShakeRoutine == null)
            return;

        StopCoroutine(cameraShakeRoutine);

        if (battleCamera != null)
            battleCamera.transform.localPosition = cameraShakeBaseLocalPosition;

        cameraShakeRoutine = null;
    }

    private IEnumerator MoveCameraToPair(
        Transform first,
        Transform second,
        float minimumDistance,
        float fov)
    {
        if (first == null || second == null)
            yield break;

        Vector3 center = (GetFocusPoint(first) + GetFocusPoint(second)) * 0.5f;
        float separation = Vector3.Distance(first.position, second.position);
        float distance = Mathf.Max(minimumDistance, minimumDistance + separation * 0.35f);

        yield return MoveCameraToFocus(center, distance, fov);
    }

    private IEnumerator MoveCameraToFocus(Vector3 focus, float distance, float fov)
    {
        if (battleCamera == null || !battleCamera.isActiveAndEnabled)
            yield break;

        if (!hasCameraHome)
            CaptureCameraHome();

        Vector3 forward = cameraHomeRotation * Vector3.forward;
        Vector3 targetPosition = focus - forward * distance;
        Quaternion targetRotation = Quaternion.LookRotation(focus - targetPosition, Vector3.up);

        yield return MoveCamera(targetPosition, targetRotation, fov);
    }

    private IEnumerator RestoreCameraHome()
    {
        if (battleCamera == null || !hasCameraHome || !battleCamera.isActiveAndEnabled)
            yield break;

        yield return MoveCamera(cameraHomePosition, cameraHomeRotation, cameraHomeFov);
    }

    private IEnumerator MoveCamera(Vector3 position, Quaternion rotation, float fov)
    {
        if (battleCamera == null)
            yield break;

        ResetCameraShake();
        Vector3 startPosition = battleCamera.transform.position;
        Quaternion startRotation = battleCamera.transform.rotation;
        float startFov = battleCamera.fieldOfView;
        float duration = Mathf.Max(0.01f, cameraMoveTime / battleSpeedMultiplier);

        for (float elapsed = 0f; elapsed < duration; elapsed += Time.deltaTime)
        {
            float t = Mathf.SmoothStep(0f, 1f, elapsed / duration);
            battleCamera.transform.position = Vector3.Lerp(startPosition, position, t);
            battleCamera.transform.rotation = Quaternion.Slerp(startRotation, rotation, t);
            battleCamera.fieldOfView = Mathf.Lerp(startFov, fov, t);
            yield return null;
        }

        battleCamera.transform.SetPositionAndRotation(position, rotation);
        battleCamera.fieldOfView = fov;
    }

    private void StartTrackedMove(BattlePresentationHandler handler, Vector3 destination, bool attackApproach = false)
    {
        if (handler == null)
            return;

        movingHandlers.Add(handler);
        StartCoroutine(TrackMovement(handler, attackApproach ? handler.RunToAttack(destination) : handler.MoveTo(destination)));
    }

    private void StartTrackedReturn(BattlePresentationHandler handler)
    {
        if (handler == null)
            return;

        movingHandlers.Add(handler);
        IEnumerator movement = runBackHandlers.Contains(handler) || returnJumpHeight <= 0f ||
            (handler.transform.position - handler.HomePosition).sqrMagnitude <= 0.36f
            ? handler.MoveBackToHome()
            : handler.JumpBackToHome(
                returnJumpDuration / battleSpeedMultiplier,
                returnJumpHeight);
        StartCoroutine(TrackMovement(handler, movement));
    }

    private IEnumerator FollowTrackedMovement(
        BattlePresentationHandler movingHandler,
        Transform movingCharacter)
    {
        if (battleCamera == null || movingHandler == null || movingCharacter == null)
            yield break;

        ResetCameraShake();
        Queue<Vector3> delayedFocusPoints = new();
        int frameDelay = Mathf.Max(0, cameraFollowFrameDelay);
        Vector3 delayedFocus = GetFocusPoint(movingCharacter);

        while (movingHandlers.Contains(movingHandler))
        {
            delayedFocusPoints.Enqueue(GetFocusPoint(movingCharacter));

            if (delayedFocusPoints.Count > frameDelay)
                delayedFocus = delayedFocusPoints.Dequeue();

            Vector3 forward = cameraHomeRotation * Vector3.forward;
            Vector3 targetPosition = delayedFocus - forward * attackerFocusDistance;
            Quaternion targetRotation = Quaternion.LookRotation(
                delayedFocus - targetPosition,
                Vector3.up);
            float followT = 1f - Mathf.Exp(-cameraFollowSharpness * Time.deltaTime);

            battleCamera.transform.position = Vector3.Lerp(
                battleCamera.transform.position,
                targetPosition,
                followT);
            battleCamera.transform.rotation = Quaternion.Slerp(
                battleCamera.transform.rotation,
                targetRotation,
                followT);
            battleCamera.fieldOfView = Mathf.Lerp(
                battleCamera.fieldOfView,
                attackerFocusFov,
                followT);

            yield return null;
        }
    }

    private IEnumerator TrackMovement(BattlePresentationHandler handler, IEnumerator movement, bool restorePassage = false)
    {
        yield return movement;
        movingHandlers.Remove(handler);
        if (restorePassage) passageOffsets.Remove(handler);
    }

    private IEnumerator WaitForTrackedMovement()
    {
        while (movingHandlers.Count > 0)
            yield return null;
    }

    private void StopTrackedMovement()
    {
        if (groundAim != null) Destroy(groundAim);
        groundAim = null;
        if (pathRunner != null) pathRunner.StopMovementAnimation();
        pathRunner = null;
        foreach (BattlePresentationHandler handler in skillHandlers)
            handler?.StopSkill();

        skillHandlers.Clear();

        foreach (BattlePresentationHandler handler in movingHandlers)
            handler?.StopMovementAnimation();

        movingHandlers.Clear();
    }

    private void HideBattleHud()
    {
        RestoreBattleHud();

        GameObject battleUiRoot = UIManager.Instance != null
            ? UIManager.Instance.battleUiRoot
            : null;

        HideHudObject(battleUiRoot);

        if (GameManager.Instance == null)
            return;

        List<CharacterManager> characters = GameManager.Instance.GetAllCharacters();

        if (characters == null)
            return;

        foreach (CharacterManager character in characters)
        {
            if (character != null && character.characterUIHandler != null)
                HideHudObject(character.characterUIHandler.StatusCanvas);
        }
    }

    private void HideHudObject(GameObject hudObject)
    {
        if (hudObject == null || !hudObject.activeSelf)
            return;

        hiddenHudObjects.Add(hudObject);
        hudObject.SetActive(false);
    }

    private void RestoreBattleHud()
    {
        foreach (GameObject hudObject in hiddenHudObjects)
        {
            if (hudObject != null)
                hudObject.SetActive(true);
        }

        hiddenHudObjects.Clear();
    }

    private static Vector3 GetFocusPoint(Transform target)
    {
        return target.position + Vector3.up * 1.2f;
    }

    private static Vector3 GetFlatDirection(Vector3 from, Vector3 to)
    {
        Vector3 direction = to - from;
        direction.y = 0f;

        if (direction.sqrMagnitude < 0.0001f)
            return Vector3.forward;

        return direction.normalized;
    }
}
