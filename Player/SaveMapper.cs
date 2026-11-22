using System.Linq;
using System.Collections.Generic;
using UnityEngine;

public static class SaveMapper
{
    // ---------- Player ----------
    public static PlayerSaveDTO ToDto(PlayerData src)
    {
        if (src == null)
            return null;

        PlayerSaveDTO dto = new PlayerSaveDTO
        {
            profileId = src.profileId,
            playerName = src.playerName,
            level = src.level,
            gold = src.gold,
            expeditionGold = src.expeditionGold,
            reservedExpeditionId = src.reservedExpeditionId,
            reservedTravelGold = src.reservedTravelGold,
            reservedSupplyCost = src.reservedSupplyCost,
            supplies = src.supplies,
            acceptedQuest = GreedDungeon.Copy(src.acceptedQuest),
            learnedEquipmentRecipes = src.learnedEquipmentRecipes?.Distinct().ToList() ?? new List<int>(),
            townShopStock = src.townShopStock?.Select(SharedInventoryUtility.CloneInventorySlot).ToList(),
            townShopBuyback = src.townShopBuyback == null ? new List<TownShopBuybackItem>() :
                Newtonsoft.Json.JsonConvert.DeserializeObject<List<TownShopBuybackItem>>(
                    Newtonsoft.Json.JsonConvert.SerializeObject(src.townShopBuyback)),
            dispatches = GreedDungeon.Copy(src.dispatches ?? new List<DispatchData>()),
            facilityGoal = src.facilityGoal,
            expeditionReport = src.expeditionReport == null ? null : Newtonsoft.Json.JsonConvert.DeserializeObject<ExpeditionReportData>(
                Newtonsoft.Json.JsonConvert.SerializeObject(src.expeditionReport)),
            facilityLevels = new[] { src.GetFacilityLevel(CompanyFacilityType.Storage),
                src.GetFacilityLevel(CompanyFacilityType.Quarters),
                src.GetFacilityLevel(CompanyFacilityType.QuestOffice),
                src.GetFacilityLevel(CompanyFacilityType.Recruitment), src.GetFacilityLevel(CompanyFacilityType.Dispatch),
                src.GetFacilityLevel(CompanyFacilityType.SupplyPouch), src.GetFacilityLevel(CompanyFacilityType.ExpeditionBag) },
            currentStage = src.currentStage,

            accountStorage = CloneInventorySlots(src.accountStorage),
            expeditionStorage = CloneInventorySlots(src.expeditionStorage),
            inventoryFavorites = new List<string>(src.inventoryFavorites ?? new List<string>()),
            companyInventorySort = src.companyInventorySort,
            expeditionInventorySort = src.expeditionInventorySort,
            lostExpeditionInventories = CloneLostExpeditionInventories(
                src.lostExpeditionInventories),

            generatedEquipments = src.generatedEquipments != null
                ? new List<GeneratedEquipmentData>(src.generatedEquipments)
                : new List<GeneratedEquipmentData>(),

            characterIds = src.characterIds != null
                ? new List<string>(src.characterIds)
                : new List<string>(),

            missingCharacterIds = src.missingCharacterIds != null
                ? new List<string>(src.missingCharacterIds)
                : new List<string>(),

            revivalRequiredCharacterIds = src.revivalRequiredCharacterIds != null
                ? new List<string>(src.revivalRequiredCharacterIds)
                : new List<string>(),

            activeCharacterIds = src.activeCharacterIds != null
                ? new List<string>(src.activeCharacterIds)
                : new List<string>(),

            recruitmentCandidates = ToCharacterDtos(src.recruitmentCandidates),
            recruitmentCandidatesInitialized = src.recruitmentCandidatesInitialized,
            recruitmentRefreshCount = src.recruitmentRefreshCount,
            reservedRecruitmentCandidateId = src.reservedRecruitmentCandidateId,

            positions = ClonePositions(src.positions),

            questState = ToDto(QuestManager.Instance)
        };

        return dto;
    }

