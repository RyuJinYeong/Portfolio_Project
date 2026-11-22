using System;
using System.Collections.Generic;
using System.Linq;

[Serializable]
public class SkillQueueData
{
    public SkillDefinitionSO skill;
    public CharacterManager user;
    public CharacterManager target;
    [NonSerialized] public CharacterManager interceptedTarget;

    public bool isConcealed;
    public bool concealResolved;
    public RevealLevel revealLevel;

    public int order;
    public bool resourcesConsumed;
    public int paidStaminaCost = -1;
    public int paidMentalCost = -1;

    // 대응 큐에서 어떤 공격을 자동으로 상대하는지 추적한다.
    public SkillDefinitionSO incomingSkill;
    public CharacterManager protectedTarget;
    public int incomingOrder;
    public bool targetFront;
    public int targetLane = -1;
    public int targetCell = -1;
    public int aimSourceCell = -1;
    public int aimForwardX, aimForwardY = 1;
    public int approachCost;
    public List<int> approachPath;
    public int responseCell = -1;
    public bool pursuit;
    [NonSerialized] internal List<CharacterManager> impactTargets;
    [NonSerialized] internal Dictionary<CharacterManager, int> impactCells;

    internal static List<int> PreviewRoute(CharacterManager source, SkillDefinitionSO skill, int destination,
        SkillQueueData entry = null)
    {
        var board = SpawnPointManager.Instance;
        if (board == null || source == null || skill == null) return null;
        if (skill.isRangedSkill) return board.ProjectilePath(source.BattleCell, destination);
        if (entry?.approachPath != null && BattlePresentationDirector.Instance?.IsPresenting == true) return entry.approachPath;

        int start = source.BattleCell;
        if (source.combatHandler != null && BattlePresentationDirector.Instance?.IsPresenting != true)
        {
            foreach (var earlier in source.GetSkillQueue())
            {
                if (earlier == null) continue;
                if (entry != null && earlier.order >= entry.order) break;
                if (earlier.skill == null || earlier.skill.isRangedSkill || earlier.target == null) continue;
                var path = board.FindPath(source, start, earlier.target.BattleCell,
                    UnityEngine.Mathf.Max(1, earlier.skill.meleeTileRange), true);
                if (path == null) return null;
                if (path.Count > 0) start = path[path.Count - 1];
            }
        }
        return board.FindPath(source, start, destination, UnityEngine.Mathf.Max(1, skill.meleeTileRange), true);
    }

    public bool Affects(CharacterManager candidate)
    {
        if (candidate?.character == null || !candidate.character.IsAlive || skill == null || user == null) return false;
        if (skill.isCounterSkill) return candidate == target;
        if (!skill.CanAffect(user, candidate)) return false;
        if (skill.aimType == SkillAimType.Character && skill.targetArea == SkillTargetArea.Single) return candidate == target;
        return skill.CoversBattleCell(targetCell >= 0 ? targetCell : target?.BattleCell ?? -1, candidate.BattleCell,
            target?.character?.IsMine ?? false, aimSourceCell >= 0 ? aimSourceCell : user.BattleCell, new UnityEngine.Vector2Int(aimForwardX, aimForwardY));
    }

    public bool CanProtect(CharacterManager protector, CharacterManager victim)
    {
        return user?.character != null && victim?.character != null &&
            user.character.IsMine != victim.character.IsMine &&
            Affects(victim) && skill.allowedCounters != SkillCounterKinds.None &&
            (protector == victim ? skill.allowSelfCounter : skill.allowAllyProtection && skill.deliveryType != SkillDeliveryType.Ground);
    }

    internal bool CrossesProtection(CharacterManager recipient, CharacterManager ward, int cell)
    {
        if (skill == null || skill.deliveryType == SkillDeliveryType.Ground || !skill.allowAllyProtection ||
            recipient?.character == null || user?.character == null || recipient.character.IsMine == user.character.IsMine) return false;
        if (skill.deliveryType != SkillDeliveryType.Projectile || cell < 0) return recipient == ward;
        int destination = impactCells != null && impactCells.TryGetValue(recipient, out int at) ? at : recipient.BattleCell;
        return SpawnPointManager.Instance?.ProjectilePath(user.BattleCell, destination)?.Contains(cell) == true;
    }

    public List<CharacterManager> GetTargets()
    {
        if (skill == null || (target == null && skill.aimType != SkillAimType.Tile)) return new List<CharacterManager>();
        if (skill.isCounterSkill || (skill.targetArea == SkillTargetArea.Single && skill.aimType == SkillAimType.Character))
            return Affects(target) ? new List<CharacterManager> { target } : new List<CharacterManager>();
        return GameManager.Instance?.GetAllCharacters()?.Where(Affects)
            .OrderBy(c => c == target ? 0 : 1).ThenBy(c => c.isFront ? 0 : 1).ThenBy(c => c.formationLane).ToList()
            ?? new List<CharacterManager>();
    }

    public SkillQueueData(
        SkillDefinitionSO skill,
        CharacterManager user,
        CharacterManager target,
        bool isConcealed,
        int order,
        bool resourcesConsumed = false)
    {
        this.skill = skill;
        this.user = user;
        this.target = target;
        targetFront = target != null && target.isFront;
        targetLane = target != null ? target.formationLane : -1;
        targetCell = target != null ? target.BattleCell : -1;
        aimSourceCell = user != null ? user.BattleCell : -1;
        var board = SpawnPointManager.Instance;
        if (user != null && board != null && board.TryCellPosition(0, out var origin) &&
            board.TryCellPosition(1, out var across) && board.TryCellPosition(FormationUtility.LaneCount, out var along))
        {
            float x = UnityEngine.Vector3.Dot(user.transform.forward, (across - origin).normalized);
            float y = UnityEngine.Vector3.Dot(user.transform.forward, (along - origin).normalized);
            aimForwardX = UnityEngine.Mathf.Abs(x) > UnityEngine.Mathf.Abs(y) ? (x >= 0 ? 1 : -1) : 0;
            aimForwardY = aimForwardX != 0 ? 0 : (y >= 0 ? 1 : -1);
        }
        this.isConcealed = isConcealed;
        this.concealResolved = false;
        this.revealLevel = RevealLevel.None;
        this.order = order;
        this.resourcesConsumed = resourcesConsumed;
    }
}
