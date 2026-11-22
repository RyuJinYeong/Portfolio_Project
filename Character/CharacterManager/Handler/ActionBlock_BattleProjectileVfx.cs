using System;
using System.Collections.Generic;
using System.Linq;
using Jorjouto.AnimComposerSystem;
using UnityEngine;

[Serializable]
[ActionSubGroup("Battle")]
[BlockColor("#8B5CF6")]
public class ActionBlock_BattleProjectileVfx : ActionBlock_Base
{
    public enum AreaTravel { Fan, Pierce, Falling, Ground }
    public GameObject castVfxPrefab;
    public GameObject projectileModelPrefab;
    public GameObject projectileVfxPrefab;
    public GameObject impactVfxPrefab;
    public bool affectAreaTargets;
    public AreaTravel areaTravel;
    public bool groundImpact;
    public Vector3 impactScale = Vector3.one;
    [Range(0f, 0.8f)] public float releaseFraction;
    [Min(0f)] public float castEffectStartTime;
    [Min(0f)] public float impactEffectStartTime;
    [Min(0.1f)] public float fallHeight = 3f;
    private List<(GameObject root, Transform model, Transform target, Vector3 start, Vector3 spread)> areaProjectiles;
    public bool useOffHand;
    public bool skipCounterSkills = true;
    public Vector3 spawnOffset;
    public Vector3 targetOffset;
    [Min(0f)] public float castForwardOffset;
    [Min(0f)] public float cameraFacingOffset;
    public Vector3 projectileModelScale = Vector3.one;
    public Vector3 projectileModelRotation;
    public Vector3 vfxScale = Vector3.one;
    public Vector3 vfxRotation;
    [Min(0f)] public float arcHeight;
    public bool tumbleModel;
    [Min(0f)] public float effectLifetime = 4f;
    [Range(0f, 1f)] public float embeddedSoundVolume = 0.35f;
    [Range(0f, 1f)] public float embeddedSoundSpatialBlend = 0.85f;

    private BattlePresentationHandler presentation;
    private Transform target;
    private GameObject projectileRoot;
    private Transform projectileModel;
    private Vector3 startPosition;
    private float elapsed;
    private bool launched;
    private bool impactSpawned;

    public override void OnStart(
        GameObject owner,
        float startTime,
        float endTime,
        float rate,
        float startOffset)
    {
        base.OnStart(owner, startTime, endTime, rate, startOffset);

        presentation = owner != null
            ? owner.GetComponentInParent<BattlePresentationHandler>()
            : null;

        if (presentation == null ||
            (skipCounterSkills && presentation.CurrentSkill != null &&
             presentation.CurrentSkill.isCounterSkill))
        {
            return;
        }

        target = presentation.CurrentSkillTarget;
        impactSpawned = false;
        elapsed = startOffset / Mathf.Max(0.01f, Mathf.Abs(rate));

        launched = false;
        startPosition = GetLaunchPosition(owner);
        if (castVfxPrefab != null)
            SpawnEffect(castVfxPrefab, startPosition, owner.transform.rotation, vfxScale, castEffectStartTime);

        if (elapsed >= duration * releaseFraction)
            Launch(owner);
    }

    private Vector3 GetLaunchPosition(GameObject owner)
    {
        Transform origin = ResolveOrigin(owner, useOffHand);
        return ResolveEffectPosition(origin.TransformPoint(spawnOffset) + owner.transform.forward * castForwardOffset);
    }

