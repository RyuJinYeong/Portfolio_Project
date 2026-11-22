using System;
using System.Collections.Generic;
using System.Collections;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Jorjouto.AnimComposerSystem;

public class TestSceneManager : MonoBehaviour
{
    [Serializable]
    public class Motion
    {
        public string label;
        public AnimationClip clip;
        public SkillDefinitionSO skill;
        public ScriptableObject_AnimComposer composer;
        public WeaponDefinitionSO weapon, subWeapon;
    }

    [Serializable]
    public class Model
    {
        public string label;
        public GameObject instance;
        public Animator animator;
        public BattlePresentationHandler presentation;
        public bool playerSkills;
        public List<Motion> motions = new();
    }

    [Serializable]
    public class Panel
    {
        public string label;
        public GameObject source;
        public string sourcePath, sourceHierarchy;
        public int variant;
        public float previewScale = 0.72f;
        public GameObject instance;
    }

    public List<Model> models = new();
    public List<Panel> panels = new();
    public Camera previewCamera;
    public Transform target;
    public BattlePresentationHandler targetPresentation;
    public GameObject capsuleTarget;
    public TMP_Dropdown motionDropdown;
    public GameObject contactMarker;
    public ParticleSystem impactPreview;
    public GameObject animationControls;
    public GameObject uiControls;
    public GameObject previewUIRoot;
    public TMP_Text modelLabel, motionLabel, timeLabel, infoLabel, panelLabel, speedLabel, distanceLabel;
    public TMP_Text playLabel, loopLabel, sequenceLabel, effectLabel;
    public Slider timeline, contactSlider, speedSlider, distanceSlider;
    public Button skillButton;
    public RectTransform contactTick;
    public GameObject viewControls;
    public Slider uiZoomSlider;
    public bool loop = true;
    public bool sequence;
    public bool showEffect = true;
    [Range(0.05f, 2f)] public float speed = 1f;
    [Range(0, 1)] public float contactNormalized = 0.5f;
    public int modelIndex, motionIndex, panelIndex;

    bool playing = true, uiMode, skillPlaying;
    float cursor, holdUntil, flashUntil, skillStarted, skillContact;
    bool skillHit;
    RuntimeAnimComposer skillPreviewComposer;
    readonly List<(RuntimeAnimComposer composer, float time, bool authoredImpact)> skillContacts = new();
    int nextSkillContact;
    bool repeatSkill, hasAuthoredContacts;
    float repeatAt;
    readonly List<GameObject> previewEffects = new();
    readonly HashSet<RuntimeAnimComposer> observedComposers = new();
    readonly Dictionary<Transform, (Vector3 position, Quaternion rotation, Vector3 scale)> restPose = new();
    public Motion SelectedMotion => models.Count == 0 || models[modelIndex].motions.Count == 0 ? null : models[modelIndex].motions[motionIndex];

    void Start()
    {
        foreach (var model in models)
            foreach (var bone in model.instance.GetComponentsInChildren<Transform>(true))
                restPose[bone] = (bone.localPosition, bone.localRotation, bone.localScale);
        foreach (var model in models.Where(m => m.playerSkills))
            model.instance.GetComponent<CharacterManager>().character = new CharacterData { customizationData = new CustomizationData() };
        SelectModel(modelIndex);
        SetCamera(1);
        SetDistance(distanceSlider.value);
        SetMode(false);
    }

