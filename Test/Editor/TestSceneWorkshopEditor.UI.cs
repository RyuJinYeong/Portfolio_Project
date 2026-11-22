using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public static partial class TestSceneWorkshopEditor
{
    const string CatalogPath = "Assets/Prefab/Test/InGameUIPreview.prefab";
    const BindingFlags Fields = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    static List<ItemDefinitionSO> previewItems;

    [MenuItem("Tools/LL/Test Scene/Refresh In-Game UI Examples")]
    static void UpdateUI()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        var existing = SceneManager.GetSceneByPath(ScenePath);
        if (existing.IsValid() && existing.isDirty) throw new InvalidOperationException("TestScene을 먼저 저장하세요.");
        var previous = SceneManager.GetActiveScene();
        var scene = existing.IsValid() ? existing : EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
        SceneManager.SetActiveScene(scene);
        var sources = new List<Scene>();
        var catalog = new GameObject("InGameUIPreview", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        catalog.SetActive(false);
        catalog.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = catalog.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; scaler.referenceResolution = new Vector2(1920,1080); scaler.matchWidthOrHeight = .5f;
        var entries = new List<TestSceneManager.Panel>();
        var covered = new HashSet<string>();
        try
        {
            cachedSkills=null; cachedTraits=null;
            previewItems = AssetDatabase.FindAssets("t:ItemDefinitionSO", new[]{"Assets/SO"}).Select(g => AssetDatabase.LoadAssetAtPath<ItemDefinitionSO>(AssetDatabase.GUIDToAssetPath(g))).Where(i => i != null && i.icon != null).OrderBy(i=>i.uid).ToList();
            foreach (var path in new[]{"Assets/Scenes/GameScene.unity", "Assets/Scenes/Lobby.unity"})
            {
                var sourceScene = EditorSceneManager.OpenPreviewScene(path); sources.Add(sourceScene);
                foreach(var sourceRoot in sourceScene.GetRootGameObjects())
                {
                    var sourceCanvas=sourceRoot.GetComponent<Canvas>();
                    if(sourceCanvas==null || sourceRoot.name=="TownMenuCanvas")continue;
                    sourceCanvas.renderMode=RenderMode.WorldSpace;
                    var sourceScaler=sourceRoot.GetComponent<CanvasScaler>();if(sourceScaler!=null)sourceScaler.enabled=false;
                    ((RectTransform)sourceRoot.transform).sizeDelta=new Vector2(1920,1080);
                }
                var transforms = sourceScene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).ToArray();
                if (path.Contains("GameScene"))
                {
                    var ui = transforms.First(t => t.name == "UIManager_Canvas");
                    foreach (Transform child in ui)
                    {
                        if (new[]{"TownUI","CompanyOperationsUI","Alert"}.Contains(child.name))
                        { foreach (Transform panel in child) Add(panel.gameObject, path, "마을 / " + panel.name); }
                        else if (child.GetComponentsInChildren<Graphic>(true).Length > 0 && child.name != "Setting") Add(child.gameObject,path,"인게임 / " + child.name);
                    }
                    foreach (string name in new[]{"QuestPanel","QuestPreferencePanel","Dialog_CounterPanel","HireDialog","DismissDialog","InsufficientGoldDialog","QuestEncounterDialog"})
                    {
                        var source = transforms.FirstOrDefault(t => t.name == name);
                        if(source != null) Add(source.gameObject,path,"상세 / " + name);
                    }
                    var coordinator=ui.GetComponentInChildren<MultiplayerDecisionPanel>(true);
                    if(coordinator!=null)
                    {
                        if(coordinator.panel!=null)Add(coordinator.panel,path,"협동 / 공동 선택");
                        if(coordinator.battlePanel!=null)Add(coordinator.battlePanel,path,"협동 / 전투 진행 상태");
                    }
                    var statusCanvas=transforms.FirstOrDefault(t=>t.name=="CharacterStatusCanvas");
                    if(statusCanvas!=null)Add(statusCanvas.gameObject,path,"전투 / 캐릭터 상태 HUD");
                    foreach(var popup in transforms.Where(t=>t.GetComponent<EscapeWindow>()!=null && (t.name.Contains("Dialog") || t.name.Contains("Confirm"))).ToArray())Add(popup.gameObject,path,"확인창 / "+popup.name);
                    var route = transforms.First(t => t.GetComponent<QuestNodeMapPanel>() != null).gameObject;
                    Add(route,path,"지도 / 협동 경로 투표",1);
                    Add(route,path,"지도 / 탐욕 던전 경로",2);
                    var encounter = transforms.First(t => t.GetComponent<QuestEncounterDialog>() != null).gameObject;
                    Add(encounter,path,"협동 / 인카운터 선택",1);
                    Add(transforms.First(t => t.GetComponent<GreedDungeonPanel>() != null).gameObject,path,"협동 / 탐욕 던전 보상 선택",1);
                    var forge = transforms.First(t => t.GetComponent<CraftingWindowUI>() != null).gameObject;
                    var formation = transforms.First(t => t.GetComponent<PartyFormationPanel>() != null).gameObject;
                    Add(formation,path,"편성 / 협동 원정",1);
                    Add(formation,path,"편성 / 구출 의뢰",2);
                    Add(formation,path,"편성 / 탐욕 던전",3);
                    Add(formation,path,"편성 / 친선전",4);
                    Add(forge,path,"제작 / 자유 연금",1);
                    var recruit = transforms.First(t => t.name == "RecruitPanel").gameObject;
                    Add(recruit,path,"고용 / 특성 탭",1); Add(recruit,path,"고용 / 스킬 탭",2);
                    var character = transforms.First(t => t.name == "CharacterManagementPanel").gameObject;
                    Add(character,path,"단원 관리 / 특성 탭",1); Add(character,path,"단원 관리 / 스킬 탭",2);
                }
                else
                {
                    foreach(var root in sourceScene.GetRootGameObjects().Where(r => new[]{"CanvasLogin","CanvasMenu","CanvasOptions","CharacterCreation"}.Contains(r.name))) Add(root,path,"로비 / " + root.name);
                    foreach(var source in transforms.Where(t => new[]{"MultiplayerPanel","TraitSelect Variant","ConfirmWindow2","CustomizationPanel","CharacterSetupPanel"}.Contains(t.name))) Add(source.gameObject,path,"로비 상세 / " + source.name);
                }
            }
            var dependencies = AssetDatabase.GetDependencies(new[]{"Assets/Scenes/GameScene.unity","Assets/Scenes/Lobby.unity"},true)
                .Where(p => p.EndsWith(".prefab") && (p.StartsWith("Assets/Prefab/InventoryUI/") || p.StartsWith("Assets/Prefab/UIPrefab/")) && !p.Contains("/Original/"));
            foreach(string path in dependencies.OrderBy(p=>p))
            {
                var source = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (source == null || source.GetComponentsInChildren<Graphic>(true).Length == 0 || covered.Contains(path)) continue;
                Add(source,path,"연결 프리팹 / " + source.name);
            }
            var loot = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/InventoryUI/BattleLoot.prefab");
            foreach(var state in new[]{(1,"입찰·양보 대기"),(2,"주사위 분배"),(3,"동점 재굴림"),(4,"분배 결과")}) Add(loot,AssetDatabase.GetAssetPath(loot),"협동 루팅 / " + state.Item2,state.Item1);
            var manager = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<TestSceneManager>(true)).Single();
            if(manager.previewUIRoot != null) Object.DestroyImmediate(manager.previewUIRoot);
            PrefabUtility.SaveAsPrefabAsset(catalog,CatalogPath);
            Object.DestroyImmediate(catalog);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(CatalogPath),scene);
            manager.previewUIRoot = instance; manager.panels.Clear();
            for(int i=0;i<entries.Count;i++) { entries[i].instance = instance.transform.GetChild(i).gameObject; manager.panels.Add(entries[i]); }
            BuildCatalogControls(manager);
            EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); AssetDatabase.SaveAssetIfDirty(AssetDatabase.LoadMainAssetAtPath(CatalogPath)); AssetDatabase.SaveAssetIfDirty(AssetDatabase.LoadMainAssetAtPath(UiPath));
            File.WriteAllLines(Work+"ui-catalog.txt",manager.panels.Select((p,i)=>$"{i+1}. {p.label} | {p.sourcePath} | {p.sourceHierarchy}"));
            File.WriteAllText(Work+"ui-updated.txt",$"{entries.Count} UI examples. Animation scene preserved. {DateTime.Now:O}");
        }
        finally
        {
            if(catalog != null) Object.DestroyImmediate(catalog);
            foreach(var source in sources) EditorSceneManager.ClosePreviewScene(source);
            if(!existing.IsValid()) EditorSceneManager.CloseScene(scene,true);
            if(previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
        }
        Validate();

        void Add(GameObject source,string path,string label,int variant=0)
        {
            File.WriteAllText(Work+"ui-progress.txt", entries.Count+" : "+label);
            string hierarchy = PathOf(source.transform);
            if(entries.Any(p=>p.sourcePath==path && p.sourceHierarchy==hierarchy && p.variant==variant)) return;
            string prefabPath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(source);
            if(!string.IsNullOrEmpty(prefabPath)) covered.Add(prefabPath);
            covered.Add(path);
            var wrapper = new GameObject($"{entries.Count+1:000} {label}",typeof(RectTransform));
            wrapper.transform.SetParent(catalog.transform,false);
            var wr = (RectTransform)wrapper.transform; wr.anchorMin=wr.anchorMax=wr.pivot=new Vector2(.5f,.5f); wr.sizeDelta=new Vector2(1920,1080); wr.anchoredPosition=new Vector2(225,-20); wr.localScale=Vector3.one*.72f;
            var clone = Object.Instantiate(source,wrapper.transform,false); clone.name=source.name;
            var rect = clone.GetComponent<RectTransform>();
            if(rect!=null)
            {
                Vector2 size = source.GetComponent<RectTransform>().rect.size;
                bool worldUI=source.GetComponentInParent<Canvas>(true)?.renderMode==RenderMode.WorldSpace && source.GetComponentInParent<Canvas>(true)?.name=="TownMenuCanvas";
                if(size.x<=0)size.x=1920; if(size.y<=0)size.y=1080;
                rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(.5f,.5f); rect.sizeDelta=size;
                rect.localPosition=Vector3.zero; rect.anchoredPosition=Vector2.zero; rect.localScale=Vector3.one*(worldUI?500:1); rect.localRotation=Quaternion.identity;
                if(source.GetComponent<Canvas>()!=null && source.transform.parent==null) rect.sizeDelta=new Vector2(1920,1080);
            }
            if(rect!=null) wr.localScale=Vector3.one*Mathf.Clamp(Mathf.Min(1320/Mathf.Max(1,rect.rect.width),840/Mathf.Max(1,rect.rect.height)),.35f,2.2f);
            foreach(var canvas in clone.GetComponentsInChildren<Canvas>(true)) { canvas.enabled=true; canvas.overrideSorting=false; canvas.sortingOrder=0; }
            foreach(var cs in clone.GetComponentsInChildren<CanvasScaler>(true)) Object.DestroyImmediate(cs);
            clone.SetActive(true);
            foreach(var group in clone.GetComponentsInChildren<CanvasGroup>(true)) {group.alpha=1; group.interactable=true;group.blocksRaycasts=true;}
            var room=source.GetComponentInParent<MultiplayerRoomPanel>(true);
            if(room!=null)
            {
                foreach(var pair in new[]{(room.statusText,"협동 원정 · 연결됨"),(room.membersText,"로웬 · 호스트 · 준비 완료\n미라 · 준비 완료\n카일 · 준비 중\n세라 · 준비 중"),(room.capacityText,"4명"),(room.modeText,"협동 원정"),(room.readyText,"준비 완료")})
                {
                    if(pair.Item1==null || !pair.Item1.transform.IsChildOf(source.transform))continue;
                    string relative=AnimationUtility.CalculateTransformPath(pair.Item1.transform,source.transform);
                    Set(clone.transform.Find(relative)?.GetComponent<TMP_Text>(),pair.Item2);
                }
            }
            var tooltip=source.GetComponentInParent<TooltipManager>(true);
            if(tooltip!=null && source==tooltip.tooltipObject)
            {
                foreach(var pair in new[]{(tooltip.skillNameText,cachedSkills?.FirstOrDefault()?.skillName ?? "공격 스킬"),(tooltip.skillTypeText,"공격 스킬"),(tooltip.skillSpeedText,"발동속도 "+cachedSkills?.FirstOrDefault()?.activationSpeed),(tooltip.costText,"지구력 "+cachedSkills?.FirstOrDefault()?.staminaCost+" 소모"),(tooltip.descriptionText,"대상에게 물리 피해를 입힙니다.")})
                {
                    if(pair.Item1==null || !pair.Item1.transform.IsChildOf(source.transform))continue;
                    var target=clone.transform.Find(AnimationUtility.CalculateTransformPath(pair.Item1.transform,source.transform))?.GetComponent<Text>();
                    if(target!=null)target.text=pair.Item2;
                }
                if(tooltip.skillIcon!=null && tooltip.skillIcon.transform.IsChildOf(source.transform))
                {var icon=clone.transform.Find(AnimationUtility.CalculateTransformPath(tooltip.skillIcon.transform,source.transform))?.GetComponent<RawImage>();if(icon!=null)icon.texture=cachedSkills?.FirstOrDefault()?.icon;}
            }
            if(clone.name=="TooltipPanel") foreach(Transform child in clone.transform)child.gameObject.SetActive(child.name!="SkillRangeTooltip");
            if(clone.name=="tooltip")
            {var text=clone.GetComponent<TMP_Text>();if(text!=null){text.text="<b>근력</b>\n무기 기반 물리 피해에 영향을 줍니다.";text.rectTransform.sizeDelta=new Vector2(180,90);}}
            if(clone.name=="CounterChanceCursorText")Set(clone.GetComponent<TMP_Text>(),"대응 성공률 78%");
            FillPreview(clone,variant);
            FillLists(clone,variant);
            foreach(var icon in clone.GetComponentsInChildren<RawImage>(true)) if(icon.texture!=null) icon.color=Color.white;
            foreach(var t in clone.GetComponentsInChildren<Transform>(true).Where(t=>t.name=="BlackTransition" || t.name=="SmokeEffect")) t.gameObject.SetActive(false);
            foreach(var component in clone.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if(component==null)continue;
                string ns=component.GetType().Namespace??"";
                if(ns!="TMPro" && !ns.StartsWith("UnityEngine.UI") && !ns.StartsWith("UnityEngine.EventSystems")) Object.DestroyImmediate(component);
            }
            foreach(var t in clone.GetComponentsInChildren<Transform>(true)) GameObjectUtility.RemoveMonoBehavioursWithMissingScript(t.gameObject);
            foreach(var behaviour in clone.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if(behaviour==null)continue;
                var serialized=new SerializedObject(behaviour);var property=serialized.GetIterator();bool changed=false;
                while(property.Next(true))
                    if(property.name=="m_PersistentCalls")
                    {var calls=property.FindPropertyRelative("m_Calls");if(calls!=null && calls.isArray && calls.arraySize>0){calls.ClearArray();changed=true;}}
                if(changed)serialized.ApplyModifiedPropertiesWithoutUndo();
            }
            foreach(var b in clone.GetComponentsInChildren<Button>(true)) b.onClick=new Button.ButtonClickedEvent();
            foreach(var s in clone.GetComponentsInChildren<Slider>(true)) s.onValueChanged=new Slider.SliderEvent();
            foreach(var t in clone.GetComponentsInChildren<Toggle>(true)) t.onValueChanged=new Toggle.ToggleEvent();
            foreach(var input in clone.GetComponentsInChildren<TMP_InputField>(true)) {input.onValueChanged=new TMP_InputField.OnChangeEvent();input.onEndEdit=new TMP_InputField.SubmitEvent();input.readOnly=true;}
            foreach(var anim in clone.GetComponentsInChildren<Animator>(true)) Object.DestroyImmediate(anim);
            foreach(var raycaster in clone.GetComponentsInChildren<GraphicRaycaster>(true)) Object.DestroyImmediate(raycaster);
            foreach(var nestedCanvas in clone.GetComponentsInChildren<Canvas>(true).Reverse()) Object.DestroyImmediate(nestedCanvas);
            FitPreview(clone,wr);
            wrapper.SetActive(false);
            entries.Add(new TestSceneManager.Panel{label=label,source=AssetDatabase.LoadAssetAtPath<GameObject>(string.IsNullOrEmpty(prefabPath)?path:prefabPath),sourcePath=path,sourceHierarchy=hierarchy,variant=variant,previewScale=wr.localScale.x});
        }
    }

    static string PathOf(Transform t) => t.parent == null ? t.name : PathOf(t.parent)+"/"+t.name;

    static void Set(TMP_Text text,string value) {if(text!=null)text.text=value;}
    static void Field(Component c,string name,string value)
    {
        var v=c.GetType().GetField(name,Fields)?.GetValue(c);
        if(v is TMP_Text t)t.text=value;
        else if(v is Text legacy)legacy.text=value;
        else if(v is TMP_InputField input)input.SetTextWithoutNotify(value);
    }
    static void FillPreview(GameObject root,int variant)
    {
        foreach(var map in root.GetComponentsInChildren<QuestNodeMapPanel>(true))
        {
            map.transform.Find("RouteBoard")?.gameObject.SetActive(true);
            foreach(var dialog in map.GetComponentsInChildren<QuestEncounterDialog>(true))dialog.gameObject.SetActive(false);
            Set(map.questTitleText,variant==2?"탐욕 던전 · T1 · 3층":"숲의 위협 제거 · T1"); Set(map.progressText,"진행 단계 2 / 7");
            Set(map.statusText,variant==1?"협동 원정 · 다음 목적지 투표 중 (2 / 4)":"밝은 노드는 탐지된 목적지입니다.");
            foreach(Transform child in map.nodeContainer.Cast<Transform>().ToArray())Object.DestroyImmediate(child.gameObject);
            foreach(Transform child in map.lineContainer.Cast<Transform>().ToArray())Object.DestroyImmediate(child.gameObject);
            var nodes=new List<QuestRouteNode>();
            for(int depth=0;depth<8;depth++) for(int col=0;col<(depth==0||depth==7?1:2);col++)
                nodes.Add(new QuestRouteNode{id=nodes.Count,depth=depth,column=col,type=depth==0?QuestRouteNodeType.Start:depth==7?(variant==2?QuestRouteNodeType.GreedGate:QuestRouteNodeType.Boss):depth==4?QuestRouteNodeType.Rest:depth==6?QuestRouteNodeType.Elite:depth==3?(variant==2?QuestRouteNodeType.GreedChest:QuestRouteNodeType.RandomEncounter):QuestRouteNodeType.Battle,cleared=depth<2});
            foreach(var node in nodes)node.nextNodeIds=nodes.Where(n=>n.depth==node.depth+1).Select(n=>n.id).ToList();
            var dict=(Dictionary<int,RectTransform>)typeof(QuestNodeMapPanel).GetField("nodeRects",Fields).GetValue(map);
            foreach(var node in nodes)
            {
                var item=Object.Instantiate(map.nodeItemPrefab,map.nodeContainer);item.gameObject.SetActive(true);
                var r=(RectTransform)item.transform;r.anchorMin=r.anchorMax=new Vector2(0,.5f);r.pivot=new Vector2(.5f,.5f);
                r.anchoredPosition=(Vector2)typeof(QuestNodeMapPanel).GetMethod("GetNodePosition",Fields).Invoke(map,new object[]{nodes,node,7});
                item.Bind(node,node.depth<=4||node.depth==7,node.depth==2,node.id==1,null);dict[node.id]=r;
                if(variant==1 && node.depth==2)AddVoters(item.transform,1,true);
            }
            typeof(QuestNodeMapPanel).GetMethod("BuildLines",Fields).Invoke(map,new object[]{nodes});
        }
        foreach(var m in root.GetComponentsInChildren<ExpeditionMapPanel>(true))
        {
            Set(m.detailTitle,"숲"); Set(m.detailText,"숲의 위협 제거\nT1 · 보통\n권장 Lv.5 · 권장 3명\n\n수락한 의뢰입니다. 파티를 편성한 뒤 출발하세요.");
            Set(m.statusText,"목적지를 선택한 뒤 파티를 편성하세요."); Set(m.formationLabel,"파티 편성");
            Set(m.boardLabel,"수락 의뢰 보기"); Set(m.pageText,"지역 파견 0건 · 1/1"); Set(m.townLabel,""); Set(m.greedLabel,"열쇠 2개");
            m.formationButton.interactable=true; m.dispatchDetailButton.interactable=false;
            if(m.tierControls!=null)m.tierControls.SetActive(false);
            foreach(var region in m.regions)
            {
                Set(region.label,region.stageKeys.Contains("Forest")?"수락 의뢰":"");
                bool shown=region.dispatchMissionIds.Contains("mining")||region.dispatchMissionIds.Contains("logging");
                var markers=region.dispatchMarkers??Array.Empty<ExpeditionMapPanel.DispatchMarker>();
                for(int i=0;i<markers.Length;i++)
                {
                    var marker=markers[i]; marker.button.gameObject.SetActive(shown && i==0); marker.workIcon.sprite=region.workIcon;
                    marker.completed.SetActive(region.dispatchMissionIds.Contains("logging"));
                    for(int j=0;j<marker.portraits.Length;j++)
                    {marker.portraits[j].gameObject.SetActive(j<2); marker.portraits[j].texture=m.missingPortrait;}
                }
                if(region.moreDispatchButton!=null)region.moreDispatchButton.gameObject.SetActive(false);
            }
            foreach(var button in m.dispatchButtons)button.gameObject.SetActive(false);
            Set(m.dispatchDetailText,"이 지역에 진행 중인 파견이 없습니다.");
        }
        foreach(var loot in root.GetComponentsInChildren<BattleLootPanel>(true))
        {
            Field(loot,"titleText",variant==0?"전투 보상 · 획득 골드 120":variant==1?"공동 전리품 · 입찰 / 양보를 선택하세요":variant==2?"공동 전리품 · 주사위 분배 중":variant==3?"공동 전리품 · 87 동점, 다시 굴리세요":"공동 전리품 · 로웬 획득 (92)");
            Field(loot,"legacyTitleText",variant==0?"전투 보상":"공동 전리품 · "+new[]{"","선택 대기","주사위 분배","동점 재굴림","로웬 획득 (92)"}[variant]);
            for(int i=0;i<(variant==0?5:1);i++){var slot=Object.Instantiate(loot.itemPrefab,loot.content);slot.gameObject.SetActive(true);FillSlot(slot,previewItems[i],i+1);}
            Label(loot.collectAllButton,variant==0?"모두 획득":"입찰");Label(loot.closeButton,variant==0?"닫기":"양보");
            if(variant>0)AddVoters(loot.transform,variant,false);
        }
        foreach(var encounter in root.GetComponentsInChildren<QuestEncounterDialog>(true))
        {
            Set(encounter.titleText,"버려진 야영지");Set(encounter.bodyText,"꺼진 모닥불 곁에 보급품이 남아 있습니다. 수풀에서는 인기척이 들립니다.\n\n"+(variant==1?"협동 선택 · 2 / 4명 선택 완료":"주변을 살피고 다음 행동을 선택하세요."));
            if(variant==1)
            {
                encounter.SharedChoiceContainer.gameObject.SetActive(true);
                for(int i=0;i<2;i++)
                {
                    var row=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UIPrefab/MultiplayerEncounterRow.prefab"),encounter.SharedChoiceContainer);
                    row.SetActive(true);
                    Label(row.transform.Find("Choice").GetComponent<Button>(),i==0?"남은 보급품만 챙긴다":"주변을 수색한다 · 추가 보상 / 전투 위험");
                    AddVoters(row.transform,0,false,row.transform.Find("Voters"),i==0?3:1,i==0?0:3);
                }
                Set(encounter.bodyText,"꺼진 모닥불 곁에 보급품이 남아 있습니다. 수풀에서는 인기척이 들립니다.\n\n협동 선택 · 4 / 4명 선택 완료");
                encounter.choiceButtonTemplate.gameObject.SetActive(false);
            }
            else if(encounter.choiceButtonTemplate!=null)
            {
                                for(int i=0;i<2;i++)typeof(QuestEncounterDialog).GetMethod("AddButton",Fields).Invoke(encounter,new object[]{i==0?"남은 보급품만 챙긴다":"주변을 수색한다 · 추가 보상 / 전투 위험",null,true});
                encounter.choiceButtonTemplate.gameObject.SetActive(false);
            }
        }
        foreach(var greed in root.GetComponentsInChildren<GreedDungeonPanel>(true))
        {
            Set(greed.titleText,"더 깊은 곳으로");Set(greed.remainingText,"T1 · 3층 완료\n전리품 7개 · 다음 층 보상 강화 선택");
            int[] rewards={0,5,8};string[] texts={"무기 보상 가중치 증가\n\n적의 물리 방어력 증가","에픽 장비 보상 가중치 증가\n\n아군 정신력 회복량 감소","다음 티어 장비 등장 가능\n\n아군 회복량 감소"};
            for(int i=0;i<greed.choiceTitles.Length;i++){Set(greed.choiceTitles[i],GreedDungeon.ChoiceTitle(new GreedDungeonChoice{reward=rewards[i%3]}));Set(greed.choiceDescriptions[i],texts[i%3]);greed.choiceFlags[i].sprite=greed.strengthFlags[i%3];greed.choiceButtons[i].gameObject.SetActive(true);}Set(greed.actionText,"귀환");
            for(int i=0;i<greed.choiceVoters.Length;i++)
            {
                greed.choiceVoters[i].gameObject.SetActive(variant==1);
                if(variant==1)AddVoters(greed.transform,0,false,greed.choiceVoters[i],i==0?2:1,i==0?0:i+1);
            }
        }
        foreach(var crafting in root.GetComponentsInChildren<CraftingWindowUI>(true)){crafting.forge.gameObject.SetActive(variant==0);crafting.alchemy.gameObject.SetActive(variant==1);if(crafting.forgeTabSelection!=null)crafting.forgeTabSelection.SetActive(variant==0);if(crafting.alchemyTabSelection!=null)crafting.alchemyTabSelection.SetActive(variant==1);}
        foreach(var shop in root.GetComponentsInChildren<TownShopPanel>(true))
        {
            Set(shop.goldText,"보유 골드 1,250");Set(shop.pageText,"1 / 2");Set(shop.productPageText,"1 / 1");Set(shop.selectionText,"선택한 상품");Set(shop.stockText,"재고 12");Set(shop.totalText,"구매 가격 30 G");
            for(int i=0;i<shop.productIcons.Length;i++){var item=previewItems[i%previewItems.Count];shop.productIcons[i].texture=item.icon;Set(shop.productNames[i],item.itemName);Set(shop.productAmounts[i],"12");shop.productButtons[i].gameObject.SetActive(true);}
            for(int i=0;i<shop.storageIcons.Length;i++){shop.storageIcons[i].texture=previewItems[(i+6)%previewItems.Count].icon;Set(shop.storageAmounts[i],"3");}
        }
        foreach(var slot in root.GetComponentsInChildren<InventoryItemSlotUI>(true)) if(slot.icon!=null && slot.icon.texture==null)FillSlot(slot,previewItems[Array.IndexOf(root.GetComponentsInChildren<InventoryItemSlotUI>(true),slot)%previewItems.Count],3);
        foreach(var c in root.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if(c==null)continue;
            switch(c.GetType().Name)
            {
                case "CompanyManagementPanel":Field(c,"goldText","보유 골드 1,250");Field(c,"rosterText","보유 단원 4 / 5");Field(c,"selectedTitle","용병단 숙소 · Lv.1");Field(c,"currentText","현재 정원 5명");Field(c,"nextText","다음 정원 7명");Field(c,"costText","업그레이드 비용 500 G");break;
                case "ExpeditionReportPanel":Field(c,"titleText","원정 보고서 · 숲의 위협 제거");Field(c,"goldText","획득 골드 470\n지출 120 · 순이익 350");Field(c,"itemsText","목재 ×3\n가죽 ×2\n탐욕 던전 열쇠 ×1");Field(c,"pendingText","단원 전원 귀환");Field(c,"pageText","1 / 1");var report=(ExpeditionReportPanel)c;report.pageText.gameObject.SetActive(false);report.previousPageButton.gameObject.SetActive(false);report.nextPageButton.gameObject.SetActive(false);break;
                case "DispatchPanel":Field(c,"headerText","자동 파견 · 1 / 2 진행 중");Field(c,"detailText","벌목 · T1 · 보통\n전문성 135 / 100\n선택 인원 2 / 3\n보급비 60 G · 출전비 40 G");Field(c,"reportText","약초 채집 완료\n기본 보상 약초 ×3 · 추가 보상 ×1");Field(c,"tierText","T1");Field(c,"difficultyText","보통");break;
                case "PartyFormationPanel":Field(c,"questTitleText","숲의 위협 제거");Field(c,"questInfoText","T1 · 보통 · 우두머리 토벌");Field(c,"totalSortiePayText","출전비 100 G");Field(c,"partyInfoText","전열 2 · 후열 2");Field(c,"multiplayerStatusText","협동 원정 · 2 / 4명 준비 완료");Field(c,"lobbyChatLogText","[로웬] 전열을 맡겠습니다.\n[미라] 준비 완료!");Field(c,"roomCodeText","테스트 방 · 123456");break;
                case "ForgePanel":Field(c,"detailText","철제 장검\n필요 재료: 광석 ×2 · 목재 ×1 · 가죽 ×1\n제작자: 로웬 · 대장장이");Field(c,"feedbackText","습득한 제작법 · 재료 충족");break;
                case "AlchemyPanel":Field(c,"resultText","생명력 회복제 ×2\nB급 · 품질 75%\n체력 회복 42 · 포션 내성 +8");Field(c,"feedbackText","용매 2 · 혈액 1 · 약초 1 · 촉매 1");break;
                case "TownCharacterManagementPanel":Field(c,"characterNameText","로웬");Field(c,"levelText","Lv. 12");break;
            }
        }
        foreach(var t in root.GetComponentsInChildren<Transform>(true))
        {
            if(t.name=="StatsPreview")t.gameObject.SetActive(variant==0);
            if(t.name=="TraitsPreview")t.gameObject.SetActive(variant==1);
            if(t.name=="SkillsPreview")t.gameObject.SetActive(variant==2);
            if(t.name=="MultiplayerStatusText")Set(t.GetComponent<TMP_Text>(),"협동 원정 · 2 / 4명 준비 완료");
            if(t.name=="MembersText")Set(t.GetComponent<TMP_Text>(),"로웬 (호스트) · 준비 완료\n미라 · 준비 완료\n카일 · 준비 중\n세라 · 준비 중");
        }
    }
    static void FillSlot(InventoryItemSlotUI slot,ItemDefinitionSO item,int count)
    {
        if(slot.icon!=null){slot.icon.texture=item.icon;slot.icon.enabled=true;}Set(slot.nameText,item.itemName);Set(slot.countText,count.ToString());if(slot.countText!=null)slot.countText.gameObject.SetActive(count>1);if(slot.legacyNameText!=null)slot.legacyNameText.text=item.itemName;if(slot.legacyCountText!=null)slot.legacyCountText.text=count>1?count.ToString():"";
    }
    static void Label(Button button,string value)
    {
        if(button==null)return;foreach(var t in button.GetComponentsInChildren<TMP_Text>(true))t.text=value;foreach(var t in button.GetComponentsInChildren<Text>(true))t.text=value;
    }
    static void AddVoters(Transform parent,int state,bool compact,Transform existing=null,int voterCount=-1,int firstVoter=0)
    {
        var voters=existing;
        if(voters==null)
        {
            var row=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UIPrefab/MultiplayerDecisionRow.prefab"),parent);
            voters=row.transform.Find("Voters");voters.SetParent(parent,false);Object.DestroyImmediate(row);
            var r=(RectTransform)voters;r.anchorMin=r.anchorMax=new Vector2(.5f,0);r.pivot=new Vector2(.5f,compact?1:0);r.anchoredPosition=new Vector2(0,compact?-8:54);r.localScale=Vector3.one*(compact?1:.42f);
        }
        voters.gameObject.SetActive(true);
        string[] names={"로웬","미라","카일","세라"};string[] values=state==3?new[]{"87→?","87→?","32","양보"}:state==4?new[]{"92","61","32","양보"}:state==2?new[]{"92","?","32","양보"}:new[]{"입찰","입찰","대기","양보"};
        for(int i=0;i<voters.childCount;i++)
        {
            int count=voterCount<0?(compact?1:4):voterCount;
            var badge=voters.GetChild(i);badge.gameObject.SetActive(i<count);if(i>=count)continue;
            int characterIndex=compact?parent.GetSiblingIndex()%4:(firstVoter+i)%4;
            Set(badge.Find("Name")?.GetComponent<TMP_Text>(),names[characterIndex]);Set(badge.Find("Value")?.GetComponent<TMP_Text>(),compact||state==0?"":values[i]);
            var border=badge.Find("Border")?.GetComponent<Image>();if(border!=null)border.color=new[]{new Color(.4f,.7f,1),new Color(1,.65f,.3f),new Color(.5f,.9f,.5f),new Color(.9f,.5f,.8f)}[characterIndex];
            if(compact){var br=(RectTransform)badge;br.anchorMin=br.anchorMax=new Vector2(.5f,1);br.pivot=new Vector2(.5f,.5f);br.localScale=Vector3.one*.5f;br.anchoredPosition=new Vector2(i%2==0?-43:43,-20-38*(i/2));}
        }
    }
    static void BuildCatalogControls(TestSceneManager manager)
    {
        font=manager.panelLabel.font;
        var controls=PrefabUtility.LoadPrefabContents(UiPath);
        try
        {
            var u=controls.GetComponentsInChildren<Transform>(true).First(t=>t.name=="UIControls");
            var previous=u.Find("CatalogList");if(previous!=null)Object.DestroyImmediate(previous.gameObject);
            var help=u.Find("Help")?.GetComponent<TMP_Text>();if(help!=null){help.text="실제 UI의 샘플 상태입니다.\n계정·서버 연결 없이 디자인을 확인합니다.\n\n원본 수정 후 플레이를 종료하고\nTools > LL > Test Scene >\nRefresh In-Game UI Examples";help.fontSize=17;help.rectTransform.sizeDelta=new Vector2(406,160);}
            var oldZoom=u.Find("UIZoom");if(oldZoom!=null)Object.DestroyImmediate(oldZoom.gameObject);
            var oldCaption=u.Find("UIZoomCaption");if(oldCaption!=null)Object.DestroyImmediate(oldCaption.gameObject);
            Text("UIZoomCaption",u,"미리보기 배율 (기본값: 화면 맞춤)",22,510,406,28,17);
            Slider("UIZoom",u,540,.5f,2f,1);
            var list=Rect("CatalogList",u,22,590,406,390);var scroll=list.gameObject.AddComponent<ScrollRect>();scroll.horizontal=false;
            var view=Rect("Viewport",list,0,0,406,390);view.gameObject.AddComponent<RectMask2D>();view.gameObject.AddComponent<Image>().color=new Color(.08f,.08f,.08f,.6f);
            var content=Rect("Content",view,0,0,406,manager.panels.Count*40);scroll.viewport=view;scroll.content=content;scroll.movementType=ScrollRect.MovementType.Clamped;scroll.scrollSensitivity=30;
            for(int i=0;i<manager.panels.Count;i++)
            {Button("SelectUI_"+i,content,$"{i+1}. {manager.panels[i].label}",0,i*40,406);var button=content.GetChild(i).GetComponent<Button>();button.GetComponent<RectTransform>().sizeDelta=new Vector2(406,38);button.GetComponentInChildren<TMP_Text>().fontSize=17;}
            PrefabUtility.SaveAsPrefabAsset(controls,UiPath);
        }
        finally{PrefabUtility.UnloadPrefabContents(controls);}
        var live=manager.uiControls.transform;
        manager.viewControls=live.root.GetComponentsInChildren<Transform>(true).First(t=>t.name=="ViewControls").gameObject;
        manager.uiZoomSlider=live.Find("UIZoom").GetComponent<Slider>();
        manager.uiZoomSlider.onValueChanged=new Slider.SliderEvent();
        UnityEventTools.AddPersistentListener(manager.uiZoomSlider.onValueChanged,manager.SetUIZoom);
        PrefabUtility.RecordPrefabInstancePropertyModifications(manager.uiZoomSlider);
        foreach(var button in live.GetComponentsInChildren<Button>(true).Where(b=>b.name.StartsWith("SelectUI_")))
        {button.onClick=new Button.ButtonClickedEvent();UnityEventTools.AddIntPersistentListener(button.onClick,manager.SelectPanelAt,int.Parse(button.name.Substring(9)));PrefabUtility.RecordPrefabInstancePropertyModifications(button);}
    }
    static void ValidateCatalog(TestSceneManager manager)
    {
        if(manager.panels.Count<40)throw new Exception("UI catalog incomplete: "+manager.panels.Count);
        foreach(var panel in manager.panels)
        {
            if(panel.instance==null || panel.instance.GetComponentsInChildren<Graphic>(true).Length==0)throw new Exception("Empty UI: "+panel.label);
            foreach(var b in panel.instance.GetComponentsInChildren<MonoBehaviour>(true))
                if(b!=null && b.GetType().Assembly.GetName().Name=="Assembly-CSharp")throw new Exception("Gameplay script in UI example: "+b.GetType().Name);
        }
        var route=manager.panels.First(p=>p.label.Contains("QuestNodeMapPanel")).instance;
        var nodes=route.GetComponentsInChildren<Transform>(true).First(t=>t.name=="RouteNodes");
        if(nodes.childCount<10)throw new Exception("Route sample nodes missing");
        foreach(string state in new[]{"입찰·양보 대기","주사위 분배","동점 재굴림","분배 결과"})
        {
            var panel=manager.panels.First(p=>p.label.Contains(state)).instance;
            if(!panel.GetComponentsInChildren<Transform>(true).Any(t=>t.name=="Voters"))throw new Exception("Voters missing: "+state);
        }
    }    static void FitPreview(GameObject root,RectTransform wrapper)
    {
        if(root.transform is RectTransform rootRect)LayoutRebuilder.ForceRebuildLayoutImmediate(rootRect);
        Vector2 min=new Vector2(float.MaxValue,float.MaxValue),max=new Vector2(float.MinValue,float.MinValue);
        bool found=false;
        foreach(var graphic in root.GetComponentsInChildren<Graphic>(true))
        {
            if(!graphic.enabled || graphic.color.a<.01f)continue;
            bool visible=true;
            for(Transform t=graphic.transform;t!=wrapper;t=t.parent)if(t==null || !t.gameObject.activeSelf){visible=false;break;}
            if(!visible)continue;
            var area=Area(graphic.rectTransform);
            for(Transform t=graphic.transform.parent;t!=null && t!=wrapper;t=t.parent)
                if(t.GetComponent<RectMask2D>()!=null || t.GetComponent<Mask>()!=null)
                {var clip=Area((RectTransform)t);area=UnityEngine.Rect.MinMaxRect(Mathf.Max(area.xMin,clip.xMin),Mathf.Max(area.yMin,clip.yMin),Mathf.Min(area.xMax,clip.xMax),Mathf.Min(area.yMax,clip.yMax));}
            if(area.width<=0 || area.height<=0)continue;
            min=Vector2.Min(min,area.min);max=Vector2.Max(max,area.max);found=true;
        }
        if(!found)return;
        var border=root.GetComponentsInChildren<Image>(true).Where(g=>g.enabled && g.sprite!=null && g.color.a>.1f && (g.type==Image.Type.Sliced || g.name.ToLowerInvariant().Contains("frame") || g.name.ToLowerInvariant().Contains("border") || g.name=="bg"))
            .Where(g=>{for(Transform t=g.transform;t!=wrapper;t=t.parent)if(t==null || !t.gameObject.activeSelf)return false;return true;})
            .Select(g=>Area(g.rectTransform)).Where(a=>a.width>250 && a.height>250).OrderByDescending(a=>a.width*a.height).FirstOrDefault();
        if(border.width>0){min=border.min;max=border.max;}
        if(root.transform.localScale.x==500 && root.transform is RectTransform worldRect){var area=Area(worldRect);min=area.min;max=area.max;}
        var center=(min+max)*.5f;
        root.transform.localPosition-=new Vector3(center.x,center.y,0);
        wrapper.localScale=Vector3.one*Mathf.Clamp(Mathf.Min(1320/Mathf.Max(1,max.x-min.x),840/Mathf.Max(1,max.y-min.y)),.02f,1320f);
        Rect Area(RectTransform r)
        {
            var corners=new Vector3[4];r.GetWorldCorners(corners);
            Vector2 low=new Vector2(float.MaxValue,float.MaxValue),high=new Vector2(float.MinValue,float.MinValue);
            foreach(var c in corners){Vector2 local=wrapper.InverseTransformPoint(c);low=Vector2.Min(low,local);high=Vector2.Max(high,local);}
            return UnityEngine.Rect.MinMaxRect(low.x,low.y,high.x,high.y);
        }
    }}