    private void Launch(GameObject owner)
    {
        launched = true;
        startPosition = GetLaunchPosition(owner);
        var skill = presentation.CurrentSkill;
        int minimum = skill != null && skill.targetArea != SkillTargetArea.Single
            ? Mathf.Clamp(skill.minimumVolleyProjectiles, 1, 8) : 1;
        if (affectAreaTargets || minimum > 1)
        {
            areaProjectiles = new();
            var action = presentation.AreaVfxAction;
            var targets = action != null ? action.GetTargets().Select(c => c.transform).ToList()
                : target != null ? new List<Transform> { target } : new List<Transform>();
            if (action?.skill.deliveryType == SkillDeliveryType.Ground && target != null &&
                !action.GetTargets().Any(c => c.BattleCell == action.targetCell))
                targets.Add(target);
            var combat = owner.GetComponentInParent<CharacterManager>()?.combatHandler;
            var ward = TurnManager.Instance?.defenseTarget;
            if (action?.skill.allowAllyProtection == true && combat?.LastProtectionSucceeded == true &&
                ward != null && combat.LastResolvedTarget != null)
                targets = targets.Select(t => action.CrossesProtection(t.GetComponent<CharacterManager>(), ward, combat.interceptCell)
                    ? combat.LastResolvedTarget.transform : t).ToList();
            if (areaTravel == AreaTravel.Pierce)
                targets = targets.OrderByDescending(t => (ResolveTargetPosition(t) - startPosition).sqrMagnitude).Take(1).ToList();
            if (targets.Count == 0 || areaTravel == AreaTravel.Ground ||
                (projectileVfxPrefab == null && projectileModelPrefab == null)) return;

            int count = Mathf.Max(targets.Count, minimum);
            for (int i = 0; i < count; i++)
            {
                Transform destination = targets[i % targets.Count];
                Vector3 end = ContactPosition(destination);
                float lane = count > 1 ? (2f * i / (count - 1) - 1f) : 0f;
                Vector3 spread = Vector3.zero;
                Vector3 originPosition = startPosition;
                if (areaTravel == AreaTravel.Falling)
                {
                    Vector3 side = Camera.main != null ? Camera.main.transform.right : owner.transform.right;
                    originPosition = end + Vector3.up * fallHeight + side * (lane * 0.85f);
                }
                else if (minimum > 1)
                {
                    // Fan apart in flight and converge on the actual recipients at contact.
                    spread = (owner.transform.right * 0.7f + Vector3.up * 0.35f) * lane;
                }

                var root = CreateProjectile("Battle Area Projectile VFX", originPosition, end, out var model);
                areaProjectiles.Add((root, model, destination, originPosition, spread));
            }
            return;
        }

        if ((projectileModelPrefab == null && projectileVfxPrefab == null) || target == null)
            return;
        projectileRoot = CreateProjectile("Battle Projectile VFX", startPosition, ContactPosition(target), out projectileModel);
    }

    private GameObject CreateProjectile(string name, Vector3 start, Vector3 end, out Transform model)
    {
        var root = new GameObject(name);
        root.transform.position = start;
        Vector3 direction = end - start;
        if (direction.sqrMagnitude > 0.0001f)
            root.transform.rotation = Quaternion.LookRotation(direction, Vector3.up);

        model = null;
        if (projectileModelPrefab != null)
        {
            model = UnityEngine.Object.Instantiate(projectileModelPrefab, root.transform).transform;
            model.localPosition = Vector3.zero;
            model.localRotation = Quaternion.Euler(projectileModelRotation);
            model.localScale = projectileModelScale;
        }
        if (projectileVfxPrefab != null)
        {
            var vfx = UnityEngine.Object.Instantiate(projectileVfxPrefab, root.transform);
            vfx.transform.localPosition = Vector3.zero;
            vfx.transform.localRotation = Quaternion.Euler(vfxRotation);
            vfx.transform.localScale = vfxScale;
            PrepareProjectile(vfx);
        }
        return root;
    }

    public override void OnUpdate(float deltaTime)
    {
        base.OnUpdate(deltaTime);
        if (presentation == null || (skipCounterSkills && presentation.CurrentSkill?.isCounterSkill == true))
            return;
        elapsed = releaseFraction > 0f
            ? (presentation.ComposerTime - startTime) / Mathf.Max(0.01f, Mathf.Abs(rate))
            : elapsed + deltaTime;
        float releaseTime = duration * releaseFraction;
        if (!launched && elapsed < releaseTime) return;
        if (!launched) Launch(Owner);
        float progress = Mathf.InverseLerp(releaseTime, duration, elapsed);
        PositionProjectiles(progress);
        if (tumbleModel)
        {
            if (projectileModel != null) projectileModel.Rotate(Vector3.right, 720f * deltaTime, Space.Self);
            if (areaProjectiles != null)
                foreach (var entry in areaProjectiles)
                    if (entry.model != null) entry.model.Rotate(Vector3.right, 720f * deltaTime, Space.Self);
        }
    }

    private Vector3 ContactPosition(Transform destination)
    {
        Vector3 position = (groundImpact ? destination.position + Vector3.up * 0.03f : ResolveTargetPosition(destination)) + targetOffset;
        return releaseFraction > 0f ? position : ResolveEffectPosition(position);
    }

    private void PositionProjectiles(float progress)
    {
        if (areaProjectiles != null)
            foreach (var entry in areaProjectiles)
                PositionProjectile(entry.root, entry.target, entry.start, progress, entry.spread);
        PositionProjectile(projectileRoot, target, startPosition, progress, Vector3.zero);
    }

    public override void OnFinish()
    {
        CompleteProjectile();
    }

