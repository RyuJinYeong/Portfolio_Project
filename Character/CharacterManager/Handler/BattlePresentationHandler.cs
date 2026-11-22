using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Jorjouto.AnimComposerSystem;
using UnityEngine;
using UnityEngine.Playables;

public class BattlePresentationHandler : MonoBehaviour
{
    [SerializeField] private Animator animator;
    [SerializeField] private float moveSpeed = 12f;
    [SerializeField, Min(0.1f)] private float formationWalkSpeed = 2.5f;
    [SerializeField] private float rotationSpeed = 1440f;
    [SerializeField] private float battleAnimationSpeed = 1.5f;
    [SerializeField] private float hitReactionAnimationSpeed = 1f;
    [SerializeField] private float standardSingleHitClipDuration = 2.6333334f;
    [SerializeField, Min(0.01f), Tooltip("전투 연출용 몸체 반경. 기본 0.35m. 무기와 VFX 크기는 포함하지 않습니다.")]
    private float presentationBodyRadius = 0.35f;

    private const float MovementAnimationSpeed = 2f;
    private const float MinimumSkillPlaybackTimeout = 2f;
    private const float SkillPlaybackTimeoutPadding = 1f;
    private const string MaleHitComposerPath = "CombatPresentation/AC_HitReaction_Male";
    private const string FemaleHitComposerPath = "CombatPresentation/AC_HitReaction_Female";

    private static ScriptableObject_AnimComposer maleHitComposer;
    private static ScriptableObject_AnimComposer femaleHitComposer;

    private readonly HashSet<int> animatorParameters = new();
    private AnimCoordinatorComponent animCoordinator;
    private int twoHandedMovementLayer = -1;
    private RuntimeAnimComposer activeSkillComposer;
    private Coroutine skillSequenceCoroutine;
    private bool isPlayingSkillSequence;
    private bool isSkillImpactReady;
    private bool isFinalSkillComposer = true;
    private bool canBlendIntoNextSkill;
    private float skillPlaybackDeadline;
    private Vector3 homePosition;
    private Quaternion homeRotation;
    private bool turningToIdle;
    private Transform facingTarget;
    internal Transform IdleFacingTarget { private get; set; }
    internal Vector3 TravelDirection { get; private set; }
    private bool continuingRun;
    private bool hasHomePose;
    private Coroutine deathPoseCoroutine;
    private Transform bowString;
    private Transform bowStringHandTarget;
    private Vector3 bowStringRestLocalPosition;
    private float bowStringPullWeight;
    private bool isAnimatingBowString;
    private float impactPauseUntil;
    private Animator impactPausedAnimator;
    private float impactPausedAnimatorSpeed;
    private AnimCoordinatorComponent impactPausedCoordinator;
    private Transform reactionSpine;
    private Transform evadeHips;
    private Quaternion spinePoseBeforeReaction;
    private Vector3 hipsPoseBeforeCorrection;
    private Vector3 evadeStartHipsPosition;
    private bool spinePoseAdjusted;
    private bool hipsPoseAdjusted;
    private float counterImpactStart = -1f;
    private Vector3 counterImpactAxis;
    private float counterImpactAngle;
    private Coroutine reactionPoseRestore;
    private static readonly WaitForEndOfFrame reactionFrameEnd = new();

    private static readonly int LocomotionHash = Animator.StringToHash("Locomotion");
    private static readonly int LocomotionStateHash = Animator.StringToHash("Base Layer.Blend Tree");
    private static readonly int GotHitHash = Animator.StringToHash("GotHit");
    private static readonly int DeathHash = Animator.StringToHash("Death");
    private static readonly int JumpBackHash = Animator.StringToHash("Jump2");

    public bool IsMoving { get; private set; }
    public Vector3 HomePosition => homePosition;
    internal bool HasHomeOffset => hasHomePose && (transform.position - homePosition).sqrMagnitude > 0.0001f;
    internal float PresentationBodyRadius => presentationBodyRadius * Mathf.Max(Mathf.Abs(transform.lossyScale.x), Mathf.Abs(transform.lossyScale.z));
    public Animator Animator => animator;
    public float SkillAnimationSpeed
    {
        get
        {
            CharacterManager manager = GetComponentInParent<CharacterManager>();
            int bonus = manager?.character?.FinalSpecialStats?.SkillActivationSpeedBonus ?? 0;
            return battleAnimationSpeed * Mathf.Max(0.01f, 1f + bonus / 100f);
        }
    }
    public bool IsPlayingSkill => isPlayingSkillSequence || IsActiveComposer(activeSkillComposer);
    public bool CurrentSkillUsesOffHand { get; private set; }
    public SkillDefinitionSO CurrentSkill { get; private set; }
    public Transform CurrentSkillTarget { get; private set; }
    internal SkillQueueData AreaVfxAction { get; private set; }

    private void Awake()
    {
        if (animator == null)
            animator = GetComponentInChildren<Animator>(true);

        ConfigureAnimator(null, false);
        CaptureHomePose();
    }

    private void OnDisable()
    {
        facingTarget = null;
        IdleFacingTarget = null;
        TravelDirection = Vector3.zero;
        continuingRun = false;
        IsMoving = false;
        if (deathPoseCoroutine != null)
        {
            StopCoroutine(deathPoseCoroutine);
            deathPoseCoroutine = null;
        }

        StopSkill();
    }

    private IEnumerator RestoreReactionAfterFrame()
    {
        yield return reactionFrameEnd;
        RestoreReactionPose();
        reactionPoseRestore = null;
    }

    private void RestoreReactionPose()
    {
        if (spinePoseAdjusted && reactionSpine != null)
            reactionSpine.localRotation = spinePoseBeforeReaction;
        if (hipsPoseAdjusted && evadeHips != null)
            evadeHips.localPosition = hipsPoseBeforeCorrection;
        spinePoseAdjusted = false;
        hipsPoseAdjusted = false;
    }

    private readonly List<UnityEngine.Animations.ParentConstraint> headAttachments = new();