    public static PlayerData FromDto(PlayerSaveDTO dto)
    {
        if (dto == null)
            return null;

        PlayerData pd = new PlayerData
        {
            profileId = string.IsNullOrEmpty(dto.profileId) ? System.Guid.NewGuid().ToString("N") : dto.profileId,
            playerName = dto.playerName,
            level = dto.level,
            gold = dto.gold,
            expeditionGold = Mathf.Max(0, dto.expeditionGold),
            reservedExpeditionId = dto.reservedExpeditionId,
            reservedTravelGold = Mathf.Max(0, dto.reservedTravelGold),
            reservedSupplyCost = Mathf.Max(0, dto.reservedSupplyCost),
            supplies = Mathf.Max(0, dto.supplies),
            acceptedQuest = GreedDungeon.Copy(dto.acceptedQuest),
            learnedEquipmentRecipes = dto.learnedEquipmentRecipes?.Where(id => id > 0).Distinct().ToList() ?? new List<int>(),
            townShopStock = dto.townShopStock?.Select(SharedInventoryUtility.CloneInventorySlot).ToList(),
            townShopBuyback = dto.townShopBuyback == null ? new List<TownShopBuybackItem>() :
                Newtonsoft.Json.JsonConvert.DeserializeObject<List<TownShopBuybackItem>>(
                    Newtonsoft.Json.JsonConvert.SerializeObject(dto.townShopBuyback)),
            dispatches = GreedDungeon.Copy(dto.dispatches ?? new List<DispatchData>()),
            facilityGoal = dto.facilityGoal,
            expeditionReport = dto.expeditionReport == null ? null : Newtonsoft.Json.JsonConvert.DeserializeObject<ExpeditionReportData>(
                Newtonsoft.Json.JsonConvert.SerializeObject(dto.expeditionReport)),
            facilityLevels = dto.facilityLevels != null ? (int[])dto.facilityLevels.Clone() : new[] { 1, 1, 1, 1 },
            currentStage = string.IsNullOrEmpty(dto.currentStage) ? "Town" : dto.currentStage,

            accountStorage = CloneInventorySlots(dto.accountStorage),
            expeditionStorage = CloneInventorySlots(dto.expeditionStorage),
            inventoryFavorites = new List<string>(dto.inventoryFavorites ?? new List<string>()),
            companyInventorySort = dto.companyInventorySort,
            expeditionInventorySort = dto.expeditionInventorySort,
            lostExpeditionInventories = CloneLostExpeditionInventories(
                dto.lostExpeditionInventories),

            generatedEquipments = dto.generatedEquipments != null
                ? new List<GeneratedEquipmentData>(dto.generatedEquipments)
                : new List<GeneratedEquipmentData>(),

            characterIds = dto.characterIds != null
                ? new List<string>(dto.characterIds)
                : new List<string>(),

            missingCharacterIds = dto.missingCharacterIds != null
                ? new List<string>(dto.missingCharacterIds)
                : new List<string>(),

            revivalRequiredCharacterIds = dto.revivalRequiredCharacterIds != null
                ? new List<string>(dto.revivalRequiredCharacterIds)
                : new List<string>(),

            activeCharacterIds = dto.activeCharacterIds != null
                ? new List<string>(dto.activeCharacterIds)
                : new List<string>(),

            recruitmentCandidates = FromCharacterDtos(dto.recruitmentCandidates),
            recruitmentCandidatesInitialized = dto.recruitmentCandidatesInitialized,
            recruitmentRefreshCount = Mathf.Max(0, dto.recruitmentRefreshCount),
            reservedRecruitmentCandidateId = dto.reservedRecruitmentCandidateId,

            positions = ClonePositions(dto.positions)
        };

        FromDto(dto.questState);

        return pd;
    }

    private static List<CharacterSaveDTO> ToCharacterDtos(List<CharacterData> source)
    {
        List<CharacterSaveDTO> result = new List<CharacterSaveDTO>();

        if (source == null)
            return result;

        foreach (CharacterData character in source)
        {
            CharacterSaveDTO dto = ToDto(character);

            if (dto != null)
                result.Add(dto);
        }

        return result;
    }

    private static List<CharacterData> FromCharacterDtos(List<CharacterSaveDTO> source)
    {
        List<CharacterData> result = new List<CharacterData>();

        if (source == null)
            return result;

        foreach (CharacterSaveDTO dto in source)
        {
            CharacterData character = FromDto(dto);

            if (character != null)
                result.Add(character);
        }

        return result;
    }

