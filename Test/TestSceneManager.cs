using System;
using System.Collections.Generic;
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
    }

    [Serializable]
    public class Model
    {
        public string label;
        public GameObject instance;
        public Animator animator;
        public BattlePresentationHandler presentation;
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
    readonly List<float> skillContacts = new();
    int nextSkillContact;
    readonly Dictionary<Transform, (Vector3 position, Quaternion rotation, Vector3 scale)> restPose = new();
    public Motion SelectedMotion => models.Count == 0 || models[modelIndex].motions.Count == 0 ? null : models[modelIndex].motions[motionIndex];

    void Start()
    {
        foreach (var model in models)
            foreach (var bone in model.instance.GetComponentsInChildren<Transform>(true))
                restPose[bone] = (bone.localPosition, bone.localRotation, bone.localScale);
        SelectModel(0);
        SetCamera(1);
        SetDistance(distanceSlider.value);
        SetMode(false);
    }

    void Update()
    {
        if (uiMode || SelectedMotion?.clip == null) return;
        if (skillPlaying)
        {
            if (skillPreviewComposer != null && skillContacts.Count > 0)
            {
                while (nextSkillContact < skillContacts.Count &&
                       skillPreviewComposer.ElapsedTime >= skillContacts[nextSkillContact])
                {
                    nextSkillContact++;
                    Contact();
                }
            }
            else if (!skillHit && Time.time - skillStarted >= skillContact) { skillHit = true; Contact(); }
            if (!models[modelIndex].presentation.IsPlayingSkill) { StopSkillPreview(); playing = false; Sample(); }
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

    void SelectMotion()
    {
        StopSkillPreview();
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
        modelLabel.text = $"{modelIndex + 1}/{models.Count}  {models[modelIndex].label}";
        motionLabel.text = $"{motionIndex + 1}/{models[modelIndex].motions.Count}  {motion.label}";
        contactNormalized = 0.5f;
        string markers = "";
        bool first = true;
        var composer = motion.skill?.composer;
        if (composer?.Tracks != null)
            foreach (var track in composer.Tracks)
                foreach (var block in track.ActionBlocks)
                {
                    if (block == null || block.IsDisabled || block.Action == null) continue;
                    markers += $"\n{block.Action.CustomName}: {block.StartTime:F3}s";
                    if (first && block.Action.CustomName == "Melee Impact")
                    { contactNormalized = Mathf.Clamp01(block.StartTime / motion.clip.length); first = false; }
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
    public void MarkContact() { contactSlider.value = cursor / SelectedMotion.clip.length; }
    public void SetSpeed(float value) { speed = value; speedLabel.text = $"모션 속도 {speed:F2}x"; }
    public void ToggleLoop() { loop = !loop; loopLabel.text = "반복 " + (loop ? "ON" : "OFF"); }
    public void ToggleSequence() { sequence = !sequence; sequenceLabel.text = "36종 순차 " + (sequence ? "ON" : "OFF"); }
    public void ToggleEffect() { showEffect = !showEffect; effectLabel.text = "이펙트 " + (showEffect ? "ON" : "OFF"); if (!showEffect) impactPreview.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear); }
    public void SetDistance(float distance) { target.localPosition = new Vector3(0, 0, distance); distanceLabel.text = $"대상 거리 {distance:F2}m"; }
    public void SetCamera(int view)
    {
        var focus = new Vector3(0, 1.2f, 1);
        var offset = view == 0 ? new Vector3(0, 1, 7) : view == 1 ? new Vector3(7, 1.5f, 1) : new Vector3(5, 3.5f, 6);
        previewCamera.transform.position = focus + offset;
        previewCamera.transform.LookAt(focus);
    }

    void Contact()
    {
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
        model.presentation.PlaySkill(SelectedMotion.skill, target);
        skillContacts.Clear();
        nextSkillContact = 0;
        skillPreviewComposer = null;
        coordinator = model.animator.GetComponent<AnimCoordinatorComponent>();
        if (coordinator != null)
            foreach (var layer in coordinator.LayersAndActiveAnimComposers)
                foreach (var runtime in layer.ActiveComposers)
                    if (runtime.SourceAnimComposer == SelectedMotion.skill.composer && runtime.IsPlaying)
                        skillPreviewComposer = runtime;
        if (skillPreviewComposer != null)
            foreach (var block in skillPreviewComposer.ActionBlocks)
                if (block != null && !block.IsDisabled && block.Action?.CustomName == "Melee Impact")
                    skillContacts.Add(block.StartTime);
        skillContacts.Sort();
        infoLabel.text = $"{SelectedMotion.skill.skillName} · 기존 스킬 연출 경로 재생\n원본 속도 슬라이더는 이 모드에 적용되지 않습니다.\n피해·보상 처리 없음 / 접촉 예상 {skillContact:F3}s";
        if (skillContacts.Count > 1)
            infoLabel.text += $" / 타격 기준점 {skillContacts.Count}회";
    }

    void StopSkillPreview()
    {
        if (!skillPlaying || models.Count == 0) return;
        models[modelIndex].presentation.StopSkill();
        models[modelIndex].animator.enabled = false;
        var coordinator = models[modelIndex].animator.GetComponent<AnimCoordinatorComponent>();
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
        UnityEngine.Object source = uiMode ? panels[panelIndex].source : SelectedMotion.skill?.composer;
        if (uiMode && source == null) source = UnityEditor.AssetDatabase.LoadMainAssetAtPath(panels[panelIndex].sourcePath);
        if (source == null && !uiMode) source = SelectedMotion?.clip;
        UnityEditor.Selection.activeObject = source;
        UnityEditor.EditorGUIUtility.PingObject(source);
#endif
    }

    public void SaveContact()
    {
#if UNITY_EDITOR
        var composer = SelectedMotion?.skill?.composer;
        if (composer?.Tracks == null) { infoLabel.text = "연결된 스킬이 없어 저장할 수 없습니다. 기준점은 임시 분석에만 사용됩니다."; return; }
        var blocks = new List<ActionBlockData>();
        foreach (var track in composer.Tracks)
            foreach (var block in track.ActionBlocks)
                if (block != null && !block.IsDisabled && block.Action?.CustomName == "Melee Impact") blocks.Add(block);
        if (blocks.Count != 1) { infoLabel.text = "단일 Melee Impact가 있는 스킬만 저장 가능합니다. 원본 SO에서 개별 타격을 편집하세요."; return; }
        float time = Mathf.Min(contactNormalized * SelectedMotion.clip.length, Mathf.Max(0, SelectedMotion.clip.length - 1 / SelectedMotion.clip.frameRate));
        if (!UnityEditor.EditorUtility.DisplayDialog("타격 기준점 저장", $"{composer.name}\n{blocks[0].StartTime:F3}s → {time:F3}s\n원본 스킬 연출 SO에 저장합니다.", "저장", "취소")) return;
        UnityEditor.Undo.RecordObject(composer, "Change skill contact time");
        float width = Mathf.Max(1 / SelectedMotion.clip.frameRate, blocks[0].EndTime - blocks[0].StartTime);
        blocks[0].StartTime = time;
        blocks[0].EndTime = Mathf.Min(SelectedMotion.clip.length, time + width);
        blocks[0].StartFrame = Mathf.RoundToInt(time * SelectedMotion.clip.frameRate);
        blocks[0].EndFrame = Mathf.RoundToInt(blocks[0].EndTime * SelectedMotion.clip.frameRate);
        UnityEditor.EditorUtility.SetDirty(composer);
        UnityEditor.AssetDatabase.SaveAssetIfDirty(composer);
        infoLabel.text = $"{composer.name} · 타격 기준점 {time:F3}s 저장 완료";
#endif
    }
}