    private void LateUpdate()
    {
        if (facingTarget != null && !IsMoving)
        {
            Vector3 direction = Vector3.ProjectOnPlane(facingTarget.position - transform.position, Vector3.up);
            if (direction.sqrMagnitude > 0.0001f)
            {
                var rotation = Quaternion.LookRotation(direction, Vector3.up);
                transform.rotation = Quaternion.RotateTowards(transform.rotation, rotation,
                    Mathf.Clamp(rotationSpeed, 1f, 900f) * Time.deltaTime);
                if (Quaternion.Angle(transform.rotation, rotation) < 0.1f) facingTarget = null;
            }
            else facingTarget = null;
        }
        else if (IdleFacingTarget != null && !IsMoving && !IsPlayingSkill && TurnManager.Instance?.IsBattleInProgress == true)
        {
            Vector3 direction = Vector3.ProjectOnPlane(IdleFacingTarget.position - transform.position, Vector3.up);
            if (direction.sqrMagnitude > 0.0001f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(direction),
                    Mathf.Clamp(rotationSpeed, 1f, 360f) * Time.deltaTime);
            turningToIdle = true;
        }
        else if (turningToIdle && !IsMoving && !IsPlayingSkill &&
            TurnManager.Instance?.IsBattleInProgress == true && !TurnManager.Instance.FormationMoveInProgress &&
            BattlePresentationDirector.Instance?.IsPresenting == false)
        {
            transform.rotation = Quaternion.RotateTowards(transform.rotation, homeRotation,
                Mathf.Clamp(rotationSpeed, 1f, 360f) * Time.deltaTime);
            turningToIdle = Quaternion.Angle(transform.rotation, homeRotation) > 0.1f;
        }
        if (evadeHips != null && CurrentSkill?.counterActionType == CounterActionType.Evade && IsPlayingSkill)
        {
            hipsPoseBeforeCorrection = evadeHips.localPosition;
            Vector3 displacement = evadeHips.parent.TransformVector(hipsPoseBeforeCorrection - evadeStartHipsPosition);
            float backwardDistance = Vector3.Dot(displacement, transform.forward);
            if (backwardDistance < 0f)
            {
                evadeHips.position -= transform.forward * backwardDistance * 0.5f;
                hipsPoseAdjusted = true;
            }
        }

        if (reactionSpine != null && counterImpactStart >= 0f)
        {
            float elapsed = Time.time - counterImpactStart;
            if (elapsed < 0.18f)
            {
                float weight = elapsed < 0.03f ? Mathf.Clamp01(elapsed / 0.03f) :
                    1f - Mathf.SmoothStep(0f, 1f, (elapsed - 0.03f) / 0.15f);
                spinePoseBeforeReaction = reactionSpine.localRotation;
                reactionSpine.rotation = Quaternion.AngleAxis(counterImpactAngle * weight, counterImpactAxis) * reactionSpine.rotation;
                spinePoseAdjusted = true;
            }
            else counterImpactStart = -1f;
        }

        if (spinePoseAdjusted || hipsPoseAdjusted || IsPlayingSkill)
            foreach (var attachment in headAttachments)
            {
                if (attachment == null || !attachment.isActiveAndEnabled || !attachment.constraintActive ||
                    attachment.weight != 1f) continue;
                int activeSource = -1;
                bool blended = false;
                for (int i = 0; i < attachment.sourceCount; i++)
                {
                    float weight = attachment.GetSource(i).weight;
                    if (weight <= 0f) continue;
                    if (weight != 1f || activeSource >= 0) { blended = true; break; }
                    activeSource = i;
                }
                if (blended || activeSource < 0) continue;
                var source = attachment.GetSource(activeSource);
                if (source.sourceTransform == null) continue;
                attachment.transform.SetPositionAndRotation(source.sourceTransform.TransformPoint(attachment.GetTranslationOffset(activeSource)),
                    source.sourceTransform.rotation * Quaternion.Euler(attachment.GetRotationOffset(activeSource)));
            }
        if ((spinePoseAdjusted || hipsPoseAdjusted) && reactionPoseRestore == null)
            reactionPoseRestore = StartCoroutine(RestoreReactionAfterFrame());

        if (impactPauseUntil > 0f)
        {
            if (Time.unscaledTime < impactPauseUntil)
                return;
            RestoreImpactPause();
        }

        if (!isAnimatingBowString || bowString == null || bowStringHandTarget == null)
            return;

        Vector3 restPosition = bowString.parent.TransformPoint(bowStringRestLocalPosition);
        bowString.position = Vector3.Lerp(
            restPosition,
            bowStringHandTarget.position,
            Mathf.Clamp01(bowStringPullWeight));
    }

    public void BindVisual(
        Transform visualRoot,
        RuntimeAnimatorController humanoidController = null,
        bool overrideHumanoidController = false)
    {
        Animator visualAnimator = FindPresentationAnimator(visualRoot);

        StopSkill();

        animator = visualAnimator != null
            ? visualAnimator
            : FindPresentationAnimator(transform);

        ConfigureAnimator(humanoidController, overrideHumanoidController);
        CaptureHomePose();
    }

    public void CaptureHomePose()
    {
        IdleFacingTarget = null;
        homePosition = transform.position;
        homeRotation = transform.rotation;
        facingTarget = null;
        turningToIdle = false;
        hasHomePose = true;
    }

    internal void SetBattleHome(Vector3 position)
    {
        homePosition = position;
        hasHomePose = true;
    }

    internal void SetIdleFacing(Vector3 direction)
    {
        direction.y = 0f;
        if (direction.sqrMagnitude <= 0.0001f) return;
        homeRotation = Quaternion.LookRotation(direction, Vector3.up);
        turningToIdle = Quaternion.Angle(transform.rotation, homeRotation) > 0.1f;
    }

    public IEnumerator MoveTo(Vector3 destination, bool walking = false, Transform facing = null)
        => MoveAlongPath(new[] { destination }, walking, facing);

    internal IEnumerator RunToAttack(Vector3 destination, bool continueRun = false)
        => MoveAlongPath(new[] { destination }, speedScale: 2f / 3f, continueRun: continueRun);

