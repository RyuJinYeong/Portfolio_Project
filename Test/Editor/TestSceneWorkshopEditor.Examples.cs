using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEditor;
using Object = UnityEngine.Object;

public static partial class TestSceneWorkshopEditor
{
    static SkillDefinitionSO[] cachedSkills;
    static TraitDefinitionSO[] cachedTraits;
    static void FillLists(GameObject root,int variant)
    {
        var skills=cachedSkills ??= AssetDatabase.FindAssets("t:SkillDefinitionSO",new[]{"Assets/SO/Skills"}).Select(g=>AssetDatabase.LoadAssetAtPath<SkillDefinitionSO>(AssetDatabase.GUIDToAssetPath(g))).Where(s=>s!=null && s.icon!=null).Take(6).ToArray();
        var traits=cachedTraits ??= AssetDatabase.FindAssets("t:TraitDefinitionSO",new[]{"Assets/SO"}).Select(g=>AssetDatabase.LoadAssetAtPath<TraitDefinitionSO>(AssetDatabase.GUIDToAssetPath(g))).Where(s=>s!=null).Take(4).ToArray();
        var equipment=previewItems.OfType<EquipmentDefinitionSO>().Take(6).ToArray();
        var materials=previewItems.OfType<MaterialDefinitionSO>().GroupBy(i=>i.materialCategory).Select(g=>g.First()).Take(6).ToArray();
        string[] names={"로웬","미라","카일","세라"};
        var uiSource=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefab/UIManager_Canvas.prefab").GetComponent<UIManager>();
        foreach(var panel in root.GetComponentsInChildren<Transform>(true).Where(t=>t.name=="Dialog_CounterPanel" || t.name=="CounterQueuePanel").ToArray())
        {
            panel.gameObject.SetActive(true);
            var frame=panel.name=="CounterQueuePanel" ? panel.gameObject : Object.Instantiate(uiSource.skillQueueFramePrefab,panel);
            frame.SetActive(true);
            var view=frame.transform;
            Set(view.Find("Title").GetComponent<TMP_Text>(),"로웬 · 대응 예약");
            Set(view.Find("Resources").GetComponent<TMP_Text>(),"잔여 지구력 3 · 정신력 5");
            var attack=AssetDatabase.FindAssets("t:SkillDefinitionSO",new[]{"Assets/SO/Skills"}).Select(g=>AssetDatabase.LoadAssetAtPath<SkillDefinitionSO>(AssetDatabase.GUIDToAssetPath(g))).FirstOrDefault(s=>s.skillName=="얼음 세례") ?? skills.FirstOrDefault();
            var defense=AssetDatabase.FindAssets("t:SkillDefinitionSO",new[]{"Assets/SO/Skills"}).Select(g=>AssetDatabase.LoadAssetAtPath<SkillDefinitionSO>(AssetDatabase.GUIDToAssetPath(g))).FirstOrDefault(s=>s.isCounterSkill && s.icon!=null);
            for(int i=0;i<7;i++)
            {
                var icon=Object.Instantiate(uiSource.skillIconPrefab,view.Find("QueueScroll/Viewport/Content")).transform;
                Set(icon.Find("Order").GetComponent<TMP_Text>(),(i+1)+" · "+attack?.skillName);
                Set(icon.Find("Count").GetComponent<TMP_Text>(),"3명 · 3타");
                icon.Find("Attack").GetComponent<RawImage>().texture=attack?.icon;
                icon.Find("Counter").GetComponent<RawImage>().texture=defense?.icon;
                icon.Find("Selected").gameObject.SetActive(i==0);
            }
            Set(view.Find("DetailTitle").GetComponent<TMP_Text>(),attack?.skillName+" · 3타 개별 판정");
            view.Find("Counter").GetComponent<RawImage>().texture=defense?.icon;
            Set(view.Find("CounterName").GetComponent<TMP_Text>(),defense?.skillName);
            Set(view.Find("CounterCost").GetComponent<TMP_Text>(),"지구력 1 · 정신력 0 / 1회");
            for(int i=0;i<3;i++)
            {
                var entry=Object.Instantiate(uiSource.counterTargetEntryPrefab,view.Find("Targets/Viewport/Content")).transform;
                Set(entry.Find("Name").GetComponent<TMP_Text>(),names[i]);
                Set(entry.Find("Chance").GetComponent<TMP_Text>(),"1타 · "+(78-i*5)+"%");
                entry.Find("Portrait").GetComponent<RawImage>().texture=AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Assets/ClassicRPGUI2/UIElementsPNG/AvatarImage"+(i%2+1)+".png");
            }
        }
        var queue=root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t=>t.name=="TurnQueuePortrait");
        if(queue!=null)for(int i=0;i<5;i++){var card=Object.Instantiate(uiSource.characterPortraitPrefab,queue);card.SetActive(true);foreach(var label in card.GetComponentsInChildren<TMP_Text>(true))label.text=names[i%4];}
        if(root.name=="BattleUI")
        {
            string[,] fields={{"Name","로웬"},{"minHP","120"},{"MAXHP","150"},{"min","18"},{"MAX","24"},{"phATK","25"},{"mgATK","8"},{"phDEF","14"},{"mgDEF","10"},{"TurnTimer","00:32"}};
            foreach(var text in root.GetComponentsInChildren<TMP_Text>(true))for(int i=0;i<fields.GetLength(0);i++)if(text.name==fields[i,0])text.text=fields[i,1];
            int index=0;foreach(var skill in root.GetComponentsInChildren<SkillButton>(true)){var icon=skill.GetComponent<RawImage>();if(icon!=null && skills.Length>0)icon.texture=skills[index++%skills.Length].icon;}
        }
        if(root.name=="ItemTooltip")
        {
            foreach(var text in root.GetComponentsInChildren<Text>(true))
            {
                if(text.name=="Name_text")text.text="날카로운 철제 장검";
                else if(text.name=="Type_text")text.text="T1 · Rare";
                else if(text.name=="Quality_text")text.text="품질 78%";
                else if(text.name=="Tags_text")text.text="한손 · 검술 · 참격";
                else if(text.name=="Description_text")text.text="단단한 철을 벼려 만든 장검.";
                else if(text.name.StartsWith("Stat")){text.text=text.name=="Stat1"?"물리 공격력 +12":text.name=="Stat2"?"기교 +3":"";text.gameObject.SetActive(text.text.Length>0);}
            }
            var icon=root.GetComponentsInChildren<RawImage>(true).FirstOrDefault(i=>i.name=="Icon");if(icon!=null && equipment.Length>0)icon.texture=equipment[0].icon;
        }
        foreach(var inventory in root.GetComponentsInChildren<SharedInventoryWindowUI>(true))
        {
            for(int i=0;i<12;i++){var slot=Object.Instantiate(inventory.itemPrefab,inventory.content);slot.gameObject.SetActive(true);FillSlot(slot,previewItems[i%previewItems.Count],i%3+1);}
            Field(inventory,"itemCountText","12 / 30");Field(inventory,"legacyItemCountText","12 / 30");Field(inventory,"legacyGoldText","1,250");Set(inventory.supplyCountText,"보급품 36 / 60");
        }
        foreach(var window in root.GetComponentsInChildren<CharacterEquipmentWindowUI>(true))
        {Field(window,"characterNameText","로웬");Field(window,"legacyCharacterNameText","로웬");Field(window,"characterLevelText","Lv.12");Field(window,"legacyCharacterLevelText","Lv.12");int i=0;foreach(var slot in window.slots)if(slot.view!=null && equipment.Length>0)FillSlot(slot.view,equipment[i++%equipment.Length],1);}
        foreach(var window in root.GetComponentsInChildren<CharacterSkillWindowUI>(true))
        {Field(window,"characterNameText","로웬 · 보유 스킬");Field(window,"legacyCharacterNameText","로웬 · 보유 스킬");for(int i=0;i<skills.Length;i++){var item=Object.Instantiate(window.itemPrefab,window.content);item.gameObject.SetActive(true);item.Bind(i,skills[i],null,null);}}
        foreach(var panel in root.GetComponentsInChildren<TownCharacterManagementPanel>(true))
        {
            Set(panel.selectedNameText,"로웬");Set(panel.selectedLevelText,"Lv.12");Set(panel.selectedOriginText,"방랑 기사");Set(panel.selectedResourceText,"체력 120 / 150 · 지구력 18 / 24 · 정신력 10 / 16");Set(panel.accountGoldText,"1,250 G");
            if(panel.cardPrefab!=null && panel.content!=null) for(int i=0;i<4;i++)
            {
                var card=Object.Instantiate(panel.cardPrefab,panel.content);card.SetActive(true);var info=card.GetComponent<CharacterInfoPanel>();
                if(info!=null){Set(info.nameText,names[i]);Set(info.levelText,"Lv. "+(12+i));Set(info.hpText,"120 / 150");foreach(var stat in info.baseStats)Set(stat,"12");}
            }
            if(panel.traitCardTemplate!=null && panel.traitCardContent!=null)
            {foreach(var trait in traits){var card=Object.Instantiate(panel.traitCardTemplate,panel.traitCardContent);card.gameObject.SetActive(true);card.Bind(null,trait);}panel.traitCardTemplate.gameObject.SetActive(false);}
            if(panel.skillCardTemplate!=null && panel.skillCardContent!=null)
            {foreach(var skill in skills){var card=Object.Instantiate(panel.skillCardTemplate,panel.skillCardContent);card.gameObject.SetActive(true);card.Bind(skill);}panel.skillCardTemplate.gameObject.SetActive(false);}
            if(panel.statsDetailUI!=null)
            {var stats=new CharacterStats();foreach(var f in typeof(CharacterStats).GetFields())if(f.FieldType==typeof(int))f.SetValue(stats,12);panel.statsDetailUI.Refresh(stats);}
        }
        foreach(var board in root.GetComponentsInChildren<QuestPanel>(true))
        {if(board.preferencePanel!=null)board.preferencePanel.SetActive(false);if(board.detailView!=null)board.detailView.gameObject.SetActive(true);if(board.cardContainer!=null && board.cardPrefab!=null)for(int i=0;i<4;i++){var card=Object.Instantiate(board.cardPrefab,board.cardContainer);card.gameObject.SetActive(true);}Set(board.pageText,"1 / 2");}
        int questIndex=0;
        foreach(var quest in root.GetComponentsInChildren<QuestPanelItem>(true))
        {Set(quest.titleText,new[]{"숲의 위협 제거","산적 소탕","고대 유적 조사","사라진 정찰대"}[questIndex++%4]);Set(quest.issuerText,"모험가 길드");Set(quest.tierDifficultyText,"T1 · 보통");Set(quest.stageText,"숲");Set(quest.monsterText,"랫맨 · 돌연변이 쥐");Set(quest.bossText,"우두머리 토벌");Set(quest.recommendText,"권장 4명");Set(quest.environmentText,"짙은 안개");Set(quest.rewardText,"350 G · 재료 · 탐욕 던전 열쇠");}
        foreach(var forge in root.GetComponentsInChildren<ForgePanel>(true))
        {
            Set(forge.recipePageText,"1 / 1");Set(forge.materialPageText,"1 / 1");Set(forge.crafterText,"로웬 · 대장장이");Set(forge.requirementText,"광석 ×2 · 목재 ×1 · 가죽 ×1");Set(forge.resultText,"철제 장검\n재료 성질: 예리함 · 고밀도\n접두사·접미사 등장 가능");Set(forge.goldText,"보유 골드 1,250");
            if(forge.recipeEmptyText!=null)forge.recipeEmptyText.gameObject.SetActive(false);
            for(int i=0;i<forge.recipeIcons.Length && i<equipment.Length;i++){forge.recipeIcons[i].texture=equipment[i].icon;Set(forge.recipeTexts[i],equipment[i].itemName);forge.recipeButtons[i].gameObject.SetActive(true);}
            for(int i=0;i<forge.materialIcons.Length && i<materials.Length;i++){forge.materialIcons[i].texture=materials[i].icon;Set(forge.materialTexts[i],materials[i].itemName);Set(forge.materialAmounts[i],"5");forge.materialButtons[i].gameObject.SetActive(true);}
            for(int i=0;i<forge.requirementIcons.Length && i<materials.Length;i++){forge.requirementIcons[i].texture=materials[i].icon;Set(forge.requirementCounts[i],"1 / 1");}
            if(forge.resultIcon!=null && equipment.Length>0)forge.resultIcon.texture=equipment[0].icon;
        }
        foreach(var alchemy in root.GetComponentsInChildren<AlchemyPanel>(true))
        {
            Set(alchemy.crafterText,"미라 · 연금술사");Set(alchemy.propertyText,"재생 B · 각성 D\n산성 C / 중화 C → 상쇄\n내성 유발 B · 순화 D");Set(alchemy.capacityText,"용매 2개 · 생산량 2개");Set(alchemy.pageText,"1 / 1");Set(alchemy.goldText,"보유 골드 1,250");
            var ingredients=previewItems.OfType<MaterialDefinitionSO>().Where(i=>(i.materialCategory & (MaterialCategory.Blood|MaterialCategory.Herb|MaterialCategory.Catalyst|MaterialCategory.Solvent))!=0).GroupBy(i=>i.materialCategory).Select(g=>g.First()).ToArray();
            for(int i=0;i<alchemy.ingredientIcons.Length && i<ingredients.Length;i++){alchemy.ingredientIcons[i].texture=ingredients[i].icon;Set(alchemy.ingredientTexts[i],ingredients[i].itemName);alchemy.ingredientButtons[i].gameObject.SetActive(true);if(i<alchemy.quantityInputs.Length && alchemy.quantityInputs[i]!=null)alchemy.quantityInputs[i].SetTextWithoutNotify("1");}
        }
        foreach(var recruit in root.GetComponentsInChildren<RecruitPanel>(true))
        {Set(recruit.currentGoldText,"1,250");Set(recruit.contractFeeText,"250");Set(recruit.sortiePayText,"25");Set(recruit.capacityText,"보유 단원 4 / 5");}
        foreach(var company in root.GetComponentsInChildren<CompanyManagementPanel>(true))
        {if(company.companyNameInput!=null)company.companyNameInput.SetTextWithoutNotify("여명 용병단");string[] facilities={"창고","숙소","의뢰 수주 시설","고용 시설","파견 시설","보급품 주머니","원정대 가방"};for(int i=0;i<company.facilityTexts.Length;i++)Set(company.facilityTexts[i],facilities[i%facilities.Length]+" · Lv.1\n강화 비용 500 G");}
        foreach(var dispatch in root.GetComponentsInChildren<DispatchPanel>(true))
        {if(dispatch.window!=null)dispatch.window.SetActive(true);for(int i=0;i<dispatch.missionTexts.Length;i++)Set(dispatch.missionTexts[i],new[]{"벌목","채광","약초 채집","사냥"}[i%4]+" · T1");for(int i=0;i<dispatch.characterTexts.Length;i++)Set(dispatch.characterTexts[i],names[i%4]+" · Lv.12\n전문성 "+(60+i*5));for(int i=0;i<dispatch.reportTexts.Length;i++)Set(dispatch.reportTexts[i],i==0?"벌목 · 수행 중":"약초 채집 · 귀환 가능");}
        foreach(var report in root.GetComponentsInChildren<ExpeditionReportPanel>(true)) if(report.window!=null)report.window.SetActive(true);
        foreach(var formation in root.GetComponentsInChildren<PartyFormationPanel>(true))
        {
            bool friendly=variant==4,coop=variant==1;
            Set(formation.headerText,new[]{"원정 준비 / 파티 편성","협동 원정 / 파티 편성","구출 원정 / 파티 편성","탐욕 던전 / 파티 편성","친선전 / 팀 편성"}[Mathf.Clamp(variant,0,4)]);
            Set(formation.questTitleText,new[]{"숲의 위협 제거","숲의 위협 제거","[구출] 실종된 정찰대","탐욕 던전 · T1","친선전 · 파티 편성"}[Mathf.Clamp(variant,0,4)]);
            string details="T1 · 보통    스테이지  숲\n권장 레벨  Lv.12    권장 인원  4명    최대 인원  4명\n주요 보상  350 G · 재료";
            if(variant==2)details="목표  실종된 원정대원 2명 구출\nT1 · 보통    스테이지  숲\n권장 레벨  Lv.12    최대 인원  4명";
            if(variant==3)details=$"입장 열쇠  T1 · 최대 4명\n입장 제한  T1 이하 캐릭터 (Lv. {ProgressionRules.GetQuestTierMaximumLevel(1)} 이하)\n주요 보상  장비 · 층별 보상 강화 선택\n경험치·특성 획득 없음 · 실패 시 전리품 일부 소실";
            if(friendly)details="4 vs 4 · 용병단 1 vs 1\n마을에서 전투 · 영구 사망 없음 · 종료 후 회복\n아이템 등록 → 각자 잠금 → 모두 수락 → 호스트 시작";
            Set(formation.questInfoText,details);formation.questInfoText.gameObject.SetActive(true);
            if(formation.friendlyControls!=null)formation.friendlyControls.SetActive(friendly);
            if(formation.travelFundsRoot!=null)formation.travelFundsRoot.SetActive(!friendly);
            if(formation.expectedProfitText!=null){formation.expectedProfitText.gameObject.SetActive(!friendly);Set(formation.expectedProfitText,variant==3?"의뢰 보수 0 G · 현장 전리품 별도\n출전 수당 100 G · 보급 충전 60 G":"의뢰 보수 350 G · 수당 −100 G\n예상 차액 +190 G\n보급 충전 60 G 포함 · 현장 수입·지출 제외");}
            if(coop)Set(formation.expectedProfitText,"내 의뢰 보수 175 G · 수당 −50 G\n예상 차액 +125 G\n보급 충전 호스트 부담 · 현장 수입·지출 제외");
            if(formation.multiplayerLobbySection!=null)formation.multiplayerLobbySection.SetActive(false);
            Set(formation.travelFundsText,coop?"반입 상한 1,150 G · 권장 575 G\n보급: 호스트 담당 · 내 충전비 0 G\n출발 합계 250 G · 출발 후 금고 1,000 G":"반입 상한 1,150 G · 권장 575 G\n보급 충전 60 G · 잔여 36/60\n출발 합계 360 G · 출발 후 금고 890 G");
            if(formation.travelGoldInput!=null)formation.travelGoldInput.SetTextWithoutNotify("200");
            Set(formation.totalSortiePayText,friendly?"내 진영 · 1팀":coop?"내 출전 수당 50 G":"총 출전 수당 100 G");
            Set(formation.partyInfoText,coop?"현재 파티 인원 4 / 4명\n내 편성 인원 2명\n계정 보유 골드 1,250 G":friendly?"현재 팀 인원 4 / 4명\n친선전 · 출전 수당 없음":"현재 파티 인원 4 / 4명\n권장 파티 인원 4명\n계정 보유 골드 1,250 G");
            Set(formation.statusText,coop?"내 단원 편성을 마치면 준비를 눌러주세요.":"");
            Set(formation.roomCodeText,coop||friendly?"방 코드 LL1234":"방 코드 없음");
            if(formation.departButton!=null)Set(formation.departButton.GetComponentInChildren<TMP_Text>(true),friendly?"친선전 시작":coop?"준비":"출발");
            if(formation.cancelAcceptedQuestButton!=null){formation.cancelAcceptedQuestButton.gameObject.SetActive(variant<3);formation.cancelAcceptedQuestButton.interactable=!coop;}
            if(formation.opposingTeamText!=null){formation.opposingTeamText.gameObject.SetActive(friendly);Set(formation.opposingTeamText,"상대 팀: 로웬 · 미라 · 카일 · 세라\n상대 편성 4 / 4명 · 수락 대기");}
            if(friendly)foreach(var text in formation.friendlyControls.GetComponentsInChildren<TMP_Text>(true))if(text.name=="FriendlySettings")Set(text,"4 vs 4 · 용병단 1 vs 1");
            for(int i=0;i<formation.partySlots.Length;i++)
            {
                var slot=formation.partySlots[i];if(slot==null)continue;
                bool occupied=i>=2 && i<6;bool front=i%2==1;int lane=i/2;
                slot.gameObject.SetActive(i<FormationUtility.LaneCount*2);
                Set(slot.characterText,$"Lv.{(variant==3?8:12)} {names[i%4]}\n"+(coop?(i%2==0?"내 단원 · 방랑 기사\n":"동료 단원 · 방랑 기사\n"):"방랑 기사\n")+(friendly?"출전 수당 없음":"수당 25 G"));
                if(slot.characterText!=null)slot.characterText.gameObject.SetActive(occupied);
                if(slot.emptyText!=null){slot.emptyText.gameObject.SetActive(!occupied);Set(slot.emptyText,$"{lane+1}행 · {(front?"전열":"후열")}\n빈자리");}
                Set(slot.rowText,front?"전열":"후열");Set(slot.laneText,$"{lane+1}행");
                foreach(var button in new[]{slot.rowButton,slot.laneButton,slot.equipmentButton,slot.removeButton})if(button!=null){button.gameObject.SetActive(occupied);button.interactable=!coop||i%2==0;}
                if(slot.characterText!=null)slot.characterText.color=coop?(i%2==0?new Color(.65f,.85f,1):new Color(1,.85f,.6f)):Color.white;
                if(slot.portrait!=null)slot.portrait.enabled=occupied && slot.portrait.texture!=null;
            }
        }
        foreach(var level in root.GetComponentsInChildren<LevelGrowthPanel>(true))
        {
            Set(level.titleText,"로웬 · 레벨 성장");Set(level.remainingText,"성장 보너스를 선택하세요 · 남은 성장 1회");
            for(int i=0;i<level.choiceSlots.Length;i++)
            {var card=Object.Instantiate(level.choiceCardPrefab,level.choiceSlots[i]);card.SetActive(true);var r=(RectTransform)card.transform;r.anchorMin=Vector2.zero;r.anchorMax=Vector2.one;r.offsetMin=r.offsetMax=Vector2.zero;
                Set(card.transform.Find("Text Title")?.GetComponent<TMP_Text>(),new[]{"근력","기교","건강"}[i%3]);Set(card.transform.Find("Text Lvl")?.GetComponent<TMP_Text>(),"현재 12 → 14 (+2)");Set(card.transform.Find("Text Description")?.GetComponent<TMP_Text>(),new[]{"물리 공격 능력을 높입니다.","정교한 무기 운용 능력을 높입니다.","최대 체력을 높입니다."}[i%3]);}
        }
        foreach(var text in root.GetComponentsInChildren<TMP_Text>(true))
        {
            if(text.name=="MembersText")text.text="로웬 · 호스트 · 준비 완료\n미라 · 준비 완료\n카일 · 준비 중\n세라 · 준비 중";
            if(text.name=="StatusText" && root.name=="MultiplayerPanel")text.text="협동 원정 · 4 / 4명";
            if(text.name=="WagerStatusText")text.text="로웬: 100 G · 미라: 장비 1개\n양측 조건 확인 대기";
            if(text.name=="FriendlySettingsText")text.text="친선전 · 2 대 2 · 팀 편성 완료";
        }
    }
}
