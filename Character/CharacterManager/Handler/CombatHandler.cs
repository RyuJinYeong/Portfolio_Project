using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class CombatHandler : MonoBehaviour
{
    internal const int UnreachableProtectionCost = int.MaxValue / 4;
    public CharacterManager characterManager;

    private List<SkillQueueData> skillQueue = new();
    private List<SkillQueueData> counterSkillQueue = new();


    public bool isDefenseTarget;
    public bool isDefenseCharacter;

    public Coroutine turnTimerCoroutine;
    private float totalDuration = 60.0f;

    private bool cancelNextSkill;
    private int resolvingAttackOrder;
    private bool resolvingArea;
    private float resolvingAreaDamageMultiplier = 1f;
    private int areaDamage;
    private readonly HashSet<CharacterManager> areaKills = new();
    private readonly List<CharacterManager> lastResolvedTargets = new();
    public IReadOnlyList<CharacterManager> LastResolvedTargets => lastResolvedTargets;

    public CharacterManager LastResolvedTarget { get; private set; }
    public bool LastSkillWasCancelled { get; private set; }
    public bool LastProtectionSucceeded { get; private set; }
    public bool LastProtectionAttempted { get; private set; }
    public int reservedProtectionStamina;
    public bool protectionApproachUsed;
    public int protectionStepsUsed;
    internal int protectionMovement = 2;
    private readonly Dictionary<CharacterManager, SkillDefinitionSO> lastSuccessfulCounters = new();
    internal int interceptCell = -1;
    internal bool bodyguardInterception;
    internal CharacterManager lastMeleeRecipient;
    internal readonly List<CharacterManager> displacedTargets = new();
    internal bool resumeAfterDisplacement;
    internal bool approachInterrupted;
    private SkillQueueData preparedTargetReservation;

    private void Update()
    {
        StatusEffectProcessor.RefreshWatching(characterManager);
    }
    public IReadOnlyDictionary<CharacterManager, SkillDefinitionSO> LastSuccessfulCounters => lastSuccessfulCounters;
    private SkillQueueData preparedProtectionSkill;
    private CharacterManager preparedProtectionCharacter;
    private CounterResolveData preparedProtectionCounter;
    private SkillQueueData preparedProtectionReservation;
    private readonly Dictionary<(CharacterManager, CharacterManager), SkillQueueData> projectileCounterReservations = new();
    private readonly Dictionary<SkillQueueData, int> projectileArrivalBonuses = new();
    private bool resolvingProjectileHits;
    private SkillDamageComponentData projectileHitComponent;
    private int projectileHitIndex = -1;
    private readonly HashSet<CharacterManager> projectileStatusTargets = new();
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
        if (!approachInterrupted) lastMeleeRecipient = null;
        resumeAfterDisplacement = false;
        approachInterrupted = false;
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

    public void SelectSkill(SkillDefinitionSO skill, CharacterManager target, bool isConcealed = false, int targetCell = -1)
    {
        if (TurnManager.Instance?.FormationMoveInProgress == true) return;
        if (MultiplayerSession.Instance != null && MultiplayerSession.Instance.RouteBattleCommand(
            "attack", characterManager, skill, target, concealed: isConcealed, cell: targetCell)) return;
        if (skill?.aimType == SkillAimType.Tile && targetCell < 0 && target != null) targetCell = target.BattleCell;
        if (skill == null || (skill.aimType == SkillAimType.Tile
            ? targetCell < 0 || targetCell >= FormationUtility.CellCount || skill.installedObject != null
            : !skill.CanAimAt(characterManager, target)))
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

        var planned = new SkillQueueData(skill, characterManager, target, isConcealed, skillQueue.Count + 1, true);
        if (skill.aimType == SkillAimType.Tile) { planned.targetCell = targetCell; planned.target = null; }
        var next = new List<SkillQueueData>(skillQueue) { planned };
        int paid = skillQueue.Sum(e => e.approachCost);
        if (!PriceApproach(next, characterManager.character.CurrentStamina + paid, out int approach, out var path) ||
            !ConsumeResources(skill, isConcealed, approach - paid))
            return;

        if (skill.actionCategory == SkillActionCategory.Displacement)
        {
            characterManager.isInMeleeCombat = false;
            characterManager.meleeTarget = null;
        }
        else if (!skill.isRangedSkill)
        {
            characterManager.isInMeleeCombat = true;
            characterManager.meleeTarget = target;
        }

        skillQueue.Add(planned);
        StoreApproach(approach, path);

        Debug.Log($"{skill.skillName} 공격 큐 등록. 은폐: {isConcealed}");

        UIManager.Instance?.PlayBattleTargetConfirmSound(!characterManager.character.IsMine);

        RefreshAutomaticCounterSkills();
        foreach (var victim in planned.GetTargets()) RefreshSkillQueueUI(victim);
        characterManager.UpdateCharacterUI();
        target?.UpdateCharacterUI();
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

        int paid = skillQueue.Sum(e => e.approachCost);
        var remaining = new List<SkillQueueData>(skillQueue);
        remaining.RemoveAt(index);
        if (!TryGetQueuedMeleeTarget(remaining, out var meleeTarget)) return;
        int refunded = entry.skill.staminaCost + (entry.isConcealed ? SkillConcealUtility.GetAdditionalStaminaCost(entry.skill) : 0);
        if (!PriceApproach(remaining, characterManager.character.CurrentStamina + paid + refunded, out int cost, out var path)) return;
        RefundResources(entry.skill, entry.isConcealed, 1f, paid - cost);

        CharacterManager target = entry.target;
        skillQueue.RemoveAt(index);
        StoreApproach(cost, path);

        RefreshAutomaticCounterSkills();
        RefreshSkillQueueUI(target);
        target?.UpdateCharacterUI();

        characterManager.isInMeleeCombat = meleeTarget != null;
        characterManager.meleeTarget = meleeTarget;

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

        if (oldEntry == null || (newSkill.aimType == SkillAimType.Tile ? oldEntry.targetCell < 0 : !newSkill.CanAimAt(characterManager, target)))
            return false;

        var replacement = new SkillQueueData(newSkill, characterManager, target, isConcealed, oldEntry.order, true);
        if (newSkill.aimType == SkillAimType.Tile)
        {
            replacement.target = null;
            replacement.targetCell = oldEntry.targetCell;
            replacement.aimSourceCell = oldEntry.aimSourceCell;
            replacement.aimForwardX = oldEntry.aimForwardX;
            replacement.aimForwardY = oldEntry.aimForwardY;
        }
        var next = new List<SkillQueueData>(skillQueue);
        next[index] = replacement;
        if (!TryGetQueuedMeleeTarget(next, out var meleeTarget)) return false;
        int paid = skillQueue.Sum(e => e.approachCost);
        int stamina = characterManager.character.CurrentStamina;
        int mental = characterManager.character.CurrentMentality;
        if (oldEntry.resourcesConsumed) RefundResources(oldEntry.skill, oldEntry.isConcealed, 1f);
        if (!PriceApproach(next, characterManager.character.CurrentStamina + paid, out int cost, out var path) ||
            !ConsumeResources(newSkill, isConcealed, cost - paid))
        {
            characterManager.character.CurrentStamina = stamina;
            characterManager.character.CurrentMentality = mental;
            characterManager.UpdateCharacterUI();
            return false;
        }
        skillQueue[index] = replacement;
        StoreApproach(cost, path);

        characterManager.isInMeleeCombat = meleeTarget != null;
        characterManager.meleeTarget = meleeTarget;

        RefreshAutomaticCounterSkills();
        RefreshSkillQueueUI(target);
        characterManager.UpdateCharacterUI();
        target?.UpdateCharacterUI();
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
        replacement.incomingOrder = oldEntry.incomingOrder;
        replacement.protectedTarget = oldEntry.protectedTarget;
        replacement.responseCell = oldEntry.responseCell;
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

    internal bool CanReserveResponse(int index, SkillDefinitionSO skill, int cell, out int lead)
    {
        lead = 0;
        if (index < 0 || index >= counterSkillQueue.Count || skill == null || !skill.isCounterSkill) return false;
        var board = SpawnPointManager.Instance;
        var entry = counterSkillQueue[index];
        var ward = entry.protectedTarget ?? characterManager;
        if (board == null || !board.IsOpenCell(cell)) return false;
        if (skill.counterActionType == CounterActionType.Evade)
        {
            if (ward != characterManager) return false;
            int start = characterManager.BattleCell;
            for (int i = 0; i < index; i++)
                if (counterSkillQueue[i].skill?.counterActionType == CounterActionType.Evade && counterSkillQueue[i].responseCell >= 0)
                    start = counterSkillQueue[i].responseCell;
            return FormationUtility.Distance(start, cell) <= 1 && !board.IsOccupied(cell, characterManager);
        }
        if (ward == characterManager) return false;
        var attack = TurnManager.Instance?.currentCharacter?.GetSkillQueue().Find(a => a != null && a.order == entry.incomingOrder);
        if (skill.isRangedSkill) return cell == ward.BattleCell && attack != null &&
            CanSelectProtectionCell(attack, ward, cell, out _, skill);
        if (cell == ward.BattleCell) return attack != null && attack.skill.allowAllyProtection &&
            board.BodyguardPath(characterManager, characterManager.BattleCell, ward, attack) != null;
        if (attack == null || attack.skill.deliveryType == SkillDeliveryType.Ground || !attack.skill.allowAllyProtection || (attack.isConcealed && attack.revealLevel != RevealLevel.Full)) return false;
        return CanIntercept(attack, cell, out lead);
    }

    internal bool CanIntercept(SkillQueueData attack, int cell, out int lead)
    {
        lead = 0;
        var board = SpawnPointManager.Instance;
        if (attack?.skill == null || attack.skill.deliveryType == SkillDeliveryType.Ground || board == null || !board.IsOpenCell(cell) || board.IsOccupied(cell, characterManager)) return false;
        var path = board.FindPath(characterManager, characterManager.BattleCell, cell, 0, false);
        if (path == null) return false;
        var destinations = attack.skill.deliveryType == SkillDeliveryType.Projectile
            ? attack.GetTargets().Where(t => t.character.IsMine != attack.user.character.IsMine).Select(t => t.BattleCell).ToList()
            : new List<int> { attack.targetCell >= 0 ? attack.targetCell : attack.target.BattleCell };
        float best = float.MinValue;
        foreach (int destination in destinations)
        {
            var route = SkillQueueData.PreviewRoute(attack.user, attack.skill, destination, attack);
            int index = route?.IndexOf(cell) ?? -1;
            if (index < 0) continue;
            float speed = Mathf.Max(1, characterManager.character.FinalStats.Speed);
            float time = (index + 1) * speed / Mathf.Max(1, attack.user.character.FinalStats.Speed) /
                (attack.skill.isRangedSkill ? 2f : 1f) - path.Count;
            best = Mathf.Max(best, time);
        }
        if (best <= 0) return false;
        lead = Mathf.Clamp(Mathf.FloorToInt(best) * 5, 0, 10);
        return true;
    }

    public void SetOrResetCounterSkill(int idx, SkillDefinitionSO newSkill, int responseCell = -1)
    {
        if (MultiplayerSession.Instance != null && MultiplayerSession.Instance.RouteBattleCommand(
            "counter", characterManager, newSkill, index: idx, cell: responseCell)) return;
        SkillDefinitionSO defaultCounter = GetDefaultCounterSkillDefinition();

        if (defaultCounter == null && newSkill == null)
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
        if (responseCell >= 0 && !CanReserveResponse(idx, finalSkill, responseCell, out _)) return;
        bool evadeUnavailable = protectedTarget != null && protectedTarget != characterManager;
        bool defaultEvadeUnavailable =
            defaultCounter?.counterActionType == CounterActionType.Evade &&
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
        replacement.incomingOrder = oldEntry.incomingOrder;
        replacement.protectedTarget = protectedTarget;
        replacement.responseCell = responseCell;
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
        int movement = Mathf.Max(1, characterManager.character.FinalSpecialStats.Movement);
        var attacker = TurnManager.Instance?.currentCharacter;
        if (attacker == null || target == null || target == characterManager) return 0;
        foreach (var incoming in attacker.GetSkillQueue())
        {
            if (incoming == null || !incoming.CanProtect(characterManager, target)) continue;
            var counter = GetAutomaticCounterSkill(incoming.isConcealed && incoming.revealLevel != RevealLevel.Full ? null : incoming.skill, target);
            if (counter != null && !counter.isRangedSkill)
            {
                var board = SpawnPointManager.Instance;
                var guardPath = board?.BodyguardPath(characterManager, characterManager.BattleCell, target, incoming);
                int minimum = guardPath == null ? UnreachableProtectionCost : (guardPath.Count + movement - 1) / movement;
                if (board != null && (!incoming.isConcealed || incoming.revealLevel == RevealLevel.Full))
                    for (int cell = 0; cell < FormationUtility.CellCount; cell++)
                        if (CanIntercept(incoming, cell, out _))
                        {
                            var route = board.FindPath(characterManager, characterManager.BattleCell, cell, 0, false);
                            minimum = Mathf.Min(minimum, (route.Count + movement - 1) / movement);
                        }
                return minimum;
            }
        }
        return 0;
    }

    public int GetProtectionReservation(SkillDefinitionSO replacement = null, CharacterManager target = null, int replacementIndex = -1, int responseCell = -1)
    {
        var board = SpawnPointManager.Instance;
        if (board == null) return 0;
        int movement = Mathf.Max(1, characterManager.character.FinalSpecialStats.Movement);
        int usedSteps = protectionMovement == movement ? protectionStepsUsed :
            ((protectionStepsUsed + protectionMovement - 1) / protectionMovement) * movement;
        int steps = usedSteps;
        int start = characterManager.BattleCell;
        for (int i = 0; i <= counterSkillQueue.Count; i++)
        {
            bool replace = replacement != null && (i == replacementIndex || (replacementIndex < 0 && i == counterSkillQueue.Count));
            var entry = i < counterSkillQueue.Count ? counterSkillQueue[i] : null;
            var skill = replace ? replacement : entry?.skill;
            var ward = replace ? target : entry?.protectedTarget;
            int cell = replace ? responseCell : entry?.responseCell ?? -1;
            if (skill == null || skill.isRangedSkill || ward == null || ward == characterManager) continue;
            if (cell < 0) cell = ward.BattleCell;
            bool bodyguard = cell == ward.BattleCell;
            var incoming = TurnManager.Instance?.currentCharacter?.GetSkillQueue().Find(a =>
                a.order == (entry?.incomingOrder ?? 0) || (entry == null && a.CanProtect(characterManager, ward)));
            var route = bodyguard ? board.BodyguardPath(characterManager, start, ward, incoming)
                : board.FindPath(characterManager, start, cell, 0, false);
            if (route == null) return UnreachableProtectionCost;
            steps += route.Count;
            if (route.Count > 0) start = route[route.Count - 1];
        }
        return (steps + movement - 1) / movement;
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
        if (entry?.skill == null || (entry.incomingSkill != null && !entry.incomingSkill.AllowsCounter(entry.skill, entry.protectedTarget != null && entry.protectedTarget != characterManager))) return false;
        if (TurnManager.Instance?.currentCharacter?.character?.IsMine == characterManager.character.IsMine &&
            (entry.skill.discipline != SkillDiscipline.Basic || entry.skill.GetTotalResourceCost() != 0 ||
             (entry.protectedTarget != null && entry.protectedTarget != characterManager))) return false;
        int stamina = FormationUtility.GetCounterStaminaCost(entry.skill, characterManager, entry.protectedTarget ?? characterManager);
        int mentality = entry.skill.mentalCost;
        int approach = GetProtectionReservation(entry.skill, entry.protectedTarget, replacementIndex, entry.responseCell);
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

    private bool TryGetQueuedMeleeTarget(List<SkillQueueData> queue, out CharacterManager target)
    {
        target = null;
        foreach (var entry in queue)
        {
            if (entry?.skill == null) continue;
            if (target != null && (entry.skill.isRangedSkill || target != entry.target)) return false;
            if (entry.skill.actionCategory == SkillActionCategory.Displacement) target = null;
            else if (!entry.skill.isRangedSkill) target = entry.target;
        }
        return true;
    }

    private bool PriceApproach(List<SkillQueueData> queue, int available, out int cost, out List<int> path)
    {
        cost = 0;
        path = null;
        var first = queue.Find(e => e?.skill != null && !e.skill.isRangedSkill);
        if (first == null) return true;
        if (first.target == null || SpawnPointManager.Instance == null) return false;
        path = SpawnPointManager.Instance.FindPath(characterManager, characterManager.BattleCell, first.target.BattleCell,
            Mathf.Max(1, first.skill.meleeTileRange), true);
        if (path == null) return false;
        cost = first.skill.GetApproachStamina(path.Count, characterManager);
        int position = path.Count > 0 ? path[path.Count - 1] : characterManager.BattleCell;
        bool newApproach = first.skill.actionCategory == SkillActionCategory.Displacement;
        foreach (var entry in queue)
        {
            if (entry == first || entry?.skill == null) continue;
            if (entry.skill.isRangedSkill)
            {
                if (entry.skill.actionCategory == SkillActionCategory.Displacement) newApproach = true;
                continue;
            }
            if (entry.target == null) return false;
            var followUp = SpawnPointManager.Instance.FindPath(characterManager, position, entry.target.BattleCell,
                Mathf.Max(1, entry.skill.meleeTileRange), true);
            if (followUp == null) return false;
            if (newApproach) cost += entry.skill.GetApproachStamina(followUp.Count, characterManager);
            newApproach = entry.skill.actionCategory == SkillActionCategory.Displacement;
            if (followUp.Count > 0) position = followUp[followUp.Count - 1];
        }
        return cost <= available;
    }

    private void StoreApproach(int cost, List<int> path)
    {
        bool first = true, newApproach = true;
        int position = characterManager.BattleCell;
        foreach (var entry in skillQueue)
        {
            entry.approachCost = 0;
            entry.approachPath = null;
            if (entry.skill.isRangedSkill)
            {
                if (entry.skill.actionCategory == SkillActionCategory.Displacement) newApproach = true;
                continue;
            }
            var route = first ? path : SpawnPointManager.Instance.FindPath(characterManager, position,
                entry.target.BattleCell, Mathf.Max(1, entry.skill.meleeTileRange), true);
            if (route == null) continue;
            if (newApproach)
            {
                entry.approachCost = Mathf.Min(cost, entry.skill.GetApproachStamina(route.Count, characterManager));
                entry.approachPath = route;
                cost -= entry.approachCost;
            }
            if (route.Count > 0) position = route[route.Count - 1];
            first = false;
            newApproach = entry.skill.actionCategory == SkillActionCategory.Displacement;
        }
    }

    private bool ConsumeResources(SkillDefinitionSO skill, bool isConcealed, int approach = 0)
    {
        if (skill == null)
            return false;

        int staminaCost = skill.staminaCost + approach;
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

    private void RefundResources(SkillDefinitionSO skill, bool isConcealed, float rate, int approach = 0)
    {
        if (skill == null)
            return;

        int stamina = skill.staminaCost + approach;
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
        return HandleEnemyDefeated(characterManager.meleeTarget);
    }

    private bool HandleEnemyDefeated(CharacterManager defeated)
    {
        if (characterManager.isInMeleeCombat && defeated != null && !defeated.character.IsAlive)
        {
            Debug.Log($"{defeated.character.Name} 처치 성공. 스킬 큐 취소 및 리소스 반환.");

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
        List<CharacterManager> affectedTargets = skillQueue.Where(item => item != null)
            .SelectMany(item => item.GetTargets()).Distinct().ToList();

        foreach (var item in skillQueue)
        {
            RefundResources(item.skill, item.isConcealed, 0.5f, item.approachCost);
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
            if (!item.skill.isRangedSkill)
            {
                characterManager.isInMeleeCombat = item.skill.actionCategory != SkillActionCategory.Displacement;
                characterManager.meleeTarget = characterManager.isInMeleeCombat ? item.target : null;
            }

            bool missedTarget = item.skill.aimType != SkillAimType.Tile && item.GetTargets().Count == 0;
            bool blockedApproach = false;
            if (!missedTarget && !cancelNextSkill && !item.skill.isRangedSkill && SpawnPointManager.Instance != null)
            {
                var anchor = item.target.character.IsAlive ? item.target : item.GetTargets().First();
                var path = SpawnPointManager.Instance.FindPath(characterManager, characterManager.BattleCell,
                    anchor.BattleCell, Mathf.Max(1, item.skill.meleeTileRange), true);
                blockedApproach = path == null;
                if (!blockedApproach) item.approachPath = path;
            }
            if (missedTarget || blockedApproach || cancelNextSkill)
            {
                if (blockedApproach) RefundResources(item.skill, item.isConcealed, 1f);
                else if (missedTarget) RefundResources(item.skill, item.isConcealed, 0.5f);
                else
                {
                    cancelNextSkill = false;
                    Debug.Log($"{item.skill.skillName} 스킬이 패링 대성공 효과로 취소됨");
                }
                skillQueue.RemoveAt(0);
                if (item.approachPath != null || item.approachCost > 0)
                {
                    characterManager.character.CurrentStamina += item.approachCost + skillQueue.Sum(entry => entry.approachCost);
                    while (true)
                    {
                        if (PriceApproach(skillQueue, characterManager.character.CurrentStamina, out int cost, out var route))
                        {
                            characterManager.character.CurrentStamina -= cost;
                            StoreApproach(cost, route);
                            break;
                        }
                        var unreachable = skillQueue.Find(entry => entry?.skill != null && !entry.skill.isRangedSkill);
                        if (unreachable == null) break;
                        skillQueue.Remove(unreachable);
                        RefundResources(unreachable.skill, unreachable.isConcealed, 0.5f);
                        DiscardCounterForCancelledAttack(unreachable);
                        if (unreachable.target != null) RefreshSkillQueueUI(unreachable.target);
                    }
                }
                DiscardCounterForCancelledAttack(item);
                if (item.target != null) RefreshSkillQueueUI(item.target);
                characterManager.UpdateCharacterUI();
                item.target?.UpdateCharacterUI();

                MultiplayerSession.Instance?.PublishBattleState(MultiplayerSession.SharedBattlePhase.Resolving);

                continue;
            }

            var protectorAtImpact = TurnManager.Instance?.defenseCharacter;
            BattlePresentationDirector presentationDirector = BattlePresentationDirector.Instance;
            bool repeatsSameSkill =
                skillQueue.Count > 1 &&
                skillQueue[1] != null &&
                item.skill != null && !item.skill.isCounterSkill &&
                skillQueue[1].skill != null && !skillQueue[1].skill.isCounterSkill &&
                skillQueue[1].skill.isRangedSkill == item.skill.isRangedSkill &&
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
                        repeatsSameSkill && !LastSkillWasCancelled && lastSuccessfulCounters.Count == 0 &&
                        characterManager.character.IsAlive && item.target != null &&
                        item.target.character != null && item.target.character.IsAlive
                            ? (item.skill.GetHighestSingleHitMultiplier() >= 1.3f ? 0.08f : 0.2f) : 0f);

                foreach (var counter in lastSuccessfulCounters)
                {
                    if (counter.Key.battlePresentationHandler != null)
                        yield return counter.Key.battlePresentationHandler.WaitForSkill();
                }
            }

            if (approachInterrupted)
            {
                resumeAfterDisplacement = characterManager.character.IsAlive;
                if (MultiplayerSession.Instance != null) yield return MultiplayerSession.Instance.WaitForBattlePresentation();
                onTurnEnd?.Invoke();
                yield break;
            }

            if (item.skill.actionCategory == SkillActionCategory.Displacement && !LastSkillWasCancelled)
            {
                characterManager.isInMeleeCombat = false;
                characterManager.meleeTarget = null;
                resumeAfterDisplacement = skillQueue.Count == 0;
            }
            else resumeAfterDisplacement = false;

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

            bool restoreCounters = false;
            foreach (var remaining in skillQueue)
            {
                if (remaining.interceptedTarget?.character?.IsAlive != true || remaining.target?.character?.IsAlive == true)
                    continue;
                remaining.target = remaining.interceptedTarget;
                remaining.interceptedTarget = null;
                RefreshSkillQueueUI(remaining.target);
                restoreCounters = true;
            }
            if (restoreCounters)
            {
                characterManager.isInMeleeCombat = false;
                characterManager.meleeTarget = null;
                TurnManager.Instance.ReopenCounterTurn();
                yield break;
            }

            if (!item.skill.isRangedSkill && !LastSkillWasCancelled)
            {
                bool protectorWasHit = protectorAtImpact != null && !protectorAtImpact.character.IsAlive &&
                    (LastResolvedTarget == protectorAtImpact || areaKills.Contains(protectorAtImpact));
                if (HandleEnemyDefeated(protectorWasHit ? protectorAtImpact : characterManager.meleeTarget))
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

    internal void InterruptApproach(SkillQueueData action, int travelled, int movement)
    {
        approachInterrupted = true;
        LastSkillWasCancelled = true;
        LastResolvedTarget = null;
        lastResolvedTargets.Clear();
        lastSuccessfulCounters.Clear();
        LastProtectionSucceeded = false;
        LastProtectionAttempted = false;
        var usedTiles = Mathf.Max(0, travelled - Mathf.Max(0, action.skill.approachTiles));
        int spent = Mathf.Min(action.approachCost, (usedTiles + movement - 1) / movement);
        var cancelled = skillQueue.ToList();
        skillQueue.Clear();
        foreach (var entry in cancelled)
        {
            RefundResources(entry.skill, entry.isConcealed, 1f, Mathf.Max(0, entry.approachCost - (entry == action ? spent : 0)));
            DiscardCounterForCancelledAttack(entry);
            if (entry.target != null) RefreshSkillQueueUI(entry.target);
        }
        if (preparedProtectionReservation != null && preparedProtectionCharacter != null)
            preparedProtectionCharacter.combatHandler.RefundCounterResources(preparedProtectionReservation);
        if (preparedTargetReservation != null && preparedTargetCounterCharacter != null)
            preparedTargetCounterCharacter.combatHandler.RefundCounterResources(preparedTargetReservation);
        preparedProtectionSkill = null;
        characterManager.isInMeleeCombat = false;
        characterManager.meleeTarget = null;
        characterManager.UpdateCharacterUI();
    }

    private void DiscardCounterForCancelledAttack(SkillQueueData cancelledAttack)
    {
        if (cancelledAttack == null || GameManager.Instance == null) return;
        foreach (var counterUser in GameManager.Instance.GetAllCharacters())
        {
            if (counterUser?.combatHandler == null) continue;
            var handler = counterUser.combatHandler;
            int before = handler.counterSkillQueue.Count;
            for (int i = handler.counterSkillQueue.Count - 1; i >= 0; i--)
            {
                var entry = handler.counterSkillQueue[i];
                if (entry == null || entry.incomingOrder != cancelledAttack.order || entry.incomingSkill != cancelledAttack.skill) continue;
                if (entry.resourcesConsumed && entry.skill != null) handler.RefundCounterResources(entry);
                handler.counterSkillQueue.RemoveAt(i);
            }
            if (before == handler.counterSkillQueue.Count) continue;
            handler.RefundUnusedProtectionApproach();
            handler.RefreshCounterSkillQueueUI(counterUser);
            counterUser.UpdateCharacterUI();
        }
    }

    public void SetDefenseCharacter(CharacterManager defenseCharacter)
    {
        Debug.Log($"{defenseCharacter.character.Name} - Set Defense Character");

        defenseCharacter.combatHandler.isDefenseCharacter = true;

        UIManager.Instance.characterTargeting.SelectCharacter(defenseCharacter);
    }

    public void SetDefenseTarget(CharacterManager target)
        => SetDefenseTarget(target, -1);

    internal bool CanSelectProtectionCell(SkillQueueData attack, CharacterManager ward, int cell, out int cost,
        SkillDefinitionSO requiredSkill = null)
    {
        cost = 0;
        if (attack == null || !attack.CanProtect(characterManager, ward) ||
            ward.character.IsMine != characterManager.character.IsMine) return false;
        if (ward == characterManager) return cell == characterManager.BattleCell;
        if (characterManager.character.IsSelfPreservationActive) return false;
        bool hidden = attack.isConcealed && attack.revealLevel != RevealLevel.Full;
        if (characterManager.character.HasTraitFlag(TraitSpecialFlag.CannotCounter)) return false;
        bool bodyguard = cell == ward.BattleCell;
        int mentality = characterManager.character.CurrentMentality +
            counterSkillQueue.Where(e => e.resourcesConsumed).Sum(e => Mathf.Max(0, e.paidMentalCost));
        var skills = requiredSkill == null ? GetAvailableSkillDefinitions() : null;
        bool Eligible(SkillDefinitionSO s) => s.isCounterSkill && s.CanBeUsedBy(characterManager.character) &&
            s.counterActionType != CounterActionType.Evade && s.mentalCost <= mentality &&
            (hidden ? s.counterActionType != CounterActionType.Break : SkillCounterCalculator.CanUseCounterAgainst(attack.skill, s, true));
        bool HasOption(bool ranged, int stamina) => requiredSkill != null
            ? requiredSkill.isRangedSkill == ranged && requiredSkill.staminaCost <= stamina && Eligible(requiredSkill)
            : skills.Any(s => s.isRangedSkill == ranged && s.staminaCost <= stamina && Eligible(s));
        int budget = characterManager.character.CurrentStamina + reservedProtectionStamina +
            counterSkillQueue.Where(e => e.resourcesConsumed).Sum(e => Mathf.Max(0, e.paidStaminaCost));
        if (bodyguard && HasOption(true, budget)) return true;
        if (!HasOption(false, budget)) return false;
        if (bodyguard)
        {
            var guard = SpawnPointManager.Instance?.BodyguardPath(characterManager, characterManager.BattleCell, ward, attack);
            if (guard == null) return false;
            int movement = Mathf.Max(1, characterManager.character.FinalSpecialStats.Movement);
            cost = (guard.Count + movement - 1) / movement;
        }
        else
        {
            if (hidden || !attack.CrossesProtection(ward, ward, cell) || !CanIntercept(attack, cell, out _)) return false;
            var route = SpawnPointManager.Instance.FindPath(characterManager, characterManager.BattleCell, cell, 0, false);
            int movement = Mathf.Max(1, characterManager.character.FinalSpecialStats.Movement);
            cost = (route.Count + movement - 1) / movement;
        }
        int available = budget - cost;
        return HasOption(false, available);
    }

    internal void SetDefenseTarget(CharacterManager target, int cell)
    {
        if (MultiplayerSession.Instance != null && MultiplayerSession.Instance.RouteBattleCommand(
            "protect", characterManager, target: target, cell: cell)) return;
        if (!isDefenseCharacter || target?.character == null || !target.character.IsAlive ||
            target.character.IsMine != characterManager.character.IsMine || TurnManager.Instance?.defenseTarget != null ||
            (target != characterManager && characterManager.character.IsSelfPreservationActive))
            return;

        CharacterManager attacker = TurnManager.Instance != null
            ? TurnManager.Instance.currentCharacter
            : null;
        bool isAttackedTarget = attacker != null &&
                                attacker.GetSkillQueue().Any(entry =>
                                    entry != null && entry.CanProtect(characterManager, target));

        if (!isAttackedTarget)
        {
            Debug.Log("현재 공격받는 캐릭터만 대응 대상으로 지정할 수 있습니다.");
            return;
        }

        int refundable = counterSkillQueue.Where(entry => entry != null && entry.resourcesConsumed)
            .Sum(entry => entry.paidStaminaCost >= 0 ? entry.paidStaminaCost : entry.skill?.staminaCost ?? 0);
        if (cell >= 0 ? !attacker.GetSkillQueue().Any(a => CanSelectProtectionCell(a, target, cell, out _))
            : characterManager.character.CurrentStamina + refundable < GetProtectionSelectionCost(target))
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
            foreach (var affected in incomingAttack.GetTargets())
            {
                if (incomingAttack.skill.deliveryType == SkillDeliveryType.Projectile && incomingAttack.skill.targetArea != SkillTargetArea.Single &&
                    target != characterManager && incomingAttack.CanProtect(characterManager, target) && affected != target) continue;
                if (affected != characterManager && (affected != target || !incomingAttack.skill.allowAllyProtection)) continue;

                SkillDefinitionSO automaticCounter = GetAutomaticCounterSkill(
                    incomingAttack.isConcealed && incomingAttack.revealLevel != RevealLevel.Full ? null : incomingAttack.skill,
                    affected);
                SkillQueueData counterData = new SkillQueueData(
                    automaticCounter,
                    characterManager,
                    characterManager,
                    false,
                    counterSkillQueue.Count + 1);
                counterData.incomingSkill = incomingAttack.skill;
                counterData.protectedTarget = affected;
                counterData.incomingOrder = incomingAttack.order;
                counterData.revealLevel = incomingAttack.revealLevel;
                if (cell >= 0 && affected != characterManager)
                {
                    counterData.responseCell = cell;
                    if (automaticCounter != null && !CanSelectProtectionCell(incomingAttack, affected, cell, out _, automaticCounter))
                        counterData.skill = null;
                }
                if (counterData.skill != null && !ConsumeCounterResources(counterData)) counterData.skill = null;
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
        lastMeleeRecipient = session.FindBattleCharacter(result.lastMeleeRecipient);
        displacedTargets.Clear();
        if (result.displacedTargets != null)
            foreach (var id in result.displacedTargets)
            {
                var unit = session.FindBattleCharacter(id);
                if (unit != null) displacedTargets.Add(unit);
            }
        lastResolvedTargets.Clear();
        foreach (var id in result.resolvedTargets)
        {
            var target = session.FindBattleCharacter(id);
            if (target != null) lastResolvedTargets.Add(target);
        }
        LastSkillWasCancelled = result.cancelled;
        approachInterrupted = result.approachInterrupted;
        interceptCell = result.interceptCell;
        bodyguardInterception = result.bodyguardInterception;
        LastProtectionSucceeded = result.protectionSucceeded;
        LastProtectionAttempted = result.protectionAttempted;
        lastSuccessfulCounters.Clear();
        foreach (var pair in result.counters)
            lastSuccessfulCounters.Add(session.FindBattleCharacter(pair.Key), GameDataRegistry.Instance.GetSkill(pair.Value));
    }

    public void PrepareProtectionForPresentation(SkillQueueData queuedSkill)
    {
        statusAttackTargets.Clear();
        displacedTargets.Clear();
        lastResolvedTargets.Clear();
        interceptCell = -1;
        bodyguardInterception = false;
        resolvingAttackOrder = queuedSkill?.order ?? 0;
        preparedProtectionSkill = null;
        preparedProtectionCharacter = null;
        preparedProtectionCounter = null;
        preparedProtectionReservation = null;
        projectileCounterReservations.Clear();
        projectileArrivalBonuses.Clear();
        preparedTargetCounterCharacter = null;
        preparedTargetCounter = null;
        preparedTargetCounterAttempted = false;
        preparedTargetReservation = null;
        approachInterrupted = false;
        LastResolvedTarget = null;
        LastSkillWasCancelled = false;
        LastProtectionSucceeded = false;
        LastProtectionAttempted = false;
        lastSuccessfulCounters.Clear();

        if (queuedSkill == null || queuedSkill.skill == null || (queuedSkill.target == null && queuedSkill.skill.aimType != SkillAimType.Tile))
            return;

        SkillDefinitionSO attackSkill = queuedSkill.skill;
        CharacterManager originalTarget = queuedSkill.target;
        if (attackSkill.targetArea != SkillTargetArea.Single || attackSkill.aimType == SkillAimType.Tile)
        {
            LastResolvedTarget = queuedSkill.GetTargets().FirstOrDefault();
            var ward = TurnManager.Instance?.defenseTarget;
            if (attackSkill.deliveryType == SkillDeliveryType.Ground || !attackSkill.allowAllyProtection || !queuedSkill.Affects(ward) ||
                TurnManager.Instance.defenseCharacter == ward) return;
            originalTarget = ward;
        }
        preparedProtectionSkill = queuedSkill;
        LastResolvedTarget = originalTarget;

        CharacterManager defenseCharacter = null;

        if (originalTarget.character.IsMine != characterManager.character.IsMine &&
            originalTarget.combatHandler != null &&
            originalTarget.combatHandler.isDefenseTarget &&
            TurnManager.Instance != null && (attackSkill.allowAllyProtection || TurnManager.Instance.defenseCharacter == originalTarget))
        {
            defenseCharacter = TurnManager.Instance.defenseCharacter;
        }

        if (defenseCharacter != null)
        {
            preparedProtectionCharacter = defenseCharacter;
            preparedProtectionReservation = defenseCharacter.combatHandler.counterSkillQueue.Find(c => c.incomingOrder == queuedSkill.order && c.protectedTarget == originalTarget);
            preparedProtectionCounter = TryUseCounterSkill(
                attackSkill,
                defenseCharacter,
                characterManager,
                originalTarget,
                showGreatSuccessResult: false,
                refreshQueueUI: false);
            if (preparedProtectionCounter == null) preparedProtectionReservation = null;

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
        preparedTargetReservation = originalTarget.combatHandler.counterSkillQueue.Find(c => c.incomingOrder == queuedSkill.order && c.protectedTarget == originalTarget);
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
        if (queuedSkill?.skill == null || (queuedSkill.target == null && queuedSkill.skill.aimType != SkillAimType.Tile)) return;
        if (!characterManager.character.IsAlive) { skillQueue.Remove(queuedSkill); LastSkillWasCancelled = true; return; }
        bool prepared = ReferenceEquals(preparedProtectionSkill, queuedSkill);
        bool area = queuedSkill.skill.targetArea != SkillTargetArea.Single || queuedSkill.skill.aimType == SkillAimType.Tile;
        resolvingProjectileHits = area && queuedSkill.skill.deliveryType == SkillDeliveryType.Projectile;
        projectileStatusTargets.Clear();
        resolvingAttackOrder = queuedSkill.order;
        lastResolvedTargets.Clear();
        displacedTargets.Clear();
        areaDamage = 0;
        areaKills.Clear();
        if (!prepared)
        {
            projectileCounterReservations.Clear();
            projectileArrivalBonuses.Clear();
            statusAttackTargets.Clear();
            lastSuccessfulCounters.Clear();
            LastProtectionAttempted = false;
        }
        skillQueue.Remove(queuedSkill);
        ResolveConceal(queuedSkill, skillQueue.Count(s => s != null && s.isConcealed));
        var targets = queuedSkill.impactTargets ?? queuedSkill.GetTargets();
        var ward = TurnManager.Instance?.defenseTarget;
        if (area && queuedSkill.skill.allowAllyProtection && ward != null && targets.Remove(ward))
            targets.Insert(0, ward);
        bool cancelled = true;
        bool protectedAny = false;
        resolvingArea = area;
        try
        {
            foreach (var target in targets)
            {
                if (target?.character?.IsAlive != true) continue;
                resolvingAreaDamageMultiplier = area &&
                    ((queuedSkill.impactCells != null && queuedSkill.impactCells.TryGetValue(target, out int struckCell) ? struckCell : target.BattleCell) != queuedSkill.targetCell)
                    ? Mathf.Max(0f, queuedSkill.skill.secondaryTargetDamageMultiplier) : 1f;
                bool interception = prepared && (!area || queuedSkill.CrossesProtection(target, ward, interceptCell) ||
                    (resolvingProjectileHits && target == preparedProtectionCharacter && preparedProtectionReservation != null));
                if (resolvingProjectileHits && queuedSkill.skill.damageComponents?.Any(c => c != null) == true)
                {
                    foreach (var component in queuedSkill.skill.damageComponents.Where(c => c != null))
                    for (int hit = 0; hit < Mathf.Max(1, component.hitCount); hit++)
                    {
                        if (!target.character.IsAlive) break;
                        projectileHitComponent = component;
                        projectileHitIndex = hit;
                        if (interception && preparedProtectionReservation != null && preparedProtectionCharacter?.character?.IsAlive == true &&
                            (target != ward || component != queuedSkill.skill.damageComponents.First(c => c != null) || hit != 0))
                            preparedProtectionCounter = TryUseCounterSkill(queuedSkill.skill, preparedProtectionCharacter,
                                characterManager, target, false, false, preparedProtectionReservation);
                        ResolveSkillTarget(queuedSkill.skill, target, interception);
                        preparedTargetCounterAttempted = false;
                        cancelled &= LastSkillWasCancelled;
                        protectedAny |= LastProtectionSucceeded;
                    }
                    projectileHitComponent = null;
                    projectileHitIndex = -1;
                }
                else
                {
                    ResolveSkillTarget(queuedSkill.skill, target, interception);
                    cancelled &= LastSkillWasCancelled;
                    protectedAny |= LastProtectionSucceeded;
                }
            }
            if (targets.Count == 0)
            {
                LastResolvedTarget = null;
                LastSkillWasCancelled = queuedSkill.skill.aimType != SkillAimType.Tile;
                cancelled = LastSkillWasCancelled;
                if (!queuedSkill.skill.isRangedSkill && queuedSkill.approachPath == null && queuedSkill.impactTargets != null)
                    RefundResources(queuedSkill.skill, queuedSkill.isConcealed, 1f, queuedSkill.approachCost);
            }
            if (area)
            {
                LastSkillWasCancelled = cancelled;
                LastProtectionSucceeded = protectedAny;
                LastResolvedTarget = lastResolvedTargets.FirstOrDefault();
                var runtime = characterManager.character.Skills?.Find(s => s.skillUid == queuedSkill.skill.uid);
                if (runtime != null)
                {
                    runtime.useCount++;
                    runtime.damageCount += areaDamage;
                    runtime.killCount += areaKills.Count;
                    TryEvolveSkill(runtime, queuedSkill.skill);
                }
            }
        }
        finally
        {
            resolvingArea = false;
            resolvingProjectileHits = false;
            projectileStatusTargets.Clear();
            projectileHitComponent = null;
            projectileHitIndex = -1;
            projectileCounterReservations.Clear();
            projectileArrivalBonuses.Clear();
            queuedSkill.impactTargets = null;
            queuedSkill.impactCells = null;
            resolvingAreaDamageMultiplier = 1f;
            preparedProtectionSkill = null;
            preparedProtectionCharacter = null;
            preparedProtectionCounter = null;
            preparedTargetCounterCharacter = null;
            preparedTargetCounter = null;
            preparedTargetCounterAttempted = false;
            CompleteStatusAttack(queuedSkill.skill);
            EndSynergyEffects();
            DiscardCounterForCancelledAttack(queuedSkill);
            foreach (var target in targets) RefreshSkillQueueUI(target);
        }
    }

    private void ResolveSkillTarget(SkillDefinitionSO attackSkill, CharacterManager originalTarget, bool hasPreparedCounters)
    {
        CharacterManager cachedProtectionCharacter = hasPreparedCounters && preparedProtectionCharacter?.character?.IsAlive == true ? preparedProtectionCharacter : null;
        CounterResolveData cachedProtectionCounter = cachedProtectionCharacter != null ? preparedProtectionCounter : null;
        CharacterManager cachedTargetCounterCharacter = hasPreparedCounters ? preparedTargetCounterCharacter : null;
        CounterResolveData cachedTargetCounter = hasPreparedCounters ? preparedTargetCounter : null;
        bool cachedTargetCounterAttempted = hasPreparedCounters && preparedTargetCounterAttempted;
        CharacterManager actualTarget = originalTarget;
        LastResolvedTarget = originalTarget;
        LastSkillWasCancelled = false;
        LastProtectionSucceeded = cachedProtectionCounter != null && cachedProtectionCounter.IsSuccess;
        if (cachedProtectionCharacter != null)
        {
            cachedProtectionCharacter.combatHandler.RefreshCounterSkillQueueUI(cachedProtectionCharacter);
            cachedProtectionCharacter.UpdateCharacterUI();
        }
        if (cachedTargetCounterCharacter != null && cachedTargetCounterCharacter != cachedProtectionCharacter)
        {
            cachedTargetCounterCharacter.combatHandler.RefreshCounterSkillQueueUI(cachedTargetCounterCharacter);
            cachedTargetCounterCharacter.UpdateCharacterUI();
        }
        CounterResolveData defenseCounter = hasPreparedCounters
            ? cachedProtectionCounter
            : null;
        CounterResolveData appliedCounter = null;

        if (cachedProtectionCharacter != null || (attackSkill.deliveryType != SkillDeliveryType.Ground && originalTarget.character.IsMine != characterManager.character.IsMine &&
            originalTarget.combatHandler.isDefenseTarget &&
            (attackSkill.allowAllyProtection || TurnManager.Instance?.defenseCharacter == originalTarget)))
        {
            CharacterManager defenseCharacter = hasPreparedCounters
                ? cachedProtectionCharacter
                : TurnManager.Instance.defenseCharacter;
            if (defenseCharacter?.character?.IsAlive != true) defenseCharacter = null;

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
                    LastProtectionAttempted = true;
                    LastProtectionSucceeded = defenseCounter.IsSuccess;
                    appliedCounter = defenseCounter;

                    if (hasPreparedCounters)
                        ShowCounterGreatSuccessResult(defenseCounter, defenseCharacter);

                    if (defenseCounter.cancelCurrentSkill)
                    {
                        LastResolvedTarget = null;
                        LastSkillWasCancelled = true;
                        Debug.Log($"{defenseCharacter.character.Name}의 파훼 대성공. {attackSkill.skillName} 무효화");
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

                            if (attackSkill.targetArea == SkillTargetArea.Single) ApplyMeleeTargetChangeAfterProtection(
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
             actualTarget.combatHandler.counterSkillQueue.Count > 0 ||
             (resolvingProjectileHits && projectileCounterReservations.ContainsKey((actualTarget, actualTarget)))))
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
        if (!attackSkill.isRangedSkill && actualTarget.character.IsMine != characterManager.character.IsMine)
            lastMeleeRecipient = attackSkill.actionCategory == SkillActionCategory.Displacement ? null : actualTarget;
        ApplyAttackDamage(attackSkill, actualTarget, counterDamageMultiplier, attackGreatSuccessDamageMultiplier, appliedCounter);

        if (appliedCounter != null &&
            appliedCounter.attackGreatSuccess)
        {
            Debug.Log(
                $"{characterManager.character.Name} 공격 대성공. " +
                $"{attackSkill.skillName} 피해 배율 " +
                $"{attackGreatSuccessDamageMultiplier:F2}");
        }

        if (!resolvingProjectileHits || projectileStatusTargets.Add(actualTarget))
        {
            ApplySkillStatusConsumeEffects(attackSkill, actualTarget);
            ApplySkillAdditionalEffects(attackSkill, actualTarget, appliedCounter);
        }

        actualTarget.UpdateCharacterUI();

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

        ApplyAttackDamage(attackSkill, protector, protectorCounter.damageMultiplier, attackGreatSuccessDamageMultiplier, protectorCounter);

        if (protectorCounter.attackGreatSuccess)
        {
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
    bool refreshQueueUI = true,
    SkillQueueData repeatedCounter = null)
    {
        TrackStatusAttackTarget(attackSkill, counterUser);
        if (counterUser == null)
            return null;

        int index = counterUser.combatHandler.counterSkillQueue.FindIndex(c => c != null &&
            (c.incomingOrder == resolvingAttackOrder || c.incomingOrder == 0) &&
            (c.incomingSkill == attackSkill || c.incomingSkill == null) &&
            (c.protectedTarget ?? c.target) == protectedTarget);
        if (counterUser.character?.IsAlive != true) return null;
        if (repeatedCounter == null && index < 0 && resolvingProjectileHits)
            projectileCounterReservations.TryGetValue((counterUser, protectedTarget), out repeatedCounter);
        if (index < 0 && repeatedCounter == null) return null;
        SkillQueueData counterData = repeatedCounter ?? counterUser.combatHandler.counterSkillQueue[index];
        if (repeatedCounter == null) counterUser.combatHandler.counterSkillQueue.RemoveAt(index);

        SkillDefinitionSO counterSkill = counterData.skill;

        if (!attackSkill.AllowsCounter(counterSkill, counterUser != protectedTarget) || counterUser.character.HasTraitFlag(TraitSpecialFlag.CannotCounter) ||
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
        int arrivalBonus = isProtectingOther && repeatedCounter != null && projectileArrivalBonuses.TryGetValue(counterData, out int savedBonus) ? savedBonus : 0;
        if (repeatedCounter == null && isProtectingOther && !counterSkill.isRangedSkill && counterData.responseCell >= 0 &&
            counterData.responseCell != protectedTarget.BattleCell)
        {
            var action = BattlePresentationDirector.Instance?.PresentingAction;
            if (action == null || !counterUser.combatHandler.CanIntercept(action, counterData.responseCell, out arrivalBonus))
                return null;
            interceptCell = counterData.responseCell;
        }
        if (repeatedCounter == null && isProtectingOther && !counterSkill.isRangedSkill)
        {
            var guardBoard = SpawnPointManager.Instance;
            bool automaticBodyguard = counterData.responseCell < 0 || counterData.responseCell == protectedTarget.BattleCell;
            bodyguardInterception = automaticBodyguard || FormationUtility.Distance(counterData.responseCell, protectedTarget.BattleCell) == 1;
            var incoming = BattlePresentationDirector.Instance?.PresentingAction ??
                attacker.GetSkillQueue().Find(a => a.order == resolvingAttackOrder);
            var guardRoute = automaticBodyguard
                ? guardBoard?.BodyguardPath(counterUser, counterUser.BattleCell, protectedTarget, incoming)
                : guardBoard?.FindPath(counterUser, counterUser.BattleCell, interceptCell, 0, false);
            if (guardRoute == null) return null;
            interceptCell = guardRoute.Count > 0 ? guardRoute[guardRoute.Count - 1] : counterUser.BattleCell;
            int steps = guardRoute.Count;
            int movement = Mathf.Max(1, counterUser.character.FinalSpecialStats.Movement);
            int previousMovement = counterUser.combatHandler.protectionMovement;
            int usedSteps = previousMovement == movement ? counterUser.combatHandler.protectionStepsUsed :
                ((counterUser.combatHandler.protectionStepsUsed + previousMovement - 1) / previousMovement) * movement;
            int spent = (usedSteps + steps + movement - 1) / movement;
            int extra = Mathf.Max(0, spent - counterUser.combatHandler.reservedProtectionStamina);
            if (counterUser.character.CurrentStamina < extra) return null;
            counterUser.character.CurrentStamina -= extra;
            counterUser.combatHandler.reservedProtectionStamina += extra;
            counterUser.combatHandler.protectionStepsUsed = usedSteps + steps;
            counterUser.combatHandler.protectionMovement = movement;
            counterUser.combatHandler.protectionApproachUsed = true;
        }

        if (repeatedCounter == null) projectileArrivalBonuses[counterData] = arrivalBonus;
        if (attackSkill.deliveryType == SkillDeliveryType.Projectile && attackSkill.targetArea != SkillTargetArea.Single)
            projectileCounterReservations[(counterUser, protectedTarget)] = counterData;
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
                counterUser.combatHandler.GetCounterSuccessChancePreview(attackSkill, attacker,
                    protectedTarget, counterSkill, counterData.revealLevel, false),
                counterSkill.counterActionType);
        }

        chance = Mathf.Min(95, chance + arrivalBonus);
        if (BattlePresentationDirector.Instance?.PresentingAction?.pursuit == true)
            chance = Mathf.Min(95, chance + 5);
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
        {
            lastSuccessfulCounters[counterUser] = counterSkill;
            if (counterSkill.counterActionType == CounterActionType.Evade && counterUser == protectedTarget)
                counterUser.pendingEvadeCell = counterData.responseCell;
        }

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

                if (showGreatSuccessResult)
                    ShowCounterGreatSuccessResult(resolveData, counterUser);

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
        RevealLevel revealLevel = RevealLevel.None, bool includeWatching = true)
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
            attackSkill != null && attackSkill.HasAttackEffect(AttackEffectType.Feint))
            chance -= 15;

        chance = Mathf.Clamp(chance, 5, 95);
        if (includeWatching && attackSkill?.isRangedSkill == true && StatusEffectProcessor.RefreshWatching(attacker))
            chance = Mathf.Min(95, chance + 10);
        return chance;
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
            CounterActionType.Break => "Break",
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

        if (attackSkill.isRangedSkill || attackSkill.actionCategory == SkillActionCategory.Displacement)
            return;

        int segmentEnd = skillQueue.Find(entry => entry.skill.actionCategory == SkillActionCategory.Displacement)?.order ?? int.MaxValue;
        var originalCounters = originalTarget.combatHandler.counterSkillQueue;
        for (int i = originalCounters.Count - 1; i >= 0; i--)
        {
            var counter = originalCounters[i];
            if (counter.incomingOrder > segmentEnd) continue;
            if (counter.incomingSkill != null && (counter.incomingSkill.targetArea != SkillTargetArea.Single ||
                !counter.incomingSkill.allowAllyProtection)) continue;
            if (counter.resourcesConsumed) originalTarget.combatHandler.RefundCounterResources(counter);
            originalCounters.RemoveAt(i);
        }
        originalTarget.combatHandler.RefreshCounterSkillQueueUI(originalTarget);
        originalTarget.UpdateCharacterUI();

        originalTarget.combatHandler.isDefenseTarget = false;
        originalTarget.isInMeleeCombat = false;
        originalTarget.meleeTarget = null;

        defenseCharacter.isInMeleeCombat = true;
        defenseCharacter.meleeTarget = characterManager;

        for (int i = 0; i < skillQueue.Count; i++)
        {
            if (skillQueue[i].target == originalTarget && skillQueue[i].skill.targetArea == SkillTargetArea.Single && skillQueue[i].skill.allowAllyProtection)
            {
                skillQueue[i].interceptedTarget ??= originalTarget;
                skillQueue[i].target = defenseCharacter;
            }
            if (skillQueue[i].skill.actionCategory == SkillActionCategory.Displacement) break;
        }

        characterManager.meleeTarget = defenseCharacter;

        Debug.Log($"공격자 {characterManager.character.Name} -> {originalTarget.character.Name}에서 {defenseCharacter.character.Name}로 경합 대상 변경");
    }

    private void ApplyAttackDamage(
    SkillDefinitionSO skill,
    CharacterManager target,
    float counterDamageMultiplier,
    float specialDamageMultiplier,
    CounterResolveData appliedCounter)
    {
        if (skill == null || target == null)
            return;

        TrackStatusAttackTarget(skill, target);
        if (!lastResolvedTargets.Contains(target)) lastResolvedTargets.Add(target);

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
            if (resolvingProjectileHits && projectileHitComponent != null && component != projectileHitComponent) continue;

            int hitCount = component.hitCount < 1 ? 1 : component.hitCount;

            for (int i = 0; i < hitCount; i++)
            {
                if (resolvingProjectileHits && projectileHitIndex >= 0 && i != projectileHitIndex) continue;
                bool wasAlive = target.character.IsAlive && target.character.CurrentHp > 0;
                if (!wasAlive) break;
                float damageMultiplier = component.damageMultiplier;
                if (resolvingArea) damageMultiplier *= resolvingAreaDamageMultiplier;
                damageMultiplier *= offHandMultiplier;
                damageMultiplier *= counterDamageMultiplier;
                damageMultiplier *= specialDamageMultiplier;

                damageMultiplier *= SpawnPointManager.Instance?.TerrainDamageFactor(characterManager, target, skill) ?? 1f;
                int damage = CalculateComponentDamage(skill, component, damageMultiplier);

                SkillType damageType = component.damageType;

                if (damageType == SkillType.Mixed)
                    damageType = SkillType.Physical;

                int finalDamage = target.TakeDamage(
                    damage,
                    damageType,
                    component.attribute,
                    counterDamageMultiplier <= 0f || appliedCounter?.IsSuccess == true,
                    appliedCounter?.attackGreatSuccess == true,
                    appliedCounter?.result == CounterResult.Success,
                    SpawnPointManager.Instance?.TerrainDamageFactor(characterManager, target, skill, coverOnly: true) ?? 1f);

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

    internal int CalculateComponentDamage(SkillDefinitionSO skill, SkillDamageComponentData component, float damageMultiplier)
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

            if (success && GameDataRegistry.Instance.GetStatusEffect(effect.statusEffectId)?.effectType == StatusEffectType.Knockback)
            {
                var board = SpawnPointManager.Instance;
                if (!target.character.IsAlive || board == null ||
                    counterResolveData?.result == CounterResult.GreatSuccess) continue;
                bool moved = board.TryKnockbackCell(characterManager.BattleCell, target, out int cell, out bool collision, out var collidedUnit);
                if (moved && board.TryCellPosition(cell, out var at))
                {
                    target.battleCell = cell;
                    target.battlePresentationHandler?.SetBattleHome(at);
                    if (BattlePresentationDirector.Instance?.IsPresenting != true) target.transform.position = at;
                    if (!displacedTargets.Contains(target)) displacedTargets.Add(target);
                    board.EnterTerrain(target, cell);
                    StatusEffectProcessor.RefreshWatching(target);
                }
                else if (collision)
                {
                    var stagger = new StatusEffectApplyData { statusEffectId = 1021, stackAmount = 1 };
                    StatusEffectProcessor.ApplyStatus(target.character, stagger, characterManager.character.ID, characterManager.character);
                    target.UpdateCharacterUI();
                    if (collidedUnit != null)
                    {
                        StatusEffectProcessor.ApplyStatus(collidedUnit.character, stagger, characterManager.character.ID, characterManager.character);
                        collidedUnit.UpdateCharacterUI();
                    }
                }
                continue;
            }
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

        if (resolvingArea)
        {
            areaDamage += finalDamage;
            if (target != null && !target.character.IsAlive) areaKills.Add(target);
            return;
        }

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
        for (int i = 0; i < skillQueue.Count; i++) skillQueue[i].order = i + 1;
        foreach (var skillTargetPair in skillQueue)
        foreach (CharacterManager target in skillTargetPair.GetTargets())
        {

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
            data.incomingOrder = skillTargetPair.order;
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

        foreach (CharacterManager target in allCharacters)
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
            if (currentEntry.responseCell >= 0 && currentEntry.protectedTarget != characterManager)
            {
                var attack = TurnManager.Instance?.currentCharacter?.GetSkillQueue().Find(a => a.order == currentEntry.incomingOrder);
                if (!CanSelectProtectionCell(attack, currentEntry.protectedTarget, currentEntry.responseCell, out _, nextSkill)) continue;
            }

            SkillQueueData replacement = new SkillQueueData(
                nextSkill,
                characterManager,
                characterManager,
                false,
                idx + 1,
                true);
            replacement.incomingSkill = currentEntry.incomingSkill;
            replacement.incomingOrder = currentEntry.incomingOrder;
            replacement.protectedTarget = currentEntry.protectedTarget;
            replacement.responseCell = currentEntry.responseCell;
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
            else
            {
                float scale = SkillCounterCalculator.GetCounterSuccessEffectScale(SkillCounterCalculator.GetCounterPowerRatio(
                    incoming.user.character, characterManager.character, incoming.skill, counter));
                if (counter.counterActionType == CounterActionType.Break)
                    mitigation = Mathf.Clamp01(counter.successArmorAttackMultiplier * scale);
                else
                {
                    float armor = GetCounterArmorBasePower(characterManager.character, counter) * scale;
                    if (counter.counterActionType == CounterActionType.Guard && incoming.skill.HasAttackEffect(AttackEffectType.Crush)) armor *= .5f;
                    float damage = incoming.user.combatHandler.EstimateAIDamage(incoming.skill, protectedTarget, 1f);
                    mitigation = Mathf.Clamp01(armor / Mathf.Max(1f, damage));
                    if (protecting && !counter.isRangedSkill) mitigation = .55f + .45f * mitigation;
                }
            }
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
        var skills = GetAvailableSkillDefinitions().Where(skill => skill != null && skill.isCounterSkill &&
            skill.CanBeUsedBy(characterManager.character)).ToList();
        for (int i = 0; i < counterSkillQueue.Count; i++)
        {
            var slot = counterSkillQueue[i];
            var incoming = attacker.GetSkillQueue().Find(entry => entry.order == slot.incomingOrder);
            if (incoming == null) continue;
            SkillDefinitionSO current = slot.skill;
            SkillDefinitionSO best = current;
            float bestScore = GetAICounterUtility(incoming, current, slot.protectedTarget);
            foreach (var candidate in skills)
            {
                var reserved = counterSkillQueue[i];
                int reservedStamina = reserved.resourcesConsumed ? Mathf.Max(0, reserved.paidStaminaCost) : 0;
                int reservedMentality = reserved.resourcesConsumed ? Mathf.Max(0, reserved.paidMentalCost) : 0;
                if (slot.responseCell >= 0 && slot.protectedTarget != characterManager &&
                    !CanSelectProtectionCell(incoming, slot.protectedTarget, slot.responseCell, out _, candidate)) continue;
                int cell = slot.responseCell;
                if (cell >= 0 && !CanReserveResponse(i, candidate, cell, out _)) continue;
                if (candidate.staminaCost + GetProtectionReservation(candidate, slot.protectedTarget, i, cell) - reservedProtectionStamina > characterManager.character.CurrentStamina + reservedStamina ||
                    candidate.mentalCost > characterManager.character.CurrentMentality + reservedMentality) continue;
                float score = GetAICounterUtility(incoming, candidate, slot.protectedTarget);
                if (score > bestScore + 1f) { bestScore = score; best = candidate; }
            }
            if (best != null && best != current) SetOrResetCounterSkill(i, best, slot.responseCell);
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
        var turn = TurnManager.Instance;
        float[] positionValues = null;
        bool holdPosition = false;
        CharacterManager mark = null;
        if (turn != null && !characterManager.isInMeleeCombat && attacks.Count > 0 && targets.Count > 0)
        {
            int cell = ChooseAIPosition(attacks, targets, out positionValues, out holdPosition, out mark);
            if (cell != characterManager.BattleCell && turn.CanMoveFormation(characterManager, cell))
            {
                turn.MoveFormation(characterManager, cell);
                MultiplayerSession.Instance?.PublishBattleState(MultiplayerSession.SharedBattlePhase.Attack);
                while (turn.FormationMoveInProgress) yield return null;
                if (!turn.IsBattleInProgress || !turn.IsAttackPhase || turn.currentCharacter != characterManager || !characterManager.isPlayerTurn)
                    yield break;
            }
        }
        var plans = new List<AIPlan>();
        foreach (CharacterManager target in targets)
        {
            if (holdPosition) break;
            var initial = new AIPlan { target = target, score = target == mark ? 10f : 0f };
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
                    TryGetQueuedMeleeTarget(previous.actions, out var plannedMeleeTarget);
                    bool inMelee = plannedMeleeTarget != null || (previous.actions.Count == 0 && characterManager.isInMeleeCombat);
                    foreach (SkillDefinitionSO skill in attacks)
                    {
                        if (!skill.CanAimAt(characterManager, target)) continue;
                        if ((inMelee && skill.isRangedSkill) ||
                            (characterManager.isInMeleeCombat && characterManager.meleeTarget != null &&
                             characterManager.meleeTarget != target)) continue;
                        int approach = 0;
                        float positionChange = 0f;
                        if (!inMelee && !skill.isRangedSkill && SpawnPointManager.Instance != null)
                        {
                            var path = SpawnPointManager.Instance.FindPath(characterManager, characterManager.BattleCell,
                                target.BattleCell, Mathf.Max(1, skill.meleeTileRange), true);
                            if (path == null) continue;
                            approach = skill.GetApproachStamina(path.Count, characterManager);
                            if (path.Count > 0 && positionValues != null)
                                positionChange = positionValues[path[path.Count - 1]] - positionValues[characterManager.BattleCell] -
                                    12f * path.Count(SpawnPointManager.Instance.IsHazardous);
                        }
                        for (int hidden = 0; hidden <= 1; hidden++)
                        {
                            bool concealed = hidden == 1;
                            if (concealed && (concealPreference <= 0f || previous.actions.Any(x => x.isConcealed))) continue;
                            int stamina = previous.stamina + skill.staminaCost + approach +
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
                            next.score += positionChange + ScoreAIAttack(skill, target, next.stacks, previous.damage,
                                concealed, concealPreference, out float damage);
                            next.damage += damage;
                            if (skill.targetArea != SkillTargetArea.Single)
                                foreach (var secondary in new SkillQueueData(skill, characterManager, target, concealed, depth + 1).GetTargets())
                                {
                                    if (secondary == target) continue;
                                    var stacks = secondary.character.StatusEffects?.Where(s => s != null)
                                        .GroupBy(s => s.statusEffectId).ToDictionary(g => g.Key, g => (float)g.Sum(s => s.stack)) ?? new Dictionary<int, float>();
                                    float secondaryScore = ScoreAIAttack(skill, secondary, stacks, 0, concealed, concealPreference, out _,
                                        Mathf.Max(0f, skill.secondaryTargetDamageMultiplier));
                                    next.score += secondaryScore * (secondary.character.IsMine == actor.IsMine ? -1.2f : .8f);
                                }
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
            if (mark == null && actor.personality != Personality.Aggressive && GameManager.Instance.GetAllCharacters().Any(other =>
                other != null && other != characterManager && other.character != null &&
                other.character.IsMine == actor.IsMine && other.combatHandler != null &&
                other.combatHandler.lastAITargetId == plan.target.character.ID)) plan.score -= 5f;
        }
        var terrainBoard = SpawnPointManager.Instance;
        SpawnPointManager.TerrainPiece objectTarget = null;
        SkillDefinitionSO objectSkill = null;
        float objectScore = plans.Count > 0 ? Mathf.Max(0f, plans.Max(plan => plan.score)) : 0f;
        if (terrainBoard != null && !characterManager.isInMeleeCombat)
        foreach (var piece in terrainBoard.terrain)
        {
            var definition = terrainBoard.Definition(piece);
            if (definition == null || !definition.destructible || piece.lit ||
                (definition.hidePlacement && !piece.spottedByEnemies && piece.ownerIsAlly != actor.IsMine)) continue;
            bool explosive = piece.kind == SpawnPointManager.TerrainKind.Barrel || piece.kind == SpawnPointManager.TerrainKind.Crystal;
            if (!explosive && piece.ownerIsAlly == actor.IsMine &&
                (piece.kind == SpawnPointManager.TerrainKind.Nest || piece.kind == SpawnPointManager.TerrainKind.Altar)) continue;
            foreach (var skill in attacks)
            {
                if (skill.damageComponents == null) continue;
                var route = skill.isRangedSkill ? new List<int>() : terrainBoard.TerrainCells(piece)
                    .Select(cell => terrainBoard.FindPath(characterManager, characterManager.BattleCell, cell, Mathf.Max(1, skill.meleeTileRange), true))
                    .Where(path => path != null).OrderBy(path => path.Count).FirstOrDefault();
                if (route == null) continue;
                if (holdPosition && route.Count > 0) continue;
                int stamina = skill.staminaCost + skill.GetApproachStamina(route.Count, characterManager);
                if (stamina > actor.CurrentStamina || skill.mentalCost > actor.CurrentMentality) continue;
                int damage = skill.damageComponents.Where(c => c != null).Sum(c =>
                    CalculateComponentDamage(skill, c, c.damageMultiplier) * Mathf.Max(1, c.hitCount));
                if (damage <= 0) continue;
                float benefit = 0f;
                if (explosive)
                {
                    foreach (var blast in terrainBoard.BlastChain(piece))
                    {
                        var blastDefinition = terrainBoard.Definition(blast);
                        foreach (var unit in GameManager.Instance.GetAllCharacters())
                        {
                            if (unit?.character?.IsAlive != true ||
                                (unit.character.IsMine == blast.ownerIsAlly ? !blastDefinition.affectsAllies : !blastDefinition.affectsEnemies)) continue;
                            int cell = unit == characterManager && route.Count > 0 ? route[route.Count - 1] : unit.BattleCell;
                            if (!terrainBoard.TerrainAffectsCell(blast, cell)) continue;
                            float hit = blast.kind == SpawnPointManager.TerrainKind.Barrel
                                ? unit.character.FinalStats.MaxHp * blastDefinition.maxHealthDamage
                                : new DamageHandler().CalculateDamage(Mathf.RoundToInt(blast.power * blastDefinition.damageMultiplier),
                                    unit.character.FinalStats, blastDefinition.damageType, blastDefinition.damageAttribute);
                            float value = 100f * Mathf.Min(hit, unit.character.CurrentHp) / Mathf.Max(1, unit.character.FinalStats.MaxHp);
                            if (hit >= unit.character.CurrentHp) value += 18f;
                            benefit += value * (unit.character.IsMine == actor.IsMine ? -1.5f : 1f);
                        }
                    }
                    if (piece.kind == SpawnPointManager.TerrainKind.Barrel) benefit *= .65f;
                }
                else if (piece.kind == SpawnPointManager.TerrainKind.Nest)
                    benefit = 20f + 10f * Mathf.Max(0, definition.spawnLimit - piece.spawned);
                else if (piece.kind == SpawnPointManager.TerrainKind.Altar)
                    benefit = 15f + targets.Count * definition.enemyDamageBonus * 100f;
                else if (piece.kind == SpawnPointManager.TerrainKind.Cover)
                {
                    foreach (var ally in GameManager.Instance.GetAllCharacters())
                    {
                        if (ally?.character?.IsAlive != true || ally.character.IsMine != actor.IsMine ||
                            ally.combatHandler?.GetAvailableSkillDefinitions().Any(s => !s.isCounterSkill &&
                                s.deliveryType == SkillDeliveryType.Projectile && !s.ignoresTerrainCover) != true) continue;
                        foreach (var target in targets)
                        {
                            var line = terrainBoard.ProjectilePath(ally.BattleCell, target.BattleCell);
                            if (line.Count > 1 && terrainBoard.TerrainCells(piece).Contains(line[line.Count - 2]))
                                benefit += definition.coverReduction * 30f;
                        }
                    }
                }
                float valueScore = benefit * Mathf.Min(1f, (float)damage / Mathf.Max(1, piece.hp)) -
                    (stamina + skill.mentalCost) * 4f - route.Count(terrainBoard.IsHazardous) * 12f;
                if (valueScore > objectScore) { objectScore = valueScore; objectTarget = piece; objectSkill = skill; }
            }
        }
        if (objectTarget != null && terrainBoard.TryStrikeTerrain(characterManager, objectSkill, objectTarget.cell))
        {
            while (turn.FormationMoveInProgress) yield return null;
            if (turn.IsBattleInProgress && turn.IsAttackPhase && turn.currentCharacter == characterManager && actor.IsAlive)
                onTurnEnd?.Invoke();
            yield break;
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
        if (turn?.IsAttackPhase == true && turn.currentCharacter == characterManager &&
            characterManager.isPlayerTurn && characterManager.character.IsAlive &&
            MultiplayerSession.Instance?.IsBattleReplica != true) onTurnEnd?.Invoke();
    }

    private int ChooseAIPosition(List<SkillDefinitionSO> attacks, List<CharacterManager> enemies,
        out float[] positionValues, out bool hold, out CharacterManager mark)
    {
        var board = SpawnPointManager.Instance;
        var turn = TurnManager.Instance;
        var actor = characterManager.character;
        int start = characterManager.BattleCell;
        hold = false;
        mark = null;
        positionValues = null;
        if (board == null || !board.IsOpenCell(start)) return start;
        bool ranged = attacks.Count(s => s.isRangedSkill) * 2 >= attacks.Count;
        float caution = actor.personality == Personality.Cautious ? 1.4f : actor.personality == Personality.Aggressive ? .75f : 1f;
        var guardValue = new float[FormationUtility.CellCount];
        var crossing = new bool[FormationUtility.CellCount];
        var allies = GameManager.Instance.GetAllCharacters().Where(a => a?.combatHandler != null &&
            a.character?.IsAlive == true && a.character.IsMine == actor.IsMine && board.IsOpenCell(a.BattleCell))
            .OrderBy(a => a.BattleCell).ToList();
        var loadouts = allies.Concat(enemies).ToDictionary(a => a, a => a.combatHandler.GetAvailableSkillDefinitions()
            .Where(s => s.CanBeUsedBy(a.character)).ToList());
        var pressure = new Dictionary<CharacterManager, float>();
        var approachRoutes = new Dictionary<(CharacterManager unit, int from, int to, int reach), List<int>>();
        List<int> Approach(CharacterManager unit, int from, int to, int reach)
        {
            var key = (unit, from, to, range: Mathf.Max(1, reach));
            if (!approachRoutes.TryGetValue(key, out var route))
                approachRoutes[key] = route = board.FindPath(unit, from, to, key.range, true);
            return route;
        }
        foreach (var enemy in enemies)
        {
            float strongest = 0f;
            foreach (var skill in loadouts[enemy])
            {
                if (skill.isCounterSkill || skill.mentalCost > enemy.character.FinalStats.MaxMentality ||
                    skill.staminaCost > enemy.character.FinalStats.MaxStamina) continue;
                foreach (var ally in allies)
                {
                    float damage = enemy.combatHandler.EstimateAIDamage(skill, ally, 1f);
                    strongest = Mathf.Max(strongest, Mathf.Clamp01(damage / Mathf.Max(1, ally.character.CurrentHp)));
                }
            }
            pressure[enemy] = strongest;
        }
        var melee = allies.Where(a => loadouts[a].Count(s => !s.isCounterSkill && !s.isRangedSkill) >
            loadouts[a].Count(s => !s.isCounterSkill && s.isRangedSkill)).ToList();
        var offense = new Dictionary<(CharacterManager, CharacterManager), float>();
        foreach (var unit in melee)
        foreach (var enemy in enemies)
        {
            float bestDamage = 0f;
            foreach (var skill in loadouts[unit])
                if (!skill.isCounterSkill && skill.staminaCost <= unit.character.CurrentStamina &&
                    skill.mentalCost <= unit.character.CurrentMentality)
                    bestDamage = Mathf.Max(bestDamage, unit.combatHandler.EstimateAIDamage(skill, enemy, 1f));
            offense[(unit, enemy)] = 100f * Mathf.Min(bestDamage, enemy.character.CurrentHp) /
                Mathf.Max(1, enemy.character.FinalStats.MaxHp) +
                (bestDamage >= enemy.character.CurrentHp + enemy.character.PhysicalArmor + enemy.character.MagicalArmor ? 18f : 0f);
        }

        var escorts = new HashSet<CharacterManager>();
        foreach (var ward in allies.OrderBy(a => (float)a.character.CurrentHp / Mathf.Max(1, a.character.FinalStats.MaxHp)))
        {
            bool rangedWard = !melee.Contains(ward) && loadouts[ward].Any(s => !s.isCounterSkill && s.isRangedSkill);
            if (!rangedWard && ward == characterManager) continue;
            var coverage = new Dictionary<(CharacterManager guard, int cell), float>();
            var guardRoutes = new Dictionary<(CharacterManager guard, int cell), List<int>>();
            foreach (var enemy in enemies)
            {
                foreach (var threat in loadouts[enemy].Where(s => !s.isCounterSkill && s.allowAllyProtection &&
                    s.mentalCost <= enemy.character.FinalStats.MaxMentality && s.CanAimAt(enemy, ward)))
                {
                    var route = threat.isRangedSkill ? board.ProjectilePath(enemy.BattleCell, ward.BattleCell) :
                        Approach(enemy, enemy.BattleCell, ward.BattleCell, threat.meleeTileRange);
                    if (route == null || threat.staminaCost + (threat.isRangedSkill ? 0 : threat.GetApproachStamina(route.Count, enemy)) >
                        enemy.character.FinalStats.MaxStamina) continue;
                    var lanes = new List<int>();
                    foreach (int cell in route)
                    {
                        if (cell == ward.BattleCell) continue;
                        crossing[cell] = true;
                        if (!rangedWard || FormationUtility.Distance(cell, ward.BattleCell) > 2 || !board.IsOpenCell(cell)) continue;
                        lanes.Add(cell);
                    }
                    if (lanes.Count == 0) continue;
                    float damage = enemy.combatHandler.EstimateAIDamage(threat, ward, 1f);
                    float danger = Mathf.Clamp01(damage / Mathf.Max(1, ward.character.CurrentHp));
                    foreach (var guard in melee)
                    {
                        if (escorts.Contains(guard) || guard.character.IsSelfPreservationActive) continue;
                        foreach (var counter in loadouts[guard])
                        {
                            if (!counter.isCounterSkill || counter.isRangedSkill || counter.staminaCost > guard.character.CurrentStamina ||
                                counter.mentalCost > guard.character.CurrentMentality ||
                                !SkillCounterCalculator.CanUseCounterAgainst(threat, counter, true)) continue;
                            float chance = guard.combatHandler.GetCounterSuccessChancePreview(threat, enemy, ward, counter,
                                includeWatching: false) / 100f;
                            float power = SkillCounterCalculator.GetCounterSuccessEffectScale(
                                SkillCounterCalculator.GetCounterPowerRatio(enemy.character, guard.character, threat, counter));
                            float armor = guard.combatHandler.GetCounterArmorBasePower(guard.character, counter) * power;
                            if (counter.counterActionType == CounterActionType.Guard && threat.HasAttackEffect(AttackEffectType.Crush)) armor *= .5f;
                            float ability = chance * (.55f + .45f * Mathf.Clamp01(armor / Mathf.Max(1f, damage)));
                            float value = ability * (35f + 85f * danger) - 4f * counter.GetTotalResourceCost();
                            foreach (int cell in lanes)
                            {
                                var key = (guard, cell);
                                if (!guardRoutes.TryGetValue(key, out var path))
                                    guardRoutes[key] = path = board.FindPath(guard, guard.BattleCell, cell, 0, false);
                                int movement = Mathf.Max(1, guard.character.FinalSpecialStats.Movement);
                                if (path == null || (path.Count + movement - 1) / movement + counter.staminaCost > guard.character.CurrentStamina) continue;
                                float benefit = value * (FormationUtility.Distance(cell, ward.BattleCell) == 1 ? 1f : .75f);
                                if (!coverage.TryGetValue(key, out float old) || benefit > old) coverage[key] = benefit;
                            }
                        }
                    }
                }
            }
            CharacterManager escort = null;
            float bestMargin = 0f;
            foreach (var option in coverage)
            {
                var (guard, cell) = option.Key;
                var path = guardRoutes[option.Key];
                float attackValue = enemies.Max(e => offense[(guard, e)]);
                float margin = option.Value - attackValue - 5f - path.Count * 2f -
                    (board.IsHazardous(cell) ? 28f : 0f) - path.Count(board.IsHazardous) * 12f;
                if (margin > bestMargin) { bestMargin = margin; escort = guard; }
            }
            if (escort == null) continue;
            escorts.Add(escort);
            if (escort == characterManager)
                foreach (var option in coverage)
                    if (option.Key.guard == escort) guardValue[option.Key.cell] = option.Value;
        }

        var markers = melee.Where(a => !escorts.Contains(a)).ToList();
        var unmarked = enemies.OrderBy(e => e.BattleCell).ToList();
        var pairScores = new Dictionary<(CharacterManager, CharacterManager), float>();
        foreach (var unit in markers)
        foreach (var enemy in enemies)
        {
            var path = Approach(unit, unit.BattleCell, enemy.BattleCell, 1);
            if (path == null) continue;
            int covered = allies.Count(a => a != unit && board.IsInMeleeRange(a.BattleCell, enemy.BattleCell, 1));
            pairScores[(unit, enemy)] = Mathf.Min(45f, offense[(unit, enemy)]) * .35f - path.Count * 4f -
                path.Count(board.IsHazardous) * 8f - covered * 5f +
                pressure[enemy] * (allies.Count < enemies.Count ? 22f : 9f);
        }
        while (markers.Count > 0 && unmarked.Count > 0)
        {
            CharacterManager marker = null, opponent = null;
            float bestMatch = float.NegativeInfinity;
            foreach (var unit in markers)
            foreach (var enemy in unmarked)
            {
                if (pairScores.TryGetValue((unit, enemy), out float fit) && fit > bestMatch)
                { bestMatch = fit; marker = unit; opponent = enemy; }
            }
            if (marker == null) break;
            if (marker == characterManager) { mark = opponent; break; }
            markers.Remove(marker);
            unmarked.Remove(opponent);
        }

        var damageScores = new Dictionary<(SkillDefinitionSO, CharacterManager), float>();
        foreach (var target in enemies)
        foreach (var skill in attacks)
        {
            var stacks = target.character.StatusEffects?.Where(s => s != null).GroupBy(s => s.statusEffectId)
                .ToDictionary(g => g.Key, g => (float)g.Sum(s => s.stack)) ?? new Dictionary<int, float>();
            damageScores[(skill, target)] = ScoreAIAttack(skill, target, stacks, 0, false, 0f, out _);
        }

        var exploding = new HashSet<SpawnPointManager.TerrainPiece>();
        foreach (var barrel in board.terrain.Where(p => p.kind == SpawnPointManager.TerrainKind.Barrel && p.lit))
            foreach (var blast in board.BlastChain(barrel)) exploding.Add(blast);
        positionValues = new float[FormationUtility.CellCount];
        for (int c = 0; c < positionValues.Length; c++)
        {
            int distance = enemies.Min(e => FormationUtility.Distance(c, e.BattleCell));
            float spacing = ranged ? Mathf.Min(distance, 3) * 5f * caution : -distance * 6f;
            if (mark != null) spacing -= Mathf.Min(6, FormationUtility.Distance(c, mark.BattleCell)) * 2.5f;
            positionValues[c] = spacing + guardValue[c] + (crossing[c] ? 3f : 0f) -
                (board.IsHazardous(c) ? 28f * caution : 0f);
            float blastDamage = 0f;
            foreach (var blast in exploding)
                if (board.TerrainAffectsCell(blast, c))
                {
                    var definition = board.Definition(blast);
                    if (actor.IsMine == blast.ownerIsAlly ? definition.affectsAllies : definition.affectsEnemies)
                        blastDamage += actor.FinalStats.MaxHp * definition.maxHealthDamage;
                }
            positionValues[c] -= blastDamage / Mathf.Max(1, actor.CurrentHp) * 60f * caution;
            if (blastDamage >= actor.CurrentHp) positionValues[c] -= 100f;
            foreach (var enemy in enemies)
            {
                if (!loadouts[enemy].Any(s => !s.isCounterSkill && s.deliveryType == SkillDeliveryType.Projectile && !s.ignoresTerrainCover)) continue;
                var path = board.ProjectilePath(enemy.BattleCell, c);
                if (path.Count < 2) continue;
                var cover = board.terrain.Find(p => p.kind == SpawnPointManager.TerrainKind.Cover && board.TerrainCells(p).Contains(path[path.Count - 2]));
                if (cover != null) positionValues[c] += board.Definition(cover).coverReduction * (8f + 16f * pressure[enemy]) * caution;
            }
        }
        int bestCell = start;
        float best = float.NegativeInfinity;
        for (int i = -1; i < FormationUtility.CellCount; i++)
        {
            int cell = i < 0 ? start : i;
            if (i >= 0 && (cell == start || !turn.CanMoveFormation(characterManager, cell))) continue;
            var move = board.FindPath(characterManager, start, cell, 0, false);
            if (move == null) continue;
            int cost = turn.FormationCost(characterManager, move);
            float travel = cost * 4f + move.Count * .5f + move.Count(board.IsHazardous) * 12f * caution;
            if (!ranged && move.Any(c => crossing[c])) travel -= 1f;
            float score = positionValues[cell] - travel;
            bool holdHere = true;
            foreach (var target in enemies)
            foreach (var skill in attacks)
            {
                if (skill.mentalCost > actor.CurrentMentality || skill.staminaCost + cost > actor.CurrentStamina) continue;
                var route = skill.isRangedSkill ? null : Approach(characterManager, cell, target.BattleCell, skill.meleeTileRange);
                if (!skill.isRangedSkill && route == null) continue;
                int approach = skill.GetApproachStamina(route?.Count ?? 0, characterManager);
                if (skill.staminaCost + cost + approach > actor.CurrentStamina) continue;
                int end = route?.Count > 0 ? route[route.Count - 1] : cell;
                float value = damageScores[(skill, target)];
                if (skill.targetArea != SkillTargetArea.Single)
                {
                    value = 0f;
                    bool hits = false;
                    foreach (var victim in enemies)
                        if (skill.CoversBattleCell(target.BattleCell, victim.BattleCell, victim.character.IsMine, cell))
                        {
                            hits = true;
                            value += damageScores[(skill, victim)] * (victim == target ? 1f : skill.secondaryTargetDamageMultiplier * .8f);
                        }
                    if ((skill.affectedFactions & (SkillTargetFaction.Ally | SkillTargetFaction.Self)) != 0)
                        foreach (var friend in GameManager.Instance.GetAllCharacters())
                            if (friend?.character?.IsAlive == true && friend.character.IsMine == actor.IsMine &&
                                skill.CanAffect(characterManager, friend) &&
                                skill.CoversBattleCell(target.BattleCell, friend == characterManager ? cell : friend.BattleCell, friend.character.IsMine, cell))
                                value -= EstimateAIDamage(skill, friend, skill.secondaryTargetDamageMultiplier) * 1.2f;
                    if (!hits) continue;
                }
                float onRoute = route?.Any(step => crossing[step]) == true ? 2f : 0f;
                float attackScore = 18f + value + (target == mark ? 10f : 0f) + positionValues[end] + onRoute - travel - approach * 4f -
                    (route?.Count(board.IsHazardous) ?? 0) * 12f * caution;
                if (attackScore >= score) { score = attackScore; holdHere = false; }
            }
            if (score > best) { best = score; bestCell = cell; hold = holdHere; }
        }
        return bestCell;
    }

    private float EstimateAIDamage(SkillDefinitionSO skill, CharacterManager target, float areaDamageMultiplier)
    {
        CharacterData actor = characterManager.character;
        CharacterData defender = target.character;
        float damage = 0f;
        var damageHandler = new DamageHandler();
        foreach (var component in skill.damageComponents)
            if (component != null)
                damage += damageHandler.CalculateDamage(CalculateComponentDamage(skill, component,
                    component.damageMultiplier * areaDamageMultiplier * (skill.ShouldUseOffHand(actor) ? 0.9f : 1f)),
                    defender.FinalStats, component.damageType, component.attribute) * Mathf.Max(1, component.hitCount);
        return damage;
    }

    private float ScoreAIAttack(SkillDefinitionSO skill, CharacterManager target,
        Dictionary<int, float> projectedStacks, float previousDamage, bool concealed,
        float concealPreference, out float expectedDamage, float areaDamageMultiplier = 1f)
    {
        CharacterData actor = characterManager.character;
        CharacterData defender = target.character;
        float damage = EstimateAIDamage(skill, target, areaDamageMultiplier);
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
            if (definition.effectType == StatusEffectType.Knockback && SpawnPointManager.Instance is SpawnPointManager board)
            {
                int from = characterManager.BattleCell;
                var route = skill.isRangedSkill ? null : board.FindPath(characterManager, from, target.BattleCell, Mathf.Max(1, skill.meleeTileRange), true);
                if (route?.Count > 0) from = route[route.Count - 1];
                bool moves = board.TryKnockbackCell(from, target, out int destination, out bool collision, out var struck);
                float benefit = collision ? 7f : 0f;
                if (struck != null) benefit += struck.character.IsMine == actor.IsMine ? -12f : 7f;
                if (moves)
                    foreach (var hazard in board.terrain)
                    {
                        var trap = board.Definition(hazard);
                        if (trap == null || (actor.IsMine ? trap.hidePlacement && !hazard.identified :
                            trap.hidePlacement && !string.IsNullOrEmpty(hazard.installerId) && !hazard.spottedByEnemies)) continue;
                        if (defender.IsMine == hazard.ownerIsAlly ? !trap.affectsAllies : !trap.affectsEnemies) continue;
                        if ((hazard.kind == SpawnPointManager.TerrainKind.Barrel && hazard.lit && board.TerrainAffectsCell(hazard, destination)) ||
                            ((hazard.kind == SpawnPointManager.TerrainKind.Snare || hazard.kind == SpawnPointManager.TerrainKind.Spikes) &&
                             board.TerrainCells(hazard).Contains(destination))) benefit += 16f;
                    }
                score += benefit * chance * statusWeight;
                continue;
            }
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

    internal bool PrefersRangedAttacks()
    {
        var attacks = GetAvailableSkillDefinitions().Where(s => !s.isCounterSkill && s.CanBeUsedBy(characterManager.character)).ToList();
        return attacks.Count > 0 && attacks.Count(s => s.isRangedSkill) * 2 >= attacks.Count;
    }

    internal List<SkillDefinitionSO> GetAvailableSkillDefinitions()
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