    internal IEnumerator MoveAlongPath(IReadOnlyList<Vector3> path, bool walking = false, Transform facing = null,
        float speedScale = 1f, bool continueRun = false, System.Func<int, bool> onArrival = null)
    {
        if (path.Count == 0) yield break;
        IsMoving = true;
        facingTarget = null;
        bool arrived = false;
        float travelSpeed = walking ? Mathf.Max(0.1f, formationWalkSpeed) : moveSpeed;
        float playbackSpeed = walking ? 1f : MovementAnimationSpeed;
        var character = GetComponentInParent<CharacterManager>()?.character;
        var monster = character != null && character.monsterRoleId > 0
            ? GameDataRegistry.Instance?.GetMonsterRole(character.monsterRoleId)?.baseMonster : null;
        if (!walking && monster != null && monster.movementSpeedAtUnitScale > 0f && animator != null)
        {
            var scale = animator.transform.lossyScale;
            float strideSpeed = monster.movementSpeedAtUnitScale *
                Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
            playbackSpeed = travelSpeed / Mathf.Max(0.1f, strideSpeed);
        }
        travelSpeed *= speedScale;
        playbackSpeed *= speedScale;
        try
        {
            if (!continuingRun && (path.Count > 1 || (path[0] - transform.position).sqrMagnitude > 0.0025f))
            {
                StopSkill();
                SetAnimatorPlaybackSpeed(playbackSpeed);
                SetLocomotion(walking ? 1f : 2f);
                if (animCoordinator != null)
                {
                    if (animCoordinator.LocomotionPlayable.HasState(0, LocomotionStateHash))
                        animCoordinator.PlayAnimatorStateWithBlend(LocomotionStateHash, 0, 0.1f);
                }
                else if (animator != null && animator.HasState(0, LocomotionStateHash))
                    animator.CrossFadeInFixedTime(LocomotionStateHash, 0.1f, 0);
            }

            int index = 0;
            while (index < path.Count)
            {
                Vector3 destination = path[index];
                Vector3 direction = destination - transform.position;
                Vector3 flatMoveDirection = direction;
                flatMoveDirection.y = 0f;
                TravelDirection = flatMoveDirection.normalized;
                float stepSpeed = travelSpeed;

                if (flatMoveDirection.sqrMagnitude > 0.0001f)
                {
                    Vector3 look = facing != null ? Vector3.ProjectOnPlane(facing.position - transform.position, Vector3.up) : flatMoveDirection;
                    Quaternion targetRotation = look.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(look, Vector3.up) : transform.rotation;
                    transform.rotation = Quaternion.RotateTowards(
                        transform.rotation,
                        targetRotation,
                        Mathf.Clamp(rotationSpeed, 1f, 720f) * Time.deltaTime);
                }

                transform.position = Vector3.MoveTowards(
                    transform.position,
                    destination,
                    stepSpeed * Time.deltaTime);

                if ((destination - transform.position).sqrMagnitude <= 0.0025f)
                {
                    transform.position = destination;
                    if (onArrival != null && !onArrival(index)) yield break;
                    if (++index == path.Count) break;
                }
                yield return null;
            }
            arrived = true;
        }
        finally
        {
            continuingRun = arrived && continueRun;
            if (!continuingRun) StopMovementAnimation();
        }
    }

    internal IEnumerator AdjustCombatDistance(Vector3 destination, float duration, Transform facingTarget = null)
    {
        IsMoving = true;
        Vector3 start = transform.position;
        Quaternion startRotation = transform.rotation;
        destination.y = start.y;
        float seconds = Mathf.Max(0.01f, duration);
        try
        {
            for (float elapsed = 0f; elapsed < seconds; elapsed += Time.deltaTime)
            {
                float t = Mathf.SmoothStep(0f, 1f, elapsed / seconds);
                transform.position = Vector3.Lerp(start, destination, t);
                if (facingTarget != null)
                {
                    Vector3 direction = Vector3.ProjectOnPlane(facingTarget.position - destination, Vector3.up);
                    if (direction.sqrMagnitude > 0.0001f)
                        transform.rotation = Quaternion.Slerp(startRotation, Quaternion.LookRotation(direction), t);
                }
                yield return null;
            }
            transform.position = destination;
            if (facingTarget != null) FaceTarget(facingTarget);
        }
        finally { IsMoving = false; }
    }

    public IEnumerator MoveBackToHome()
    {
        if (!hasHomePose)
            yield break;

        if ((homePosition - transform.position).sqrMagnitude <= 0.36f)
            yield return AdjustCombatDistance(homePosition, 0.12f);
        else
            yield return MoveTo(homePosition);
        Quaternion arrivalRotation = transform.rotation;
        float turnDuration = Mathf.Min(0.15f, Quaternion.Angle(arrivalRotation, homeRotation) / Mathf.Max(1f, rotationSpeed));
        for (float elapsed = 0f; elapsed < turnDuration; elapsed += Time.deltaTime)
        {
            transform.rotation = Quaternion.Slerp(arrivalRotation, homeRotation,
                Mathf.SmoothStep(0f, 1f, elapsed / turnDuration));
            yield return null;
        }
        transform.rotation = homeRotation;
    }

    public IEnumerator JumpBackToHome(float duration, float jumpHeight)
    {
        if (!hasHomePose)
            yield break;

        IsMoving = true;
        SetAnimatorPlaybackSpeed(MovementAnimationSpeed);
        SetLocomotion(0f);
        SetTrigger(JumpBackHash);

        Vector3 startPosition = transform.position;
        Quaternion startRotation = transform.rotation;
        float moveDuration = Mathf.Max(0.01f, duration);

        for (float elapsed = 0f; elapsed < moveDuration; elapsed += Time.deltaTime)
        {
            float t = Mathf.Clamp01(elapsed / moveDuration);
            float eased = Mathf.SmoothStep(0f, 1f, t);
            Vector3 position = Vector3.Lerp(startPosition, homePosition, eased);
            position.y += Mathf.Sin(t * Mathf.PI) * jumpHeight;

            transform.position = position;
            transform.rotation = Quaternion.Slerp(startRotation, homeRotation, eased);
            yield return null;
        }

        transform.position = homePosition;
        transform.rotation = homeRotation;
        SetAnimatorPlaybackSpeed(battleAnimationSpeed);
        IsMoving = false;
    }

    public void FaceTarget(Transform target)
    {
        IdleFacingTarget = null;
        facingTarget = null;
        if (target == null) return;
        Vector3 direction = Vector3.ProjectOnPlane(target.position - transform.position, Vector3.up);
        if (direction.sqrMagnitude > 0.0001f && Vector3.Angle(transform.forward, direction) > 0.1f)
            facingTarget = target;
    }

    internal IEnumerator TurnToTarget(Transform target)
    {
        FaceTarget(target);
        while (facingTarget != null && isActiveAndEnabled) yield return null;
    }

    public void SetLocomotion(float value)
    {
        if (animator != null && twoHandedMovementLayer >= 0)
        {
            WeaponDefinitionSO weapon = GetComponentInParent<CharacterManager>()?.character?.GetMainWeapon();
            bool twoHandedMelee = weapon != null && weapon.weaponTags != null &&
                weapon.weaponTags.Contains(WeaponTag.TwoHanded) &&
                (weapon.weaponType == WeaponType.Two_HandedSword || weapon.weaponType == WeaponType.Greatsword ||
                 weapon.weaponType == WeaponType.LongSword || weapon.weaponType == WeaponType.Mace ||
                 weapon.weaponType == WeaponType.Hammer || weapon.weaponType == WeaponType.Axe ||
                 weapon.weaponType == WeaponType.Spear);
            if (animCoordinator != null)
                animCoordinator.LocomotionPlayable.SetLayerWeight(twoHandedMovementLayer, value > 0f && twoHandedMelee ? 1f : 0f);
            else
                animator.SetLayerWeight(twoHandedMovementLayer, value > 0f && twoHandedMelee ? 1f : 0f);
        }

        if (animator != null && animatorParameters.Contains(LocomotionHash))
        {
            if (animCoordinator != null)
                animCoordinator.LocomotionPlayable.SetFloat(LocomotionHash, value);
            else
                animator.SetFloat(LocomotionHash, value);
        }
    }

