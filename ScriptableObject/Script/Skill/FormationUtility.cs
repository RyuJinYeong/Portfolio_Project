public enum FormationRow
{
    Front,
    Back
}

public enum SkillTargetArea
{
    Single = 0,
    Adjacent = 1,
    Pierce = 2,
    CustomRelative = 5
}

public static class FormationUtility
{
    public const int LaneCount = 4;
    public const int Depth = 8;
    public const int CellCount = Depth * LaneCount;

    public static int Distance(int a, int b) => System.Math.Abs(a / LaneCount - b / LaneCount) +
        System.Math.Abs(a % LaneCount - b % LaneCount);

    public static int StartCell(bool ally, bool front, int lane) =>
        lane < 0 || lane >= LaneCount ? -1 : (ally ? (front ? 1 : 0) : (front ? 6 : 7)) * LaneCount + lane;
    public static readonly int[] DefaultLaneOrder = { 1, 2, 0, 3 };

    public static bool IsSkillAreaCell(SkillTargetArea area, bool targetFront, int targetLane, bool front, int lane)
    {
        if (targetLane < 0 || targetLane >= LaneCount || lane < 0 || lane >= LaneCount) return false;
        switch (area)
        {
            case SkillTargetArea.Adjacent:
                return front == targetFront && UnityEngine.Mathf.Abs(lane - targetLane) <= 1;
            case SkillTargetArea.Pierce:
                return targetFront && lane == targetLane;
            default:
                return front == targetFront && lane == targetLane;
        }
    }

    public static int GetCounterStaminaCost(SkillDefinitionSO skill, CharacterManager protector, CharacterManager target)
    {
        return skill != null ? skill.staminaCost : 0;
    }

    public static int GetProtectionApproachCost(CharacterManager protector, CharacterManager target)
    {
        if (protector == null || target == null || protector == target) return 0;
        var board = SpawnPointManager.Instance;
        if (board == null) return 0;
        var path = board.FindPath(protector, protector.BattleCell, target.BattleCell, 1, true);
        int movement = UnityEngine.Mathf.Max(1, protector.character.FinalSpecialStats.Movement);
        return path == null ? int.MaxValue / 4 : (path.Count + (protector.BattleCell == target.BattleCell ? 0 : 1) + movement - 1) / movement;
    }

    public static int GetProtectionFormationBonus(CharacterManager protector, CharacterManager target)
    {
        return 0;
    }

    public static int GetProtectionFormationBonus(FormationRow protectorRow, FormationRow targetRow)
    {
        if (protectorRow == FormationRow.Front && targetRow == FormationRow.Back)
            return 15;

        if (protectorRow == FormationRow.Front && targetRow == FormationRow.Front)
            return 5;

        if (protectorRow == FormationRow.Back && targetRow == FormationRow.Front)
            return -15;

        return 0;
    }
}
