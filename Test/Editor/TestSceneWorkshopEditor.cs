using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public static partial class TestSceneWorkshopEditor
{
    const string ScenePath = "Assets/Scenes/TestScene.unity";
    const string UiPath = "Assets/Prefab/Test/TestSceneControls.prefab";
    const string Work = "Logs/TestSceneWorkshop/";
    static TMP_FontAsset font;
    static Sprite frame;

    [MenuItem("Tools/LL/Test Scene/Open Workshop")]
    public static void Open()
    {
        if (EditorApplication.isPlaying) return;
        if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) EditorSceneManager.OpenScene(ScenePath);
    }

    [MenuItem("Tools/LL/Test Scene/Rebuild Workshop")]
    public static void Rebuild()
    {
        if (EditorApplication.isPlaying || !EditorUtility.DisplayDialog("TestScene 재구성", "현재 TestScene과 테스트 조작부 프리팹을 초기 구성으로 교체합니다. 이전 테스트 구성은 보존하지 않습니다.", "재구성", "취소")) return;
        Build();
    }

    public static void Build()
    {
        var previous = SceneManager.GetActiveScene();
        var existing = SceneManager.GetSceneByPath(ScenePath);
        if (existing.IsValid() && existing.isDirty) throw new InvalidOperationException("TestScene에 저장하지 않은 변경이 있습니다. 저장 후 다시 실행하세요.");
        Directory.CreateDirectory(Work);
        AssetDatabase.Refresh();
        font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(AssetDatabase.GUIDToAssetPath("33b584e849573af4aa3ec56500537c95"));
        var forge = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/InventoryUI/Forge.prefab");
        frame = forge.GetComponentsInChildren<Image>(true).Where(i => i.sprite != null && i.type == Image.Type.Sliced).OrderByDescending(i => i.rectTransform.rect.width * i.rectTransform.rect.height).Select(i => i.sprite).FirstOrDefault();
        var scene = existing.IsValid() ? existing : EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        SceneManager.SetActiveScene(scene);
        try
        {
            foreach (var root in scene.GetRootGameObjects()) Object.DestroyImmediate(root);
            var manager = new GameObject("Test Workshop").AddComponent<TestSceneManager>();
            var camera = new GameObject("Preview Camera").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.12f, 0.14f, 0.17f);
            camera.fieldOfView = 42;
            camera.nearClipPlane = 0.03f;
            camera.farClipPlane = 80;
            camera.rect = new Rect(0.27f, 0.06f, 0.73f, 0.86f);
            camera.gameObject.AddComponent<AudioListener>();
            manager.previewCamera = camera;
            var light = new GameObject("Key Light").AddComponent<Light>();
            light.type = LightType.Directional; light.intensity = 1.6f;
            light.transform.rotation = Quaternion.Euler(40, -35, 0);
            var fill = new GameObject("Fill Light").AddComponent<Light>();
            fill.type = LightType.Directional; fill.intensity = 0.6f;
            fill.transform.rotation = Quaternion.Euler(20, 150, 0);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.6f, 0.6f, 0.65f);
            var ground = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ground.name = "Preview Floor"; ground.transform.position = new Vector3(0, -0.1f, 0);
            ground.transform.localScale = new Vector3(18, 0.2f, 18);
            Object.DestroyImmediate(ground.GetComponent<Collider>());
            var materialPath = "Assets/Prefab/Test/PreviewFloor.mat";
            Directory.CreateDirectory("Assets/Prefab/Test"); AssetDatabase.Refresh();
            var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (material == null) { material = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(material, materialPath); }
            material.SetColor("_BaseColor", new Color(0.23f, 0.25f, 0.28f));
            ground.GetComponent<Renderer>().sharedMaterial = material;
            var target = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            target.name = "Target - distance adjustable"; Object.DestroyImmediate(target.GetComponent<Collider>());
            var targetRoot = new GameObject("Target").transform;
            target.transform.SetParent(targetRoot, false); target.transform.localPosition = Vector3.up;
            manager.target = targetRoot;
            var marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            marker.name = "Contact Marker"; marker.transform.SetParent(targetRoot, false);
            marker.transform.localPosition = new Vector3(0, 1.2f, -0.5f); marker.transform.localScale = Vector3.one * 0.25f;
            Object.DestroyImmediate(marker.GetComponent<Collider>()); marker.SetActive(false); manager.contactMarker = marker;
            var fx = new GameObject("Impact Preview - replace ParticleSystem for other effects").AddComponent<ParticleSystem>();
            fx.transform.SetParent(targetRoot, false); fx.transform.localPosition = new Vector3(0, 1.2f, -0.5f);
            fx.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = fx.main; main.playOnAwake = false; main.loop = false; main.duration = 0.3f;
            main.startLifetime = 0.2f; main.startSpeed = 2f; main.startSize = 0.07f; main.startColor = new Color(1, 0.7f, 0.15f);
            var emission = fx.emission; emission.rateOverTime = 0; emission.SetBursts(new[] { new ParticleSystem.Burst(0, 16) });
            var fxPath = "Assets/Prefab/Test/PreviewImpact.mat";
            var fxMaterial = AssetDatabase.LoadAssetAtPath<Material>(fxPath);
            if (fxMaterial == null) { fxMaterial = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit")); AssetDatabase.CreateAsset(fxMaterial, fxPath); }
            fx.GetComponent<ParticleSystemRenderer>().sharedMaterial = fxMaterial;
            manager.impactPreview = fx;
            string[] names = { "WereRat", "Chupocabra", "Werewolf", "WereBoar", "Werebear" };
            foreach (string name in names)
            {
                var monster = AssetDatabase.FindAssets("t:MonsterBaseSO", new[] { "Assets/SO/Monster/" + name }).Select(g => AssetDatabase.LoadAssetAtPath<MonsterBaseSO>(AssetDatabase.GUIDToAssetPath(g))).First();
                var root = (GameObject)PrefabUtility.InstantiatePrefab(monster.modelPrefab, scene);
                root.name = name + " Preview";
                root.transform.position = Vector3.zero;
                root.transform.rotation = Quaternion.identity;
                foreach (var collider in root.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
                var model = new TestSceneManager.Model { label = monster.monsterName, instance = root, animator = root.GetComponentInChildren<Animator>(true), presentation = root.AddComponent<BattlePresentationHandler>() };
                var skills = AssetDatabase.FindAssets("t:SkillDefinitionSO", new[] { "Assets/SO/Skills/Monster/" + name }).Select(g => AssetDatabase.LoadAssetAtPath<SkillDefinitionSO>(AssetDatabase.GUIDToAssetPath(g))).Where(s => s.composer?.AnimationClip != null).ToArray();
                var files = Directory.GetFiles("Assets/Legendary Mythtical monster pack/" + name, "*.fbx", SearchOption.AllDirectories).Where(p => Path.GetFileNameWithoutExtension(p).Contains("@attack", StringComparison.OrdinalIgnoreCase)).OrderBy(p => int.Parse(System.Text.RegularExpressions.Regex.Match(Path.GetFileNameWithoutExtension(p), @"\d+$").Value));
                foreach (var path in files)
                {
                    string number = System.Text.RegularExpressions.Regex.Match(Path.GetFileNameWithoutExtension(path), @"\d+$").Value;
                    var skill = skills.FirstOrDefault(s => s.composer.AnimationClip.name.EndsWith("_attack" + number, StringComparison.OrdinalIgnoreCase));
                    var clip = skill != null ? skill.composer.AnimationClip : AssetDatabase.LoadAllAssetsAtPath(path.Replace('\\', '/')).OfType<AnimationClip>().First(c => !c.name.StartsWith("__preview__"));
                    model.motions.Add(new TestSceneManager.Motion { label = "Attack " + number, clip = clip, skill = skill });
                }
                model.animator.enabled = false;
                root.SetActive(false);
                manager.models.Add(model);
            }
            BuildControls();
            var controls = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(UiPath), scene);
            Wire(manager, controls);
            var previewCanvas = new GameObject("UI Preview - isolated layout only", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            previewCanvas.SetActive(false);
            var canvas = previewCanvas.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 0;
            var scaler = previewCanvas.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; scaler.referenceResolution = new Vector2(1920, 1080); scaler.matchWidthOrHeight = 0.5f;
            manager.previewUIRoot = previewCanvas;
            var input = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

            manager.SetCamera(1); manager.target.localPosition = new Vector3(0, 0, 2);
            manager.NextModel(-manager.modelIndex);
            manager.models[0].instance.SetActive(true);
            manager.models[0].motions[0].clip.SampleAnimation(manager.models[0].animator.gameObject, 0);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
            File.WriteAllText(Work + "built.txt", "Created TestScene, controls prefab, 5 models / 36 attacks / 15 skills; UI catalog generated separately");
        }
        finally
        {
            if (!existing.IsValid()) EditorSceneManager.CloseScene(scene, true);
            if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
        }
        UpdateUI();
        UpdatePlayerSkills();
    }

    [MenuItem("Tools/LL/Test Scene/Refresh Player Skill Previews")]
    public static void UpdatePlayerSkills()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        var existing = SceneManager.GetSceneByPath(ScenePath);
        if (existing.IsValid() && existing.isDirty) throw new InvalidOperationException("TestScene을 먼저 저장하세요.");
        var previous = SceneManager.GetActiveScene();
        var scene = existing.IsValid() ? existing : EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
        SceneManager.SetActiveScene(scene);
        try
        {
            var manager = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<TestSceneManager>(true)).Single();
            foreach (var old in manager.models.Where(m => m.playerSkills).ToArray())
            { Object.DestroyImmediate(old.instance); manager.models.Remove(old); }
            var weapons = AssetDatabase.FindAssets("t:WeaponDefinitionSO", new[] { "Assets/SO/Equipment" })
                .Select(g => AssetDatabase.LoadAssetAtPath<WeaponDefinitionSO>(AssetDatabase.GUIDToAssetPath(g))).OrderBy(w => w.uid).ToArray();
            var registry = scene.GetRootGameObjects().Select(r => r.GetComponent<GameDataRegistry>()).FirstOrDefault(r => r != null);
            if (registry == null) registry = new GameObject("Preview Equipment Catalog").AddComponent<GameDataRegistry>();
            registry.items = weapons.Cast<ItemDefinitionSO>().ToList();
            var player = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/Character/P09_Human_Variant_Male.prefab"), scene);
            PrefabUtility.UnpackPrefabInstance(player, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            player.name = "Player Skill Preview";
            player.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            foreach (var canvas in player.GetComponentsInChildren<Canvas>(true)) Object.DestroyImmediate(canvas.gameObject);
            var owner = player.GetComponent<CharacterManager>(); owner.characterUIHandler = null; owner.enabled = false;
            var customization = player.GetComponent<CharacterCustomization>();
            customization.twoHandedWeapons = customization.twoHandedRoot.Cast<Transform>().Select(t => t.gameObject).ToArray();
            foreach (var collider in player.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            foreach (var constraint in player.GetComponent<CharacterCustomization>().weaponRoot.GetComponentsInChildren<UnityEngine.Animations.ParentConstraint>(true))
            {
                int hand = -1;
                for (int i = 0; i < constraint.sourceCount; i++)
                {
                    var source = constraint.GetSource(i).sourceTransform;
                    if (source != null && source.name.EndsWith("_Hand_R")) { hand = i; break; }
                    if (source != null && source.name.EndsWith("_Hand_L")) hand = i;
                }
                if (hand < 0) continue;
                for (int i = 0; i < constraint.sourceCount; i++)
                {
                    var source = constraint.GetSource(i);
                    source.weight = i == hand ? 1f : 0f;
                    constraint.SetSource(i, source);
                }
                constraint.weight = 1f;
                constraint.constraintActive = true;
            }
            var presentation = player.GetComponent<BattlePresentationHandler>() ?? player.AddComponent<BattlePresentationHandler>();
            var model = new TestSceneManager.Model { label = "플레이어 스킬", playerSkills = true, instance = player,
                animator = player.GetComponentInChildren<Animator>(true), presentation = presentation };
            var skills = AssetDatabase.FindAssets("t:SkillDefinitionSO", new[] { "Assets/SO/Skills" })
                .Select(g => AssetDatabase.LoadAssetAtPath<SkillDefinitionSO>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(s => !s.monsterOnly && !s.isCounterSkill && s.composer?.AnimationClip != null).OrderBy(s => s.discipline).ThenBy(s => s.uid);
            foreach (var skill in skills)
            {
                var r = skill.equipmentRequirement ?? new SkillEquipmentRequirementData();
                bool empty = skill.discipline == SkillDiscipline.MartialArt || r.requireMainHandEmpty;
                var sub = r.allowedSubWeaponTypes.Count > 0 ? weapons.FirstOrDefault(w => r.allowedSubWeaponTypes.Contains(w.weaponType)) :
                    r.requireShield ? weapons.FirstOrDefault(w => w.weaponType == WeaponType.Shield) : null;
                foreach (bool twoHand in skill.twoHandComposer != null ? new[] { false, true } : new[] { r.requireTwoHandedMainWeapon || skill.discipline == SkillDiscipline.Archery })
                {
                    if (twoHand && empty || r.requireTwoHandedMainWeapon && !twoHand) continue;
                    var weapon = empty ? null : weapons.Where(w =>
                        w.weaponTags.Contains(WeaponTag.TwoHanded) == twoHand &&
                        (skill.discipline == SkillDiscipline.Magic || w.weaponType != WeaponType.Staff && w.weaponType != WeaponType.Book && w.weaponType != WeaponType.Orb) &&
                        (skill.discipline == SkillDiscipline.Archery || w.weaponType != WeaponType.Bow) &&
                        (skill.discipline == SkillDiscipline.ShieldArt || w.weaponType != WeaponType.Shield) &&
                        (!r.requireMainWeaponAttribute || w.attributes.Contains(r.mainWeaponAttribute)) &&
                        !r.excludedMainWeaponTypes.Contains(w.weaponType) &&
                        (r.allowedMainWeaponTypes.Count == 0 || r.allowedMainWeaponTypes.Contains(w.weaponType)) &&
                        (r.allowedAnyWeaponTypes.Count == 0 || r.allowedAnyWeaponTypes.Contains(w.weaponType) || sub != null && r.allowedAnyWeaponTypes.Contains(sub.weaponType)) &&
                        (r.HasAnyRequirement() || skill.damageComponents.Where(c => c.damageType == SkillType.Physical &&
                            (c.attribute == SkillAttribute.Slash || c.attribute == SkillAttribute.Pierce || c.attribute == SkillAttribute.Smash))
                            .All(c => w.attributes.Contains(c.attribute))))
                        .OrderBy(w => skill.discipline == SkillDiscipline.Magic ? w.weaponType == WeaponType.Staff ? 0 : 1 :
                            w.weaponType == WeaponType.LongSword || w.weaponType == WeaponType.Greatsword ? 0 : 1).ThenBy(w => w.uid).FirstOrDefault();
                    if (!empty && weapon == null) continue;
                    bool offHand = sub != null && (skill.discipline == SkillDiscipline.ShieldArt || skill.discipline == SkillDiscipline.DaggerArt || r.requireShield);
                    var composer = (twoHand ? skill.twoHandComposer : offHand ? skill.offHandComposer : skill.oneHandComposer) ?? skill.composer;
                    if (composer?.AnimationClip == null) continue;
                    model.motions.Add(new TestSceneManager.Motion { skill = skill, composer = composer, clip = composer.AnimationClip,
                        weapon = weapon, subWeapon = sub, label = $"{skill.skillName} · {(weapon == null ? "맨손" : weapon.itemName)}" });
                    if (skill.followUpComposers != null)
                    {
                        foreach (var followUp in skill.followUpComposers.Where(c => c != null && c != composer && c.AnimationClip != null && c.Tracks != null &&
                            c.Tracks.Any(t => t?.ActionBlocks != null && t.ActionBlocks.Any(b => b != null && !b.IsDisabled &&
                                (b.Action is ActionBlock_BattleProjectileVfx || b.Action?.CustomName == "Melee Impact")))).Distinct())
                            model.motions.Add(new TestSceneManager.Motion { skill = skill, composer = followUp, clip = followUp.AnimationClip,
                                weapon = weapon, subWeapon = sub, label = $"{skill.skillName} · 타격 모션 · {followUp.name}" });
                    }
                }
            }
            if (model.motions.Count == 0) throw new Exception("No player skills found");
            model.animator.enabled = false; player.SetActive(false);
            manager.models.Insert(0, model); manager.modelIndex = 0; manager.motionIndex = 0;
            if (manager.targetPresentation == null)
            {
                var rat = AssetDatabase.FindAssets("t:MonsterBaseSO", new[] { "Assets/SO/Monster/WereRat" })
                    .Select(g => AssetDatabase.LoadAssetAtPath<MonsterBaseSO>(AssetDatabase.GUIDToAssetPath(g))).First();
                var victim = (GameObject)PrefabUtility.InstantiatePrefab(rat.modelPrefab, scene);
                victim.name = "Ratman Hit Target"; victim.transform.SetParent(manager.target, false);
                victim.transform.localRotation = Quaternion.Euler(0, 180, 0);
                foreach (var collider in victim.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
                manager.targetPresentation = victim.GetComponent<BattlePresentationHandler>() ?? victim.AddComponent<BattlePresentationHandler>();
            }
            foreach (var collider in manager.targetPresentation.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(collider);
            manager.capsuleTarget = manager.target.Find("Target - distance adjustable")?.gameObject;
            var controls = PrefabUtility.LoadPrefabContents(UiPath);
            try
            {
                var a = controls.transform.Find("Sidebar/AnimationControls");
                foreach (var pair in new[] { ("PreviousModel", "이전 모델"), ("NextModel", "다음 모델"), ("PreviousMotion", "이전 모션/스킬"), ("NextMotion", "다음 모션/스킬"), ("Sequence", "모션 순차 OFF"), ("Effect", "접촉 표시 ON") })
                    a.Find(pair.Item1).GetComponentInChildren<TMP_Text>(true).text = pair.Item2;
                var label = a.Find("MotionLabel"); label.gameObject.SetActive(false);
                if (a.Find("MotionDropdown") == null)
                {
                    var dropdown = TMP_DefaultControls.CreateDropdown(new TMP_DefaultControls.Resources());
                    dropdown.name = "MotionDropdown"; dropdown.transform.SetParent(a, false);
                    var rect = dropdown.GetComponent<RectTransform>(); rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
                    rect.anchoredPosition = new Vector2(22, -112); rect.sizeDelta = new Vector2(382, 40);
                    foreach (var text in dropdown.GetComponentsInChildren<TMP_Text>(true))
                    { text.font = manager.motionLabel.font; text.fontSize = 19; text.color = new Color(.94f,.9f,.81f); }
                    dropdown.GetComponent<Image>().color = new Color(.23f,.22f,.2f);
                    dropdown.transform.Find("Template").GetComponent<Image>().color = new Color(.18f,.18f,.18f);
                    dropdown.transform.Find("Template").GetComponent<RectTransform>().sizeDelta = new Vector2(0, 330);
                }
                var picker = a.Find("MotionDropdown").GetComponent<TMP_Dropdown>();
                picker.ClearOptions(); picker.AddOptions(model.motions.Select(m => m.label).ToList());
                foreach (var image in picker.template.GetComponentsInChildren<Image>(true))
                    image.color = image.name.Contains("Checkmark") || image.name == "Handle" ? new Color(.7f,.6f,.4f) : new Color(.18f,.18f,.18f);
                var item = picker.template.Find("Viewport/Content/Item").GetComponent<RectTransform>();
                item.sizeDelta = new Vector2(item.sizeDelta.x, 32);
                foreach (var text in picker.GetComponentsInChildren<TMP_Text>(true))
                { text.textWrappingMode = TextWrappingModes.NoWrap; text.overflowMode = TextOverflowModes.Ellipsis; }
                picker.GetComponentInChildren<ScrollRect>(true).scrollSensitivity = 25;
                picker.transform.Find("Arrow").GetComponent<Image>().sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/DropdownArrow.psd");
                picker.transform.Find("Template/Viewport/Content/Item/Item Checkmark").GetComponent<Image>().sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Checkmark.psd");
                PrefabUtility.SaveAsPrefabAsset(controls, UiPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(controls); }
            manager.motionDropdown = manager.animationControls.transform.Find("MotionDropdown").GetComponent<TMP_Dropdown>();
            manager.motionDropdown.onValueChanged.RemoveAllListeners();
            while (manager.motionDropdown.onValueChanged.GetPersistentEventCount() > 0) UnityEventTools.RemovePersistentListener(manager.motionDropdown.onValueChanged, 0);
            UnityEventTools.AddPersistentListener(manager.motionDropdown.onValueChanged, manager.SelectMotionAt);
            manager.motionDropdown.ClearOptions(); manager.motionDropdown.AddOptions(model.motions.Select(m => m.label).ToList());
            PrefabUtility.RecordPrefabInstancePropertyModifications(manager.motionDropdown);
            EditorUtility.SetDirty(manager.motionDropdown);
            foreach (var m in manager.models) m.instance.SetActive(m.playerSkills);
            manager.capsuleTarget?.SetActive(false);
            manager.targetPresentation.gameObject.SetActive(true);
            EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            File.WriteAllText(Work + "player-skills.txt", $"Player motions: {model.motions.Count}; skills: {model.motions.Select(m => m.skill.uid).Distinct().Count()}; existing monster motions: {manager.models.Where(m => !m.playerSkills).Sum(m => m.motions.Count)}; UI examples: {manager.panels.Count}");
        }
        finally
        {
            if (!existing.IsValid()) EditorSceneManager.CloseScene(scene, true);
            if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
        }
    }

    static RectTransform Rect(string name, Transform parent, float x, float y, float w, float h)
    {
        var r = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        r.SetParent(parent, false); r.anchorMin = r.anchorMax = new Vector2(0, 1); r.pivot = new Vector2(0, 1);
        r.anchoredPosition = new Vector2(x, -y); r.sizeDelta = new Vector2(w, h); return r;
    }
    static TMP_Text Text(string name, Transform parent, string value, float x, float y, float w, float h, float size = 22)
    {
        var text = Rect(name, parent, x, y, w, h).gameObject.AddComponent<TextMeshProUGUI>();
        text.font = font; text.text = value; text.fontSize = size; text.color = new Color(0.94f, 0.9f, 0.81f); text.raycastTarget = false;
        text.textWrappingMode = TextWrappingModes.Normal; return text;
    }
    static void Button(string name, Transform parent, string value, float x, float y, float w = 184)
    {
        var r = Rect(name, parent, x, y, w, 44); var image = r.gameObject.AddComponent<Image>();
        image.sprite = frame; image.type = Image.Type.Sliced; image.color = new Color(0.30f, 0.28f, 0.25f, 1);
        var button = r.gameObject.AddComponent<Button>(); button.targetGraphic = image;
        Text("Label", r, value, 8, 7, w - 16, 32, 20).alignment = TextAlignmentOptions.Center;
    }
    static void Slider(string name, Transform parent, float y, float min, float max, float value)
    {
        var root = Rect(name, parent, 22, y, 382, 32); var slider = root.gameObject.AddComponent<Slider>();
        slider.minValue = min; slider.maxValue = max;
        var background = Rect("Track", root, 0, 12, 382, 8).gameObject.AddComponent<Image>(); background.color = new Color(0.3f, 0.3f, 0.3f);
        var area = Rect("Handle Area", root, 8, 0, 366, 32);
        var handle = Rect("Handle", area, 0, 0, 16, 32).gameObject.AddComponent<Image>(); handle.color = new Color(0.8f, 0.65f, 0.35f);
        handle.rectTransform.pivot = new Vector2(0.5f, 0.5f); handle.rectTransform.sizeDelta = new Vector2(16, 0);
        handle.rectTransform.anchoredPosition = Vector2.zero;
        slider.handleRect = handle.rectTransform; slider.targetGraphic = handle; slider.value = value;
    }
    static void BuildControls()
    {
        var root = new GameObject("TestSceneControls", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay; root.GetComponent<Canvas>().sortingOrder = 100;
        var scaler = root.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080); scaler.matchWidthOrHeight = 0.5f;
        var header = Rect("Header", root.transform, 0, 0, 1920, 76); header.gameObject.AddComponent<Image>().color = new Color(0.09f, 0.10f, 0.12f, 0.98f);
        Text("Title", header, "TEST WORKSHOP", 24, 18, 420, 45, 30);
        Button("AnimationMode", header, "애니메이션", 490, 14, 220); Button("UIMode", header, "UI 프리팹", 724, 14, 220);
        Text("Safety", header, "계정 저장·전투 피해 처리 없음", 1160, 22, 690, 38, 21);
        var background = Rect("Sidebar", root.transform, 0, 76, 450, 1004); background.gameObject.AddComponent<Image>().color = new Color(0.12f, 0.13f, 0.15f, 0.98f);
        var a = Rect("AnimationControls", background, 0, 0, 450, 1004);
        Text("ModelLabel", a, "몬스터", 22, 16, 400, 40, 26);
        Button("PreviousModel", a, "이전 몬스터", 22, 62); Button("NextModel", a, "다음 몬스터", 220, 62);
        Text("MotionLabel", a, "공격 모션", 22, 118, 400, 34);
        Button("PreviousMotion", a, "이전 모션", 22, 158); Button("NextMotion", a, "다음 모션", 220, 158);
        Button("Play", a, "일시정지", 22, 216); Button("Restart", a, "처음부터", 220, 216);
        Button("StepBack", a, "이전 1 프레임", 22, 272); Button("StepForward", a, "다음 1 프레임", 220, 272);
        Slider("Timeline", a, 328, 0, 1, 0);
        var tick = Rect("ContactTick", a.Find("Timeline"), 0, 0, 3, 34); tick.pivot = new Vector2(0.5f, 0.5f); tick.anchoredPosition = Vector2.zero;
        var tickImage = tick.gameObject.AddComponent<Image>(); tickImage.color = Color.yellow; tickImage.raycastTarget = false;
        Text("TimeLabel", a, "시간 / 프레임", 22, 368, 406, 64, 19);
        Text("ContactCaption", a, "타격 기준점 (임시 조절)", 22, 437, 400, 30, 20);
        Slider("ContactSlider", a, 468, 0, 1, 0.5f);
        Button("MarkContact", a, "현재 시점 지정", 22, 510); Button("SaveContact", a, "스킬 SO에 저장", 220, 510);
        Text("SpeedLabel", a, "모션 속도 1.00x", 22, 568, 400, 30, 20); Slider("SpeedSlider", a, 600, 0.05f, 2, 1);
        Button("Loop", a, "반복 ON", 22, 644); Button("Sequence", a, "36종 순차 OFF", 220, 644);
        Button("Effect", a, "이펙트 ON", 22, 700); Button("Skill", a, "실제 스킬 연출", 220, 700);
        Button("Source", a, "선택한 원본 에셋 보기", 22, 756, 382);
        Text("InfoLabel", a, "모션을 선택하세요", 22, 816, 406, 170, 18);
        var u = Rect("UIControls", background, 0, 0, 450, 1004);
        Text("PanelLabel", u, "UI", 22, 22, 406, 180, 22);
        Button("PreviousPanel", u, "이전 UI", 22, 220); Button("NextPanel", u, "다음 UI", 220, 220);
        Button("UISource", u, "원본 프리팹 선택", 22, 280, 382);
        Text("Help", u, "프리팹 인스턴스의 배경·프레임·텍스트 배치를 확인합니다.\n\n게임 스크립트와 거래·저장 기능은 제거된 외형 미리보기입니다.\n\n게임 뷰 해상도를 바꿔 배치를 비교하세요. 실제 데이터와 상호작용 검증은 본게임에서 진행하세요.", 22, 350, 406, 330, 22);
        u.gameObject.SetActive(false);
        var bottom = Rect("ViewControls", root.transform, 470, 990, 1428, 76);
        bottom.gameObject.AddComponent<Image>().color = new Color(0.12f, 0.13f, 0.15f, 0.96f);
        Button("Front", bottom, "정면", 12, 16, 120); Button("Side", bottom, "측면", 144, 16, 120); Button("Angle", bottom, "사선", 276, 16, 120);
        Text("DistanceLabel", bottom, "대상 거리 2.00m", 425, 24, 250, 34, 20);
        var holder = Rect("Distance", bottom, 700, 10, 450, 60); Slider("DistanceSlider", holder, 14, 0.5f, 5, 2);
        PrefabUtility.SaveAsPrefabAsset(root, UiPath); Object.DestroyImmediate(root);
    }

    static void Wire(TestSceneManager m, GameObject root)
    {
        T Find<T>(string name) where T : Component => root.GetComponentsInChildren<T>(true).First(c => c.name == name);
        Button B(string name) => Find<Button>(name);
        void Int(string n, UnityEngine.Events.UnityAction<int> action, int value) => UnityEventTools.AddIntPersistentListener(B(n).onClick, action, value);
        void Action(string n, UnityEngine.Events.UnityAction action) => UnityEventTools.AddPersistentListener(B(n).onClick, action);
        m.animationControls = Find<RectTransform>("AnimationControls").gameObject; m.uiControls = Find<RectTransform>("UIControls").gameObject;
        m.modelLabel = Find<TMP_Text>("ModelLabel"); m.motionLabel = Find<TMP_Text>("MotionLabel"); m.timeLabel = Find<TMP_Text>("TimeLabel"); m.infoLabel = Find<TMP_Text>("InfoLabel"); m.panelLabel = Find<TMP_Text>("PanelLabel");
        m.speedLabel = Find<TMP_Text>("SpeedLabel"); m.distanceLabel = Find<TMP_Text>("DistanceLabel");
        m.playLabel = B("Play").GetComponentInChildren<TMP_Text>(); m.loopLabel = B("Loop").GetComponentInChildren<TMP_Text>(); m.sequenceLabel = B("Sequence").GetComponentInChildren<TMP_Text>(); m.effectLabel = B("Effect").GetComponentInChildren<TMP_Text>();
        m.timeline = Find<Slider>("Timeline"); m.contactSlider = Find<Slider>("ContactSlider"); m.speedSlider = Find<Slider>("SpeedSlider"); m.distanceSlider = Find<Slider>("DistanceSlider"); m.contactTick = Find<RectTransform>("ContactTick"); m.skillButton = B("Skill");
        UnityEventTools.AddPersistentListener(m.timeline.onValueChanged, m.Seek); UnityEventTools.AddPersistentListener(m.contactSlider.onValueChanged, m.SetContact); UnityEventTools.AddPersistentListener(m.speedSlider.onValueChanged, m.SetSpeed); UnityEventTools.AddPersistentListener(m.distanceSlider.onValueChanged, m.SetDistance);
        UnityEventTools.AddBoolPersistentListener(B("AnimationMode").onClick, m.SetMode, false); UnityEventTools.AddBoolPersistentListener(B("UIMode").onClick, m.SetMode, true);
        Int("PreviousModel", m.NextModel, -1); Int("NextModel", m.NextModel, 1); Int("PreviousMotion", m.NextMotion, -1); Int("NextMotion", m.NextMotion, 1);
        Action("Play", m.TogglePlay); Action("Restart", m.Restart); Int("StepBack", m.Step, -1); Int("StepForward", m.Step, 1);
        Action("MarkContact", m.MarkContact); Action("SaveContact", m.SaveContact); Action("Loop", m.ToggleLoop); Action("Sequence", m.ToggleSequence); Action("Effect", m.ToggleEffect); Action("Skill", m.PlaySkillPreview); Action("Source", m.SelectSource); Action("UISource", m.SelectSource);
        Int("Front", m.SetCamera, 0); Int("Side", m.SetCamera, 1); Int("Angle", m.SetCamera, 2); Int("PreviousPanel", m.SelectPanel, -1); Int("NextPanel", m.SelectPanel, 1);
    }

    [MenuItem("Tools/LL/Test Scene/Validate Workshop")]
    public static void Validate()
    {
        var scene = EditorSceneManager.OpenPreviewScene(ScenePath);
        try
        {
            var manager = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<TestSceneManager>(true)).Single();
            if (manager.models.Count(m => !m.playerSkills) != 5 || manager.models.Where(m => !m.playerSkills).Sum(m => m.motions.Count) != 36) throw new Exception("Wrong model/clip/skill count");
            typeof(TestSceneManager).GetMethod("Start", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(manager, null);
            manager.Seek(0.5f); manager.Step(1); manager.MarkContact(); manager.SetSpeed(0.25f); manager.SetDistance(2.5f);
            manager.NextMotion(1); manager.NextModel(1); manager.SetMode(true); manager.SelectPanel(1); manager.SetMode(false);
            foreach (var model in manager.models)
            {
                if (model.animator == null || model.presentation == null || model.motions.Any(m => m.clip == null || m.clip.length <= 0)) throw new Exception("Missing animation wiring");
                model.instance.SetActive(true);
                foreach (var motion in model.motions)
                    foreach (float phase in new[] { 0f, 0.25f, 0.5f, 0.75f, 1f }) motion.clip.SampleAnimation(model.animator.gameObject, motion.clip.length * phase);
                model.instance.SetActive(false);
            }
            foreach (var root in scene.GetRootGameObjects())
                foreach (var transform in root.GetComponentsInChildren<Transform>(true))
                    if (GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(transform.gameObject) > 0) throw new Exception("Missing script: " + transform.name);
            var forbidden = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MonoBehaviour>(true)).Where(b => b is GameManager || b is PlayerManager || b is QuestManager || b is UIManager || b is MultiplayerSession).ToArray();
            if (forbidden.Length != 0) throw new Exception("Game singleton found in preview");
            var buttons = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Button>(true)).Where(b => b.GetComponentInParent<Canvas>()?.sortingOrder == 100);
            foreach (var button in buttons)
                if (button.onClick.GetPersistentEventCount() != 1 || button.onClick.GetPersistentTarget(0) != manager) throw new Exception("Unwired button: " + button.name);
            ValidateCatalog(manager);
            if(File.Exists(Work+"error.txt")) File.Delete(Work+"error.txt");
            File.WriteAllText(Work + "validation.txt", $"{manager.models.Count} models / {manager.models.Sum(m => m.motions.Count)} motions / {manager.panels.Count} UI previews; no missing scripts or game singletons; all workshop buttons wired");
            manager.NextModel(-manager.modelIndex);
            manager.models[0].instance.SetActive(true);
            manager.models[0].motions[0].clip.SampleAnimation(manager.models[0].animator.gameObject, manager.models[0].motions[0].clip.length * 0.5f);
            var rt = RenderTexture.GetTemporary(1280, 720, 24);
            manager.previewCamera.targetTexture = rt;
            var rect = manager.previewCamera.rect; manager.previewCamera.rect = new Rect(0, 0, 1, 1);
            var uiCamera = new GameObject("UI capture camera").AddComponent<Camera>();
            SceneManager.MoveGameObjectToScene(uiCamera.gameObject, scene);
            uiCamera.transform.position = new Vector3(10000, 10000, -10);
            uiCamera.scene = scene;
            uiCamera.orthographic = true; uiCamera.orthographicSize = 540;
            uiCamera.backgroundColor = new Color(0.12f, 0.14f, 0.17f);
            uiCamera.clearFlags = CameraClearFlags.Depth; uiCamera.targetTexture = rt;
            foreach (var canvas in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Canvas>(true)).Where(c => c.isRootCanvas))
            {
                var scaler = canvas.GetComponent<CanvasScaler>(); if (scaler != null) scaler.enabled = false;
                canvas.renderMode = RenderMode.WorldSpace;
                var canvasRect = canvas.GetComponent<RectTransform>(); canvasRect.pivot = new Vector2(0.5f, 0.5f); canvasRect.sizeDelta = new Vector2(1920, 1080);
                canvasRect.position = new Vector3(10000, 10000, canvas.sortingOrder == 100 ? -1 : 0);
                canvasRect.rotation = Quaternion.identity; canvasRect.localScale = Vector3.one;
            }
            Canvas.ForceUpdateCanvases();
            manager.previewCamera.Render(); uiCamera.Render();
            var old = RenderTexture.active; RenderTexture.active = rt;
            var image = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); image.Apply();
            File.WriteAllBytes(Work + "preview.png", image.EncodeToPNG());
            manager.SetMode(true); manager.SelectPanel(-manager.panelIndex);
            Canvas.ForceUpdateCanvases(); manager.previewCamera.Render(); uiCamera.Render();
            image.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); image.Apply();
            File.WriteAllBytes(Work + "ui-preview.png", image.EncodeToPNG());
            foreach (string example in new[]{"QuestNodeMapPanel", "협동 경로 투표", "ExpeditionMap", "주사위 분배", "동점 재굴림", "자유 연금", "RecruitPanel", "상세 / QuestPanel", "인카운터 선택"})
            {
                int index = manager.panels.FindIndex(p => p.label.Contains(example));
                if(index < 0) continue;
                manager.SelectPanelAt(index); Canvas.ForceUpdateCanvases(); manager.previewCamera.Render(); uiCamera.Render();
                image.ReadPixels(new Rect(0,0,1280,720),0,0); image.Apply();
                File.WriteAllBytes(Work + "example-" + index + ".png", image.EncodeToPNG());
            }
            var sheet = new Texture2D(1280, Mathf.CeilToInt(manager.panels.Count / 8f) * 90, TextureFormat.RGB24, false);
            var thumbnail = new Texture2D(160,90,TextureFormat.RGB24,false);
            var small = RenderTexture.GetTemporary(160,90,0);
            var renderMessages=new List<string>();
            Application.LogCallback capture=(message,trace,type)=>{if(type==LogType.Error || type==LogType.Exception || type==LogType.Warning)renderMessages.Add(manager.panelIndex+" "+manager.panels[manager.panelIndex].label+" : "+message);};
            Application.logMessageReceived+=capture;
            try
            {
            for(int index=0; index<manager.panels.Count; index++)
            {
                manager.SelectPanelAt(index); Canvas.ForceUpdateCanvases(); manager.previewCamera.Render(); uiCamera.Render();
                Graphics.Blit(rt,small); RenderTexture.active=small;
                thumbnail.ReadPixels(new Rect(0,0,160,90),0,0); thumbnail.Apply();
                sheet.SetPixels((index%8)*160,sheet.height-(index/8+1)*90,160,90,thumbnail.GetPixels());
            }
            }
            finally { Application.logMessageReceived-=capture; }
            File.WriteAllLines(Work+"ui-render-messages.txt",renderMessages);
            sheet.Apply(); File.WriteAllBytes(Work+"ui-contact-sheet.png",sheet.EncodeToPNG());
            Object.DestroyImmediate(sheet);Object.DestroyImmediate(thumbnail);RenderTexture.ReleaseTemporary(small);
            manager.previewCamera.targetTexture = null; manager.previewCamera.rect = rect; RenderTexture.active = old;
            uiCamera.targetTexture = null; Object.DestroyImmediate(uiCamera.gameObject);
            Object.DestroyImmediate(image); RenderTexture.ReleaseTemporary(rt);
        }
        finally { EditorSceneManager.ClosePreviewScene(scene); }
    }
}