    void Update()
    {
        if (uiMode || SelectedMotion?.clip == null) return;
        if (repeatSkill && Time.unscaledTime >= repeatAt)
        {
            repeatSkill = false;
            if (loop) PlaySkillPreview();
        }
        if (skillPlaying)
        {
            var coordinator = models[modelIndex].animator.GetComponent<AnimCoordinatorComponent>();
            if (coordinator != null)
                foreach (var layer in coordinator.LayersAndActiveAnimComposers)
                    foreach (var runtime in layer.ActiveComposers)
                    {
                        if (!runtime.IsPlaying || observedComposers.Contains(runtime)) continue;
                        if (runtime.SourceAnimComposer != (SelectedMotion.composer ?? SelectedMotion.skill.composer) &&
                            !SelectedMotion.skill.followUpComposers.Contains(runtime.SourceAnimComposer)) continue;
                        observedComposers.Add(runtime);
                        skillPreviewComposer = runtime;
                        bool projectileContact = false;
                        foreach (var block in runtime.ActionBlocks)
                            if (block != null && !block.IsDisabled && block.Action is ActionBlock_BattleProjectileVfx projectile)
                            {
                                skillContacts.Add((runtime, block.EndTime, projectile.impactVfxPrefab != null));
                                projectileContact = true;
                            }
                        if (!projectileContact)
                            foreach (var block in runtime.ActionBlocks)
                                if (block != null && !block.IsDisabled && block.Action?.CustomName == "Melee Impact")
                                    skillContacts.Add((runtime, block.StartTime, false));
                    }
            if (skillPreviewComposer != null)
            {
                timeline.SetValueWithoutNotify(skillPreviewComposer.ElapsedTime / Mathf.Max(.001f, skillPreviewComposer.AnimationLength));
                timeLabel.text = $"스킬 연출 {Time.time - skillStarted:F2}s / {skillPreviewComposer.SourceAnimComposer.name}";
            }
            for (int i = 0; i < skillContacts.Count;)
            {
                var contact = skillContacts[i];
                if (contact.composer.ElapsedTime >= contact.time)
                {
                    nextSkillContact++;
                    Contact(contact.authoredImpact);
                    skillContacts.RemoveAt(i);
                }
                else i++;
            }
            if (!hasAuthoredContacts && !skillHit && Time.time - skillStarted >= skillContact) { skillHit = true; Contact(); }
            if (!models[modelIndex].presentation.IsPlayingSkill)
            {
                StopSkillPreview(); playing = false;
                repeatSkill = loop; repeatAt = Time.unscaledTime + 1.5f;
            }
        }
        else if (playing && Time.unscaledTime >= holdUntil)
        {
            float before = cursor;
            cursor = Mathf.Min(SelectedMotion.clip.length, cursor + Time.unscaledDeltaTime * speed);
            float hit = contactNormalized * SelectedMotion.clip.length;
            if ((before < hit && cursor >= hit) || (before == 0 && hit == 0)) Contact();
            Sample();
            if (cursor >= SelectedMotion.clip.length)
            {
                if (sequence) { NextMotion(1); holdUntil = Time.unscaledTime + 0.6f; }
                else if (loop) { cursor = 0; holdUntil = Time.unscaledTime + 0.6f; }
                else playing = false;
            }
        }
        contactMarker.SetActive(Time.unscaledTime < flashUntil);
        playLabel.text = playing ? "일시정지" : "재생";
    }

    void OnDisable() { StopSkillPreview(); }

    public void NextModel(int delta) => SelectModel((modelIndex + delta + models.Count) % models.Count);

    void SelectModel(int index)
    {
        StopSkillPreview();
        foreach (var model in models) model.instance.SetActive(false);
        modelIndex = index;
        models[modelIndex].instance.SetActive(!uiMode);
        models[modelIndex].animator.enabled = false;
        motionIndex = 0;
        if (motionDropdown != null)
        {
            motionDropdown.ClearOptions();
            motionDropdown.AddOptions(models[modelIndex].motions.Select(m => m.label).ToList());
        }
        if (targetPresentation != null)
        {
            targetPresentation.gameObject.SetActive(!uiMode && models[modelIndex].playerSkills);
            if (Application.isPlaying && models[modelIndex].playerSkills) targetPresentation.BindVisual(targetPresentation.transform);
        }
        if (capsuleTarget != null) capsuleTarget.SetActive(!models[modelIndex].playerSkills);
        SelectMotion();
    }

    public void NextMotion(int delta)
    {
        int count = models[modelIndex].motions.Count;
        int next = motionIndex + delta;
        if (sequence && next >= count) { NextModel(1); return; }
        motionIndex = (next + count) % count;
        SelectMotion();
    }

    public void SelectMotionAt(int index)
    {
        if (index < 0 || index >= models[modelIndex].motions.Count) return;
        motionIndex = index;
        SelectMotion();
    }

