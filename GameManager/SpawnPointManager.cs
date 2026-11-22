using UnityEngine;
using System.Collections.Generic;

public partial class SpawnPointManager : MonoBehaviour
{
    public static SpawnPointManager Instance { get; private set; }

    public Transform[] allyFrontRowSpawnPoints;
    public Transform[] allyBackRowSpawnPoints;
    public Transform[] enemyFrontRowSpawnPoints;
    public Transform[] enemyBackRowSpawnPoints;

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            if (GetComponent<BattlePresentationDirector>() == null)
                gameObject.AddComponent<BattlePresentationDirector>();

            DontDestroyOnLoad(gameObject);
        }
        else
        {
            Destroy(gameObject);
        }
    }

    public Transform[] GetAllySpawnPoints(int frontCount, int backCount)
    {
        List<Transform> spawnPoints = new List<Transform>();
        List<int> frontPositions = GetPositions(frontCount);
        List<int> backPositions = GetPositions(backCount);

        foreach (int pos in frontPositions)
        {
            spawnPoints.Add(allyFrontRowSpawnPoints[pos]);
        }
        foreach (int pos in backPositions)
        {
            spawnPoints.Add(allyBackRowSpawnPoints[pos]);
        }
        return spawnPoints.ToArray();
    }

    public Transform[] GetEnemySpawnPoints(int frontCount, int backCount)
    {
        List<Transform> spawnPoints = new List<Transform>();
        List<int> frontPositions = GetPositions(frontCount);
        List<int> backPositions = GetPositions(backCount);

        foreach (int pos in frontPositions)
        {
            spawnPoints.Add(enemyFrontRowSpawnPoints[pos]);
        }
        foreach (int pos in backPositions)
        {
            spawnPoints.Add(enemyBackRowSpawnPoints[pos]);
        }
        return spawnPoints.ToArray();
    }

    public Transform GetFormationSpawnPoint(bool ally, bool front, int lane)
    {
        var points = ally ? (front ? allyFrontRowSpawnPoints : allyBackRowSpawnPoints)
            : (front ? enemyFrontRowSpawnPoints : enemyBackRowSpawnPoints);
        return points != null && lane >= 0 && lane < points.Length ? points[lane] : null;
    }

    [SerializeField] private int[] blockedBattleCells = new int[0];
    [SerializeField, Tooltip("AI가 통과 또는 정착을 기피하는 위험 칸 (0~31)")]
    private int[] hazardousBattleCells = new int[0];

    internal bool IsHazardous(int cell) => System.Array.IndexOf(hazardousBattleCells, cell) >= 0 ||
        terrain.Exists(p => p.cell == cell && IsFloor(p.kind) && (string.IsNullOrEmpty(p.installerId) || Definition(p)?.hidePlacement != true || p.spottedByEnemies)) ||
        terrain.Exists(p => p.kind == TerrainKind.Barrel && p.lit && BlastChain(p).Exists(blast => TerrainAffectsCell(blast, cell)));

    public bool IsOpenCell(int cell) => cell >= 0 && cell < FormationUtility.CellCount &&
        System.Array.IndexOf(blockedBattleCells, cell) < 0 && !BlocksMovement(cell);

    public bool IsOccupied(int cell, CharacterManager except)
    {
        var units = GameManager.Instance?.GetAllCharacters();
        if (units == null) return false;
        foreach (var other in units)
            if (other != null && other != except && other.character?.IsAlive == true && other.BattleCell == cell)
                return true;
        return false;
    }

    public bool TryCellPosition(int cell, out Vector3 position)
    {
        position = default;
        if (cell < 0 || cell >= FormationUtility.CellCount) return false;
        int lane = cell % FormationUtility.LaneCount;
        int depth = cell / FormationUtility.LaneCount;
        var a = GetFormationSpawnPoint(true, false, lane);
        var b = GetFormationSpawnPoint(false, false, lane);
        if (!a || !b) return false;
        position = Vector3.Lerp(a.position, b.position, depth / (FormationUtility.Depth - 1f));
        return true;
    }

    internal bool PlaceBattleTile(RectTransform tile, int cell)
    {
        if (!TryCellPosition(cell, out var center) ||
            !TryCellPosition(0, out var origin) ||
            !TryCellPosition(1, out var laneNext) ||
            !TryCellPosition(FormationUtility.LaneCount, out var depthNext)) return false;

        Vector3 laneStep = laneNext - origin;
        Vector3 depthStep = depthNext - origin;
        Vector3 normal = Vector3.Cross(laneStep, depthStep).normalized;
        if (normal.sqrMagnitude < .5f) return false;
        if (Vector3.Dot(normal, transform.up) < 0f) normal = -normal;
        tile.SetPositionAndRotation(center + normal * .055f, Quaternion.LookRotation(-normal, depthStep));
        tile.sizeDelta = new Vector2(laneStep.magnitude, depthStep.magnitude) * .85f;
        return true;
    }

    internal bool TryKnockbackCell(int source, CharacterManager target, out int destination, out bool collision, out CharacterManager collidedUnit)
    {
        destination = -1;
        collision = false;
        collidedUnit = null;
        if (target == null || source < 0 || source >= FormationUtility.CellCount || target.BattleCell < 0 || target.BattleCell >= FormationUtility.CellCount ||
            source == target.BattleCell) return false;
        int lane = target.BattleCell % FormationUtility.LaneCount;
        int depth = target.BattleCell / FormationUtility.LaneCount;
        int dx = System.Math.Sign(lane - source % FormationUtility.LaneCount);
        int dy = System.Math.Sign(depth - source / FormationUtility.LaneCount);
        int nextLane = lane + dx, nextDepth = depth + dy;
        if (nextLane < 0 || nextLane >= FormationUtility.LaneCount || nextDepth < 0 || nextDepth >= FormationUtility.Depth)
        { collision = true; return false; }
        int cell = nextDepth * FormationUtility.LaneCount + nextLane;
        if (!IsOpenCell(cell) || (dx != 0 && dy != 0 && !IsOpenCell(depth * FormationUtility.LaneCount + nextLane) &&
            !IsOpenCell(nextDepth * FormationUtility.LaneCount + lane)))
        { collision = true; return false; }
        collidedUnit = GameManager.Instance?.GetAllCharacters()?.Find(u => u != null && u != target &&
            u.character?.IsAlive == true && u.BattleCell == cell);
        if (collidedUnit != null) { collision = true; return false; }
        destination = cell;
        return true;
    }

    internal bool IsInMeleeRange(int from, int target, int reach)
    {
        if (!IsOpenCell(from) || (!IsOpenCell(target) && !BlocksMovement(target)) || from == target || reach < 1) return false;
        if (FormationUtility.Distance(from, target) <= reach) return true;
        if (reach != 1 || System.Math.Abs(from / FormationUtility.LaneCount - target / FormationUtility.LaneCount) != 1 ||
            System.Math.Abs(from % FormationUtility.LaneCount - target % FormationUtility.LaneCount) != 1) return false;
        return IsOpenCell(from / FormationUtility.LaneCount * FormationUtility.LaneCount + target % FormationUtility.LaneCount) ||
            IsOpenCell(target / FormationUtility.LaneCount * FormationUtility.LaneCount + from % FormationUtility.LaneCount);
    }

    public List<int> FindPath(CharacterManager actor, int start, int target, int reach, bool approach)
    {
        if (!IsOpenCell(start) || (!IsOpenCell(target) && !(approach && reach > 0 && BlocksMovement(target)))) return null;
        bool InRange(int cell) => approach && reach > 0 ? IsInMeleeRange(cell, target, reach) :
            FormationUtility.Distance(cell, target) <= reach;
        if (InRange(start) && !IsOccupied(start, actor)) return new List<int>();
        var previous = new int[FormationUtility.CellCount];
        var distances = new int[FormationUtility.CellCount];
        var penalties = new int[FormationUtility.CellCount];
        bool avoidHazards = (hazardousBattleCells.Length > 0 || terrain.Count > 0) && actor?.character != null && actor.character.Type != CharacterType.Character;
        System.Array.Fill(previous, -1);
        var open = new Queue<int>();
        previous[start] = start;
        open.Enqueue(start);
        int end = -1;
        int shortest = int.MaxValue;
        while (open.Count > 0)
        {
            int cell = open.Dequeue();
            if (distances[cell] > shortest) break;
            bool occupied = IsOccupied(cell, actor);
            if (cell != start && !occupied && InRange(cell))
            {
                if (end < 0 || penalties[cell] < penalties[end]) end = cell;
                shortest = distances[cell];
            }
            if (distances[cell] >= shortest) continue;
            foreach (int step in NeighbourSteps)
            {
                int next = cell + step;
                if (!IsOpenCell(next) || FormationUtility.Distance(cell, next) != 1 ||
                    (approach ? next == target && reach > 0 : IsOccupied(next, actor))) continue;
                int penalty = penalties[cell] + (avoidHazards && IsHazardous(next) ? FormationUtility.CellCount : 0) +
                    (approach && IsOccupied(next, actor) ? 1 : 0);
                if (previous[next] >= 0)
                {
                    if (distances[next] == distances[cell] + 1 && penalty < penalties[next])
                    {
                        previous[next] = cell;
                        penalties[next] = penalty;
                    }
                    continue;
                }
                penalties[next] = penalty;
                previous[next] = cell;
                distances[next] = distances[cell] + 1;
                open.Enqueue(next);
            }
        }
        if (end < 0) return null;
        var path = new List<int>();
        for (int cell = end; cell != start; cell = previous[cell]) path.Add(cell);
        path.Reverse();
        return path;
    }

    internal List<int> SettlementPath(CharacterManager actor, int start, int recipient, int original,
        List<int> approach, bool preview = false)
    {
        if (!IsOpenCell(start) || recipient < 0) return null;
        if (!IsOccupied(start, actor))
            return new List<int>();
        var previous = new int[FormationUtility.CellCount];
        var distance = new int[previous.Length];
        System.Array.Fill(previous, -1);
        var open = new Queue<int>();
        open.Enqueue(start);
        previous[start] = start;
        int best = -1;
        var bestScore = (int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue);
        while (open.Count > 0)
        {
            int cell = open.Dequeue();
            if (cell != recipient && !IsOccupied(cell, actor))
            {
                bool onApproach = cell == start || approach?.Contains(cell) == true ||
                    (preview && cell == actor.BattleCell);
                var score = (FormationUtility.Distance(cell, recipient), onApproach ? 0 : 1,
                    distance[cell], original >= 0 ? FormationUtility.Distance(cell, original) : 0, cell);
                if (score.CompareTo(bestScore) < 0) { best = cell; bestScore = score; }
            }
            foreach (int step in NeighbourSteps)
            {
                int next = cell + step;
                if (!IsOpenCell(next) || previous[next] >= 0 || FormationUtility.Distance(cell, next) != 1 ||
                    next == recipient) continue;
                previous[next] = cell;
                distance[next] = distance[cell] + 1;
                open.Enqueue(next);
            }
        }
        if (best < 0) return null;
        var route = new List<int>(distance[best]);
        for (int cell = best; cell != start; cell = previous[cell]) route.Add(cell);
        route.Reverse();
        return route;
    }

    public List<int> ProjectilePath(int start, int end)
    {
        var cells = new List<int>();
        if (start < 0 || end < 0 || start >= FormationUtility.CellCount || end >= FormationUtility.CellCount) return cells;
        int x = start % FormationUtility.LaneCount, y = start / FormationUtility.LaneCount;
        int tx = end % FormationUtility.LaneCount, ty = end / FormationUtility.LaneCount;
        int dx = Mathf.Abs(tx - x), dy = Mathf.Abs(ty - y), error = dx - dy;
        while (x != tx || y != ty)
        {
            int twice = error * 2;
            if (twice > -dy) { error -= dy; x += x < tx ? 1 : -1; }
            if (twice < dx) { error += dx; y += y < ty ? 1 : -1; }
            cells.Add(y * FormationUtility.LaneCount + x);
        }
        return cells;
    }

    internal List<int> BodyguardPath(CharacterManager guard, int start, CharacterManager ward, SkillQueueData attack)
    {
        if (guard == null || ward == null || attack?.skill == null) return null;
        int center = attack.skill.targetArea != SkillTargetArea.Single && attack.targetCell >= 0
            ? attack.targetCell : attack.target.BattleCell;
        var attackPath = SkillQueueData.PreviewRoute(attack.user, attack.skill, center, attack);
        if (attackPath == null) return null;
        for (int i = attackPath.Count - 1; i >= 0; i--)
        {
            int cell = attackPath[i];
            if (FormationUtility.Distance(cell, ward.BattleCell) != 1 || IsOccupied(cell, guard)) continue;
            var path = FindPath(guard, start, cell, 0, false);
            if (path == null) continue;
            float available = (i + 1) * Mathf.Max(1, guard.character.FinalStats.Speed) /
                (float)Mathf.Max(1, attack.user.character.FinalStats.Speed) / (attack.skill.isRangedSkill ? 2f : 1f);
            if (path.Count < available) return path;
        }
        return null;
    }

    private static readonly int[] NeighbourSteps = { FormationUtility.LaneCount, -FormationUtility.LaneCount, 1, -1 };

    public int GetFormationLane(Transform point)
    {
        foreach (var row in new[] { allyFrontRowSpawnPoints, allyBackRowSpawnPoints, enemyFrontRowSpawnPoints, enemyBackRowSpawnPoints })
        {
            int index = row == null ? -1 : System.Array.IndexOf(row, point);
            if (index >= 0) return index;
        }
        return -1;
    }

    private List<int> GetPositions(int count)
    {
        var positions = new List<int>();
        for (int i = 0; i < count && i < FormationUtility.LaneCount; i++)
            positions.Add(FormationUtility.DefaultLaneOrder[i]);
        positions.Sort();
        return positions;
    }
}