    private static List<PositionEntry> ClonePositions(List<PositionEntry> source)
    {
        List<PositionEntry> result = new List<PositionEntry>();

        if (source == null)
            return result;

        foreach (PositionEntry position in source)
        {
            if (position == null || string.IsNullOrEmpty(position.characterId))
                continue;

            result.Add(new PositionEntry
            {
                characterId = position.characterId,
                isFront = position.isFront,
                formationLane = position.formationLane
            });
        }

        return result;
    }

    private static List<InventorySlotData> CloneInventorySlots(List<InventorySlotData> source)
    {
        List<InventorySlotData> result = new List<InventorySlotData>();

        if (source == null)
            return result;

        foreach (InventorySlotData slot in source)
        {
            if (slot == null)
                continue;

            if (slot.itemUid <= 0 || slot.count <= 0)
                continue;

            result.Add(MaterialInstanceData.NormalizeSlot(new InventorySlotData
            {
                itemUid = slot.itemUid,
                count = slot.count,
                equipmentInstanceId = slot.equipmentInstanceId,
                ownerId = slot.ownerId,
                essenceQuestId = slot.essenceQuestId,
                essenceMonsterRoleId = slot.essenceMonsterRoleId,
                essenceMonsterName = slot.essenceMonsterName,
                essenceTraits = CloneEssenceTraits(slot.essenceTraits),
                essenceAppraised = slot.essenceAppraised,
                essenceTraitCountRevealed = slot.essenceTraitCountRevealed,
                essenceTraitAppraisals = CloneEssenceTraitAppraisals(
                    slot.essenceTraitAppraisals),
                material = slot.material?.Clone(),
                potion = slot.potion?.Clone(),
                craftingLocked = slot.craftingLocked,
                skillBookSkillUid = slot.skillBookSkillUid
            }));
        }

        return result;
    }

    private static List<LostExpeditionInventoryData> CloneLostExpeditionInventories(
        List<LostExpeditionInventoryData> source)
    {
        List<LostExpeditionInventoryData> result = new();

        if (source == null)
            return result;

        foreach (LostExpeditionInventoryData inventory in source)
        {
            if (inventory == null || string.IsNullOrEmpty(inventory.sourceQuestId))
                continue;

            result.Add(new LostExpeditionInventoryData
            {
                sourceQuestId = inventory.sourceQuestId,
                gold = inventory.gold,
                characterIds = inventory.characterIds != null
                    ? new List<string>(inventory.characterIds)
                    : new List<string>(),
                items = CloneInventorySlots(inventory.items)
            });
        }

        return result;
    }

    private static List<MonsterEssenceTraitData> CloneEssenceTraits(
        List<MonsterEssenceTraitData> source)
    {
        List<MonsterEssenceTraitData> result = new List<MonsterEssenceTraitData>();

        if (source == null)
            return result;

        foreach (MonsterEssenceTraitData trait in source)
        {
            if (trait == null || trait.traitId <= 0)
                continue;

            result.Add(new MonsterEssenceTraitData
            {
                traitId = trait.traitId,
                point = trait.point
            });
        }

        return result;
    }

    private static List<MonsterEssenceTraitAppraisalData> CloneEssenceTraitAppraisals(
        List<MonsterEssenceTraitAppraisalData> source)
    {
        List<MonsterEssenceTraitAppraisalData> result =
            new List<MonsterEssenceTraitAppraisalData>();

        if (source == null)
            return result;

        foreach (MonsterEssenceTraitAppraisalData appraisal in source)
        {
            if (appraisal == null)
                continue;

            result.Add(new MonsterEssenceTraitAppraisalData
            {
                traitId = appraisal.traitId,
                revealLevel = appraisal.revealLevel
            });
        }

        return result;
    }