    void SelectMotion()
    {
        StopSkillPreview();
        foreach (var effect in previewEffects) if (effect != null) Destroy(effect);
        previewEffects.Clear();
        foreach (var bone in models[modelIndex].instance.GetComponentsInChildren<Transform>(true))
            if (restPose.TryGetValue(bone, out var pose))
            {
                bone.SetLocalPositionAndRotation(pose.position, pose.rotation);
                bone.localScale = pose.scale;
            }
        cursor = 0;
        holdUntil = 0;
        flashUntil = 0;
        impactPreview.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var motion = SelectedMotion;
        if (motionDropdown != null) motionDropdown.SetValueWithoutNotify(motionIndex);
        if (Application.isPlaying && models[modelIndex].playerSkills)
        {
            var owner = models[modelIndex].instance.GetComponent<CharacterManager>();
            owner.character ??= new CharacterData { customizationData = new CustomizationData() };
            owner.character.EquipmentSlots ??= new EquipmentSlotData();
            owner.character.EquipmentSlots.weaponUid = motion.weapon != null ? motion.weapon.uid : 0;
            owner.character.EquipmentSlots.weaponInstanceId = null;
            owner.character.EquipmentSlots.subWeaponUid = motion.subWeapon != null ? motion.subWeapon.uid : 0;
            owner.character.EquipmentSlots.subWeaponInstanceId = null;
            var customization = owner.GetComponent<CharacterCustomization>();
            customization.ApplyCustomization(owner.character);
            customization.UpdateWeaponAppearance(owner.character);
        }
        modelLabel.text = $"{modelIndex + 1}/{models.Count}  {models[modelIndex].label}";
        motionLabel.text = $"{motionIndex + 1}/{models[modelIndex].motions.Count}  {motion.label}";
        contactNormalized = 0.5f;
        string markers = "";
        bool first = true;
        var composer = motion.composer != null ? motion.composer : motion.skill?.composer;
        var projectileBlock = composer?.Tracks?.Where(t => t?.ActionBlocks != null).SelectMany(t => t.ActionBlocks)
            .FirstOrDefault(b => b != null && !b.IsDisabled && b.Action is ActionBlock_BattleProjectileVfx);
        if (projectileBlock != null)
        { contactNormalized = Mathf.Clamp01(projectileBlock.EndTime / motion.clip.length); first = false; }
        if (composer?.Tracks != null)
            foreach (var track in composer.Tracks)
            {
                if (track?.ActionBlocks == null) continue;
                foreach (var block in track.ActionBlocks)
                {
                    if (block == null || block.IsDisabled || block.Action == null) continue;
                    markers += block.Action is ActionBlock_BattleProjectileVfx
                        ? $"\n{block.Action.CustomName}: 도착 {block.EndTime:F3}s"
                        : $"\n{block.Action.CustomName}: {block.StartTime:F3}s";
                    if (first && block.Action.CustomName == "Melee Impact")
                    { contactNormalized = Mathf.Clamp01(block.StartTime / motion.clip.length); first = false; }
                }
            }
        infoLabel.text = (motion.skill == null ? "미연결 원본 모션 · 기준점은 임시값" : $"연결 스킬: {motion.skill.skillName}{markers}") +
            "\n노란 기준점은 접촉 분석용입니다. 실제 피해 판정은 실행하지 않습니다.";
        skillButton.interactable = motion.skill != null;
        contactSlider.SetValueWithoutNotify(contactNormalized);
        Sample();
    }

    void Sample()
    {
        var motion = SelectedMotion;
        if (motion?.clip == null) return;
        var model = models[modelIndex];
        var p = model.instance.transform.localPosition;
        var r = model.instance.transform.localRotation;
        motion.clip.SampleAnimation(model.animator.gameObject, cursor);
        model.instance.transform.SetLocalPositionAndRotation(p, r);
        timeline.SetValueWithoutNotify(cursor / Mathf.Max(0.001f, motion.clip.length));
        contactTick.anchorMin = contactTick.anchorMax = new Vector2(contactNormalized, 0.5f);
        timeLabel.text = $"{cursor:F3} / {motion.clip.length:F3}s  |  프레임 {Mathf.RoundToInt(cursor * motion.clip.frameRate)} / {Mathf.RoundToInt(motion.clip.length * motion.clip.frameRate)}\n기준점 {contactNormalized * motion.clip.length:F3}s ({contactNormalized:P0})";
    }