    public void PlaySkill(SkillDefinitionSO skill)
    {
        PlaySkill(skill, null);
    }

    public void PlaySkill(SkillDefinitionSO skill, Transform target)
    {
        PlaySkill(skill, target, null);
    }

    internal void PlaySkill(SkillDefinitionSO skill, Transform target, SkillQueueData areaAction)
    {
        ScriptableObject_AnimComposer composer = GetSkillComposer(skill);

        if (canBlendIntoNextSkill && composer != null &&
            activeSkillComposer != null && activeSkillComposer.IsPlaying &&
            CurrentSkill != null && !CurrentSkill.isCounterSkill &&
            skill != null && !skill.isCounterSkill &&
            CurrentSkillTarget == target && CurrentSkill.isRangedSkill == skill.isRangedSkill)
        {
            if (skillSequenceCoroutine != null)
                StopCoroutine(skillSequenceCoroutine);
            skillSequenceCoroutine = null;
            isPlayingSkillSequence = false;
            ResetBowString();
        }
        else
        {
            StopSkill();
        }
        canBlendIntoNextSkill = false;
        isFinalSkillComposer = true;
        CurrentSkill = skill;
        CurrentSkillTarget = target;
        AreaVfxAction = areaAction;
        if (evadeHips != null && skill?.counterActionType == CounterActionType.Evade)
            evadeStartHipsPosition = evadeHips.localPosition;

        CharacterManager manager = GetComponentInParent<CharacterManager>();
        CurrentSkillUsesOffHand = skill != null && manager != null &&
                                  skill.ShouldUseOffHand(manager.character);

        if (composer == null)
        {
            PlayAttack();
            return;
        }

        if (skill.followUpComposers != null && skill.followUpComposers.Count > 0)
        {
            isPlayingSkillSequence = true;
            isSkillImpactReady = HasProjectileImpactBlock(composer);
            skillSequenceCoroutine = StartCoroutine(PlayComposerSequence(skill));
            return;
        }

        isSkillImpactReady = true;

        if (!PlayComposer(composer, GetSkillPlaybackRate(skill, composer)))
            PlayAttack();
    }

    private ScriptableObject_AnimComposer GetSkillComposer(SkillDefinitionSO skill)
    {
        if (skill == null)
            return null;

        CharacterData character = GetComponentInParent<CharacterManager>()?.character;
        if (character == null)
            return skill.composer;

        if (skill.monsterOnly && skill.isCounterSkill && skill.composer == null && character.monsterRoleId > 0)
        {
            var monster = GameDataRegistry.Instance?.GetMonsterRole(character.monsterRoleId)?.baseMonster;
            if (skill.counterActionType == CounterActionType.Guard)
                return monster?.guardComposer;
            if (skill.counterActionType == CounterActionType.Evade)
                return monster?.evadeComposer;
        }

        bool useOffHand = skill.ShouldUseOffHand(character);
        WeaponDefinitionSO weapon = useOffHand
            ? character.GetSubWeapon()
            : character.GetMainWeapon();

        if (weapon == null)
            return skill.composer;

        bool isTwoHanded = weapon.weaponTags != null &&
                           weapon.weaponTags.Contains(WeaponTag.TwoHanded);
        ScriptableObject_AnimComposer composer = isTwoHanded
            ? skill.twoHandComposer
            : useOffHand ? skill.offHandComposer : skill.oneHandComposer;

        return composer != null ? composer : skill.composer;
    }

    internal bool HasFlyingSpell => activeSkillComposer?.ActionBlocks.Any(block =>
        block != null && !block.IsDisabled && block.Action is ActionBlock_BattleProjectileVfx { releaseFraction: > 0f }) == true;

    internal float ComposerTime => activeSkillComposer?.ElapsedTime ?? 0f;

    internal IEnumerator WaitForSpellArrival()
    {
        var composer = activeSkillComposer;
        if (composer == null) yield break;
        float arrival = composer.ActionBlocks.Where(block => block != null && !block.IsDisabled &&
            block.Action is ActionBlock_BattleProjectileVfx { releaseFraction: > 0f }).Max(block => block.EndTime);
        while (activeSkillComposer == composer && composer.IsPlaying && composer.ElapsedTime < arrival && !HasSkillPlaybackTimedOut())
            yield return null;
    }

    internal void PlayResolvedImpactEffects(SkillDefinitionSO skill, IReadOnlyList<CharacterManager> targets)
    {
        var composer = GetSkillComposer(skill);
        if (composer?.Tracks == null) return;
        foreach (var track in composer.Tracks)
        {
            if (track?.ActionBlocks == null) continue;
            foreach (var block in track.ActionBlocks)
                if (block != null && !block.IsDisabled && block.Action is ActionBlock_BattleProjectileVfx effect &&
                    (effect.affectAreaTargets || effect.releaseFraction > 0f))
                    effect.PlayResolvedImpacts(targets, transform.position, AreaVfxAction);
        }
    }

    public bool PlayComposer(ScriptableObject_AnimComposer composer)
    {
        float playbackRate = composer != null
            ? composer.PlayRate * battleAnimationSpeed
            : 0f;

        return PlayComposer(composer, playbackRate);
    }

    private bool PlayComposer(ScriptableObject_AnimComposer composer, float playbackRate)
    {
        if (composer == null)
            return false;

        if (composer.AnimationClip == null || composer.Loop || composer.PlayRate <= 0f)
        {
            Debug.LogWarning($"{composer.name}: 전투 Composer는 클립, 양수 재생 속도, Loop 해제가 필요합니다.", composer);
            return false;
        }

        if (animator == null)
            return false;

        if (animCoordinator == null)
            animCoordinator = animator.gameObject.AddComponent<AnimCoordinatorComponent>();

        SetAnimatorPlaybackSpeed(battleAnimationSpeed);
        animCoordinator.SetRootMotionBlocked(true);
        animator.applyRootMotion = false;
        activeSkillComposer = animCoordinator.PlayAnimComposer(composer);

        if (activeSkillComposer != null)
        {
            animCoordinator.SetAnimComposersRate(playbackRate);
            float playbackDuration = composer.AnimationClip.length /
                                     Mathf.Max(0.01f, Mathf.Abs(playbackRate));
            skillPlaybackDeadline = Time.time + Mathf.Max(
                MinimumSkillPlaybackTimeout,
                playbackDuration + composer.BlendOutTime + SkillPlaybackTimeoutPadding);
        }

        return activeSkillComposer != null;
    }

