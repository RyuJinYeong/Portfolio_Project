using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

public class BattleObjectPreviewEditor : EditorWindow
{
    const string ScenePath = "Assets/Scenes/BattleObjectPreview.unity";
    BattleObjectDefinitionSO definition;
    GameObject monster;
    float scale = 1.625f, height = 1.15f;
    int stage = 1;
    static readonly string[] Stages = { "Forest", "AncientForest", "Dungeon" };
    static readonly string[] Maps = { "Assets/Prefab/Map/Forest Variant.prefab", "Assets/Prefab/Map/AncientForest/AncientForest.prefab", "Assets/Prefab/Map/Dungeon.prefab" };

    [MenuItem("Tools/LL/Battle Object Preview")]
    static void Open() => GetWindow<BattleObjectPreviewEditor>("전투 오브젝트 미리보기");

    void OnEnable()
    {
        definition = AssetDatabase.LoadAssetAtPath<BattleObjectDefinitionSO>("Assets/SO/BattleObjects/5005_랫맨 둥지.asset");
        monster = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/Monster/WereRat/WereRat_Skin1_URP.prefab");
        if (definition) { scale = definition.modelScale; height = definition.modelHeightScale; }
    }

    void OnGUI()
    {
        EditorGUILayout.HelpBox("플레이 모드 없이 사용합니다. 크기를 조정하고 '미리보기 생성 / 갱신'을 누르세요. 갱신은 프리뷰 씬을 다시 만들며, 실제 게임 데이터는 'SO에 적용'을 눌러야 변경됩니다.", MessageType.Info);
        EditorGUI.BeginChangeCheck();
        definition = (BattleObjectDefinitionSO)EditorGUILayout.ObjectField("오브젝트 SO", definition, typeof(BattleObjectDefinitionSO), false);
        if (EditorGUI.EndChangeCheck() && definition) { scale = definition.modelScale; height = definition.modelHeightScale; }
        stage = EditorGUILayout.Popup("맵", stage, Stages);
        monster = (GameObject)EditorGUILayout.ObjectField("비교 몬스터 프리팹", monster, typeof(GameObject), false);
        scale = Mathf.Max(.1f, EditorGUILayout.FloatField("전체 배율", scale));
        height = Mathf.Max(.1f, EditorGUILayout.FloatField("세로 추가 배율", height));
        using (new EditorGUI.DisabledScope(!definition || EditorApplication.isPlayingOrWillChangePlaymode))
        {
            if (GUILayout.Button("미리보기 생성 / 갱신 + 촬영")) Build(definition, scale, height, stage, monster);
            if (GUILayout.Button("현재 크기를 SO에 적용"))
            {
                Undo.RecordObject(definition, "Battle object scale");
                definition.modelScale = scale; definition.modelHeightScale = height;
                EditorUtility.SetDirty(definition); AssetDatabase.SaveAssetIfDirty(definition);
            }
        }
        if (GUILayout.Button("저장된 프리뷰 씬 열기") && AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath))
        {
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) EditorSceneManager.OpenScene(ScenePath);
        }
    }

    static void Build(BattleObjectDefinitionSO source, float scale, float height, int stage, GameObject monster)
    {
        var existing = SceneManager.GetSceneByPath(ScenePath);
        bool keepOpen = existing.IsValid() && existing.isLoaded;
        if (existing.IsValid() && existing.isLoaded)
        {
            if (existing.isDirty && !EditorSceneManager.SaveModifiedScenesIfUserWantsTo(new[] { existing })) return;
        }
        var previous = SceneManager.GetActiveScene();
        var lights = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None).Select(l => (l, l.enabled)).ToArray();
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        if (existing.IsValid() && existing.isLoaded) EditorSceneManager.CloseScene(existing, true);
        var definition = UnityEngine.Object.Instantiate(source);
        Material material = null;
        try
        {
            SceneManager.SetActiveScene(scene);
            foreach (var e in lights) if (e.l) e.l.enabled = false;
            definition.modelScale = scale; definition.modelHeightScale = height;
            var map = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Maps[stage])); map.name = "Map";
            var layout = map.GetComponentInChildren<QuestStageMapLayout>(); UnityEngine.Random.InitState(1); layout.ActivateArea(QuestRouteNodeType.Battle);
            var board = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/SpawnPointManager.prefab")).GetComponent<SpawnPointManager>(); board.name = "Battle Grid";
            var anchor = layout.GetBattleSpawnPoint(); board.transform.SetPositionAndRotation(anchor.position, anchor.rotation);
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var c in root.GetComponentsInChildren<Camera>(true)) c.enabled = false;
                foreach (var l in root.GetComponentsInChildren<Light>(true)) l.enabled = false;
            }
            var camera = board.GetComponentsInChildren<Camera>(true).First(c => c.name == "MainCamera"); camera.gameObject.SetActive(true); camera.enabled = true; camera.cullingMask = 1 << 30;
            var data = camera.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>(); if (data) { data.renderPostProcessing = false; data.volumeLayerMask = 0; data.cameraStack.Clear(); }
            RenderSettings.ambientMode = AmbientMode.Trilight; RenderSettings.ambientSkyColor = new Color(.6f,.64f,.7f); RenderSettings.ambientEquatorColor = new Color(.35f,.38f,.42f); RenderSettings.ambientGroundColor = new Color(.2f,.2f,.2f); RenderSettings.fog = false;
            var sun = new GameObject("Preview Light").AddComponent<Light>(); sun.type = LightType.Directional; sun.intensity = .8f; sun.cullingMask = 1 << 30; sun.transform.rotation = Quaternion.Euler(45,-30,0);
            board.TryCellPosition(0,out var a); board.TryCellPosition(4,out var b); board.TryCellPosition(1,out var d);
            const string materialPath = "Assets/Scripts/Test/BattleObjectPreviewGrid.mat";
            material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (!material) { material = new Material(Shader.Find("Universal Render Pipeline/Unlit")); material.color = new Color(.1f,.8f,.8f); AssetDatabase.CreateAsset(material, materialPath); }
            for (int cell = 0; cell < 32; cell++)
            {
                board.TryCellPosition(cell,out var pos); var x=(b-a)*.46f; var z=(d-a)*.46f;
                var line = new GameObject("Tile " + cell).AddComponent<LineRenderer>(); line.transform.SetParent(board.transform,true); line.sharedMaterial=material; line.widthMultiplier=.018f; line.positionCount=5;
                line.SetPositions(new[]{pos-x-z+Vector3.up*.04f,pos+x-z+Vector3.up*.04f,pos+x+z+Vector3.up*.04f,pos-x+z+Vector3.up*.04f,pos-x-z+Vector3.up*.04f});
            }
            foreach (int cell in new[]{4,7,14})
            {
                var human=UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/Character/P09_Human_Variant_Male.prefab")); human.name="Character Reference " + cell;
                foreach (var canvas in human.GetComponentsInChildren<Canvas>(true)) canvas.gameObject.SetActive(false);
                foreach (var t in human.GetComponentsInChildren<Transform>(true)) if(t.name.Contains("WeaponRoot")) t.gameObject.SetActive(false);
                board.TryCellPosition(cell,out var pos); human.transform.SetPositionAndRotation(pos,Quaternion.LookRotation(b-a));
            }
            if (monster)
            {
                var reference=UnityEngine.Object.Instantiate(monster); reference.name="Monster Reference - " + monster.name;
                board.TryCellPosition(22,out var pos); reference.transform.SetPositionAndRotation(pos,Quaternion.LookRotation(a-b));
                foreach(var canvas in reference.GetComponentsInChildren<Canvas>(true)) canvas.gameObject.SetActive(false);
            }
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(SpawnPointManager).GetField("terrainDefinitions",flags).SetValue(board,new[]{definition});
            typeof(SpawnPointManager).GetMethod("DrawTerrain",flags).Invoke(board,new object[]{new SpawnPointManager.TerrainPiece{definitionId=definition.uid,cell=18,kind=definition.kind,stageKey=Stages[stage]}});
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer=30;
                foreach (var script in root.GetComponentsInChildren<MonoBehaviour>(true).Reverse())
                    if (script && script.GetType().Assembly == typeof(SpawnPointManager).Assembly) UnityEngine.Object.DestroyImmediate(script);
            }
            EditorSceneManager.SaveScene(scene,ScenePath);
            Directory.CreateDirectory("Temp/BattleObjectPreview");
            var rt=new RenderTexture(1600,900,24); var old=RenderTexture.active; camera.targetTexture=rt;
            try
            {
                camera.Render(); RenderTexture.active=rt; var image=new Texture2D(1600,900,TextureFormat.RGB24,false);
                try { image.ReadPixels(new Rect(0,0,1600,900),0,0); image.Apply(); File.WriteAllBytes("Temp/BattleObjectPreview/Latest.png",image.EncodeToPNG()); }
                finally { UnityEngine.Object.DestroyImmediate(image); }
            }
            finally { camera.targetTexture=null; RenderTexture.active=old; UnityEngine.Object.DestroyImmediate(rt); }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(definition);
            if (!keepOpen) EditorSceneManager.CloseScene(scene,true);
            if(previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
            else if (keepOpen) SceneManager.SetActiveScene(scene);
            foreach(var e in lights) if(e.l) e.l.enabled=e.enabled;
        }
        AssetDatabase.Refresh();
    }
}