    public override void OnExit()
    {
        if (areaProjectiles != null)
            foreach (var entry in areaProjectiles)
                if (entry.root != null) UnityEngine.Object.Destroy(entry.root);
        areaProjectiles = null;
        if (projectileRoot != null)
            UnityEngine.Object.Destroy(projectileRoot);

        projectileRoot = null;
        projectileModel = null;
        target = null;
        presentation = null;
        base.OnExit();
    }

    public override bool CheckCanStartActionBlock()
    {
        return Owner != null &&
               (castVfxPrefab != null ||
                projectileModelPrefab != null ||
                projectileVfxPrefab != null ||
                impactVfxPrefab != null);
    }

    private void PositionProjectile(GameObject root, Transform destination, Vector3 start, float progress, Vector3 spread)
    {
        if (root == null || destination == null) return;
        Vector3 end = ContactPosition(destination);
        Vector3 position = Vector3.Lerp(start, end, progress);
        position += (Vector3.up * arcHeight + spread) * Mathf.Sin(progress * Mathf.PI);
        root.transform.position = position;
        Vector3 direction = end - position;
        if (direction.sqrMagnitude > 0.0001f)
            root.transform.rotation = Quaternion.LookRotation(direction.normalized, Vector3.up);
    }

    private void CompleteProjectile()
    {
        if (impactSpawned)
            return;

        impactSpawned = true;
        if (presentation == null || (skipCounterSkills && presentation.CurrentSkill?.isCounterSkill == true)) return;
        if (!launched) Launch(Owner);
        PositionProjectiles(1f);
        float linger = releaseFraction > 0f ? Mathf.Max(Time.deltaTime, 0.035f) : 0f;

        if (areaProjectiles != null)
        {
            if (presentation.AreaVfxAction == null && target != null && impactVfxPrefab != null)
            {
                SpawnEffect(impactVfxPrefab, ContactPosition(target), Quaternion.identity, affectAreaTargets ? impactScale : vfxScale, impactEffectStartTime);
            }
            if (areaProjectiles != null)
                foreach (var entry in areaProjectiles)
                    if (entry.root != null) UnityEngine.Object.Destroy(entry.root, linger);
            areaProjectiles = null;
            return;
        }

        var skill = presentation != null ? presentation.CurrentSkill : null;
        var director = BattlePresentationDirector.Instance;
        var combat = presentation != null ? presentation.GetComponentInParent<CharacterManager>()?.combatHandler : null;
        var victim = target != null ? target.GetComponentInParent<CharacterManager>() : null;
        bool evaded = director != null && director.IsPresenting && combat != null && victim != null &&
            combat.LastSuccessfulCounters.TryGetValue(victim, out var counter) &&
            counter != null && counter.counterActionType == CounterActionType.Evade;
        bool usesPhysicalImpact = director != null && director.IsPresenting && skill?.damageComponents != null &&
            skill.damageComponents.Any(c => c != null && c.damageType == SkillType.Physical && c.damageMultiplier > 0f && director.GetPhysicalImpactPrefab(c.attribute) != null) &&
            !skill.damageComponents.Any(c => c != null && c.damageType != SkillType.Physical && c.damageMultiplier > 0f);
        bool resolvedByDirector = releaseFraction > 0f && director?.PresentingAction?.user?.battlePresentationHandler == presentation;
        if (target != null && impactVfxPrefab != null && !usesPhysicalImpact && !evaded && !resolvedByDirector)
        {
            Vector3 impactPosition = ContactPosition(target);
            Vector3 direction = impactPosition - startPosition;
            Quaternion rotation = direction.sqrMagnitude > 0.0001f
                ? Quaternion.LookRotation(direction.normalized, Vector3.up)
                : Quaternion.identity;
            SpawnEffect(impactVfxPrefab, impactPosition, rotation, vfxScale, impactEffectStartTime);
        }

        if (projectileRoot != null)
            UnityEngine.Object.Destroy(projectileRoot, linger);

        projectileRoot = null;
        projectileModel = null;
    }

    private GameObject SpawnEffect(
        GameObject prefab,
        Vector3 position,
        Quaternion rotation,
        Vector3 scale,
        float effectStartTime = 0f)
    {
        GameObject effect = UnityEngine.Object.Instantiate(prefab, position, rotation);
        effect.transform.localScale = scale;
        PrepareEffect(effect);
        if (effectStartTime > 0f)
        {
            var particles = effect.GetComponentsInChildren<ParticleSystem>(true);
            foreach (var particle in particles)
                particle.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            foreach (var particle in particles)
            {
                if (!particle.gameObject.activeInHierarchy) continue;
                particle.Simulate(effectStartTime, false, true, true);
                particle.Play(false);
            }
        }
        UnityEngine.Object.Destroy(effect, Mathf.Max(0.1f, effectLifetime));
        return effect;
    }