    public IEnumerator WaitForSkill(float endSkipRatio = 0f)
    {
        canBlendIntoNextSkill = false;
        while (IsPlayingSkill)
        {
            if (HasSkillPlaybackTimedOut())
            {
                Debug.LogWarning($"{name}: 스킬 애니메이션 종료가 확인되지 않아 재생을 중단합니다.");
                StopSkill();
                yield break;
            }

            if (endSkipRatio > 0f && isFinalSkillComposer &&
                activeSkillComposer != null && activeSkillComposer.IsPlaying)
            {
                float skipTime = Mathf.Min(activeSkillComposer.AnimationLength * Mathf.Clamp(endSkipRatio, 0f, 0.5f),
                    0.22f * Mathf.Max(0.01f, Mathf.Abs(activeSkillComposer.PlayRate)));
                float exitTime = activeSkillComposer.AnimationLength - skipTime;
                bool hasActiveBlocks = false;
                foreach (var block in activeSkillComposer.ActionBlocks)
                {
                    if (block == null || block.IsDisabled || block.Action == null) continue;
                    exitTime = Mathf.Max(exitTime, block.EndTime);
                    hasActiveBlocks |= block.Action.IsActive;
                }
                if (!hasActiveBlocks && activeSkillComposer.ElapsedTime >= exitTime)
                {
                    canBlendIntoNextSkill = true;
                    yield break;
                }
            }

            yield return null;
        }
    }

    public IEnumerator WaitForSkillImpact()
    {
        while (isPlayingSkillSequence && !isSkillImpactReady)
        {
            if (HasSkillPlaybackTimedOut())
            {
                Debug.LogWarning($"{name}: 연속 스킬의 타격 시점이 확인되지 않아 재생을 중단합니다.");
                StopSkill();
                yield break;
            }

            yield return null;
        }
    }

    public float GetSkillContactLeadTime(SkillDefinitionSO skill)
    {
        ScriptableObject_AnimComposer composer = GetSkillComposer(skill);

        if (composer == null || composer.AnimationClip == null)
            return 0f;

        float contactTime = composer.AnimationClip.length * 0.2f;
        bool foundContactBlock = false;
        float projectileContactTime = 0f;
        bool foundProjectileContact = false;
        bool foundMeleeContact = false;
        float meleeContactTime = 0f;

        if (composer.Tracks != null)
        {
            foreach (AnimationTrack track in composer.Tracks)
            {
                if (track == null || track.ActionBlocks == null)
                    continue;

                foreach (ActionBlockData block in track.ActionBlocks)
                {
                    if (block == null || block.IsDisabled || block.Action == null)
                        continue;

                    if (block.Action is ActionBlock_BattleProjectileVfx)
                    {
                        projectileContactTime = Mathf.Max(projectileContactTime, block.EndTime);
                        foundProjectileContact = true;
                        continue;
                    }

                    string actionName = block.Action.CustomName;
                    if (actionName == "Melee Impact")
                    {
                        meleeContactTime = foundMeleeContact ? Mathf.Min(meleeContactTime, block.StartTime) : block.StartTime;
                        foundMeleeContact = true;
                        continue;
                    }
                    bool isContactBlock =
                        !string.IsNullOrEmpty(actionName) &&
                        (actionName.Contains("Impact") ||
                         actionName.Contains("Intercept") ||
                         actionName.Contains("Swish") ||
                         actionName.Contains("Attack"));

                    if (!isContactBlock)
                        continue;

                    contactTime = foundContactBlock
                        ? Mathf.Min(contactTime, block.StartTime)
                        : block.StartTime;
                    foundContactBlock = true;
                }
            }
        }

        float playbackRate = GetSkillPlaybackRate(skill, composer);
        if (foundProjectileContact)
            contactTime = projectileContactTime;
        else if (foundMeleeContact)
            contactTime = meleeContactTime;

        return contactTime / Mathf.Max(0.01f, Mathf.Abs(playbackRate));
    }

    public float GetSkillVisualImpactLeadTime(SkillDefinitionSO skill)
    {
        return TryGetSkillVisualImpactLeadTime(skill, out float time) ? time : 0f;
    }

    internal bool TryGetSkillVisualImpactLeadTime(SkillDefinitionSO skill, out float impactTime)
    {
        impactTime = 0f;
        if (skill == null)
            return false;

        ScriptableObject_AnimComposer composer = GetSkillComposer(skill);

        if (!HasProjectileImpactBlock(composer) &&
            skill.followUpComposers != null && skill.followUpComposers.Count > 0)
        {
            composer = skill.followUpComposers[skill.followUpComposers.Count - 1];
        }

        if (composer == null || composer.AnimationClip == null || composer.Tracks == null)
            return false;

        bool foundImpact = false;
        bool projectileImpact = HasProjectileImpactBlock(composer);

        foreach (AnimationTrack track in composer.Tracks)
        {
            if (track == null || track.ActionBlocks == null)
                continue;

            foreach (ActionBlockData block in track.ActionBlocks)
            {
                    if (block == null || block.IsDisabled || block.Action == null)
                    {
                        continue;
                    }

                    if (block.Action is ActionBlock_BattleProjectileVfx)
                    {
                        impactTime = Mathf.Max(impactTime, block.EndTime);
                        foundImpact = true;
                    }
                    else if (!projectileImpact && block.Action.CustomName == "Melee Impact")
                    {
                        impactTime = foundImpact ? Mathf.Min(impactTime, block.StartTime) : block.StartTime;
                        foundImpact = true;
                    }
            }
        }

        if (!foundImpact)
            return false;

        float playbackRate = GetSkillPlaybackRate(skill, composer);
        impactTime /= Mathf.Max(0.01f, Mathf.Abs(playbackRate));
        return true;
    }

    private static bool HasProjectileImpactBlock(ScriptableObject_AnimComposer composer)
    {
        if (composer == null || composer.Tracks == null)
            return false;

        foreach (AnimationTrack track in composer.Tracks)
        {
            if (track == null || track.ActionBlocks == null)
                continue;

            foreach (ActionBlockData block in track.ActionBlocks)
            {
                if (block != null && !block.IsDisabled &&
                    block.Action is ActionBlock_BattleProjectileVfx)
                {
                    return true;
                }
            }
        }

        return false;
    }

