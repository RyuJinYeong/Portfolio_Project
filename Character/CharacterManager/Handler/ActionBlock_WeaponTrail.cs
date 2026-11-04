using System;
using INab.Common;
using Jorjouto.AnimComposerSystem;
using UnityEngine;

[Serializable]
[ActionSubGroup("Battle")]
[BlockColor("#79C9D8")]
public class ActionBlock_WeaponTrail : ActionBlock_Base
{
    public string trailName = "Sword_001";
    public bool useOffHand;
    [Min(0f)] public float fadeInDuration = 0.03f;
    [Min(0f)] public float fadeOutDuration = 0.05f;
    [Min(0.01f)] public float trailLifetime = 0.12f;

    private WeaponTrailEffect activeTrail;
    private bool finished;

    public override void OnStart(GameObject owner, float startTime, float endTime, float rate, float startOffset)
    {
        base.OnStart(owner, startTime, endTime, rate, startOffset);
        activeTrail = null;
        finished = false;

        BattlePresentationHandler presentation = owner.GetComponentInParent<BattlePresentationHandler>();
        if (presentation == null)
            return;

        foreach (WeaponTrailEffect trail in presentation.GetComponentsInChildren<WeaponTrailEffect>(true))
        {
            if (trail.trailName != trailName)
                continue;

            if (trail.vfxComponent == null || !BindToEquippedWeapon(presentation, trail) ||
                !trail.isActiveAndEnabled)
                continue;

            activeTrail = trail;
            activeTrail.vfxComponent.Reinit();
            activeTrail.StartTrailWithLength(fadeInDuration / rate, trailLifetime / rate);
            break;
        }
    }

    public override void OnFinish()
    {
        finished = true;
        if (activeTrail != null && activeTrail.gameObject.activeInHierarchy)
            activeTrail.StopTrail(fadeOutDuration / rate);
    }

    public override void OnExit()
    {
        if (activeTrail != null && (!finished || !activeTrail.gameObject.activeInHierarchy))
        {
            if (activeTrail.gameObject.activeInHierarchy)
                activeTrail.StopTrail(0f);
            else
            {
                activeTrail.SetProperty_EffectActive(false);
                activeTrail.SetProperty_EffectAlive(0f);
                activeTrail.SendStopEvent();
                activeTrail.currentEffectState = WeaponTrailEffect.EffectState.Off;
            }
            activeTrail.vfxComponent.Reinit();
        }

        activeTrail = null;
        base.OnExit();
    }

    private bool BindToEquippedWeapon(
        BattlePresentationHandler presentation,
        WeaponTrailEffect trail)
    {
        CharacterManager manager = presentation.GetComponentInParent<CharacterManager>();
        CharacterCustomization customization =
            presentation.GetComponentInChildren<CharacterCustomization>(true);

        if (manager == null || manager.character == null ||
            customization == null || customization.weaponRoot == null)
            return false;

        bool bindOffHand = useOffHand || presentation.CurrentSkillUsesOffHand;
        EquipmentRuntimeData equipment = bindOffHand
            ? manager.character.GetSubWeaponRuntime()
            : manager.character.GetMainWeaponRuntime();

        if (equipment == null || string.IsNullOrEmpty(equipment.visualKey))
            return false;

        Transform weaponVisual = FindChildRecursive(
            customization.weaponRoot,
            equipment.visualKey);

        if (weaponVisual == null && !bindOffHand &&
            equipment.definition is WeaponDefinitionSO weapon &&
            weapon.weaponType == WeaponType.Hammer && weapon.weaponTags != null &&
            weapon.weaponTags.Contains(WeaponTag.TwoHanded) && customization.twoHandedWeapons != null)
        {
            foreach (GameObject model in customization.twoHandedWeapons)
            {
                if (model != null && model.activeInHierarchy && model.name.Contains("Hammer"))
                {
                    weaponVisual = model.transform;
                    break;
                }
            }
        }

        if (weaponVisual == null || !weaponVisual.gameObject.activeInHierarchy)
            return false;

        trail.transform.SetParent(weaponVisual, false);
        trail.transform.localPosition = Vector3.zero;
        trail.transform.localRotation = Quaternion.identity;
        trail.transform.localScale = Vector3.one;
        trail.weaponMountTransform = weaponVisual;
        if (!FitTrailToWeapon(trail, weaponVisual))
            return false;

        trail.gameObject.SetActive(true);
        return true;
    }

    private Transform FindChildRecursive(Transform root, string targetName)
    {
        if (root.name == targetName)
            return root;

        for (int i = 0; i < root.childCount; i++)
        {
            Transform found = FindChildRecursive(root.GetChild(i), targetName);
            if (found != null)
                return found;
        }

        return null;
    }

    private bool FitTrailToWeapon(WeaponTrailEffect trail, Transform weaponVisual)
    {
        Transform start = weaponVisual.Find("TrailStart");
        Transform end = weaponVisual.Find("TrailEnd");
        if (start == null || end == null || trail.lineBottomTransform == null ||
            trail.lineTipTransform == null || (end.position - start.position).sqrMagnitude < 0.000001f)
            return false;

        trail.lineBottomTransform.position = start.position;
        trail.lineTipTransform.position = end.position;
        return true;
    }
}
