using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class CombatHandler : MonoBehaviour
{
    public CharacterManager characterManager;

    private List<SkillQueueData> skillQueue = new();
    private List<SkillQueueData> counterSkillQueue = new();


    public bool isDefenseTarget;
    public bool isDefenseCharacter;

    public Coroutine turnTimerCoroutine;
    private float totalDuration = 60.0f;

    private bool cancelNextSkill;

    public CharacterManager LastResolvedTarget { get; private set; }
    public bool LastSkillWasCancelled { get; private set; }
    public bool LastProtectionSucceeded { get; private set; }
    public bool LastProtectionAttempted { get; private set; }
    public int reservedProtectionStamina;
    public bool protectionApproachUsed;
    private readonly Dictionary<CharacterManager, SkillDefinitionSO> lastSuccessfulCounters = new();
    public IReadOnlyDictionary<CharacterManager, SkillDefinitionSO> LastSuccessfulCounters => lastSuccessfulCounters;
    private SkillQueueData preparedProtectionSkill;
    private CharacterManager preparedProtectionCharacter;
    private CounterResolveData preparedProtectionCounter;
    private CharacterManager preparedTargetCounterCharacter;
    private CounterResolveData preparedTargetCounter;
    private bool preparedTargetCounterAttempted;
    private readonly Dictionary<CharacterManager, List<StatusEffectRuntimeData>> statusAttackTargets = new();
    private readonly Queue<string> recentAIPlans = new();
    private SkillDefinitionSO observedCounterSkill;
    private string lastAITargetId;

    private sealed class AIPlan
    {
        public CharacterManager target;
        public List<SkillQueueData> actions = new();
        public Dictionary<int, float> stacks = new();
        public float damage;
        public float score;
        public int stamina;
        public int mentality;
    }

    public void Awake()
    {
        characterManager = GetComponent<CharacterManager>();

        skillQueue = new List<SkillQueueData>();
        counterSkillQueue = new List<SkillQueueData>();
    }

    public void StartTurn(System.Action onTurnEnd)
    {
        if (MultiplayerSession.Instance != null && MultiplayerSession.Instance.IsBattleReplica) return;
        characterManager.isPlayerTurn = true;
        bool useTurnTimer =
            TurnManager.Instance != null &&
            TurnManager.Instance.IsTurnTimeLimitEnabled &&
            !(MultiplayerSession.Instance != null && MultiplayerSession.Instance.IsSharedBattle);

        if (characterManager.character.Type != CharacterType.Character)
        {
            Debug.Log("AI 턴 시작");
            if (useTurnTimer)
                turnTimerCoroutine = StartCoroutine(TurnTimer(totalDuration, onTurnEnd));

            characterManager.UpdateCharacterUI();
            StartCoroutine(HandleAITurn(onTurnEnd));
        }
        else
        {
            Debug.Log("플레이어 턴 시작");
            if (useTurnTimer)
                turnTimerCoroutine = StartCoroutine(TurnTimer(totalDuration, onTurnEnd));

            characterManager.UpdateCharacterUI();

            UIManager.Instance.characterTargeting.SelectCharacter(characterManager);
        }
    }

    public IEnumerator TurnTimer(float duration, System.Action onTurnEnd)
    {
        float timeRemaining = duration;

        while (timeRemaining > 0)
        {
            UIManager.Instance.UpdateTurnTimer(timeRemaining);

            yield return null;
            timeRemaining -= Time.deltaTime;
        }

        if (characterManager.isPlayerTurn)
            onTurnEnd();
    }

    public void SelectSkill(SkillDefinitionSO skill, CharacterManager target, bool isConcealed = false)
    {
        if (MultiplayerSession.Instance != null && MultiplayerSession.Instance.RouteBattleCommand(
            "attack", characterManager, skill, target, concealed: isConcealed)) return;
        if (skill == null || target == null)
            return;

        if (!characterManager.isPlayerTurn)
        {
            Debug.Log("본인 턴이 아니므로 스킬을 등록할 수 없습니다.");
            return;
        }

        if (skill.isCounterSkill)
        {
            Debug.Log("대응 스킬은 공격 스킬 큐에 등록할 수 없습니다.");
            return;
        }

        if (characterManager.isInMeleeCombat && skill.isRangedSkill)
        {
            Debug.Log("경합 상태에서는 원거리 스킬을 사용할 수 없습니다.");
            return;
        }

        if (characterManager.isInMeleeCombat &&
            !skill.isRangedSkill &&
            characterManager.meleeTarget != null &&
            characterManager.meleeTarget != target)
        {
            Debug.Log("경합 상태에서는 확정된 상대에게만 근접 스킬을 사용할 수 있습니다.");
            return;
        }

        if (!ConsumeResources(skill, isConcealed))
            return;

        if (!skill.isRangedSkill)
        {
            characterManager.isInMeleeCombat = true;
            characterManager.meleeTarget = target;
        }

        int order = skillQueue.Count + 1;
        SkillQueueData data = new SkillQueueData(
            skill,
            characterManager,
            target,
            isConcealed,
            order,
            true);

        skillQueue.Add(data);

        Debug.Log($"{skill.skillName} 공격 큐 등록. 은폐: {isConcealed}");

        UIManager.Instance?.PlayBattleTargetConfirmSound(!characterManager.character.IsMine);

        RefreshAutomaticCounterSkills();
        RefreshSkillQueueUI(target);
        characterManager.UpdateCharacterUI();
        target.UpdateCharacterUI();
        UIManager.Instance.UpdateSkillTransparency(characterManager);
        UIManager.Instance.characterTargeting.RefreshConfirmedTargetLines();

        UpdateSynergies();
    }

    public void RemoveSkillFromQueue(int index)
    {
        if (MultiplayerSession.Instance != null && MultiplayerSession.Instance.RouteBattleCommand(
            "removeAttack", characterManager, index: index)) return;
        if (index < 0 || index >= skillQueue.Count)
            return;

        SkillQueueData entry = skillQueue[index];

        RefundResources(entry.skill, entry.isConcealed, 1f);

        CharacterManager target = entry.target;
        skillQueue.RemoveAt(index);

        RefreshAutomaticCounterSkills();
        RefreshSkillQueueUI(target);
        target?.UpdateCharacterUI();

        bool hasMeleeSkill = skillQueue.Any(s => !s.skill.isRangedSkill);

        if (!hasMeleeSkill && characterManager.isInMeleeCombat)
        {
            characterManager.isInMeleeCombat = false;
            characterManager.meleeTarget = null;

            Debug.Log("경합 상태 해제");
        }

        UIManager.Instance.characterTargeting.RefreshConfirmedTargetLines();

        characterManager.UpdateCharacterUI();
        UIManager.Instance.UpdateSkillTransparency(characterManager);
    }

    public bool ReplaceSkillInQueue(int index, SkillDefinitionSO newSkill, bool isConcealed = false)
    {
        if (MultiplayerSession.Instance != null && MultiplayerSession.Instance.RouteBattleCommand(
            "replaceAttack", characterManager, newSkill, index: index, concealed: isConcealed)) return true;
        if (index < 0 ||
            index >= skillQueue.Count ||
            newSkill == null ||
            newSkill.isCounterSkill)
        {
            return false;
        }

        SkillQueueData oldEntry = skillQueue[index];
        CharacterManager target = oldEntry != null ? oldEntry.target : null;

        if (oldEntry == null || target == null)
            return false;

        bool hasOtherMeleeSkill = skillQueue
            .Where((entry, queueIndex) => queueIndex != index)
            .Any(entry =>
                entry != null &&
                entry.skill != null &&
                !entry.skill.isRangedSkill);

        if (newSkill.isRangedSkill && hasOtherMeleeSkill)
        {
            Debug.Log("경합 상태에서는 원거리 스킬을 사용할 수 없습니다.");
            return false;
        }

        if (characterManager.isInMeleeCombat &&
            !newSkill.isRangedSkill &&
            characterManager.meleeTarget != null &&
            characterManager.meleeTarget != target)
        {
            Debug.Log("경합 상태에서는 확정된 상대에게만 근접 스킬을 사용할 수 있습니다.");
            return false;
        }

        if (oldEntry.resourcesConsumed)
            RefundResources(oldEntry.skill, oldEntry.isConcealed, 1f);

        if (!ConsumeResources(newSkill, isConcealed))
        {
            if (oldEntry.resourcesConsumed)
                ConsumeResources(oldEntry.skill, oldEntry.isConcealed);

            return false;
        }

        SkillQueueData replacement = new SkillQueueData(
            newSkill,
            characterManager,
            target,
            isConcealed,
            oldEntry.order,
            true);
        skillQueue[index] = replacement;

        SkillQueueData firstMeleeSkill = skillQueue.FirstOrDefault(entry =>
            entry != null && entry.skill != null && !entry.skill.isRangedSkill);
        characterManager.isInMeleeCombat = firstMeleeSkill != null;
        characterManager.meleeTarget = firstMeleeSkill != null
            ? firstMeleeSkill.target
            : null;

        RefreshAutomaticCounterSkills();
        RefreshSkillQueueUI(target);
        characterManager.UpdateCharacterUI();
        target.UpdateCharacterUI();
        UIManager.Instance.UpdateSkillTransparency(characterManager);
        UIManager.Instance.characterTargeting.RefreshConfirmedTargetLines();
        UpdateSynergies();

        Debug.Log($"{oldEntry.skill.skillName} 공격 큐를 {newSkill.skillName}(으)로 교체");
        return true;
    }

    public void SelectCounterSkill(SkillDefinitionSO skill, CharacterManager target)
    {
        if (MultiplayerSession.Instance != null && MultiplayerSession.Instance.RouteBattleCommand(
            "appendCounter", characterManager, skill, target)) return;
        if (skill == null || target == null ||
            (characterManager.character.IsSelfPreservationActive &&
             (target != characterManager ||
              (TurnManager.Instance != null && TurnManager.Instance.defenseCharacter == characterManager &&
               TurnManager.Instance.defenseTarget != null && TurnManager.Instance.defenseTarget != characterManager))))
            return;

        if (!skill.isCounterSkill)
        {
            Debug.Log("대응 스킬이 아닙니다.");
            return;
        }

        if (skill.counterActionType == CounterActionType.Evade &&
            TurnManager.Instance != null &&
            TurnManager.Instance.defenseCharacter == characterManager &&
            TurnManager.Instance.defenseTarget != characterManager)
        {
            Debug.Log("회피는 다른 캐릭터를 보호할 때 사용할 수 없습니다.");
            return;
        }

        int order = counterSkillQueue.Count + 1;
        SkillQueueData data = new SkillQueueData(
            skill,
            characterManager,
            characterManager,
            false,
            order,
            true);

        data.protectedTarget = TurnManager.Instance?.defenseCharacter == characterManager
            ? TurnManager.Instance.defenseTarget : target;
        if (!ConsumeCounterResources(data)) return;
        counterSkillQueue.Add(data);

        Debug.Log($"{skill.skillName} 대응 큐 등록");

        RefreshCounterSkillQueueUI(characterManager);
        characterManager.UpdateCharacterUI();
        UIManager.Instance.UpdateSkillTransparency(characterManager);
    }

    public void RemoveCounterSkillFromQueue(int index)
    {
        if (MultiplayerSession.Instance != null && MultiplayerSession.Instance.RouteBattleCommand(
            "clearCounter", characterManager, index: index)) return;
        if (index < 0 || index >= counterSkillQueue.Count)
            return;

        SkillQueueData entry = counterSkillQueue[index];

        if (entry.resourcesConsumed)
            RefundCounterResources(entry);

        counterSkillQueue.RemoveAt(index);
        RefundUnusedProtectionApproach();

        RefreshCounterSkillQueueUI(entry.target);
        characterManager.UpdateCharacterUI();
        entry.target?.UpdateCharacterUI();
        UIManager.Instance.UpdateSkillTransparency(characterManager);
        UIManager.Instance.characterTargeting.RefreshConfirmedTargetLines();
    }

    public void ClearCounterSkillAt(int idx)
    {
        if (MultiplayerSession.Instance != null && MultiplayerSession.Instance.RouteBattleCommand(
            "clearCounter", characterManager, index: idx)) return;
        if (idx < 0 || idx >= counterSkillQueue.Count)
            return;

        SkillQueueData oldEntry = counterSkillQueue[idx];

        if (oldEntry == null)
            return;

        if (oldEntry.resourcesConsumed && oldEntry.skill != null)
            RefundCounterResources(oldEntry);

        SkillQueueData replacement = new SkillQueueData(
            null,
            characterManager,
            characterManager,
            false,
            idx + 1);
        replacement.incomingSkill = oldEntry.incomingSkill;
        replacement.protectedTarget = oldEntry.protectedTarget;
        replacement.revealLevel = oldEntry.revealLevel;
        counterSkillQueue[idx] = replacement;
        RefundUnusedProtectionApproach();

        RefreshCounterSkillQueueUI(characterManager);
        characterManager.UpdateCharacterUI();
        UIManager.Instance.UpdateSkillTransparency(characterManager);
        UIManager.Instance.characterTargeting.RefreshConfirmedTargetLines();

        TurnManager turnManager = TurnManager.Instance;

        if (turnManager != null)
        {
            UIManager.Instance.UpdateCounterSkillPanel(
                turnManager.defenseCharacter,
                turnManager.defenseTarget);
        }
    }

    public void SetOrResetCounterSkill(int idx, SkillDefinitionSO newSkill)
    {
        if (MultiplayerSession.Instance != null && MultiplayerSession.Instance.RouteBattleCommand(
            "counter", characterManager, newSkill, index: idx)) return;
        SkillDefinitionSO defaultCounter = GetDefaultCounterSkillDefinition();

        if (defaultCounter == null)
        {
            Debug.Log("기본 대응 스킬이 없습니다.");
            return;
        }

        CharacterManager protectedTarget = idx >= 0 && idx < counterSkillQueue.Count
            ? counterSkillQueue[idx]?.protectedTarget
            : null;
        if (protectedTarget == null && TurnManager.Instance != null &&
            TurnManager.Instance.defenseCharacter == characterManager)
            protectedTarget = TurnManager.Instance.defenseTarget;
        if (protectedTarget != null && protectedTarget != characterManager &&
            characterManager.character.IsSelfPreservationActive)
            return;

        SkillDefinitionSO finalSkill = newSkill != null ? newSkill : defaultCounter;
        bool evadeUnavailable =
            TurnManager.Instance != null &&
            TurnManager.Instance.defenseCharacter == characterManager &&
            TurnManager.Instance.defenseTarget != characterManager;
        bool defaultEvadeUnavailable =
            defaultCounter.counterActionType == CounterActionType.Evade &&
            evadeUnavailable;

        if (finalSkill.counterActionType == CounterActionType.Evade &&
            evadeUnavailable)
        {
            Debug.Log("회피는 다른 캐릭터를 보호할 때 사용할 수 없습니다.");
            return;
        }

        while (idx >= counterSkillQueue.Count)
        {
            counterSkillQueue.Add(new SkillQueueData(
                defaultEvadeUnavailable ? null : defaultCounter,
                characterManager,
                characterManager,
                false,
                counterSkillQueue.Count + 1));
        }

        SkillQueueData oldEntry = counterSkillQueue[idx];
        SkillDefinitionSO oldSkill = oldEntry.skill;

        bool wasPaid = oldEntry.resourcesConsumed;
        RefundCounterResources(oldEntry);
        bool consumeImmediately = true;

        SkillQueueData replacement = new SkillQueueData(
            finalSkill,
            characterManager,
            characterManager,
            false,
            idx + 1,
            consumeImmediately);
        replacement.incomingSkill = oldEntry.incomingSkill;
        replacement.protectedTarget = protectedTarget;
        replacement.revealLevel = oldEntry.revealLevel;
        if (!ConsumeCounterResources(replacement, idx))
        {
            if (wasPaid)
            {
                characterManager.character.CurrentStamina -= oldEntry.paidStaminaCost >= 0 ? oldEntry.paidStaminaCost : oldSkill?.staminaCost ?? 0;
                characterManager.character.CurrentMentality -= oldEntry.paidMentalCost >= 0 ? oldEntry.paidMentalCost : oldSkill?.mentalCost ?? 0;
                oldEntry.resourcesConsumed = true;
            }
            return;
        }
        counterSkillQueue[idx] = replacement;

        RefreshCounterSkillQueueUI(characterManager);
        characterManager.UpdateCharacterUI();
        UIManager.Instance.UpdateSkillTransparency(characterManager);

        var tm = TurnManager.Instance;
        UIManager.Instance.UpdateCounterSkillPanel(tm.defenseCharacter, tm.defenseTarget);
    }

    public int GetProtectionSelectionCost(CharacterManager target)
    {
        var attacker = TurnManager.Instance?.currentCharacter;
        if (attacker == null || target == null || target == characterManager) return 0;
        foreach (var incoming in attacker.GetSkillQueue())
        {
            if (incoming == null || incoming.target != target) continue;
            var counter = GetAutomaticCounterSkill(incoming.isConcealed && incoming.revealLevel != RevealLevel.Full ? null : incoming.skill, target);
            if (counter != null && !counter.isRangedSkill)
                return FormationUtility.GetProtectionApproachCost(characterManager, target);
        }
        return 0;
    }

    public int GetProtectionReservation(SkillDefinitionSO replacement = null, CharacterManager target = null, int replacementIndex = -1)
    {
        if (protectionApproachUsed) return reservedProtectionStamina;
        int cost = replacement != null && !replacement.isRangedSkill
            ? FormationUtility.GetProtectionApproachCost(characterManager, target) : 0;
        for (int i = 0; i < counterSkillQueue.Count; i++)
        {
            var entry = counterSkillQueue[i];
            if (i == replacementIndex || entry?.skill == null || entry.skill.isRangedSkill) continue;
            cost = Mathf.Max(cost, FormationUtility.GetProtectionApproachCost(characterManager, entry.protectedTarget));
        }
        return cost;
    }

    private void RefundUnusedProtectionApproach()
    {
        int required = GetProtectionReservation();
        if (required >= reservedProtectionStamina) return;
        characterManager.character.CurrentStamina += reservedProtectionStamina - required;
        reservedProtectionStamina = required;
    }

    private bool ConsumeCounterResources(SkillQueueData entry, int replacementIndex = -1)
    {
        if (entry?.skill == null) return false;
        int stamina = FormationUtility.GetCounterStaminaCost(entry.skill, characterManager, entry.protectedTarget ?? characterManager);
        int mentality = entry.skill.mentalCost;
        int approach = GetProtectionReservation(entry.skill, entry.protectedTarget, replacementIndex);
        int approachDifference = approach - reservedProtectionStamina;
        if (characterManager.character.CurrentStamina < stamina + approachDifference || characterManager.character.CurrentMentality < mentality) return false;
        characterManager.character.CurrentStamina -= stamina + approachDifference;
        reservedProtectionStamina = approach;
        characterManager.character.CurrentMentality -= mentality;
        entry.paidStaminaCost = stamina;
        entry.paidMentalCost = mentality;
        entry.resourcesConsumed = true;
        return true;
    }

    private void RefundCounterResources(SkillQueueData entry)
    {
        if (entry == null || !entry.resourcesConsumed) return;
        characterManager.character.CurrentStamina += entry.paidStaminaCost >= 0 ? entry.paidStaminaCost : entry.skill?.staminaCost ?? 0;
        characterManager.character.CurrentMentality += entry.paidMentalCost >= 0 ? entry.paidMentalCost : entry.skill?.mentalCost ?? 0;
        entry.resourcesConsumed = false;
    }

    public void ClearCounterQueue()
    {
        foreach (var entry in counterSkillQueue) RefundCounterResources(entry);
        counterSkillQueue.Clear();
        RefundUnusedProtectionApproach();
    }

    private bool ConsumeResources(SkillDefinitionSO skill, bool isConcealed)
    {
        if (skill == null)
            return false;

        int staminaCost = skill.staminaCost;
        int mentalCost = skill.mentalCost;

        if (isConcealed)
        {
            staminaCost += SkillConcealUtility.GetAdditionalStaminaCost(skill);
            mentalCost += SkillConcealUtility.GetAdditionalMentalCost(skill);
        }

        if (characterManager.character.CurrentStamina < staminaCost ||
            characterManager.character.CurrentMentality < mentalCost)
        {
            Debug.Log("리소스가 부족하여 스킬을 사용할 수 없습니다.");
            return false;
        }

        characterManager.character.CurrentStamina -= staminaCost;
        characterManager.character.CurrentMentality -= mentalCost;

        characterManager.UpdateCharacterUI();

        return true;
    }

    private void RefundResources(SkillDefinitionSO skill, bool isConcealed, float rate)
    {
        if (skill == null)
            return;

        int stamina = skill.staminaCost;
        int mental = skill.mentalCost;

        if (isConcealed)
        {
            stamina += SkillConcealUtility.GetAdditionalStaminaCost(skill);
            mental += SkillConcealUtility.GetAdditionalMentalCost(skill);
        }

        characterManager.character.CurrentStamina += Mathf.FloorToInt(stamina * rate);
        characterManager.character.CurrentMentality += Mathf.FloorToInt(mental * rate);
        characterManager.UpdateCharacterUI();
    }

    public bool HandleEnemyDefeated()
    {
        if (characterManager.isInMeleeCombat &&
            characterManager.meleeTarget != null &&
            !characterManager.meleeTarget.character.IsAlive)
        {
            Debug.Log($"{characterManager.meleeTarget.character.Name} 처치 성공. 스킬 큐 취소 및 리소스 반환.");

            CancelRemainingSkills();

            characterManager.isInMeleeCombat = false;
            characterManager.meleeTarget = null;

            characterManager.hasExtraTurn = true;

            return true;
        }

        return false;
    }

    private void CancelRemainingSkills()
    {
        CharacterManager lastTarget = null;
        List<CharacterManager> affectedTargets = skillQueue
            .Where(item => item != null && item.target != null)
            .Select(item => item.target)
            .Distinct()
            .ToList();

        foreach (var item in skillQueue)
        {
            RefundResources(item.skill, item.isConcealed, 0.5f);
            lastTarget = item.target;
        }

        skillQueue.Clear();

        foreach (CharacterManager target in affectedTargets)
        {
            RefreshSkillQueueUI(target);
            target.UpdateCharacterUI();
        }

        if (lastTarget != null)
        {
            lastTarget.combatHandler.ClearCounterQueue();
            lastTarget.combatHandler.RefreshCounterSkillQueueUI(lastTarget);
            lastTarget.UpdateCharacterUI();
        }

        characterManager.UpdateCharacterUI();

        Debug.Log($"스킬 시전 예약 취소 지구력: {characterManager.character.CurrentStamina}, 정신력: {characterManager.character.CurrentMentality}");
    }

    public void ExecuteSkillQueue(System.Action onTurnEnd)
    {
        if (turnTimerCoroutine != null)
        {
            StopCoroutine(turnTimerCoroutine);
            turnTimerCoroutine = null;
        }

        if (skillQueue.Count > 0)
        {
            StartCoroutine(ExecuteSkills(onTurnEnd));
        }
        else
        {
            Debug.Log("선택된 스킬이 없습니다. 턴 종료");
            onTurnEnd();
        }
    }

    public IEnumerator ExecuteSkills(System.Action onTurnEnd)
    {
        while (skillQueue.Count > 0)
        {
            SkillQueueData item = skillQueue[0];

            if (MultiplayerSession.Instance?.IsFriendlyMatch == true &&
                (item.target == null || !item.target.character.IsAlive))
            {
                RefundResources(item.skill, item.isConcealed, 0.5f);
                skillQueue.RemoveAt(0);
                DiscardCounterForCancelledAttack(item);
                if (item.target != null) RefreshSkillQueueUI(item.target);
                characterManager.UpdateCharacterUI();
                continue;
            }

            if (cancelNextSkill)
            {
                cancelNextSkill = false;

                Debug.Log($"{item.skill.skillName} 스킬이 패링 대성공 효과로 취소됨");

                skillQueue.RemoveAt(0);
                DiscardCounterForCancelledAttack(item);
                RefreshSkillQueueUI(item.target);
                characterManager.UpdateCharacterUI();
                item.target?.UpdateCharacterUI();

                MultiplayerSession.Instance?.PublishBattleState(MultiplayerSession.SharedBattlePhase.Resolving);

                continue;
            }

            BattlePresentationDirector presentationDirector = BattlePresentationDirector.Instance;
            bool repeatsSameSkill =
                skillQueue.Count > 1 &&
                skillQueue[1] != null &&
                skillQueue[1].skill == item.skill &&
                skillQueue[1].target == item.target;

            if (presentationDirector != null)
                yield return presentationDirector.PlaySkill(
                    item,
                    () => UseSkill(item),
                    repeatsSameSkill);
            else
            {
                characterManager.battlePresentationHandler?.PlaySkill(
                    item.skill,
                    item.target != null ? item.target.transform : null);
                UseSkill(item);

                foreach (var counter in lastSuccessfulCounters)
                {
                    if (counter.Key.character != null && counter.Key.character.IsAlive)
                    {
                        counter.Key.battlePresentationHandler?.FaceTarget(characterManager.transform);
                        counter.Key.battlePresentationHandler?.PlaySkill(
                            counter.Value,
                            characterManager.transform);
                    }
                }

                if (characterManager.battlePresentationHandler != null)
                    yield return characterManager.battlePresentationHandler.WaitForSkill(
                        repeatsSameSkill ? 0.2f : 0f);

                foreach (var counter in lastSuccessfulCounters)
                {
                    if (counter.Key.battlePresentationHandler != null)
                        yield return counter.Key.battlePresentationHandler.WaitForSkill();
                }
            }

            if (MultiplayerSession.Instance != null)
                yield return MultiplayerSession.Instance.WaitForBattlePresentation();

            if (MultiplayerSession.Instance?.IsFriendlyMatch == true)
            {
                if (TurnManager.Instance.CheckBattleEnd()) yield break;
            }
            if (!characterManager.character.IsAlive)
            {
                CancelRemainingSkills();
                onTurnEnd?.Invoke();
                yield break;
            }

            if (item.target != null)
            {
                RefreshSkillQueueUI(item.target);
                RefreshCounterSkillQueueUI(item.target);
                item.target.UpdateCharacterUI();
            }

            if (item.target != null &&
                !item.target.character.IsAlive &&
                !item.skill.isRangedSkill)
            {
                if (HandleEnemyDefeated())
                {
                    onTurnEnd?.Invoke();
                    yield break;
                }
            }

        }

        skillQueue.Clear();
        ClearCounterQueue();

        onTurnEnd();
    }

    private void DiscardCounterForCancelledAttack(SkillQueueData cancelledAttack)
    {
        if (cancelledAttack == null || cancelledAttack.target == null)
            return;

        CharacterManager counterUser = cancelledAttack.target;
        TurnManager turnManager = TurnManager.Instance;

        if (turnManager != null &&
            turnManager.defenseCharacter != null &&
            turnManager.defenseTarget == cancelledAttack.target)
        {
            counterUser = turnManager.defenseCharacter;
        }

        if (counterUser.combatHandler == null)
            return;

        List<SkillQueueData> queue = counterUser.combatHandler.counterSkillQueue;
        int counterIndex = queue.FindIndex(entry =>
            entry != null &&
            entry.incomingSkill == cancelledAttack.skill &&
            (entry.protectedTarget ?? entry.target) == cancelledAttack.target);

        if (counterIndex < 0)
            return;

        SkillQueueData counterEntry = queue[counterIndex];

        if (counterEntry.resourcesConsumed && counterEntry.skill != null)
            counterUser.combatHandler.RefundCounterResources(counterEntry);

        queue.RemoveAt(counterIndex);
        counterUser.combatHandler.RefundUnusedProtectionApproach();
        counterUser.combatHandler.RefreshCounterSkillQueueUI(counterUser);
        counterUser.UpdateCharacterUI();
    }

    public void SetDefenseCharacter(CharacterManager defenseCharacter)
    {
        Debug.Log($"{defenseCharacter.character.Name} - Set Defense Character");

        defenseCharacter.combatHandler.isDefenseCharacter = true;

        UIManager.Instance.characterTargeting.SelectCharacter(defenseCharacter);
    }

    public void SetDefenseTarget(CharacterManager target)
    {
        if (MultiplayerSession.Instance != null && MultiplayerSession.Instance.RouteBattleCommand(
            "protect", characterManager, target: target)) return;
        if (!isDefenseCharacter || target?.character == null || !target.character.IsAlive ||
            target.character.IsMine != characterManager.character.IsMine || TurnManager.Instance?.defenseTarget != null ||
            (target != characterManager && characterManager.character.IsSelfPreservationActive))
            return;

        CharacterManager attacker = TurnManager.Instance != null
            ? TurnManager.Instance.currentCharacter
            : null;
        bool isAttackedTarget = attacker != null &&
                                attacker.GetSkillQueue().Any(entry =>
                                    entry != null && entry.target == target);

        if (!isAttackedTarget)
        {
            Debug.Log("현재 공격받는 캐릭터만 대응 대상으로 지정할 수 있습니다.");
            return;
        }

        int refundable = counterSkillQueue.Where(entry => entry != null && entry.resourcesConsumed)
            .Sum(entry => entry.paidStaminaCost >= 0 ? entry.paidStaminaCost : entry.skill?.staminaCost ?? 0);
        if (characterManager.character.CurrentStamina + refundable < GetProtectionSelectionCost(target))
        {
            Debug.Log("보호 접근에 필요한 지구력이 부족합니다.");
            return;
        }

        target.combatHandler.isDefenseTarget = true;
        TurnManager.Instance.defenseTarget = target;

        ClearCounterQueue();

        if (attacker != null)
        {
            foreach (SkillQueueData incomingAttack in attacker.GetSkillQueue())
            {
                if (incomingAttack == null ||
                    (incomingAttack.target != characterManager && incomingAttack.target != target))
                {
                    continue;
                }

                SkillDefinitionSO automaticCounter = GetAutomaticCounterSkill(
                    incomingAttack.isConcealed && incomingAttack.revealLevel != RevealLevel.Full ? null : incomingAttack.skill,
                    incomingAttack.target);
                SkillQueueData counterData = new SkillQueueData(
                    automaticCounter,
                    characterManager,
                    characterManager,
                    false,
                    counterSkillQueue.Count + 1);
                counterData.incomingSkill = incomingAttack.skill;
                counterData.protectedTarget = incomingAttack.target;
                counterData.revealLevel = incomingAttack.revealLevel;
                if (automaticCounter != null && !ConsumeCounterResources(counterData)) counterData.skill = null;
                counterSkillQueue.Add(counterData);
            }
        }

        RefreshCounterSkillQueueUI(characterManager);
        target.characterUIHandler?.UpdateSkillQueueUI(
            attacker != null ? attacker.GetSkillQueue() : null,
            attacker);

        Debug.Log($"방어자 : {characterManager.character.Name} - 방어대상 : {target.character.Name}");

        if (TurnManager.Instance.defenseCharacter != null &&
            TurnManager.Instance.defenseTarget != null)
        {
            UIManager.Instance.UpdateCounterSkillPanel(
                TurnManager.Instance.defenseCharacter,
                TurnManager.Instance.defenseTarget);
        }
    }

    public void ApplySharedPresentation(MultiplayerSession.BattlePresentationResult result)
    {
        var session = MultiplayerSession.Instance;
        LastResolvedTarget = session.FindBattleCharacter(result.resolvedTarget);
        LastSkillWasCancelled = result.cancelled;
        LastProtectionSucceeded = result.protectionSucceeded;
        LastProtectionAttempted = result.protectionAttempted;
        lastSuccessfulCounters.Clear();
        foreach (var pair in result.counters)
            lastSuccessfulCounters.Add(session.FindBattleCharacter(pair.Key), GameDataRegistry.Instance.GetSkill(pair.Value));
    }

    public void PrepareProtectionForPresentation(SkillQueueData queuedSkill)
    {
        statusAttackTargets.Clear();
        preparedProtectionSkill = null;
        preparedProtectionCharacter = null;
        preparedProtectionCounter = null;
        preparedTargetCounterCharacter = null;
        preparedTargetCounter = null;
        preparedTargetCounterAttempted = false;
        LastResolvedTarget = null;
        LastSkillWasCancelled = false;
        LastProtectionSucceeded = false;
        LastProtectionAttempted = false;
        lastSuccessfulCounters.Clear();

        if (queuedSkill == null || queuedSkill.skill == null || queuedSkill.target == null)
            return;

        preparedProtectionSkill = queuedSkill;

        SkillDefinitionSO attackSkill = queuedSkill.skill;
        CharacterManager originalTarget = queuedSkill.target;
        LastResolvedTarget = originalTarget;

        CharacterManager defenseCharacter = null;

        if (originalTarget.combatHandler != null &&
            originalTarget.combatHandler.isDefenseTarget &&
            TurnManager.Instance != null)
        {
            defenseCharacter = TurnManager.Instance.defenseCharacter;
        }

        if (defenseCharacter != null)
        {
            preparedProtectionCharacter = defenseCharacter;
            preparedProtectionCounter = TryUseCounterSkill(
                attackSkill,
                defenseCharacter,
                characterManager,
                originalTarget,
                showGreatSuccessResult: false,
                refreshQueueUI: false);

            LastProtectionAttempted = preparedProtectionCounter != null;

            if (preparedProtectionCounter != null)
            {
                LastProtectionSucceeded = preparedProtectionCounter.IsSuccess;

                if (preparedProtectionCounter.cancelCurrentSkill)
                {
                    LastResolvedTarget = null;
                    LastSkillWasCancelled = true;
                    return;
                }

                if (preparedProtectionCounter.IsSuccess ||
                    (attackSkill.HasAttackEffect(AttackEffectType.Breakthrough) &&
                     defenseCharacter.isInMeleeCombat && defenseCharacter.meleeTarget == characterManager))
                {
                    LastResolvedTarget = preparedProtectionCounter.counterSkill != null &&
                                         preparedProtectionCounter.counterSkill.isRangedSkill
                        ? originalTarget
                        : defenseCharacter;
                    return;
                }
            }
        }

        if (originalTarget.combatHandler == null ||
            originalTarget.combatHandler.counterSkillQueue.Count == 0)
        {
            return;
        }

        preparedTargetCounterCharacter = originalTarget;
        preparedTargetCounterAttempted = true;
        preparedTargetCounter = TryUseCounterSkill(
            attackSkill,
            originalTarget,
            characterManager,
            originalTarget,
            showGreatSuccessResult: false,
            refreshQueueUI: false);

        if (preparedTargetCounter != null &&
            preparedTargetCounter.cancelCurrentSkill)
        {
            LastResolvedTarget = null;
            LastSkillWasCancelled = true;
        }
    }

    public void UseSkill(SkillQueueData queuedSkill)
    {
        bool hasPreparedCounters =
            queuedSkill != null &&
            ReferenceEquals(preparedProtectionSkill, queuedSkill);
        CharacterManager cachedProtectionCharacter = preparedProtectionCharacter;
        CounterResolveData cachedProtectionCounter = preparedProtectionCounter;
        CharacterManager cachedTargetCounterCharacter = preparedTargetCounterCharacter;
        CounterResolveData cachedTargetCounter = preparedTargetCounter;
        bool cachedTargetCounterAttempted = preparedTargetCounterAttempted;

        preparedProtectionSkill = null;
        preparedProtectionCharacter = null;
        preparedProtectionCounter = null;
        preparedTargetCounterCharacter = null;
        preparedTargetCounter = null;
        preparedTargetCounterAttempted = false;

        LastResolvedTarget = null;
        LastSkillWasCancelled = false;
        LastProtectionSucceeded = hasPreparedCounters &&
            cachedProtectionCounter != null &&
            cachedProtectionCounter.IsSuccess;

        if (!hasPreparedCounters)
        {
            statusAttackTargets.Clear();
            LastProtectionAttempted = false;
            lastSuccessfulCounters.Clear();
        }

        if (queuedSkill == null || queuedSkill.skill == null || queuedSkill.target == null)
            return;

        SkillDefinitionSO attackSkill = queuedSkill.skill;
        CharacterManager originalTarget = queuedSkill.target;
        CharacterManager actualTarget = originalTarget;
        LastResolvedTarget = originalTarget;

        skillQueue.RemoveAt(0);
        RefreshSkillQueueUI(originalTarget);

        if (hasPreparedCounters && cachedProtectionCharacter != null)
        {
            cachedProtectionCharacter.combatHandler.RefreshCounterSkillQueueUI(
                cachedProtectionCharacter);
            cachedProtectionCharacter.UpdateCharacterUI();
        }

        if (hasPreparedCounters &&
            cachedTargetCounterCharacter != null &&
            cachedTargetCounterCharacter != cachedProtectionCharacter)
        {
            cachedTargetCounterCharacter.combatHandler.RefreshCounterSkillQueueUI(
                cachedTargetCounterCharacter);
            cachedTargetCounterCharacter.UpdateCharacterUI();
        }

        ResolveConceal(queuedSkill, skillQueue.Count(s => s != null && s.isConcealed));

        CounterResolveData defenseCounter = hasPreparedCounters
            ? cachedProtectionCounter
            : null;
        CounterResolveData appliedCounter = null;

        if (cachedProtectionCharacter != null || originalTarget.combatHandler.isDefenseTarget)
        {
            CharacterManager defenseCharacter = hasPreparedCounters
                ? cachedProtectionCharacter
                : TurnManager.Instance.defenseCharacter;

            if (defenseCharacter != null)
            {
                if (!hasPreparedCounters)
                {
                    defenseCounter = TryUseCounterSkill(
                        attackSkill,
                        defenseCharacter,
                        characterManager,
                        originalTarget);
                }

                if (defenseCounter != null)
                {
                    LastProtectionSucceeded = defenseCounter.IsSuccess;
                    appliedCounter = defenseCounter;

                    if (hasPreparedCounters)
                        ShowCounterGreatSuccessResult(defenseCounter, defenseCharacter);

                    if (defenseCounter.cancelCurrentSkill)
                    {
                        LastResolvedTarget = null;
                        LastSkillWasCancelled = true;
                        Debug.Log($"{defenseCharacter.character.Name}의 파훼 대성공. {attackSkill.skillName} 무효화");
                        CompleteStatusAttack(attackSkill);
                        EndSynergyEffects();
                        return;
                    }

                    if (defenseCounter.cancelNextSkill)
                        cancelNextSkill = true;

                    bool isRangedDefenseCounter = defenseCounter.counterSkill != null &&
                                                  defenseCounter.counterSkill.isRangedSkill;

                    if (attackSkill.HasAttackEffect(AttackEffectType.Breakthrough) &&
                        !isRangedDefenseCounter &&
                        (defenseCounter.IsSuccess ||
                         (defenseCharacter.isInMeleeCombat && defenseCharacter.meleeTarget == characterManager)))
                    {
                        LastResolvedTarget = defenseCharacter;
                        ResolveBreakthroughProtection(
                            attackSkill,
                            originalTarget,
                            defenseCharacter,
                            defenseCounter);

                        CompleteStatusAttack(attackSkill);
                        EndSynergyEffects();
                        return;
                    }

                    if (defenseCounter.IsSuccess)
                    {
                        if (isRangedDefenseCounter)
                        {
                            actualTarget = originalTarget;
                        }
                        else
                        {
                            actualTarget = defenseCharacter;

                            ApplyMeleeTargetChangeAfterProtection(
                                attackSkill,
                                originalTarget,
                                defenseCharacter);
                        }
                    }
                }
            }
        }

        CounterResolveData targetCounter = null;

        bool protectionAlreadyCountered =
            defenseCounter != null &&
            defenseCounter.IsSuccess;

        bool usePreparedTargetCounter =
            hasPreparedCounters &&
            cachedTargetCounterAttempted &&
            cachedTargetCounterCharacter == actualTarget;

        if (!protectionAlreadyCountered &&
            (usePreparedTargetCounter ||
             actualTarget.combatHandler.counterSkillQueue.Count > 0))
        {
            targetCounter = usePreparedTargetCounter
                ? cachedTargetCounter
                : TryUseCounterSkill(
                    attackSkill,
                    actualTarget,
                    characterManager,
                    actualTarget);

            if (targetCounter != null)
            {
                appliedCounter = targetCounter;

                if (usePreparedTargetCounter)
                    ShowCounterGreatSuccessResult(targetCounter, actualTarget);

                if (targetCounter.cancelCurrentSkill)
                {
                    LastResolvedTarget = null;
                    LastSkillWasCancelled = true;
                    Debug.Log($"{actualTarget.character.Name}의 파훼 대성공. {attackSkill.skillName} 무효화");
                    CompleteStatusAttack(attackSkill);
                    EndSynergyEffects();
                    return;
                }

                if (targetCounter.cancelNextSkill)
                    cancelNextSkill = true;
            }
        }

        float counterDamageMultiplier = appliedCounter != null
            ? appliedCounter.damageMultiplier
            : 1f;

        float attackGreatSuccessDamageMultiplier =
            GetAttackGreatSuccessDamageMultiplier(appliedCounter);

        LastResolvedTarget = actualTarget;
        ApplyAttackDamage(attackSkill, actualTarget, counterDamageMultiplier, attackGreatSuccessDamageMultiplier);

        if (appliedCounter != null &&
            appliedCounter.attackGreatSuccess)
        {
            UIManager.Instance?.ShowCombatResult(
                "Critical",
                actualTarget.transform.position);

            Debug.Log(
                $"{characterManager.character.Name} 공격 대성공. " +
                $"{attackSkill.skillName} 피해 배율 " +
                $"{attackGreatSuccessDamageMultiplier:F2}");
        }

        ApplySkillStatusConsumeEffects(attackSkill, actualTarget);

        ApplySkillAdditionalEffects(attackSkill, actualTarget, appliedCounter);

        actualTarget.UpdateCharacterUI();

        CompleteStatusAttack(attackSkill);
        EndSynergyEffects();
    }

    private void TrackStatusAttackTarget(SkillDefinitionSO skill, CharacterManager target)
    {
        if (skill == null || skill.isCounterSkill || target == null || target == characterManager ||
            target.character == null || !target.character.IsAlive ||
            target.character.IsMine == characterManager.character.IsMine || statusAttackTargets.ContainsKey(target))
            return;
        statusAttackTargets[target] = target.character.StatusEffects?.Where(s => s != null).ToList()
            ?? new List<StatusEffectRuntimeData>();
    }

    private void CompleteStatusAttack(SkillDefinitionSO skill)
    {
        foreach (var entry in statusAttackTargets)
        {
            if (entry.Key == null)
                continue;
            StatusEffectProcessor.CompleteIncomingAttack(entry.Key.character, skill, entry.Value);
            entry.Key.UpdateCharacterUI();
        }
        statusAttackTargets.Clear();
    }

    private void ResolveBreakthroughProtection(
    SkillDefinitionSO attackSkill,
    CharacterManager originalTarget,
    CharacterManager protector,
    CounterResolveData protectorCounter)
    {
        if (attackSkill == null || originalTarget == null || protector == null || protectorCounter == null)
            return;

        CounterActionType actionType = protectorCounter.counterSkill != null
            ? protectorCounter.counterSkill.counterActionType
            : CounterActionType.None;

        bool stopsBreakthrough =
            protectorCounter.IsSuccess &&
            actionType != CounterActionType.Evade;

        float attackGreatSuccessDamageMultiplier =
            GetAttackGreatSuccessDamageMultiplier(protectorCounter);

        ApplyAttackDamage(attackSkill, protector, protectorCounter.damageMultiplier, attackGreatSuccessDamageMultiplier);

        if (protectorCounter.attackGreatSuccess)
        {
            UIManager.Instance?.ShowCombatResult(
                "Critical",
                protector.transform.position);

            Debug.Log(
                $"{characterManager.character.Name} 돌파 공격 대성공. " +
                $"{attackSkill.skillName} 피해 배율 " +
                $"{attackGreatSuccessDamageMultiplier:F2}");
        }

        ApplySkillStatusConsumeEffects(attackSkill, protector);

        ApplySkillAdditionalEffects(attackSkill, protector, protectorCounter);

        protector.UpdateCharacterUI();

        if (stopsBreakthrough)
        {
            Debug.Log($"{protector.character.Name}이 돌파를 저지함");

            ApplyMeleeTargetChangeAfterProtection(
                attackSkill,
                originalTarget,
                protector);

            return;
        }

        CancelProtectionAfterBreakthrough(originalTarget, protector);

        Debug.Log($"{attackSkill.skillName} 돌파 성공. {protector.character.Name}의 보호선을 돌파함");
    }

    private CounterResolveData TryUseCounterSkill(
    SkillDefinitionSO attackSkill,
    CharacterManager counterUser,
    CharacterManager attacker,
    CharacterManager protectedTarget,
    bool showGreatSuccessResult = true,
    bool refreshQueueUI = true)
    {
        TrackStatusAttackTarget(attackSkill, counterUser);
        if (counterUser == null || counterUser.combatHandler.counterSkillQueue.Count == 0)
            return null;

        SkillQueueData counterData = counterUser.combatHandler.counterSkillQueue[0];
        counterUser.combatHandler.counterSkillQueue.RemoveAt(0);

        SkillDefinitionSO counterSkill = counterData.skill;

        if (counterSkill == null || counterUser.character.HasTraitFlag(TraitSpecialFlag.CannotCounter) ||
            (counterUser != protectedTarget && counterUser.character.IsSelfPreservationActive))
        {
            if (refreshQueueUI)
            {
                counterUser.combatHandler.RefreshCounterSkillQueueUI(counterUser);
                counterUser.UpdateCharacterUI();
            }

            return null;
        }

        if (!counterData.resourcesConsumed)
        {
            counterData.protectedTarget = protectedTarget;
            if (!counterUser.combatHandler.ConsumeCounterResources(counterData)) return null;
        }

        bool isProtectingOther = counterUser != protectedTarget;
        if (isProtectingOther && !counterSkill.isRangedSkill)
            counterUser.combatHandler.protectionApproachUsed = true;

        CounterResolveData resolveData = new CounterResolveData
        {
            result = CounterResult.Fail,
            counterSkill = counterSkill,
            counterUser = counterUser,
            damageMultiplier = 1f,
            effectScale = 1f
        };

        if (SkillCounterCalculator.CanUseCounterAgainst(attackSkill, counterSkill, isProtectingOther) &&
            StatusEffectProcessor.ConsumeCancelNextCounterStatus(counterUser.character, counterSkill))
        {
            Debug.Log($"{counterUser.character.Name}의 대응이 상태이상으로 취소됨");

            if (refreshQueueUI)
            {
                counterUser.combatHandler.RefreshCounterSkillQueueUI(counterUser);
                counterUser.UpdateCharacterUI();
            }

            return resolveData;
        }

        if (!SkillCounterCalculator.CanUseCounterAgainst(attackSkill, counterSkill, isProtectingOther))
        {
            Debug.Log($"{counterUser.character.Name}의 {counterSkill.skillName} 대응 불가");

            if (refreshQueueUI)
            {
                counterUser.combatHandler.RefreshCounterSkillQueueUI(counterUser);
                counterUser.UpdateCharacterUI();
            }

            return resolveData;
        }

        counterUser.combatHandler.observedCounterSkill = counterSkill;

        int chance = counterUser.combatHandler.GetCounterSuccessChancePreview(
            attackSkill,
            attacker,
            protectedTarget,
            counterSkill,
            counterData.revealLevel);

        float counterPowerRatio = SkillCounterCalculator.GetCounterPowerRatio(
            attacker.character,
            counterUser.character,
            attackSkill,
            counterSkill);

        float successEffectScale = SkillCounterCalculator.GetCounterSuccessEffectScale(counterPowerRatio);

        int greatSuccessChance = 0;

        bool hasStyleAdvantage = HasCounterStyleAdvantage(
            counterSkill.style,
            attackSkill.style);

        if (hasStyleAdvantage)
        {
            greatSuccessChance = GetCounterGreatSuccessChance(
                chance,
                counterSkill.counterActionType);
        }

        int roll = Random.Range(1, 101);

        CounterResult result;

        if (greatSuccessChance > 0 && roll <= greatSuccessChance)
        {
            result = CounterResult.GreatSuccess;
        }
        else if (roll <= chance)
        {
            result = CounterResult.Success;
        }
        else
        {
            result = CounterResult.Fail;
        }

        resolveData.result = result;
        resolveData.effectScale = successEffectScale;

        if (resolveData.IsSuccess)
            lastSuccessfulCounters[counterUser] = counterSkill;

        CharacterManager counterEffectTarget =
            counterSkill.isRangedSkill && protectedTarget != null
                ? protectedTarget
                : counterUser;

        switch (result)
        {
            case CounterResult.Fail:
                resolveData.damageMultiplier = 1f;

                ApplyCounterFailureMinimumArmor(
                    counterUser,
                    counterEffectTarget,
                    counterSkill,
                    successEffectScale);

                bool attackHasStyleAdvantage = HasCounterStyleAdvantage(
                    attackSkill.style,
                    counterSkill.style);

                if (attackHasStyleAdvantage &&
                    attacker != null &&
                    attacker.character != null &&
                    attacker.character.FinalSpecialStats != null)
                {
                    int attackGreatSuccessChance = Mathf.Clamp(
                        attacker.character.FinalSpecialStats.CriticalChance,
                        0,
                        100);

                    int attackGreatSuccessRoll = Random.Range(1, 101);

                    resolveData.attackGreatSuccess =
                        attackGreatSuccessRoll <= attackGreatSuccessChance;

                    Debug.Log(
                        $"{attacker.character.Name} 공격 대성공 판정 " +
                        $"확률:{attackGreatSuccessChance}% " +
                        $"굴림:{attackGreatSuccessRoll} " +
                        $"결과:{resolveData.attackGreatSuccess}");
                }

                Debug.Log(
                    $"{counterUser.character.Name} {counterSkill.skillName} 대응 실패 " +
                    $"성공률:{chance}% 대성공률:{greatSuccessChance}% 위력비:{counterPowerRatio:F2}");
                break;

            case CounterResult.Success:
                if (counterSkill.counterActionType == CounterActionType.Evade)
                {
                    resolveData.damageMultiplier = GetCounterSuccessDamageMultiplier(
                        attackSkill,
                        counterSkill,
                        attacker.character,
                        counterUser.character);

                    if (attackSkill.HasAttackEffect(AttackEffectType.Tracking))
                        resolveData.damageMultiplier = 1f - (1f - resolveData.damageMultiplier) * 0.6f;

                    resolveData.skipStatusEffects = true;
                }
                else if (counterSkill.counterActionType == CounterActionType.Break)
                {
                    float reductionRate = Mathf.Clamp01(
                        counterSkill.successArmorAttackMultiplier * successEffectScale);
                    resolveData.damageMultiplier = 1f - reductionRate;
                }
                else
                {
                    resolveData.damageMultiplier = 1f;
                    ApplyCounterSuccess(
                        counterUser,
                        counterEffectTarget,
                        counterSkill,
                        successEffectScale * (counterSkill.counterActionType == CounterActionType.Guard &&
                            attackSkill.HasAttackEffect(AttackEffectType.Crush) ? 0.5f : 1f));
                }

                Debug.Log(
                    $"{counterUser.character.Name} {counterSkill.skillName} 대응 성공 " +
                    $"성공률:{chance}% 대성공률:{greatSuccessChance}% 위력비:{counterPowerRatio:F2}");
                break;

            case CounterResult.GreatSuccess:
                ApplyCounterGreatSuccess(resolveData, counterUser, counterSkill, attackSkill);
                if (counterSkill.counterActionType == CounterActionType.Evade &&
                    statusAttackTargets.TryGetValue(counterUser, out var statusesBeforeEvade))
                    statusesBeforeEvade.Clear();

                if (showGreatSuccessResult)
                    ShowCounterGreatSuccessResult(resolveData, counterUser);

                Debug.Log(
                    $"{counterUser.character.Name} {counterSkill.skillName} 대응 대성공 " +
                    $"성공률:{chance}% 대성공률:{greatSuccessChance}% 위력비:{counterPowerRatio:F2}");
                break;
        }

        if (refreshQueueUI)
        {
            counterUser.combatHandler.RefreshCounterSkillQueueUI(counterUser);
            counterUser.UpdateCharacterUI();
        }

        return resolveData;
    }

    public int GetCounterSuccessChancePreview(
        SkillDefinitionSO attackSkill,
        CharacterManager attacker,
        CharacterManager protectedTarget,
        SkillDefinitionSO counterSkill,
        RevealLevel revealLevel = RevealLevel.None)
    {
        if (characterManager == null || characterManager.character == null ||
            attacker == null || attacker.character == null ||
            protectedTarget == null || counterSkill == null ||
            (protectedTarget != characterManager && characterManager.character.IsSelfPreservationActive) ||
            characterManager.character.HasTraitFlag(TraitSpecialFlag.CannotCounter))
        {
            return 0;
        }

        bool isProtectingOther = characterManager != protectedTarget;

        if (!SkillCounterCalculator.CanUseCounterAgainst(
            attackSkill,
            counterSkill,
            isProtectingOther))
        {
            return 0;
        }

        int chance = SkillCounterCalculator.GetCounterSuccessChance(
            attacker.character,
            characterManager.character,
            attackSkill,
            counterSkill,
            isProtectingOther);

        if (!counterSkill.isRangedSkill && isProtectingOther)
        {
            chance += FormationUtility.GetProtectionFormationBonus(characterManager, protectedTarget);
        }

        if (attackSkill != null && revealLevel == RevealLevel.Full)
            chance += SkillConcealUtility.FullRevealCounterBonus;

        if (counterSkill.isRangedSkill)
            chance -= 10;

        chance = SkillCounterCalculator.ApplyDefenseSkillSuccessRateBonus(
            characterManager.character,
            counterSkill,
            chance,
            isProtectingOther);

        chance = StatusEffectProcessor.ApplyCounterStatusPenalty(
            characterManager.character,
            counterSkill,
            chance);

        if (counterSkill.counterActionType == CounterActionType.Parry &&
            attackSkill.HasAttackEffect(AttackEffectType.Feint))
            chance -= 15;

        return Mathf.Clamp(chance, 5, 95);
    }

    private static void ShowCounterGreatSuccessResult(
        CounterResolveData resolveData,
        CharacterManager counterUser)
    {
        if (resolveData == null ||
            resolveData.result != CounterResult.GreatSuccess ||
            resolveData.counterSkill == null ||
            counterUser == null)
        {
            return;
        }

        string resultText = resolveData.counterSkill.counterActionType switch
        {
            CounterActionType.Parry => "Parry",
            CounterActionType.Guard => "Guard",
            CounterActionType.Evade => "Evade",
            _ => null
        };

        if (!string.IsNullOrEmpty(resultText))
        {
            UIManager.Instance?.ShowCombatResult(
                resultText,
                counterUser.transform.position);
        }
    }

    private void ApplyCounterGreatSuccess(
    CounterResolveData resolveData,
    CharacterManager counterUser,
    SkillDefinitionSO counterSkill,
    SkillDefinitionSO attackSkill)
    {
        if (resolveData == null ||
            counterUser == null ||
            counterSkill == null ||
            attackSkill == null)
        {
            return;
        }

        switch (counterSkill.counterActionType)
        {
            case CounterActionType.Guard:
                resolveData.damageMultiplier = 0f;
                resolveData.skipStatusEffects = false;
                break;

            case CounterActionType.Evade:
                resolveData.damageMultiplier = 0f;
                resolveData.skipStatusEffects = true;
                break;

            case CounterActionType.Parry:
                resolveData.damageMultiplier = 0f;
                resolveData.skipStatusEffects = false;

                if (!attackSkill.isRangedSkill)
                    resolveData.cancelNextSkill = true;

                break;

            case CounterActionType.Break:
                resolveData.damageMultiplier = 1f;
                resolveData.cancelCurrentSkill = true;
                resolveData.skipStatusEffects = true;
                break;

            default:
                resolveData.damageMultiplier = 1f;
                break;
        }
    }

    private void ApplyCounterSuccess(
        CharacterManager counterUser,
        CharacterManager counterEffectTarget,
        SkillDefinitionSO counterSkill,
        float effectScale)
    {
        ApplyCounterArmor(
            counterUser,
            counterEffectTarget,
            counterSkill,
            effectScale,
            1f);
    }

    private void ApplyCounterFailureMinimumArmor(
        CharacterManager counterUser,
        CharacterManager counterEffectTarget,
        SkillDefinitionSO counterSkill,
        float effectScale)
    {
        ApplyCounterArmor(
            counterUser,
            counterEffectTarget,
            counterSkill,
            effectScale,
            0.33f);
    }

    private void ApplyCounterArmor(
        CharacterManager counterUser,
        CharacterManager counterEffectTarget,
        SkillDefinitionSO counterSkill,
        float effectScale,
        float resultScale)
    {
        if (counterUser == null || counterUser.character == null ||
            counterEffectTarget == null || counterEffectTarget.character == null ||
            counterSkill == null)
            return;

        if (counterSkill.counterActionType != CounterActionType.Guard &&
            counterSkill.counterActionType != CounterActionType.Parry)
            return;

        int basePower = GetCounterArmorBasePower(counterUser.character, counterSkill);

        int armorGain = Mathf.RoundToInt(
            basePower *
            effectScale *
            resultScale);

        if (armorGain <= 0 && counterSkill.successArmorAttackMultiplier > 0f)
            armorGain = 1;

        if (armorGain <= 0)
            return;

        if (counterSkill.type == SkillType.Magical)
            counterEffectTarget.character.MagicalArmor += armorGain;
        else
            counterEffectTarget.character.PhysicalArmor += armorGain;

        Debug.Log(
            $"{counterUser.character.Name} {counterSkill.skillName} 대응으로 " +
            $"{counterEffectTarget.character.Name} 방어도 획득: {armorGain}");
    }

    private void ApplyMeleeTargetChangeAfterProtection(
        SkillDefinitionSO attackSkill,
        CharacterManager originalTarget,
        CharacterManager defenseCharacter)
    {
        if (attackSkill == null || originalTarget == null || defenseCharacter == null)
            return;

        if (attackSkill.isRangedSkill)
            return;

        originalTarget.combatHandler.ClearCounterQueue();
        originalTarget.combatHandler.RefreshCounterSkillQueueUI(originalTarget);
        originalTarget.UpdateCharacterUI();

        originalTarget.combatHandler.isDefenseTarget = false;
        originalTarget.isInMeleeCombat = false;
        originalTarget.meleeTarget = null;

        defenseCharacter.isInMeleeCombat = true;
        defenseCharacter.meleeTarget = characterManager;

        for (int i = 0; i < skillQueue.Count; i++)
        {
            if (skillQueue[i].target == originalTarget)
                skillQueue[i].target = defenseCharacter;
        }

        characterManager.meleeTarget = defenseCharacter;

        Debug.Log($"공격자 {characterManager.character.Name} -> {originalTarget.character.Name}에서 {defenseCharacter.character.Name}로 경합 대상 변경");
    }

    private void ApplyAttackDamage(
    SkillDefinitionSO skill,
    CharacterManager target,
    float counterDamageMultiplier,
    float specialDamageMultiplier)
    {
        if (skill == null || target == null)
            return;

        TrackStatusAttackTarget(skill, target);

        if (skill.damageComponents == null || skill.damageComponents.Count == 0)
            return;

        SkillRuntimeData runtime = SkillManager.GetRuntime(characterManager.character, skill.uid);

        float offHandMultiplier = 1f;

        if (runtime != null && runtime.useOffHand)
            offHandMultiplier = 0.9f;

        int totalFinalDamage = 0;
        bool receivedMeleePhysicalDamage = false;

        foreach (SkillDamageComponentData component in skill.damageComponents)
        {
            if (component == null)
                continue;

            int hitCount = component.hitCount < 1 ? 1 : component.hitCount;

            for (int i = 0; i < hitCount; i++)
            {
                bool wasAlive = target.character.IsAlive && target.character.CurrentHp > 0;
                if (!wasAlive) break;
                float damageMultiplier = component.damageMultiplier;
                damageMultiplier *= offHandMultiplier;
                damageMultiplier *= counterDamageMultiplier;
                damageMultiplier *= specialDamageMultiplier;

                int damage = CalculateComponentDamage(skill, component, damageMultiplier);

                SkillType damageType = component.damageType;

                if (damageType == SkillType.Mixed)
                    damageType = SkillType.Physical;

                int finalDamage = target.TakeDamage(
                    damage,
                    damageType,
                    component.attribute,
                    counterDamageMultiplier <= 0f);

                totalFinalDamage += finalDamage;
                if (finalDamage > 0 && damageType == SkillType.Physical && !skill.isRangedSkill)
                    receivedMeleePhysicalDamage = true;

                int statusAdditionalDamage = StatusEffectProcessor.ApplyDamageTakenPerHitEffects(target);
                totalFinalDamage += statusAdditionalDamage;
                characterManager.RecoverOnKill(target.character, wasAlive);

                Debug.Log(
                    $"{characterManager.character.Name} - {skill.skillName} 사용 -> {target.character.Name}, " +
                    $"{component.attribute} {damageType} 피해 {finalDamage}");
            }
        }

        RegisterSkillRuntimeResult(skill, totalFinalDamage, target);

        if (receivedMeleePhysicalDamage && !skill.isCounterSkill && target != characterManager &&
            target.character.HasTraitFlag(TraitSpecialFlag.AcidBlood) &&
            characterManager.character.IsAlive && characterManager.character.CurrentHp > 0 &&
            UnityEngine.Random.Range(0, 100) < 20)
        {
            CharacterData attacker = characterManager.character;
            int reflectedDamage = attacker.LimitFatalDamage(2);
            attacker.CurrentHp = Mathf.Max(0, attacker.CurrentHp - reflectedDamage);
            attacker.IsAlive = attacker.CurrentHp > 0;
            target.RecoverOnKill(attacker, true);
            BattlePresentationDirector director = BattlePresentationDirector.Instance;
            if (reflectedDamage > 0 &&
                (director == null || !director.TryQueueDamagePopup(reflectedDamage, characterManager.transform.position)))
                UIManager.Instance?.ShowDamage(reflectedDamage, characterManager.transform.position);
            characterManager.UpdateCharacterUI();
        }

        if (receivedMeleePhysicalDamage && !skill.isCounterSkill && target != characterManager &&
            target.character.HasTraitFlag(TraitSpecialFlag.ToxicBlood) &&
            characterManager.character.IsAlive && characterManager.character.CurrentHp > 0 &&
            UnityEngine.Random.Range(0, 100) < 20)
        {
            var poison = new StatusEffectApplyData
            {
                statusEffectId = StatusEffectProcessor.PoisonStatusId,
                stackAmount = 1,
                baseChance = 100
            };
            if (StatusEffectProcessor.ApplyPoisonAttempts(target.character, characterManager.character, null, poison) > 0)
                characterManager.UpdateCharacterUI();
        }

        Debug.Log($"{characterManager.character.Name} - {skill.skillName} 총 피해 {totalFinalDamage}");
    }

    private int CalculateComponentDamage(SkillDefinitionSO skill, SkillDamageComponentData component, float damageMultiplier)
    {
        if (component == null || characterManager == null || characterManager.character == null)
            return 0;

        CharacterData caster = characterManager.character;

        if (caster.FinalStats == null)
            return 0;

        int affinityBonus = component.attribute switch
        {
            SkillAttribute.Fire => caster.FinalStats.FireAffinity,
            SkillAttribute.Ice => caster.FinalStats.IceAffinity,
            SkillAttribute.Lightning => caster.FinalStats.LightningAffinity,
            SkillAttribute.Slash => caster.FinalStats.SlashAffinity,
            SkillAttribute.Pierce => caster.FinalStats.PierceAffinity,
            SkillAttribute.Smash => caster.FinalStats.SmashAffinity,
            _ => 0
        };
        CharacterSpecialStats specialStats = caster.FinalSpecialStats;
        int skillSpecialization = skill == null || specialStats == null ? 0 : skill.discipline switch
        {
            SkillDiscipline.Basic => specialStats.BasicSpecialization,
            SkillDiscipline.WeaponArt => specialStats.WeaponArtSpecialization,
            SkillDiscipline.Swordsmanship => specialStats.SwordsmanshipSpecialization,
            SkillDiscipline.Archery => specialStats.ArcherySpecialization,
            SkillDiscipline.ShieldArt => specialStats.ShieldArtSpecialization,
            SkillDiscipline.MartialArt => specialStats.MartialArtSpecialization,
            SkillDiscipline.DaggerArt => specialStats.DaggerArtSpecialization,
            SkillDiscipline.Magic => specialStats.MagicSpecialization,
            SkillDiscipline.Monster => specialStats.MonsterSpecialization,
            _ => 0
        };
        damageMultiplier *= Mathf.Max(0f, 1f + (affinityBonus + skillSpecialization) / 100f);

        switch (component.damageType)
        {
            case SkillType.Physical:
                return Mathf.FloorToInt(
                    caster.FinalStats.PhysicalAttack *
                    damageMultiplier *
                    caster.PhysicalDamageMultiplier);

            case SkillType.Magical:
                return Mathf.FloorToInt(
                    caster.FinalStats.MagicalAttack *
                    damageMultiplier *
                    caster.MagicalDamageMultiplier);

            case SkillType.Mixed:
                return Mathf.FloorToInt(
                    caster.FinalStats.PhysicalAttack *
                    damageMultiplier *
                    caster.PhysicalDamageMultiplier);

            default:
                return 0;
        }
    }

    private float GetCounterSuccessDamageMultiplier(
    SkillDefinitionSO attackSkill,
    SkillDefinitionSO counterSkill,
    CharacterData attacker,
    CharacterData counterUser)
    {
        if (counterSkill == null)
            return 1f;

        if (counterSkill.counterActionType != CounterActionType.Evade)
            return 1f;

        float attackFinalSpeed = GetFinalSkillSpeed(attacker, attackSkill);
        float evadeFinalSpeed = GetFinalSkillSpeed(counterUser, counterSkill);

        return GetEvadeSuccessDamageMultiplier(
            attackFinalSpeed,
            evadeFinalSpeed,
            counterSkill.minEvadeReductionRate);
    }

    private float GetEvadeSuccessDamageMultiplier(
        float attackFinalSpeed,
        float evadeFinalSpeed,
        float minReductionRate = 0.10f)
    {
        if (attackFinalSpeed <= 0f || evadeFinalSpeed <= 0f)
            return 1f;

        float reductionRate = 1f - (attackFinalSpeed / evadeFinalSpeed);

        reductionRate = Mathf.Max(minReductionRate, reductionRate);
        reductionRate = Mathf.Min(1f, reductionRate);

        return 1f - reductionRate;
    }

    private float GetFinalSkillSpeed(CharacterData character, SkillDefinitionSO skill)
    {
        if (character == null || character.FinalStats == null || skill == null)
            return 1f;

        float baseSpeed = 1f;

        switch (skill.type)
        {
            case SkillType.Physical:
                baseSpeed = character.FinalStats.AttackSpeed;
                break;

            case SkillType.Magical:
                baseSpeed = character.FinalStats.CastSpeed;
                break;

            case SkillType.Mixed:
                baseSpeed = Mathf.Min(
                    character.FinalStats.AttackSpeed,
                    character.FinalStats.CastSpeed);
                break;
        }

        return baseSpeed * skill.activationSpeed;
    }

    private int GetCounterArmorBasePower(CharacterData character, SkillDefinitionSO counterSkill)
    {
        if (character == null || character.FinalStats == null || counterSkill == null)
            return 0;

        if (counterSkill.type == SkillType.Magical)
            return character.FinalStats.MagicalAttack;

        return character.FinalStats.PhysicalAttack;
    }

    private void ApplySkillAdditionalEffects(
        SkillDefinitionSO skill,
        CharacterManager target,
        CounterResolveData counterResolveData)
    {
        if (skill == null || target == null)
            return;

        if (!skill.HasStatusEffects())
            return;

        if (counterResolveData != null && counterResolveData.skipStatusEffects)
            return;

        foreach (var effect in skill.statusEffects)
        {
            if (effect == null)
                continue;

            if (!CanApplyStatusAfterCounter(effect.statusEffectId, counterResolveData))
                continue;

            if (effect.statusEffectId == StatusEffectProcessor.PoisonStatusId)
            {
                StatusEffectProcessor.ApplyPoisonAttempts(characterManager.character, target.character, skill, effect);
                continue;
            }

            int chance = StatusEffectCalculator.GetStatusApplyChance(
                characterManager.character,
                target.character,
                skill,
                effect);

            int roll = Random.Range(1, 101);

            bool success = StatusEffectCalculator.RollStatusApply(
                characterManager.character,
                target.character,
                skill,
                effect,
                roll);

            if (success)
            {
                Debug.Log(
                    $"{target.character.Name}에게 상태이상 {effect.statusEffectId} 적용 성공 " +
                    $"확률:{chance}% 굴림:{roll}");

                StatusEffectProcessor.ApplyStatus(target.character, effect, characterManager.character.ID, characterManager.character);
            }
            else
            {
                Debug.Log(
                    $"{target.character.Name}에게 상태이상 {effect.statusEffectId} 적용 실패 " +
                    $"확률:{chance}% 굴림:{roll}");
            }
        }
    }

    private int GetCounterGreatSuccessChance(
    int counterSuccessChance,
    CounterActionType actionType)
    {
        float ratio = GetCounterGreatSuccessRatio(actionType);

        int result = Mathf.RoundToInt(counterSuccessChance * ratio);

        return Mathf.Clamp(result, 0, counterSuccessChance);
    }

    private float GetCounterGreatSuccessRatio(CounterActionType actionType)
    {
        switch (actionType)
        {
            case CounterActionType.Guard:
                return 0.20f;

            case CounterActionType.Evade:
                return 0.20f;

            case CounterActionType.Parry:
                return 0.15f;

            case CounterActionType.Break:
                return 0.15f;

            default:
                return 0f;
        }
    }

    private float GetAttackGreatSuccessDamageMultiplier(
    CounterResolveData counterResolveData)
    {
        if (counterResolveData == null ||
            !counterResolveData.attackGreatSuccess)
        {
            return 1f;
        }

        if (characterManager == null ||
            characterManager.character == null ||
            characterManager.character.FinalSpecialStats == null)
        {
            return 1f;
        }

        int criticalDamagePercent =
            characterManager.character
                .FinalSpecialStats
                .CriticalDamageBonus;

        return Mathf.Max(1f, criticalDamagePercent / 100f);
    }

    private bool CanApplyStatusAfterCounter(
    int statusEffectId,
    CounterResolveData counterResolveData)
    {
        if (counterResolveData == null)
            return true;

        if (counterResolveData.result != CounterResult.GreatSuccess)
            return true;

        SkillDefinitionSO counterSkill = counterResolveData.counterSkill;

        if (counterSkill == null)
            return true;

        if (counterSkill.counterActionType != CounterActionType.Guard &&
            counterSkill.counterActionType != CounterActionType.Parry)
            return true;

        return IsStatusAllowedThroughPerfectGuardOrParry(statusEffectId);
    }

    private bool IsStatusAllowedThroughPerfectGuardOrParry(int statusEffectId)
    {
        StatusEffectDefinitionSO def = GameDataRegistry.Instance.GetStatusEffect(statusEffectId);

        if (def == null)
            return false;

        if (statusEffectId == 4001)
            return false;

        if (statusEffectId == 4011)
            return false;

        if (def.effectType == StatusEffectType.DamageTakenPerHit)
            return false;

        return true;
    }

    private void ApplySkillStatusConsumeEffects(
    SkillDefinitionSO skill,
    CharacterManager target)
    {
        if (skill == null || target == null)
            return;

        if (!skill.HasStatusConsumeEffects())
            return;

        foreach (StatusConsumeEffectData effect in skill.statusConsumeEffects)
        {
            StatusEffectProcessor.ApplyStatusConsumeEffect(
                characterManager,
                target,
                effect);
        }
    }

    private bool HasCounterStyleAdvantage(
    SkillStyle counterStyle,
    SkillStyle attackStyle)
    {
        return
            counterStyle == SkillStyle.Dexterity &&
            attackStyle == SkillStyle.Strength ||

            counterStyle == SkillStyle.Speed &&
            attackStyle == SkillStyle.Dexterity ||

            counterStyle == SkillStyle.Strength &&
            attackStyle == SkillStyle.Speed;
    }

    private void CancelProtectionAfterBreakthrough(
    CharacterManager originalTarget,
    CharacterManager protector)
    {
        if (originalTarget == null || protector == null)
            return;

        protector.combatHandler.ClearCounterQueue();
        protector.combatHandler.RefreshCounterSkillQueueUI(protector);
        protector.UpdateCharacterUI();

        originalTarget.combatHandler.isDefenseTarget = false;
        protector.combatHandler.isDefenseCharacter = false;

        if (TurnManager.Instance.defenseTarget == originalTarget)
            TurnManager.Instance.defenseTarget = null;

        if (TurnManager.Instance.defenseCharacter == protector)
            TurnManager.Instance.defenseCharacter = null;

        Debug.Log($"{protector.character.Name}의 보호용 대응 큐가 돌파로 취소됨");
    }

    private void RegisterSkillRuntimeResult(
        SkillDefinitionSO skill,
        int finalDamage,
        CharacterManager target)
    {
        if (skill == null || characterManager.character.Skills == null)
            return;

        SkillRuntimeData runtime = characterManager.character.Skills
            .FirstOrDefault(s => s.skillUid == skill.uid);

        if (runtime == null)
            return;

        runtime.useCount += 1;
        runtime.damageCount += finalDamage;

        if (target != null && !target.character.IsAlive)
            runtime.killCount += 1;

        TryEvolveSkill(runtime, skill);
    }

    private void TryEvolveSkill(SkillRuntimeData runtime, SkillDefinitionSO skill)
    {
        if (runtime == null || skill == null)
            return;

        if (!skill.isEvolvableSkill)
            return;

        if (runtime.useCount < skill.evolRequiredUseCount)
            return;

        if (runtime.killCount < skill.evolRequiredKillCount)
            return;

        if (runtime.damageCount < skill.evolRequiredDamageCount)
            return;

        foreach (int traitId in skill.evolRequiredTraitIds)
        {
            if (!characterManager.character.HasTrait(traitId))
                return;
        }

        SkillDefinitionSO evolvedSkill = GameDataRegistry.Instance.GetSkill(skill.evolvedSkillUid);

        if (evolvedSkill == null)
            return;

        runtime.skillUid = evolvedSkill.uid;
        runtime.useCount = 0;
        runtime.killCount = 0;
        runtime.damageCount = 0;

        Debug.Log($"{skill.skillName} -> {evolvedSkill.skillName} 진화");
    }

    public void ResolveConcealForSkillQueue()
    {
        int concealedCount = skillQueue.Count(s => s != null && s.isConcealed);

        foreach (var queuedSkill in skillQueue)
        {
            ResolveConceal(queuedSkill, concealedCount);
        }
    }

    private void ResolveConceal(SkillQueueData queuedSkill, int concealedCount)
    {
        if (queuedSkill == null)
            return;

        if (!queuedSkill.isConcealed)
            return;

        if (queuedSkill.concealResolved)
            return;

        List<CharacterManager> defenders = GameManager.Instance.GetAllCharacters()
            .Where(c => c.character.IsMine != characterManager.character.IsMine && c.character.IsAlive)
            .ToList();

        List<CharacterData> defenderDataList = defenders.Select(c => c.character).ToList();

        CharacterData perceiver = SkillConcealUtility.GetBestPerceiver(defenderDataList);

        if (perceiver == null)
        {
            queuedSkill.revealLevel = RevealLevel.None;
            queuedSkill.concealResolved = true;
            return;
        }

        int chance = SkillConcealUtility.GetRevealChance(
            perceiver,
            characterManager.character,
            queuedSkill.skill,
            concealedCount);

        int roll = Random.Range(1, 101);

        queuedSkill.revealLevel = SkillConcealUtility.GetRevealLevelByRoll(chance, roll);
        queuedSkill.concealResolved = true;

        Debug.Log($"{queuedSkill.skill.skillName} 은폐 간파 판정: {queuedSkill.revealLevel} / 확률 {chance}, 굴림 {roll}");
    }

    public void AutoAssignDefaultCounterSkills()
    {
        foreach (var skillTargetPair in skillQueue)
        {
            CharacterManager target = skillTargetPair.target;

            if (target == null || target.combatHandler == null)
                continue;

            SkillDefinitionSO defaultCounterSkill =
                target.combatHandler.GetAutomaticCounterSkill(
                    skillTargetPair.isConcealed && skillTargetPair.revealLevel != RevealLevel.Full
                        ? null : skillTargetPair.skill,
                    target);

            SkillQueueData data = new SkillQueueData(
                defaultCounterSkill,
                target,
                target,
                false,
                target.combatHandler.counterSkillQueue.Count + 1);
            data.incomingSkill = skillTargetPair.skill;
            data.protectedTarget = target;
            data.revealLevel = skillTargetPair.revealLevel;

            target.combatHandler.counterSkillQueue.Add(data);
            target.combatHandler.RefreshCounterSkillQueueUI(target);
            target.UpdateCharacterUI();

            if (defaultCounterSkill != null)
                Debug.Log($"{target.character.Name} - {defaultCounterSkill.skillName} 자동 대응 스킬 등록");
        }
    }

    private void RefreshAutomaticCounterSkills()
    {
        if (GameManager.Instance == null)
            return;

        List<CharacterManager> allCharacters = GameManager.Instance.GetAllCharacters();

        if (allCharacters == null)
            return;

        foreach (CharacterManager character in allCharacters)
        {
            if (character == null || character.combatHandler == null)
                continue;

            character.combatHandler.ClearCounterQueue();
            character.characterUIHandler?.ClearCounterSkillQueueUI();
        }

        AutoAssignDefaultCounterSkills();

        foreach (CharacterManager target in skillQueue
                     .Where(entry => entry != null && entry.target != null)
                     .Select(entry => entry.target)
                     .Distinct())
        {
            RefreshSkillQueueUI(target);
        }
    }

    public void CycleBasicCounterSkill(int idx)
    {
        if (MultiplayerSession.Instance != null && MultiplayerSession.Instance.RouteBattleCommand(
            "cycle", characterManager, index: idx)) return;
        if (idx < 0 || idx >= counterSkillQueue.Count)
            return;

        SkillQueueData currentEntry = counterSkillQueue[idx];
        SkillDefinitionSO currentSkill = currentEntry.skill;
        CounterActionType currentType = currentSkill != null
            ? currentSkill.counterActionType
            : CounterActionType.Evade;
        CounterActionType[] cycleOrder =
        {
            CounterActionType.Guard,
            CounterActionType.Parry,
            CounterActionType.Evade
        };
        int currentTypeIndex = System.Array.IndexOf(cycleOrder, currentType);
        bool refundedCurrentSkill = currentEntry.resourcesConsumed;

        if (refundedCurrentSkill)
            RefundCounterResources(currentEntry);

        for (int offset = 1; offset <= cycleOrder.Length; offset++)
        {
            CounterActionType nextType = cycleOrder[
                (Mathf.Max(0, currentTypeIndex) + offset) % cycleOrder.Length];
            SkillDefinitionSO nextSkill = GetBestCounterSkillForType(
                nextType,
                currentEntry.incomingSkill,
                currentEntry.protectedTarget ?? characterManager);

            if (nextSkill == null)
                continue;

            SkillQueueData replacement = new SkillQueueData(
                nextSkill,
                characterManager,
                characterManager,
                false,
                idx + 1,
                true);
            replacement.incomingSkill = currentEntry.incomingSkill;
            replacement.protectedTarget = currentEntry.protectedTarget;
            replacement.revealLevel = currentEntry.revealLevel;
            if (!ConsumeCounterResources(replacement, idx)) continue;
            counterSkillQueue[idx] = replacement;

            RefreshCounterSkillQueueUI(characterManager);
            characterManager.UpdateCharacterUI();
            UIManager.Instance?.UpdateSkillTransparency(characterManager);

            if (TurnManager.Instance != null)
            {
                UIManager.Instance?.UpdateCounterSkillPanel(
                    TurnManager.Instance.defenseCharacter,
                    TurnManager.Instance.defenseTarget);
            }

            return;
        }

        if (refundedCurrentSkill)
        {
            characterManager.character.CurrentStamina -= currentEntry.paidStaminaCost >= 0 ? currentEntry.paidStaminaCost : currentSkill?.staminaCost ?? 0;
            characterManager.character.CurrentMentality -= currentEntry.paidMentalCost >= 0 ? currentEntry.paidMentalCost : currentSkill?.mentalCost ?? 0;
            currentEntry.resourcesConsumed = true;
        }
    }

    private SkillDefinitionSO GetAutomaticCounterSkill(
        SkillDefinitionSO incomingSkill,
        CharacterManager protectedTarget)
    {
        bool isProtectingOther = protectedTarget != null && protectedTarget != characterManager;
        if (isProtectingOther && characterManager.character.IsSelfPreservationActive)
            return null;

        return GetAvailableSkillDefinitions()
            .Where(skill =>
                skill != null &&
                skill.isCounterSkill &&
                skill.CanBeUsedBy(characterManager.character) &&
                skill.discipline == SkillDiscipline.Basic && skill.GetTotalResourceCost() == 0 &&
                (!isProtectingOther || skill.counterActionType != CounterActionType.Evade) &&
                (incomingSkill == null || SkillCounterCalculator.CanUseCounterAgainst(
                     incomingSkill,
                     skill,
                     isProtectingOther)) &&
                skill.counterActionType != CounterActionType.Break)
            .OrderByDescending(skill => incomingSkill != null &&
                                        HasCounterStyleAdvantage(skill.style, incomingSkill.style))
            .ThenByDescending(GetCounterPerformance)
            .FirstOrDefault();
    }

    public SkillDefinitionSO GetAutomaticCounterSkillForProtection(
        SkillDefinitionSO incomingSkill,
        CharacterManager protectedTarget)
    {
        if (protectedTarget == null || protectedTarget == characterManager)
            return null;

        SkillDefinitionSO skill = GetAutomaticCounterSkill(incomingSkill, protectedTarget);

        if (skill == null ||
            characterManager.character.CurrentStamina < skill.staminaCost + GetProtectionSelectionCost(protectedTarget) ||
            characterManager.character.CurrentMentality < skill.mentalCost)
        {
            return null;
        }

        return skill;
    }

    private SkillDefinitionSO GetBestCounterSkillForType(
        CounterActionType actionType,
        SkillDefinitionSO incomingSkill,
        CharacterManager protectedTarget)
    {
        bool isProtectingOther = protectedTarget != null && protectedTarget != characterManager;
        if (isProtectingOther && characterManager.character.IsSelfPreservationActive)
            return null;

        return GetAvailableSkillDefinitions()
            .Where(skill =>
                skill != null &&
                skill.isCounterSkill &&
                skill.CanBeUsedBy(characterManager.character) &&
                skill.discipline == SkillDiscipline.Basic && skill.GetTotalResourceCost() == 0 &&
                skill.counterActionType == actionType &&
                characterManager.character.CurrentStamina + reservedProtectionStamina >= skill.staminaCost &&
                characterManager.character.CurrentMentality >= skill.mentalCost &&
                (incomingSkill == null || SkillCounterCalculator.CanUseCounterAgainst(
                    incomingSkill,
                    skill,
                    isProtectingOther)))
            .OrderByDescending(GetCounterPerformance)
            .FirstOrDefault();
    }

    private static float GetCounterPerformance(SkillDefinitionSO skill)
    {
        if (skill == null)
            return 0f;

        return skill.counterActionType == CounterActionType.Evade
            ? skill.minEvadeReductionRate
            : skill.successArmorAttackMultiplier;
    }

    private SkillDefinitionSO GetDefaultCounterSkillDefinition()
    {
        if (characterManager == null || characterManager.character == null)
            return null;

        if (characterManager.character.DefaultCounterSkill <= 0)
            return null;

        SkillDefinitionSO skill = GameDataRegistry.Instance.GetSkill(characterManager.character.DefaultCounterSkill);
        if (skill != null && skill.isCounterSkill && skill.discipline == SkillDiscipline.Basic &&
            skill.GetTotalResourceCost() == 0 && skill.CanBeUsedBy(characterManager.character))
            return skill;

        return GetAvailableSkillDefinitions().FirstOrDefault(candidate =>
            candidate != null && candidate.isCounterSkill && candidate.discipline == SkillDiscipline.Basic &&
            candidate.GetTotalResourceCost() == 0 && candidate.CanBeUsedBy(characterManager.character));
    }

    private void UpdateSynergies()
    {
        // TODO:
        // SynergyManager가 SkillBase 기준이면 여기서 임시 비활성화.
        // 이후 SynergyManager를 SkillDefinitionSO 기준으로 바꾼 뒤 연결.
    }

    private void EndSynergyEffects() // 시너지 이펙트 구현 보류로 임시 비활성화   
    {
        /*
        foreach (var effect in activeSynergyEffects)
            effect.OnExpire(characterManager);

        activeSynergyEffects.Clear();*/
    }

    public float GetAICounterUtility(SkillQueueData incoming, SkillDefinitionSO counter, CharacterManager protectedTarget)
    {
        if (incoming?.skill == null || counter == null || protectedTarget?.character == null ||
            !counter.CanBeUsedBy(characterManager.character)) return float.NegativeInfinity;
        bool protecting = protectedTarget != characterManager;
        if (protecting && characterManager.character.IsSelfPreservationActive)
            return float.NegativeInfinity;
        bool known = !incoming.isConcealed || incoming.revealLevel == RevealLevel.Full;
        if ((protecting && counter.counterActionType == CounterActionType.Evade) ||
            (!known && counter.counterActionType == CounterActionType.Break) ||
            (known && !SkillCounterCalculator.CanUseCounterAgainst(incoming.skill, counter, protecting)))
            return float.NegativeInfinity;
        float chance = 0.5f;
        float mitigation = counter.counterActionType == CounterActionType.Evade
            ? Mathf.Max(0.25f, counter.minEvadeReductionRate) : Mathf.Clamp(counter.successArmorAttackMultiplier * 0.35f, 0.1f, 0.9f);
        float threat = 1f;
        if (known && incoming.user != null)
        {
            chance = GetCounterSuccessChancePreview(incoming.skill, incoming.user, protectedTarget, counter, incoming.revealLevel) / 100f;
            threat = Mathf.Clamp(incoming.skill.GetTotalDamageMultiplier(), 0.5f, 3f);
            if (counter.counterActionType == CounterActionType.Evade)
            {
                mitigation = 1f - GetCounterSuccessDamageMultiplier(incoming.skill, counter, incoming.user.character, characterManager.character);
                if (incoming.skill.HasAttackEffect(AttackEffectType.Tracking)) mitigation *= 0.6f;
                if (incoming.skill.HasStatusEffects()) mitigation += 0.2f;
            }
            else if (counter.counterActionType == CounterActionType.Guard && incoming.skill.HasAttackEffect(AttackEffectType.Crush))
                mitigation *= 0.5f;
            if (HasCounterStyleAdvantage(counter.style, incoming.skill.style)) mitigation += 0.2f;
            if (protecting && incoming.skill.HasAttackEffect(AttackEffectType.Breakthrough)) threat += 0.4f;
        }
        else if (incoming.revealLevel == RevealLevel.Partial)
        {
            if (HasCounterStyleAdvantage(counter.style, incoming.skill.style)) chance += 0.1f;
            float power = incoming.skill.GetTotalDamageMultiplier();
            threat = power >= 1.5f ? 2f : power >= 0.9f ? 1f : 0.5f;
            if (counter.counterActionType == CounterActionType.Evade)
                mitigation += incoming.skill.activationSpeed < 0.9f ? 0.1f : incoming.skill.activationSpeed >= 1.2f ? -0.1f : 0f;
        }
        float urgency = 1f + (1f - Mathf.Clamp01((float)protectedTarget.character.CurrentHp /
            Mathf.Max(1, protectedTarget.character.FinalStats.MaxHp)));
        float costWeight = characterManager.character.personality == Personality.Aggressive ? 7f : 4f;
        return chance * Mathf.Clamp01(mitigation) * threat * urgency * 40f - (FormationUtility.GetCounterStaminaCost(counter, characterManager, protectedTarget) + counter.mentalCost) * costWeight;
    }

    public void ChooseAICounters()
    {
        if (characterManager?.character == null || characterManager.character.IsMine ||
            characterManager.character.HasTraitFlag(TraitSpecialFlag.CannotCounter) ||
            MultiplayerSession.Instance?.IsBattleReplica == true) return;
        CharacterManager attacker = TurnManager.Instance?.currentCharacter;
        if (attacker == null) return;
        CharacterManager protectedTarget = TurnManager.Instance.defenseCharacter == characterManager
            ? TurnManager.Instance.defenseTarget : null;
        var incoming = attacker.GetSkillQueue().Where(entry => entry != null &&
            (entry.target == characterManager || (protectedTarget != null && entry.target == protectedTarget))).ToList();
        var skills = GetAvailableSkillDefinitions().Where(skill => skill != null && skill.isCounterSkill &&
            skill.CanBeUsedBy(characterManager.character)).ToList();
        for (int i = 0; i < incoming.Count && i < counterSkillQueue.Count; i++)
        {
            SkillDefinitionSO current = counterSkillQueue[i].skill;
            SkillDefinitionSO best = current;
            float bestScore = GetAICounterUtility(incoming[i], current, incoming[i].target);
            foreach (var candidate in skills)
            {
                var reserved = counterSkillQueue[i];
                int reservedStamina = reserved.resourcesConsumed ? Mathf.Max(0, reserved.paidStaminaCost) : 0;
                int reservedMentality = reserved.resourcesConsumed ? Mathf.Max(0, reserved.paidMentalCost) : 0;
                if (candidate.staminaCost + GetProtectionReservation(candidate, incoming[i].target, i) - reservedProtectionStamina > characterManager.character.CurrentStamina + reservedStamina ||
                    candidate.mentalCost > characterManager.character.CurrentMentality + reservedMentality) continue;
                float score = GetAICounterUtility(incoming[i], candidate, incoming[i].target);
                if (score > bestScore + 1f) { bestScore = score; best = candidate; }
            }
            if (best != null && best != current) SetOrResetCounterSkill(i, best);
        }
    }

    public void ResetAIHistory()
    {
        recentAIPlans.Clear();
        observedCounterSkill = null;
        lastAITargetId = null;
    }

    public IEnumerator HandleAITurn(System.Action onTurnEnd)
    {
        yield return new WaitForSeconds(0.6f);
        if (characterManager == null || !characterManager.isPlayerTurn ||
            !characterManager.character.IsAlive || MultiplayerSession.Instance?.IsBattleReplica == true)
            yield break;

        CharacterData actor = characterManager.character;
        MonsterRoleSO role = GameDataRegistry.Instance.GetMonsterRole(actor.monsterRoleId);
        int limit = Mathf.Clamp(role != null ? role.maxQueuedSkills : 1, 1, 3);
        float reserve = role != null ? role.resourceReserveRatio : 0.2f;
        float concealPreference = role != null ? role.concealPreference : 0f;
        var attacks = GetAvailableSkillDefinitions().Where(skill => skill != null && !skill.isCounterSkill &&
            skill.CanBeUsedBy(actor)).ToList();
        var targets = GameManager.Instance.GetAllCharacters().Where(target => target != null &&
            target.character != null && target.character.IsAlive && target.character.IsMine != actor.IsMine).ToList();
        var plans = new List<AIPlan>();
        foreach (CharacterManager target in targets)
        {
            var initial = new AIPlan { target = target };
            if (target.character.StatusEffects != null)
                foreach (var status in target.character.StatusEffects)
                    if (status != null) initial.stacks[status.statusEffectId] = status.stack;
            var frontier = new List<AIPlan> { initial };
            for (int depth = 0; depth < limit && frontier.Count > 0; depth++)
            {
                var expanded = new List<AIPlan>();
                foreach (AIPlan previous in frontier)
                {
                    if (previous.damage >= target.character.CurrentHp + target.character.PhysicalArmor +
                        target.character.MagicalArmor) continue;
                    bool inMelee = characterManager.isInMeleeCombat || previous.actions.Any(x => !x.skill.isRangedSkill);
                    foreach (SkillDefinitionSO skill in attacks)
                    {
                        if ((inMelee && skill.isRangedSkill) ||
                            (characterManager.isInMeleeCombat && characterManager.meleeTarget != null &&
                             characterManager.meleeTarget != target)) continue;
                        for (int hidden = 0; hidden <= 1; hidden++)
                        {
                            bool concealed = hidden == 1;
                            if (concealed && (concealPreference <= 0f || previous.actions.Any(x => x.isConcealed))) continue;
                            int stamina = previous.stamina + skill.staminaCost +
                                (concealed ? SkillConcealUtility.GetAdditionalStaminaCost(skill) : 0);
                            int mentality = previous.mentality + skill.mentalCost +
                                (concealed ? SkillConcealUtility.GetAdditionalMentalCost(skill) : 0);
                            if (stamina > actor.CurrentStamina || mentality > actor.CurrentMentality) continue;
                            var next = new AIPlan
                            {
                                target = target, actions = new List<SkillQueueData>(previous.actions),
                                stacks = new Dictionary<int, float>(previous.stacks), stamina = stamina,
                                mentality = mentality, damage = previous.damage, score = previous.score
                            };
                            next.score += ScoreAIAttack(skill, target, next.stacks, previous.damage,
                                concealed, concealPreference, out float damage);
                            next.damage += damage;
                            next.actions.Add(new SkillQueueData(skill, characterManager, target, concealed, depth + 1));
                            if (previous.actions.Any(x => x.skill == skill)) next.score -= 9f;
                            float reserveWeight = actor.personality == Personality.Cautious ? 20f :
                                actor.personality == Personality.Aggressive ? 5f : 12f;
                            float beforeDeficit = Mathf.Max(0, actor.FinalStats.MaxStamina * reserve -
                                (actor.CurrentStamina - previous.stamina)) + Mathf.Max(0, actor.FinalStats.MaxMentality * reserve -
                                (actor.CurrentMentality - previous.mentality));
                            float afterDeficit = Mathf.Max(0, actor.FinalStats.MaxStamina * reserve -
                                (actor.CurrentStamina - stamina)) + Mathf.Max(0, actor.FinalStats.MaxMentality * reserve -
                                (actor.CurrentMentality - mentality));
                            next.score -= (afterDeficit - beforeDeficit) * reserveWeight;
                            expanded.Add(next);
                            plans.Add(next);
                        }
                    }
                }
                frontier = expanded.OrderByDescending(plan => plan.score).Take(6).ToList();
            }
        }
        foreach (AIPlan plan in plans)
        {
            string signature = plan.target.character.ID + ":" + string.Join(",", plan.actions.Select(x => x.skill.uid));
            plan.score -= recentAIPlans.Count(x => x == signature) * 12f;
            if (actor.personality != Personality.Aggressive && GameManager.Instance.GetAllCharacters().Any(other =>
                other != null && other != characterManager && other.character != null &&
                other.character.IsMine == actor.IsMine && other.combatHandler != null &&
                other.combatHandler.lastAITargetId == plan.target.character.ID)) plan.score -= 5f;
        }
        if (plans.Count > 0)
        {
            float best = plans.Max(plan => plan.score);
            var choices = plans.Where(plan => plan.score >= best - Mathf.Max(4f, Mathf.Abs(best) * 0.15f))
                .OrderByDescending(plan => plan.score).Take(6).ToList();
            float weight = choices.Sum(plan => 1f / (1f + best - plan.score));
            float roll = Random.value * weight;
            AIPlan selected = choices[choices.Count - 1];
            foreach (AIPlan candidate in choices)
            {
                roll -= 1f / (1f + best - candidate.score);
                if (roll <= 0f) { selected = candidate; break; }
            }
            foreach (SkillQueueData action in selected.actions)
            {
                int count = skillQueue.Count;
                SelectSkill(action.skill, action.target, action.isConcealed);
                if (skillQueue.Count == count) break;
            }
            if (skillQueue.Count > 0)
            {
                recentAIPlans.Enqueue(selected.target.character.ID + ":" + string.Join(",", skillQueue.Select(x => x.skill.uid)));
                while (recentAIPlans.Count > 2) recentAIPlans.Dequeue();
                lastAITargetId = selected.target.character.ID;
            }
        }
        yield return new WaitForSeconds(0.5f);
        if (characterManager.isPlayerTurn && characterManager.character.IsAlive &&
            MultiplayerSession.Instance?.IsBattleReplica != true) onTurnEnd?.Invoke();
    }

    private float ScoreAIAttack(SkillDefinitionSO skill, CharacterManager target,
        Dictionary<int, float> projectedStacks, float previousDamage, bool concealed,
        float concealPreference, out float expectedDamage)
    {
        CharacterData actor = characterManager.character;
        CharacterData defender = target.character;
        float damage = 0f;
        var damageHandler = new DamageHandler();
        foreach (var component in skill.damageComponents)
            if (component != null)
                damage += damageHandler.CalculateDamage(CalculateComponentDamage(skill, component,
                    component.damageMultiplier * (skill.ShouldUseOffHand(actor) ? 0.9f : 1f)),
                    defender.FinalStats, component.damageType, component.attribute) * Mathf.Max(1, component.hitCount);
        float penalty = 0f;
        float cancelChance = 0f;
        SkillDefinitionSO observed = target.combatHandler != null ? target.combatHandler.observedCounterSkill : null;
        if (observed != null && (!observed.CanBeUsedBy(defender) ||
            !SkillCounterCalculator.CanUseCounterAgainst(skill, observed, false))) observed = null;
        foreach (var status in projectedStacks.ToList())
        {
            var definition = GameDataRegistry.Instance.GetStatusEffect(status.Key);
            if (definition == null) continue;
            if (definition.effectType == StatusEffectType.CounterSuccessPenalty ||
                (definition.effectType == StatusEffectType.PhysicalCounterPenalty && observed?.type == SkillType.Physical) ||
                (definition.effectType == StatusEffectType.MagicalCounterPenalty && observed?.type == SkillType.Magical))
                penalty += status.Value * definition.counterPenaltyPerStack;
            if (cancelChance <= 0f && status.Value > 0f && (definition.effectType == StatusEffectType.CancelNextCounter ||
                (definition.effectType == StatusEffectType.CancelNextPhysicalCounter && observed != null && observed.type != SkillType.Magical) ||
                (definition.effectType == StatusEffectType.CancelNextMagicalCounter && observed != null && observed.type != SkillType.Physical)))
            {
                cancelChance = Mathf.Max(cancelChance, Mathf.Clamp01(status.Value));
                projectedStacks.Remove(status.Key);
                if (definition.immunityStatusId > 0)
                    projectedStacks[definition.immunityStatusId] = 1f;
            }
        }
        float success = 0.5f;
        float reduction = 0.3f;
        if (observed != null && observed.CanBeUsedBy(defender))
        {
            success = target.combatHandler.GetCounterSuccessChancePreview(skill, characterManager, target, observed) / 100f;
            float actualPenalty = StatusEffectProcessor.GetCounterSuccessPenalty(defender, observed);
            success = Mathf.Clamp(success - (penalty - actualPenalty) / 100f, 0.05f, 0.95f);
            if (observed.counterActionType == CounterActionType.Evade)
            {
                reduction = 1f - GetCounterSuccessDamageMultiplier(skill, observed, actor, defender);
                if (skill.HasAttackEffect(AttackEffectType.Tracking)) reduction *= 0.6f;
            }
            else if (observed.counterActionType == CounterActionType.Guard || observed.counterActionType == CounterActionType.Parry)
            {
                float armor = GetCounterArmorBasePower(defender, observed) * SkillCounterCalculator.GetCounterSuccessEffectScale(
                    SkillCounterCalculator.GetCounterPowerRatio(actor, defender, skill, observed));
                if (observed.counterActionType == CounterActionType.Guard && skill.HasAttackEffect(AttackEffectType.Crush)) armor *= 0.5f;
                reduction = Mathf.Clamp01(armor / Mathf.Max(1f, damage));
            }
        }
        else success = Mathf.Clamp(success - penalty / 100f, 0.05f, 0.95f);
        if (defender.HasTraitFlag(TraitSpecialFlag.CannotCounter)) success = 0f;
        success *= 1f - cancelChance;
        expectedDamage = damage * (1f - success * Mathf.Clamp01(reduction));
        float remaining = Mathf.Max(0f, defender.CurrentHp + defender.PhysicalArmor + defender.MagicalArmor - previousDamage);
        float scale = Mathf.Max(10f, defender.FinalStats.MaxHp);
        float score = Mathf.Min(expectedDamage, remaining) / scale * 100f;
        if (expectedDamage >= remaining && remaining > 0f) score += actor.personality == Personality.Aggressive ? 25f : 16f;
        if (actor.personality == Personality.Aggressive) score *= 1.15f;
        float statusWeight = actor.personality == Personality.Cunning ? 1.4f : 1f;
        float lands = 1f - success * (observed != null && observed.counterActionType == CounterActionType.Evade ? 1f : 0.15f);
        foreach (var effect in skill.statusConsumeEffects)
        {
            if (effect == null || !projectedStacks.TryGetValue(effect.sourceStatusId, out float available)) continue;
            if (effect.resultStatusId > 0 && (!StatusEffectProcessor.CanApplyStatus(defender, effect.resultStatusId) ||
                projectedStacks.Any(status => status.Value > 0f &&
                    GameDataRegistry.Instance.GetStatusEffect(status.Key) is BuffDefinitionSO immunity &&
                    immunity.blockedStatusId == effect.resultStatusId))) continue;
            float consumed = effect.consumeAllStacks ? available : Mathf.Min(available, effect.maxConsumeStack);
            if (consumed <= 0f) continue;
            score += consumed * effect.damagePerStackAttackMultiplier * 10f;
            float consumeChance = 1f;
            if (effect.resultStatusId > 0)
            {
                var resultEffect = new StatusEffectApplyData
                {
                    statusEffectId = effect.resultStatusId,
                    baseChance = Mathf.RoundToInt(effect.resultBaseChance + consumed * effect.resultChancePerConsumedStack),
                    stackAmount = Mathf.Max(1, effect.resultStackAmount)
                };
                float probability = StatusEffectCalculator.GetStatusApplyChance(actor, defender, null, resultEffect) / 100f;
                consumeChance = probability;
                projectedStacks.TryGetValue(effect.resultStatusId, out float previous);
                projectedStacks[effect.resultStatusId] = Mathf.Max(previous, probability * resultEffect.stackAmount);
                score += probability * 7f * statusWeight;
            }
            if (effect.removeConsumedStacks) projectedStacks[effect.sourceStatusId] = Mathf.Max(0f, available - consumed * consumeChance);
        }
        foreach (var effect in skill.statusEffects)
        {
            if (effect == null) continue;
            var definition = GameDataRegistry.Instance.GetStatusEffect(effect.statusEffectId);
            if (definition == null || !StatusEffectProcessor.CanApplyStatus(defender, effect.statusEffectId) ||
                projectedStacks.Any(status => status.Value > 0f &&
                    GameDataRegistry.Instance.GetStatusEffect(status.Key) is BuffDefinitionSO immunity &&
                    immunity.blockedStatusId == effect.statusEffectId)) continue;
            float chance = StatusEffectCalculator.GetStatusApplyChance(actor, defender, skill, effect) / 100f * lands;
            projectedStacks.TryGetValue(effect.statusEffectId, out float previous);
            if (definition.effectType == StatusEffectType.Poison)
            {
                float projectedPoison = previous;
                for (int attempt = 0; attempt < Mathf.Max(1, effect.stackAmount); attempt++)
                    projectedPoison += StatusEffectCalculator.GetStatusApplyChance(actor, defender, skill, effect, projectedPoison) / 100f * lands;
                projectedStacks[effect.statusEffectId] = projectedPoison;
                float hpAtTick = Mathf.Max(0, defender.CurrentHp - previousDamage - expectedDamage);
                float beforePoison = Mathf.Min(hpAtTick, hpAtTick * previous * 0.02f);
                float afterPoison = Mathf.Min(hpAtTick, hpAtTick * projectedPoison * 0.02f);
                score += (afterPoison - beforePoison) / scale * 150f * statusWeight;
                continue;
            }
            float added = effect.stackAmount * chance;
            projectedStacks[effect.statusEffectId] = definition.maxStack > 0
                ? Mathf.Min(definition.maxStack, previous + added) : previous + added;
            score += (projectedStacks[effect.statusEffectId] - previous) * 3f * statusWeight;
            if (definition.automaticResultStatusId > 0 && definition.maxStack > 0 && previous + added > definition.maxStack &&
                StatusEffectProcessor.CanApplyStatus(defender, definition.automaticResultStatusId) &&
                !projectedStacks.Any(status => status.Value > 0f &&
                    GameDataRegistry.Instance.GetStatusEffect(status.Key) is BuffDefinitionSO immunity &&
                    immunity.blockedStatusId == definition.automaticResultStatusId))
            {
                projectedStacks[definition.automaticResultStatusId] = Mathf.Clamp01((previous + added - definition.maxStack));
                projectedStacks[effect.statusEffectId] = 0f;
            }
        }
        if (skill.HasAttackEffect(AttackEffectType.Breakthrough) && GameManager.Instance.GetAllCharacters().Any(other =>
            other != null && other != target && other.character != null && other.character.IsAlive &&
            other.character.IsMine == defender.IsMine && other.isFront)) score += 4f;
        int cost = skill.GetTotalResourceCost();
        if (concealed)
        {
            var perceiver = SkillConcealUtility.GetBestPerceiver(GameManager.Instance.GetAllCharacters()
                .Where(other => other != null && other.character != null && other.character.IsAlive &&
                    other.character.IsMine != actor.IsMine).Select(other => other.character).ToList());
            float revealChance = SkillConcealUtility.GetRevealChance(perceiver, actor, skill, 1) / 100f;
            float threat = skill.HasStatusEffects() || skill.HasStatusConsumeEffects() || skill.attackEffects.Count > 0 ? 1.4f : 1f;
            score += concealPreference * (1f - revealChance) * threat * 20f - revealChance * 4f;
            cost += SkillConcealUtility.GetAdditionalStaminaCost(skill) + SkillConcealUtility.GetAdditionalMentalCost(skill);
        }
        score -= cost * (actor.personality == Personality.Simple || actor.personality == Personality.Cautious ? 5f : 3f) + 4f;
        return score;
    }

    private List<SkillDefinitionSO> GetAvailableSkillDefinitions()
    {
        List<SkillDefinitionSO> result = new List<SkillDefinitionSO>();

        if (characterManager.character.Skills == null)
            return result;

        foreach (SkillRuntimeData runtime in characterManager.character.Skills)
        {
            SkillDefinitionSO def = GameDataRegistry.Instance.GetSkill(runtime.skillUid);

            if (def == null)
                continue;

            if (!runtime.canUse)
                continue;

            result.Add(def);
        }

        return result;
    }

    private void RefreshSkillQueueUI(CharacterManager target)
    {
        if (target == null || target.characterUIHandler == null)
            return;

        target.characterUIHandler.UpdateSkillQueueUI(skillQueue, characterManager);
    }

    private void RefreshCounterSkillQueueUI(CharacterManager target)
    {
        if (target != null &&
            target != characterManager &&
            target.characterUIHandler != null)
        {
            target.characterUIHandler.ClearCounterSkillQueueUI();
        }

        if (characterManager == null || characterManager.characterUIHandler == null)
            return;

        characterManager.characterUIHandler.UpdateCounterSkillQueueUI(
            counterSkillQueue,
            characterManager);

        CharacterManager attacker = TurnManager.Instance != null
            ? TurnManager.Instance.currentCharacter
            : null;

        if (attacker == null || attacker.combatHandler == null)
            return;

        foreach (CharacterManager protectedTarget in counterSkillQueue
                     .Where(entry => entry != null)
                     .Select(entry => entry.protectedTarget ?? entry.target)
                     .Where(target => target != null && target != characterManager)
                     .Distinct())
        {
            protectedTarget.characterUIHandler?.UpdateSkillQueueUI(
                attacker.GetSkillQueue(),
                attacker);
        }
    }

    public List<SkillQueueData> GetSkillQueue()
    {
        return skillQueue;
    }

    public List<SkillQueueData> GetCounterSkillQueue()
    {
        return counterSkillQueue;
    }
}