    public void StopSkill()
    {
        if (reactionPoseRestore != null)
        {
            StopCoroutine(reactionPoseRestore);
            reactionPoseRestore = null;
        }
        RestoreReactionPose();
        counterImpactStart = -1f;
        RestoreImpactPause();

        if (skillSequenceCoroutine != null)
        {
            StopCoroutine(skillSequenceCoroutine);
            skillSequenceCoroutine = null;
        }

        isPlayingSkillSequence = false;
        isSkillImpactReady = true;
        isFinalSkillComposer = true;
        canBlendIntoNextSkill = false;

        if (animCoordinator != null)
            animCoordinator.InterruptAllAnimComposers(0f);

        activeSkillComposer = null;
        skillPlaybackDeadline = 0f;
        CurrentSkillUsesOffHand = false;
        CurrentSkill = null;
        CurrentSkillTarget = null;
        AreaVfxAction = null;
        ResetBowString();
    }

    internal void PauseForImpact(float duration)
    {
        if (duration <= 0f || animator == null || !isActiveAndEnabled)
            return;

        if (impactPauseUntil <= 0f)
        {
            impactPausedAnimator = animator;
            impactPausedAnimatorSpeed = animator.speed;
            impactPausedCoordinator = animCoordinator != null && animCoordinator.isActiveAndEnabled
                ? animCoordinator : null;
            if (impactPausedCoordinator != null)
                impactPausedCoordinator.enabled = false;
            animator.speed = 0f;
        }

        float previousEnd = Mathf.Max(Time.unscaledTime, impactPauseUntil);
        impactPauseUntil = Mathf.Max(previousEnd, Time.unscaledTime + duration);
        if (skillPlaybackDeadline > 0f)
            skillPlaybackDeadline += (impactPauseUntil - previousEnd) * Time.timeScale;
    }

    private void RestoreImpactPause()
    {
        if (impactPauseUntil <= 0f)
            return;

        if (impactPausedAnimator != null)
            impactPausedAnimator.speed = impactPausedAnimatorSpeed;
        if (impactPausedCoordinator != null)
            impactPausedCoordinator.enabled = true;
        impactPausedAnimator = null;
        impactPausedCoordinator = null;
        impactPauseUntil = 0f;
    }

    private IEnumerator PlayComposerSequence(SkillDefinitionSO skill)
    {
        List<ScriptableObject_AnimComposer> sequence = new List<ScriptableObject_AnimComposer>
        {
            GetSkillComposer(skill)
        };
        sequence.AddRange(skill.followUpComposers);

        bool animateBowString = skill.discipline == SkillDiscipline.Archery &&
                                BeginBowStringAnimation();

        for (int i = 0; i < sequence.Count; i++)
        {
            ScriptableObject_AnimComposer composer = sequence[i];

            if (composer == null || !PlayComposer(composer, GetSkillPlaybackRate(skill, composer)))
                continue;

            bool isLastComposer = i == sequence.Count - 1;
            isFinalSkillComposer = isLastComposer;

            if (isLastComposer)
                isSkillImpactReady = true;

            if (animateBowString && i > 0 && !isLastComposer)
                bowStringPullWeight = 1f;

            while (IsActiveComposer(activeSkillComposer))
            {
                if (impactPauseUntil > Time.unscaledTime)
                {
                    yield return null;
                    continue;
                }

                if (HasSkillPlaybackTimedOut())
                {
                    Debug.LogWarning($"{name}: {composer.name} 재생이 종료되지 않아 연속 스킬을 중단합니다.", composer);
                    if (animCoordinator != null)
                        animCoordinator.InterruptAllAnimComposers(0f);

                    activeSkillComposer = null;
                    skillPlaybackDeadline = 0f;
                    isPlayingSkillSequence = false;
                    isSkillImpactReady = true;
                    skillSequenceCoroutine = null;
                    ResetBowString();
                    yield break;
                }

                if (animateBowString)
                    UpdateBowStringPull(i, sequence.Count, activeSkillComposer);

                if (!isLastComposer)
                {
                    ScriptableObject_AnimComposer nextComposer = sequence[i + 1];
                    float nextBlendTime = nextComposer != null
                        ? nextComposer.BlendInTime
                        : 0f;
                    float transitionTime = Mathf.Min(
                        activeSkillComposer.AnimationLength * 0.25f,
                        nextBlendTime * activeSkillComposer.PlayRate);
                    if (skill.discipline == SkillDiscipline.Archery)
                        transitionTime = Mathf.Max(transitionTime, activeSkillComposer.BlendOutTime - activeSkillComposer.BlendOutOffset);
                    float transitionStart = activeSkillComposer.AnimationLength - transitionTime;
                    bool hasActiveBlocks = false;
                    foreach (var block in activeSkillComposer.ActionBlocks)
                        if (block != null && !block.IsDisabled && block.Action != null)
                        {
                            if (skill.discipline == SkillDiscipline.Archery &&
                                block.Action is Jorjouto.AnimComposerSystem.Sample.ActionBlock_PlaySoundSpatial { IsLooped: false }) continue;
                            transitionStart = Mathf.Max(transitionStart, block.EndTime);
                            hasActiveBlocks |= block.Action.IsActive;
                        }

                    if (!hasActiveBlocks && activeSkillComposer.ElapsedTime >= transitionStart)
                    {
                        break;
                    }
                }

                yield return null;
            }
        }

        isPlayingSkillSequence = false;
        isSkillImpactReady = true;
        activeSkillComposer = null;
        skillPlaybackDeadline = 0f;
        skillSequenceCoroutine = null;
        ResetBowString();
    }

    private bool BeginBowStringAnimation()
    {
        ResetBowString();

        if (animator == null || animator.avatar == null || !animator.avatar.isHuman)
            return false;

        Transform[] transforms = GetComponentsInChildren<Transform>(false);
        foreach (Transform candidate in transforms)
        {
            if (candidate.name != "String" && candidate.name != "WB.string")
                continue;

            if (!IsBowTransform(candidate))
                continue;

            bowString = candidate;
            break;
        }

        if (bowString == null || bowString.parent == null)
            return false;

        bowStringHandTarget = animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
        if (bowStringHandTarget == null)
            bowStringHandTarget = animator.GetBoneTransform(HumanBodyBones.RightHand);

        if (bowStringHandTarget == null)
        {
            bowString = null;
            return false;
        }

        bowStringRestLocalPosition = bowString.localPosition;
        bowStringPullWeight = 0f;
        isAnimatingBowString = true;
        return true;
    }