    public void TogglePlay() { StopSkillPreview(); playing = !playing; if (playing && cursor >= SelectedMotion.clip.length) cursor = 0; holdUntil = 0; }
    public void Restart() { StopSkillPreview(); cursor = 0; holdUntil = 0; playing = true; Sample(); }
    public void Seek(float normalized) { StopSkillPreview(); playing = false; cursor = normalized * SelectedMotion.clip.length; Sample(); }
    public void Step(int direction) { Seek(Mathf.Clamp01((cursor + direction / Mathf.Max(1, SelectedMotion.clip.frameRate)) / SelectedMotion.clip.length)); }
    public void SetContact(float normalized) { StopSkillPreview(); playing = false; contactNormalized = normalized; Sample(); }
    public void MarkContact()
    {
        if (SelectedMotion?.clip == null) return;
        if (skillPlaying && skillPreviewComposer != null)
        {
            if (skillPreviewComposer.SourceAnimComposer != (SelectedMotion.composer ?? SelectedMotion.skill?.composer))
            { infoLabel.text = "다른 연속 모션이 재생 중입니다. 목록에서 해당 타격 모션을 선택한 뒤 시점을 지정하세요."; return; }
            cursor = Mathf.Clamp(skillPreviewComposer.ElapsedTime, 0f, SelectedMotion.clip.length);
        }
        float normalized = cursor / SelectedMotion.clip.length;
        SetContact(normalized);
        contactSlider.SetValueWithoutNotify(normalized);
    }
    public void SetSpeed(float value) { speed = value; speedLabel.text = $"모션 속도 {speed:F2}x"; }
    public void ToggleLoop() { loop = !loop; loopLabel.text = "반복 " + (loop ? "ON" : "OFF"); }
    public void ToggleSequence() { sequence = !sequence; sequenceLabel.text = "모션 순차 " + (sequence ? "ON" : "OFF"); }
    public void ToggleEffect() { showEffect = !showEffect; effectLabel.text = "접촉 표시 " + (showEffect ? "ON" : "OFF"); if (!showEffect) impactPreview.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear); }
    public void SetDistance(float distance) { target.localPosition = new Vector3(0, 0, distance); distanceLabel.text = $"대상 거리 {distance:F2}m"; }
    public void SetCamera(int view)
    {
        var focus = new Vector3(0, 1.2f, 1);
        var offset = view == 0 ? new Vector3(0, 1, 7) : view == 1 ? new Vector3(7, 1.5f, 1) : new Vector3(5, 3.5f, 6);
        previewCamera.transform.position = focus + offset;
        previewCamera.transform.LookAt(focus);
    }

    void Contact(bool authoredImpact = false)
    {
        if (skillPlaying && models[modelIndex].playerSkills)
        {
            if (targetPresentation != null) targetPresentation.PlayHit();
            if (!authoredImpact)
                StartCoroutine(PlayPhysicalHitPreview(SelectedMotion.skill, nextSkillContact + skillContacts.Count > 2));
            return;
        }
        flashUntil = Time.unscaledTime + 0.12f;
        if (showEffect) { impactPreview.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear); impactPreview.Play(true); }
    }

    public void PlaySkillPreview()
    {
        if (SelectedMotion?.skill == null) return;
        StopSkillPreview();
        playing = false;
        var model = models[modelIndex];
        model.animator.enabled = true;
        var coordinator = model.animator.GetComponent<AnimCoordinatorComponent>();
        if (coordinator != null) coordinator.enabled = true;
        model.presentation.BindVisual(model.instance.transform);
        skillContact = model.presentation.GetSkillContactLeadTime(SelectedMotion.skill);
        skillStarted = Time.time;
        skillHit = false;
        skillPlaying = true;
        model.presentation.PlaySkill(SelectedMotion.skill, targetPresentation != null && model.playerSkills ? targetPresentation.transform : target);
        skillContacts.Clear(); nextSkillContact = 0; skillPreviewComposer = null;
        observedComposers.Clear();
        var composers = new List<ScriptableObject_AnimComposer> { SelectedMotion.composer ?? SelectedMotion.skill.composer };
        composers.AddRange(SelectedMotion.skill.followUpComposers);
        hasAuthoredContacts = composers.Where(c => c?.Tracks != null).SelectMany(c => c.Tracks)
            .Where(t => t?.ActionBlocks != null).SelectMany(t => t.ActionBlocks)
            .Any(b => b != null && !b.IsDisabled && (b.Action is ActionBlock_BattleProjectileVfx || b.Action?.CustomName == "Melee Impact"));
        infoLabel.text = $"{SelectedMotion.skill.skillName} · 기존 스킬 연출 경로 재생\n원본 속도 슬라이더는 이 모드에 적용되지 않습니다.\n피해·보상 처리 없음 / 접촉 예상 {skillContact:F3}s";
        if (skillContacts.Count > 1)
            infoLabel.text += $" / 타격 기준점 {skillContacts.Count}회";
    }

    IEnumerator PlayPhysicalHitPreview(SkillDefinitionSO skill, bool separateContacts)
    {
        previewEffects.RemoveAll(effect => effect == null);
        foreach (var component in skill.damageComponents)
        {
            if (component == null || component.damageType != SkillType.Physical || component.damageMultiplier <= 0) continue;
            var kind = component.attribute == SkillAttribute.Slash ? "Slash" : component.attribute == SkillAttribute.Pierce ? "Pierce" : "Blunt";
            var prefab = Resources.Load<GameObject>("CombatPresentation/VFX_Physical_" + kind);
            if (prefab == null) continue;
            int count = separateContacts ? 1 : Mathf.Max(1, component.hitCount);
            for (int hit = 0; hit < count; hit++)
            {
                var position = ActionBlock_BattleProjectileVfx.ResolveTargetPosition(targetPresentation.transform);
                var effect = Instantiate(prefab, position, Quaternion.LookRotation(position - models[modelIndex].instance.transform.position));
                previewEffects.Add(effect);
                foreach (var audio in effect.GetComponentsInChildren<AudioSource>(true)) audio.mute = true;
                var particles = effect.GetComponentsInChildren<ParticleSystem>(true);
                foreach (var particle in particles) particle.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                foreach (var particle in particles)
                    if (particle.gameObject.activeInHierarchy)
                    { particle.Simulate(kind == "Slash" ? .1f : .033f, false, true, true); particle.Play(false); }
                Destroy(effect, 2f);
                if (hit + 1 < count) yield return new WaitForSeconds(.07f);
            }
        }
    }

    void StopSkillPreview()
    {
        repeatSkill = false;
        StopAllCoroutines();
        if (!skillPlaying || models.Count == 0) return;
        var model = models[modelIndex];
        if (model.presentation != null) model.presentation.StopSkill();
        if (model.animator != null) model.animator.enabled = false;
        var coordinator = model.animator != null ? model.animator.GetComponent<AnimCoordinatorComponent>() : null;
        if (coordinator != null) coordinator.enabled = false;
        skillPlaying = false;
        skillPreviewComposer = null;
        skillContacts.Clear();
    }

    public void SetMode(bool showUI)
    {
        StopSkillPreview();
        impactPreview.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        flashUntil = 0; contactMarker.SetActive(false);
        uiMode = showUI;
        animationControls.SetActive(!showUI);
        uiControls.SetActive(showUI);
        if (viewControls != null) viewControls.SetActive(!showUI);
        previewUIRoot.SetActive(showUI);
        foreach (var model in models) model.instance.SetActive(!showUI && model == models[modelIndex]);
        target.gameObject.SetActive(!showUI);
        if (showUI) SelectPanel(0); else Sample();
    }

    public void SetUIZoom(float value)
    {
        if (panels.Count > 0) panels[panelIndex].instance.transform.localScale = Vector3.one * panels[panelIndex].previewScale * value;
    }

    public void SelectPanelAt(int index) => SelectPanel(index - panelIndex);

    public void SelectPanel(int delta)
    {
        if (panels.Count == 0) return;
        panelIndex = (panelIndex + delta + panels.Count) % panels.Count;
        for (int i = 0; i < panels.Count; i++)
        {
            bool visible = uiMode && i == panelIndex;
            if (panels[i].instance.activeSelf != visible) panels[i].instance.SetActive(visible);
        }
        if (uiZoomSlider != null) uiZoomSlider.SetValueWithoutNotify(1);
        SetUIZoom(1);
        panelLabel.text = $"{panelIndex + 1}/{panels.Count}  {panels[panelIndex].label}\n샘플 상태 · 실제 게임 처리 없음\n{panels[panelIndex].sourceHierarchy}";
    }

    public void SelectSource()
    {
#if UNITY_EDITOR
        UnityEngine.Object source = uiMode ? panels[panelIndex].source : SelectedMotion.composer ?? SelectedMotion.skill?.composer;
        if (uiMode && source == null) source = UnityEditor.AssetDatabase.LoadMainAssetAtPath(panels[panelIndex].sourcePath);
        if (source == null && !uiMode) source = SelectedMotion?.clip;
        UnityEditor.Selection.activeObject = source;
        UnityEditor.EditorGUIUtility.PingObject(source);
#endif
    }

    public void SaveContact()
    {
#if UNITY_EDITOR
        var motion = SelectedMotion;
        var composer = motion?.composer ?? motion?.skill?.composer;
        if (composer?.AnimationClip == null || motion?.clip == null || motion.skill == null)
        { infoLabel.text = "연결된 스킬이 없어 저장할 수 없습니다. 기준점은 임시 분석에만 사용됩니다."; return; }
        var allBlocks = composer.Tracks?.Where(t => t?.ActionBlocks != null).SelectMany(t => t.ActionBlocks)
            .Where(b => b != null && !b.IsDisabled && b.Action != null).ToList() ?? new List<ActionBlockData>();
        var blocks = allBlocks.Where(b => b.Action is ActionBlock_BattleProjectileVfx).ToList();
        bool projectile = blocks.Count > 0;
        if (!projectile) blocks = allBlocks.Where(b => b.Action.CustomName == "Melee Impact").ToList();
        if (blocks.Count > 1) { infoLabel.text = "여러 타격 지점이 있습니다. Composer에서 각 타격을 개별 편집하세요."; return; }
        if (blocks.Count == 0 && motion.skill.followUpComposers != null && motion.skill.followUpComposers.Count > 0 &&
            composer != motion.skill.followUpComposers.Last())
        { infoLabel.text = "현재는 준비 모션입니다. 스킬 목록에서 해당 스킬의 타격 모션을 선택하세요."; return; }
        float frame = 1f / Mathf.Max(1f, motion.clip.frameRate);
        float time = Mathf.Clamp(contactNormalized * motion.clip.length, 0f, Mathf.Max(0f, motion.clip.length - frame));
        if (projectile)
        {
            if (blocks[0].StartTime + frame > motion.clip.length)
            { infoLabel.text = "투사체 도착 구간이 모션 밖에 있습니다. Composer에서 도착 시점을 편집하세요."; return; }
            time = Mathf.Clamp(contactNormalized * motion.clip.length, blocks[0].StartTime + frame, motion.clip.length);
        }
        string previous = blocks.Count == 0 ? "타격 표시 추가" : $"{(projectile ? blocks[0].EndTime : blocks[0].StartTime):F3}s";
        if (!UnityEditor.EditorUtility.DisplayDialog("타격 기준점 저장", $"{composer.name}\n{previous} → {time:F3}s\n선택한 모션의 Composer SO에 저장합니다. 이 Composer를 공유하는 스킬에도 적용됩니다.", "저장", "취소")) return;
        StopSkillPreview();
        UnityEditor.Undo.RecordObject(composer, "Change skill contact time");
        if (blocks.Count == 0)
        {
            composer.Tracks ??= new List<AnimationTrack>();
            var track = new AnimationTrack();
            var marker = new ActionBlockData { Action = new Jorjouto.AnimComposerSystem.Sample.ActionBlock_PlaySoundSpatial
                { CustomName = "Melee Impact", SoundsToPlay = Array.Empty<AudioClip>() } };
            track.ActionBlocks.Add(marker); composer.Tracks.Add(track); blocks.Add(marker);
        }
        if (projectile) blocks[0].EndTime = time;
        else
        {
            float width = Mathf.Max(frame, blocks[0].EndTime - blocks[0].StartTime);
            blocks[0].StartTime = time;
            blocks[0].EndTime = Mathf.Min(motion.clip.length, time + width);
        }
        blocks[0].StartFrame = Mathf.RoundToInt(blocks[0].StartTime * motion.clip.frameRate);
        blocks[0].EndFrame = Mathf.RoundToInt(blocks[0].EndTime * motion.clip.frameRate);
        composer.BlendOutOffset = Mathf.Max(composer.BlendOutOffset,
            blocks[0].EndTime + frame - motion.clip.length + composer.BlendOutTime);
        UnityEditor.EditorUtility.SetDirty(composer);
        UnityEditor.AssetDatabase.SaveAssetIfDirty(composer);
        contactNormalized = time / motion.clip.length;
        contactSlider.SetValueWithoutNotify(contactNormalized);
        Sample();
        infoLabel.text = $"{composer.name} · 타격 기준점 {time:F3}s 저장 완료";
#endif
    }
}