    // ---------- Quest ----------
    public static QuestStateDTO ToDto(QuestManager qm)
    {
        if (qm == null)
            return null;

        return new QuestStateDTO
        {
            board = qm.board != null
                ? new List<QuestBoardEntry>(qm.board)
                : new List<QuestBoardEntry>(),

            preferredIssuers = qm.preferredIssuers != null
                ? new List<QuestIssuer>(qm.preferredIssuers)
                : new List<QuestIssuer>(),

            preferredQuestTiers = qm.preferredQuestTiers != null
                ? new List<int>(qm.preferredQuestTiers)
                : new List<int>(),

            active = qm.active == null
                ? null
                : new ActiveQuestRuntime
                {
                    greed = GreedDungeon.Copy(qm.active.greed),
                    stageConditionRemoved = qm.active.stageConditionRemoved,
                    conditionSourceNodeId = qm.active.conditionSourceNodeId,
                    expeditionStatuses = GreedDungeon.Copy(qm.active.expeditionStatuses),
                    def = qm.active.def,
                    status = qm.active.status,
                    leaderCharacterId = qm.active.leaderCharacterId,
                    partyCharacterIds = new List<string>(qm.active.partyCharacterIds ?? new List<string>()),
                    stageKey = qm.active.stageKey,
                    stageNodeIndex = qm.active.stageNodeIndex,
                    currentRouteNodeId = qm.active.currentRouteNodeId,
                    routeNodes = CloneRouteNodes(qm.active.routeNodes),
                    encounterEffects = CloneEncounterEffects(qm.active.encounterEffects),
                    retreated = qm.active.retreated
                },

            completed = qm.completed != null
                ? new List<CompletedQuestEntry>(qm.completed)
                : new List<CompletedQuestEntry>()
        };
    }

    public static void FromDto(QuestStateDTO dto)
    {
        QuestManager qm = QuestManager.Instance;

        if (qm == null)
        {
            Debug.LogWarning("[SaveMapper] QuestManager.Instance is null. Quest state not applied.");
            return;
        }

        if (dto == null)
        {
            qm.board = new List<QuestBoardEntry>();
            qm.SetBoardPreferences(null, null);
            qm.active = null;
            qm.completed = new List<CompletedQuestEntry>();
            qm.GenerateBoardIfEmpty();
            return;
        }

        qm.board = dto.board != null
            ? new List<QuestBoardEntry>(dto.board)
            : new List<QuestBoardEntry>();

        qm.SetBoardPreferences(
            dto.preferredIssuers,
            dto.preferredQuestTiers);

        qm.active = dto.active == null
            ? null
            : new ActiveQuestRuntime
            {
                greed = GreedDungeon.Copy(dto.active.greed),
                stageConditionRemoved = dto.active.stageConditionRemoved,
                conditionSourceNodeId = dto.active.conditionSourceNodeId,
                expeditionStatuses = GreedDungeon.Copy(dto.active.expeditionStatuses) ?? new(),
                def = dto.active.def,
                status = dto.active.status,
                leaderCharacterId = dto.active.leaderCharacterId,
                partyCharacterIds = new List<string>(dto.active.partyCharacterIds ?? new List<string>()),
                stageKey = dto.active.stageKey,
                stageNodeIndex = dto.active.stageNodeIndex,
                currentRouteNodeId = dto.active.currentRouteNodeId,
                routeNodes = CloneRouteNodes(dto.active.routeNodes),
                encounterEffects = CloneEncounterEffects(dto.active.encounterEffects),
                retreated = dto.active.retreated
            };

        qm.completed = dto.completed != null
            ? new List<CompletedQuestEntry>(dto.completed)
            : new List<CompletedQuestEntry>();

        qm.GenerateBoardIfEmpty();
    }

    private static List<QuestRouteNode> CloneRouteNodes(List<QuestRouteNode> source)
    {
        List<QuestRouteNode> result = new List<QuestRouteNode>();

        if (source == null)
            return result;

        foreach (QuestRouteNode node in source)
        {
            if (node == null)
                continue;

            result.Add(new QuestRouteNode
            {
                id = node.id,
                depth = node.depth,
                column = node.column,
                type = node.type,
                mapPrefabIndex = node.mapPrefabIndex,
                nextNodeIds = node.nextNodeIds != null
                    ? new List<int>(node.nextNodeIds)
                    : new List<int>(),
                cleared = node.cleared,
                encounterId = node.encounterId,
                merchantStock = GreedDungeon.Copy(node.merchantStock),
                merchantInventories = GreedDungeon.Copy(node.merchantInventories),
                encounterResolved = node.encounterResolved,
                encounterMonsterRoleIds = node.encounterMonsterRoleIds != null
                    ? new List<int>(node.encounterMonsterRoleIds)
                    : new List<int>(),
                encounterRevealed = node.encounterRevealed,
                encounterInsightRolled = node.encounterInsightRolled,
                encounterInsightSucceeded = node.encounterInsightSucceeded,
                encounterInsightCharacterName = node.encounterInsightCharacterName
            });
        }

        return result;
    }