    internal void PlayResolvedImpacts(IReadOnlyList<CharacterManager> targets, Vector3 origin, SkillQueueData action = null)
    {
        if (impactVfxPrefab == null || targets == null) return;
        if (action?.skill.aimType == SkillAimType.Tile && action.skill.deliveryType == SkillDeliveryType.Ground &&
            SpawnPointManager.Instance?.TryCellPosition(action.targetCell, out var groundPosition) == true)
            SpawnEffect(impactVfxPrefab, groundPosition, Quaternion.identity, affectAreaTargets ? impactScale : vfxScale, impactEffectStartTime);
        foreach (var victim in targets.Where(t => t != null).Distinct())
        {
            if (action?.skill.aimType == SkillAimType.Tile && action.skill.deliveryType == SkillDeliveryType.Ground && victim.BattleCell == action.targetCell) continue;
            Vector3 position = ContactPosition(victim.transform);
            Vector3 direction = position - origin;
            Quaternion rotation = groundImpact || direction.sqrMagnitude < 0.0001f
                ? Quaternion.identity : Quaternion.LookRotation(direction.normalized);
            SpawnEffect(impactVfxPrefab, position, rotation, affectAreaTargets ? impactScale : vfxScale, impactEffectStartTime);
        }
    }

    private Vector3 ResolveEffectPosition(Vector3 position)
    {
        if (cameraFacingOffset <= 0f) return position;
        var camera = Camera.main;
        if (camera == null) return position;
        Vector3 towardsCamera = camera.orthographic ? -camera.transform.forward : camera.transform.position - position;
        towardsCamera.y = 0f;
        return position + towardsCamera.normalized * cameraFacingOffset;
    }

    private void PrepareProjectile(GameObject visual)
    {
        PrepareEffect(visual);
        if (releaseFraction <= 0f) return;
        foreach (var collider in visual.GetComponentsInChildren<Collider>(true))
            collider.enabled = false;
        foreach (var body in visual.GetComponentsInChildren<Rigidbody>(true))
        {
            body.isKinematic = true;
            body.detectCollisions = false;
        }
        foreach (var particle in visual.GetComponentsInChildren<ParticleSystem>(true))
        {
            // The pack authors the projectile head as a burst in world space.
            if (!particle.name.Contains("Projectile") && particle.name != "PS_VFX_Base") continue;
            var main = particle.main;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
        }
    }

    private void PrepareEffect(GameObject effect)
    {
        if (effect == null)
            return;

        foreach (MonoBehaviour behaviour in effect.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (behaviour != null && behaviour.GetType().Name == "MagicAttacks_Projectile")
                behaviour.enabled = false;
        }

        foreach (AudioSource source in effect.GetComponentsInChildren<AudioSource>(true))
        {
            source.volume *= embeddedSoundVolume;
            source.spatialBlend = embeddedSoundSpatialBlend;
            source.dopplerLevel = 0f;
        }
    }

    private static Transform ResolveOrigin(GameObject owner, bool offHand)
    {
        Animator animator = owner != null ? owner.GetComponent<Animator>() : null;
        if (animator == null && owner != null)
            animator = owner.GetComponentInChildren<Animator>();

        if (animator != null && animator.isHuman)
        {
            Transform hand = animator.GetBoneTransform(
                offHand ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            if (hand != null)
                return hand;
        }

        return owner != null ? owner.transform : null;
    }

    internal static Vector3 ResolveTargetPosition(Transform targetTransform)
    {
        if (targetTransform == null)
            return Vector3.zero;

        Animator animator = targetTransform.GetComponentInChildren<Animator>();
        if (animator != null && animator.isHuman)
        {
            Transform chest = animator.GetBoneTransform(HumanBodyBones.Chest);
            if (chest != null)
                return chest.position;
        }

        CharacterController controller = targetTransform.GetComponentInChildren<CharacterController>();
        if (controller != null && controller.enabled)
            return controller.bounds.center;

        Collider collider = targetTransform.GetComponentInChildren<Collider>();
        if (collider != null && collider.enabled && !collider.isTrigger) return collider.bounds.center;
        var skin = targetTransform.GetComponentInChildren<SkinnedMeshRenderer>();
        return skin != null ? skin.bounds.center : targetTransform.position + Vector3.up;
    }
}