    private void UpdateBowStringPull(
        int sequenceIndex,
        int sequenceCount,
        RuntimeAnimComposer composer)
    {
        if (!isAnimatingBowString || composer == null)
            return;

        float normalizedTime = composer.AnimationLength > 0f
            ? Mathf.Clamp01(composer.ElapsedTime / composer.AnimationLength)
            : 1f;

        if (sequenceIndex == 0)
        {
            bowStringPullWeight = Mathf.SmoothStep(0f, 1f, normalizedTime);
            return;
        }

        if (sequenceIndex == sequenceCount - 1)
        {
            bowStringPullWeight = 1f - Mathf.SmoothStep(0f, 1f, normalizedTime * 5f);
            return;
        }

        bowStringPullWeight = 1f;
    }

    private void ResetBowString()
    {
        if (bowString != null && bowString.parent != null)
            bowString.localPosition = bowStringRestLocalPosition;

        bowString = null;
        bowStringHandTarget = null;
        bowStringPullWeight = 0f;
        isAnimatingBowString = false;
    }

    private static bool IsBowTransform(Transform transformToCheck)
    {
        Transform current = transformToCheck;

        while (current != null)
        {
            if (current.name.ToLowerInvariant().Contains("bow"))
                return true;

            current = current.parent;
        }

        return false;
    }

    private bool HasSkillPlaybackTimedOut()
    {
        return skillPlaybackDeadline > 0f && Time.time >= skillPlaybackDeadline;
    }

    private bool IsActiveComposer(RuntimeAnimComposer composer)
    {
        if (composer == null || animCoordinator == null ||
            (!animCoordinator.isActiveAndEnabled && impactPausedCoordinator != animCoordinator))
            return false;

        int layer = composer.SourceAnimComposer.AnimationLayer;

        return layer >= 0 &&
               layer < animCoordinator.LayersAndActiveAnimComposers.Count &&
               animCoordinator.LayersAndActiveAnimComposers[layer].ActiveComposers.Contains(composer);
    }

    public void PlayAttack(int attackIndex = 1)
    {
        SetAnimatorPlaybackSpeed(SkillAnimationSpeed);
        SetTrigger(Animator.StringToHash($"Attack{Mathf.Clamp(attackIndex, 1, 10)}"));
    }

    public void PlayHit()
    {
        ScriptableObject_AnimComposer hitComposer = GetHitComposer();

        if (hitComposer != null &&
            animator != null &&
            animator.avatar != null &&
            animator.avatar.isHuman &&
            PlayComposer(hitComposer, hitComposer.PlayRate * hitReactionAnimationSpeed))
        {
            return;
        }

        SetAnimatorPlaybackSpeed(hitReactionAnimationSpeed);
        SetTrigger(GotHitHash);
    }