    private static List<QuestEncounterRuntimeEffect> CloneEncounterEffects(
        List<QuestEncounterRuntimeEffect> source)
    {
        List<QuestEncounterRuntimeEffect> result = new List<QuestEncounterRuntimeEffect>();

        if (source == null)
            return result;

        foreach (QuestEncounterRuntimeEffect effect in source)
        {
            if (effect == null)
                continue;

            result.Add(new QuestEncounterRuntimeEffect
            {
                characterId = effect.characterId,
                effectName = effect.effectName,
                remainingRooms = effect.remainingRooms,
                sourceNodeId = effect.sourceNodeId,
                statModifiers = effect.statModifiers != null
                    ? effect.statModifiers.Copy()
                    : new CharacterStats()
            });
        }

        return result;
    }

    // ---------- Character ----------
    public static CharacterSaveDTO ToDto(CharacterData c)
    {
        if (c == null)
            return null;

        CharacterSaveDTO dto = new CharacterSaveDTO
        {
            id = c.ID,
            name = c.Name,
            type = (int)c.Type,

            originId = c.originId,
            originName = c.originName,

            personality = (int)c.personality,
            belonging = c.Belonging,
            belongingRemainder = c.BelongingRemainder,
            lastBelongingMissionId = c.LastBelongingMissionId,
            morale = c.Morale,

            isMale = c.customizationData?.IsMale ?? true,
            genderId = c.customizationData?.GenderId ?? 1,
            faceTypeId = c.customizationData?.FaceTypeId ?? 1,
            hairStyleId = c.customizationData?.HairStyleId ?? 1,
            hairColorId = c.customizationData?.HairColorId ?? 1,
            skinColorId = c.customizationData?.SkinColorId ?? 1,
            eyeColorId = c.customizationData?.EyeColorId ?? 1,
            facialHairId = c.customizationData?.FacialHairId ?? 0,
            bustSizeId = c.customizationData?.BustSizeId ?? 2,

            level = c.Level,
            exp = c.Exp,
            pendingLevelUps = c.PendingLevelUps,
            lastStandUsed = c.LastStandUsed,
            currentHp = c.CurrentHp,
            currentStamina = c.CurrentStamina,
            currentMentality = c.CurrentMentality,
            potionTolerance = c.PotionTolerance,
            potionPoisons = c.PotionPoisons?.Where(p => p != null).Select(p => p.Clone()).ToList() ?? new List<PotionPoisonData>(),

            originBaseStats = c.OriginBaseStats?.Copy(),
            originSpecialStats = c.OriginSpecialStats?.Copy(),

            modifiedStats = c.ModifiedStats?.Copy(),
            modifiedSpecialStats = c.ModifiedSpecialStats?.Copy(),

            equipmentSlots = CloneEquipmentSlots(c.EquipmentSlots),

            physicalDamageMultiplier = c.PhysicalDamageMultiplier,
            magicalDamageMultiplier = c.MagicalDamageMultiplier,
            attackSpeedMultiplier = c.AttackSpeedMultiplier,
            castSpeedMultiplier = c.CastSpeedMultiplier,

            isAlive = c.IsAlive,
            isMine = c.IsMine,

            physicalArmor = c.PhysicalArmor,
            magicalArmor = c.MagicalArmor,

            defaultCounterSkillUid = c.DefaultCounterSkill
        };

        if (c.Skills != null)
        {
            foreach (SkillRuntimeData s in c.Skills)
            {
                if (s == null)
                    continue;

                dto.skills.Add(new SkillSaveDTO
                {
                    uid = s.skillUid,
                    useCount = s.useCount,
                    killCount = s.killCount,
                    damageCount = s.damageCount,
                    quickSlot = s.quickSlot,
                    canUse = s.canUse,
                    useOffHand = s.useOffHand
                });
            }
        }

        if (c.Traits != null)
        {
            foreach (TraitRuntimeData t in c.Traits)
            {
                if (t == null)
                    continue;

                dto.traits.Add(new TraitSaveDTO
                {
                    id = t.traitId,
                    point = t.point
                });
            }
        }

        return dto;
    }