    internal void PlayCounterImpact(Vector3 attackPosition, bool parried)
    {
        if (reactionSpine == null || !isActiveAndEnabled) return;
        Vector3 direction = transform.position - attackPosition;
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f) direction = -transform.forward;
        counterImpactAxis = Vector3.Cross(Vector3.up, direction.normalized);
        counterImpactAngle = parried ? 2.5f : 4f;
        counterImpactStart = Time.time;
    }

    public void PlayDeath()
    {
        IdleFacingTarget = null;
        facingTarget = null;
        turningToIdle = false;
        RestoreReactionPose();
        counterImpactStart = -1f;
        SetAnimatorPlaybackSpeed(battleAnimationSpeed);
        SetTrigger(DeathHash);

        if (deathPoseCoroutine != null)
            StopCoroutine(deathPoseCoroutine);

        deathPoseCoroutine = StartCoroutine(HoldDeathPose());
    }

    public void SetDeadState(bool isDead)
    {
        if (deathPoseCoroutine != null)
        {
            StopCoroutine(deathPoseCoroutine);
            deathPoseCoroutine = null;
        }

        SetAnimatorPlaybackSpeed(battleAnimationSpeed);

        if (isDead)
        {
            PlayDeath();
            return;
        }

        if (animator == null)
            return;

        bool coordinatorReady = animCoordinator != null &&
                                animCoordinator.LocomotionPlayable.IsValid();
        bool hasLocomotionState = coordinatorReady
            ? animCoordinator.LocomotionPlayable.HasState(0, LocomotionStateHash)
            : animator.HasState(0, LocomotionStateHash);

        if (!hasLocomotionState)
            return;

        if (coordinatorReady)
            animCoordinator.LocomotionPlayable.Play(LocomotionStateHash, 0, 0f);
        else
            animator.Play(LocomotionStateHash, 0, 0f);
    }

    public void StopMovementAnimation()
    {
        TravelDirection = Vector3.zero;
        continuingRun = false;
        IsMoving = false;
        SetLocomotion(0f);
        SetAnimatorPlaybackSpeed(battleAnimationSpeed);
    }

    private void ConfigureAnimator(
        RuntimeAnimatorController humanoidController,
        bool overrideHumanoidController)
    {
        animatorParameters.Clear();
        headAttachments.Clear();
        animCoordinator = null;
        twoHandedMovementLayer = -1;
        reactionSpine = null;
        evadeHips = null;

        if (animator == null)
            return;

        animCoordinator = animator.GetComponent<AnimCoordinatorComponent>();
        if (animator.isHuman)
        {
            var head = animator.GetBoneTransform(HumanBodyBones.Head);
            var leftHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            var rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            foreach (var attachment in GetComponentsInChildren<UnityEngine.Animations.ParentConstraint>(true))
            {
                if (attachment.translationAxis != (UnityEngine.Animations.Axis)7 ||
                    attachment.rotationAxis != (UnityEngine.Animations.Axis)7) continue;
                for (int i = 0; i < attachment.sourceCount; i++)
                    if (attachment.GetSource(i).sourceTransform is Transform source &&
                        ((head != null && source.IsChildOf(head)) || (leftHand != null && source.IsChildOf(leftHand)) ||
                         (rightHand != null && source.IsChildOf(rightHand))))
                    { headAttachments.Add(attachment); break; }
            }
            reactionSpine = animator.GetBoneTransform(HumanBodyBones.Chest);
            if (reactionSpine == null) reactionSpine = animator.GetBoneTransform(HumanBodyBones.Spine);
            evadeHips = animator.GetBoneTransform(HumanBodyBones.Hips);
        }
        else
        {
            foreach (Transform bone in animator.GetComponentsInChildren<Transform>(true))
            {
                string boneName = bone.name.ToLowerInvariant();
                if (evadeHips == null && (boneName.EndsWith("hips") || boneName.EndsWith("pelvis"))) evadeHips = bone;
                if (reactionSpine == null && (boneName.EndsWith("spine") || boneName.EndsWith("chest"))) reactionSpine = bone;
            }
        }

        if (overrideHumanoidController &&
            humanoidController != null &&
            animator.avatar != null &&
            animator.avatar.isValid &&
            animator.avatar.isHuman)
        {
            if (animCoordinator != null)
            {
                if (animCoordinator.LocomotionController != humanoidController)
                    animCoordinator.SetLocomotionAnimatorController(humanoidController);
            }
            else
            {
                animator.runtimeAnimatorController = humanoidController;
                animator.Rebind();
                animator.Update(0f);
            }
        }

        animator.applyRootMotion = false;
        SetAnimatorPlaybackSpeed(battleAnimationSpeed);

        if (animCoordinator != null)
        {
            animCoordinator.SetRootMotionBlocked(true);
            var locomotion = animCoordinator.LocomotionPlayable;
            twoHandedMovementLayer = locomotion.GetLayerIndex("TwoHandedMovement");
            for (int i = 0; i < locomotion.GetParameterCount(); i++)
                animatorParameters.Add(locomotion.GetParameter(i).nameHash);
        }
        else
        {
            twoHandedMovementLayer = animator.GetLayerIndex("TwoHandedMovement");
            foreach (AnimatorControllerParameter parameter in animator.parameters)
                animatorParameters.Add(parameter.nameHash);
        }
    }

    private void SetTrigger(int parameterHash)
    {
        StopSkill();

        if (animator != null && animatorParameters.Contains(parameterHash))
        {
            if (animCoordinator != null)
                animCoordinator.LocomotionPlayable.SetTrigger(parameterHash);
            else
                animator.SetTrigger(parameterHash);
        }
    }

    private IEnumerator HoldDeathPose()
    {
        const float stateTimeout = 2f;
        float elapsed = 0f;
        bool enteredDeath = false;

        while (elapsed < stateTimeout)
        {
            if (impactPauseUntil > Time.unscaledTime)
            {
                yield return null;
                continue;
            }

            AnimatorStateInfo state = animCoordinator != null &&
                                      animCoordinator.LocomotionPlayable.IsValid()
                ? animCoordinator.LocomotionPlayable.GetCurrentAnimatorStateInfo(0)
                : animator.GetCurrentAnimatorStateInfo(0);

            if (state.shortNameHash == DeathHash)
            {
                enteredDeath = true;

                if (state.normalizedTime >= 0.98f)
                    break;
            }
            else if (enteredDeath)
            {
                break;
            }

            elapsed += Time.deltaTime;
            yield return null;
        }

        if (enteredDeath)
            SetAnimatorPlaybackSpeed(0f);

        deathPoseCoroutine = null;
    }

    private void SetAnimatorPlaybackSpeed(float speed)
    {
        if (animator == null)
            return;

        if (animCoordinator != null && animCoordinator.LocomotionPlayable.IsValid())
        {
            animator.speed = 1f;
            animCoordinator.LocomotionPlayable.SetSpeed(speed);
        }
        else
            animator.speed = speed;
    }

    private ScriptableObject_AnimComposer GetHitComposer()
    {
        CharacterManager manager = GetComponentInParent<CharacterManager>();
        bool useFemaleComposer = manager != null &&
                                 manager.character != null &&
                                 manager.character.customizationData != null &&
                                 !manager.character.customizationData.IsMale;

        if (useFemaleComposer)
        {
            if (femaleHitComposer == null)
                femaleHitComposer = Resources.Load<ScriptableObject_AnimComposer>(FemaleHitComposerPath);

            return femaleHitComposer;
        }

        if (maleHitComposer == null)
            maleHitComposer = Resources.Load<ScriptableObject_AnimComposer>(MaleHitComposerPath);

        return maleHitComposer;
    }

    private float GetSkillPlaybackRate(
        SkillDefinitionSO skill,
        ScriptableObject_AnimComposer composer)
    {
        AnimationClip clip = composer != null ? composer.AnimationClip : null;

        if (clip == null)
            return 0f;

        float playbackRate = composer.PlayRate * SkillAnimationSpeed;

        if (skill == null ||
            skill.isCounterSkill ||
            skill.counterActionType != CounterActionType.None)
        {
            return playbackRate;
        }

        float durationScale = Mathf.Clamp(2f - skill.activationSpeed, 0.25f, 2f);

        if (!IsSingleHitMeleeAttack(skill))
            return playbackRate / durationScale;

        float targetDuration = standardSingleHitClipDuration /
                               Mathf.Max(0.01f, SkillAnimationSpeed) *
                               durationScale;

        return clip.length / Mathf.Max(0.01f, targetDuration) * composer.PlayRate;
    }

    private static bool IsSingleHitMeleeAttack(SkillDefinitionSO skill)
    {
        if (skill == null ||
            skill.isCounterSkill ||
            skill.counterActionType != CounterActionType.None ||
            skill.isRangedSkill ||
            skill.type != SkillType.Physical ||
            skill.damageComponents == null)
        {
            return false;
        }

        int hitCount = 0;

        foreach (SkillDamageComponentData component in skill.damageComponents)
        {
            if (component != null)
                hitCount += Mathf.Max(1, component.hitCount);
        }

        return hitCount == 1;
    }

    private static Animator FindPresentationAnimator(Transform visualRoot)
    {
        if (visualRoot == null)
            return null;

        Animator[] animators = visualRoot.GetComponentsInChildren<Animator>(true);

        foreach (Animator candidate in animators)
        {
            if (candidate.gameObject.activeInHierarchy && HasParameter(candidate, LocomotionHash))
                return candidate;
        }

        foreach (Animator candidate in animators)
        {
            if (candidate.gameObject.activeInHierarchy)
                return candidate;
        }

        return animators.Length > 0 ? animators[0] : null;
    }

    private static bool HasParameter(Animator candidate, int parameterHash)
    {
        if (candidate == null)
            return false;

        AnimCoordinatorComponent coordinator = candidate.GetComponent<AnimCoordinatorComponent>();
        if (coordinator != null && coordinator.LocomotionPlayable.IsValid())
        {
            var locomotion = coordinator.LocomotionPlayable;
            for (int i = 0; i < locomotion.GetParameterCount(); i++)
            {
                if (locomotion.GetParameter(i).nameHash == parameterHash)
                    return true;
            }

            return false;
        }

        if (candidate.runtimeAnimatorController == null)
            return false;

        foreach (AnimatorControllerParameter parameter in candidate.parameters)
        {
            if (parameter.nameHash == parameterHash)
                return true;
        }

        return false;
    }
}