    public static CharacterData FromDto(CharacterSaveDTO dto)
    {
        if (dto == null)
            return null;

        CharacterData c = new CharacterData
        {
            ID = dto.id,
            Name = dto.name,
            Type = (CharacterType)dto.type,

            originId = dto.originId,
            originName = dto.originName,

            personality = (Personality)dto.personality,
            Belonging = dto.belonging,
            BelongingRemainder = Mathf.Clamp(dto.belongingRemainder, 0f, 0.9999f),
            LastBelongingMissionId = dto.lastBelongingMissionId,
            Morale = dto.morale,

            customizationData = new CustomizationData
            {
                IsMale = dto.isMale,
                GenderId = dto.genderId <= 0 ? (dto.isMale ? 1 : 2) : dto.genderId,
                FaceTypeId = dto.faceTypeId <= 0 ? 1 : dto.faceTypeId,
                HairStyleId = dto.hairStyleId <= 0 ? 1 : dto.hairStyleId,
                HairColorId = dto.hairColorId <= 0 ? 1 : dto.hairColorId,
                SkinColorId = dto.skinColorId <= 0 ? 1 : dto.skinColorId,
                EyeColorId = dto.eyeColorId <= 0 ? 1 : dto.eyeColorId,
                FacialHairId = dto.facialHairId,
                BustSizeId = dto.bustSizeId <= 0 ? 2 : dto.bustSizeId
            },

            OriginBaseStats = dto.originBaseStats?.Copy() ?? new CharacterStats(),
            OriginSpecialStats = dto.originSpecialStats?.Copy() ?? new CharacterSpecialStats(),

            BaseStats = dto.originBaseStats?.Copy() ?? new CharacterStats(),
            BaseSpecialStats = dto.originSpecialStats?.Copy() ?? new CharacterSpecialStats(),

            ModifiedStats = dto.modifiedStats?.Copy() ?? new CharacterStats(),
            ModifiedSpecialStats = dto.modifiedSpecialStats?.Copy() ?? new CharacterSpecialStats(),

            FinalStats = new CharacterStats(),
            FinalSpecialStats = new CharacterSpecialStats(),

            Traits = new List<TraitRuntimeData>(),
            EquipmentTraitRuntimes = new List<TraitRuntimeData>(),
            Skills = new List<SkillRuntimeData>(),
            StatusEffects = new List<StatusEffectRuntimeData>(),
            AvailableAttributes = new List<SkillAttribute>(),

            EquipmentSlots = CloneEquipmentSlots(dto.equipmentSlots),

            Level = dto.level,
            Exp = dto.exp,
            PendingLevelUps = dto.pendingLevelUps,
            LastStandUsed = dto.lastStandUsed,
            CurrentHp = dto.currentHp,
            CurrentStamina = dto.currentStamina,
            CurrentMentality = dto.currentMentality,
            PotionTolerance = Mathf.Clamp(dto.potionTolerance, 0, PotionEffects.MaximumTolerance),
            PotionPoisons = dto.potionPoisons?.Where(p => p != null && (p.stack > 0 || (p.damage > 0 && p.rounds > 0))).Select(p => p.Clone()).ToList() ?? new List<PotionPoisonData>()
        };

        StatusEffectProcessor.SyncPoisonStatus(c);
        c.PhysicalDamageMultiplier = dto.physicalDamageMultiplier > 0f ? dto.physicalDamageMultiplier : 1f;
        c.MagicalDamageMultiplier = dto.magicalDamageMultiplier > 0f ? dto.magicalDamageMultiplier : 1f;
        c.AttackSpeedMultiplier = dto.attackSpeedMultiplier > 0f ? dto.attackSpeedMultiplier : 1f;
        c.CastSpeedMultiplier = dto.castSpeedMultiplier > 0f ? dto.castSpeedMultiplier : 1f;

        c.IsAlive = dto.isAlive;
        c.IsMine = dto.isMine;
        c.PhysicalArmor = dto.physicalArmor;
        c.MagicalArmor = dto.magicalArmor;

        if (dto.skills != null)
        {
            foreach (SkillSaveDTO s in dto.skills)
            {
                SkillDefinitionSO def = GameDataRegistry.Instance.GetSkill(s.uid);

                if (def == null)
                    continue;

                c.Skills.Add(new SkillRuntimeData
                {
                    skillUid = s.uid,
                    useCount = s.useCount,
                    killCount = s.killCount,
                    damageCount = s.damageCount,
                    quickSlot = s.quickSlot,
                    canUse = s.canUse,
                    useOffHand = s.useOffHand
                });
            }
        }

        if (dto.v < 4 && c.originId != 1001)
            c.Skills.RemoveAll(skill => skill != null && skill.skillUid == 3003);

        if (dto.traits != null)
        {
            foreach (TraitSaveDTO t in dto.traits)
            {
                TraitDefinitionSO def = GameDataRegistry.Instance.GetTrait(t.id);

                if (def == null)
                    continue;

                int traitPoint = def.canGradeUp
                    ? Mathf.Clamp(t.point, TraitGradeUtility.GetGradeValue(def.defaultAcquireGrade), TraitGradeUtility.MaxPoint)
                    : TraitGradeUtility.GetGradeValue(def.defaultAcquireGrade);
                var existing = c.Traits.Find(trait => trait.traitId == def.id);
                if (existing != null)
                {
                    existing.point = def.canGradeUp ? Mathf.Max(existing.point, traitPoint) : traitPoint;
                    continue;
                }
                c.Traits.Add(new TraitRuntimeData
                {
                    traitId = def.id,
                    point = traitPoint
                });
            }
        }

        if (dto.v < 3 && GameDataRegistry.Instance != null)
        {
            int advancedCounterSkillUid = c.originId switch
            {
                1001 => 3101,
                1002 => 3102,
                1003 => 3103,
                1004 => 3104,
                _ => 0
            };

            if (advancedCounterSkillUid > 0 &&
                !c.Skills.Exists(skill => skill != null &&
                                          skill.skillUid == advancedCounterSkillUid))
            {
                SkillDefinitionSO advancedCounterSkill =
                    GameDataRegistry.Instance.GetSkill(advancedCounterSkillUid);

                if (advancedCounterSkill != null)
                    c.Skills.Add(SkillRuntimeFactory.Create(advancedCounterSkill));
            }

            if (c.originId == 1000)
            {
                c.Traits.RemoveAll(trait => trait != null && trait.traitId == 1000);

                TraitDefinitionSO additionalDefenseTrait =
                    GameDataRegistry.Instance.GetTrait(1029);

                if (additionalDefenseTrait != null)
                {
                    TraitGradeUtility.AddTrait(
                        c.Traits,
                        additionalDefenseTrait,
                        additionalDefenseTrait.defaultAcquireGrade);
                }
            }
        }

        c.DefaultCounterSkill = dto.defaultCounterSkillUid;

        EquipmentManager.RebuildEquipmentStats(c);
        EquipmentManager.UpdateAvailableAttributes(c);
        EquipmentManager.UpdateSkillAvailability(c);

        c.RemoveAllTraits(null);
        c.ApplyAllTraits(null);
        c.UpdateFinalStats();
        c.ClampRuntimeResources();

        return c;
    }

    private static EquipmentSlotData CloneEquipmentSlots(EquipmentSlotData source)
    {
        if (source == null)
            return new EquipmentSlotData();

        return new EquipmentSlotData
        {
            helmetUid = source.helmetUid,
            helmetInstanceId = source.helmetInstanceId,

            armorUid = source.armorUid,
            armorInstanceId = source.armorInstanceId,

            glovesUid = source.glovesUid,
            glovesInstanceId = source.glovesInstanceId,

            shoesUid = source.shoesUid,
            shoesInstanceId = source.shoesInstanceId,

            ring1Uid = source.ring1Uid,
            ring1InstanceId = source.ring1InstanceId,

            ring2Uid = source.ring2Uid,
            ring2InstanceId = source.ring2InstanceId,

            necklaceUid = source.necklaceUid,
            necklaceInstanceId = source.necklaceInstanceId,

            weaponUid = source.weaponUid,
            weaponInstanceId = source.weaponInstanceId,

            subWeaponUid = source.subWeaponUid,
            subWeaponInstanceId = source.subWeaponInstanceId
        };
    }
}
