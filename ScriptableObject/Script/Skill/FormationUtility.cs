public enum FormationRow
{
    Front,
    Back
}

public static class FormationUtility
{
    public const int LaneCount = 4;
    public static readonly int[] DefaultLaneOrder = { 1, 2, 0, 3 };

    public static int GetCounterStaminaCost(SkillDefinitionSO skill, CharacterManager protector, CharacterManager target)
    {
        return skill != null ? skill.staminaCost : 0;
    }

    public static int GetProtectionApproachCost(CharacterManager protector, CharacterManager target)
    {
        if (protector == null || target == null || protector == target) return 0;
        if (protector.formationLane < 0 || target.formationLane < 0 ||
            protector.formationLane >= LaneCount || target.formationLane >= LaneCount) return 1;
        return 1 + UnityEngine.Mathf.Min(2, UnityEngine.Mathf.Abs(protector.formationLane - target.formationLane));
    }

    public static int GetProtectionFormationBonus(CharacterManager protector, CharacterManager target)
    {
        if (protector == null || target == null) return 0;
        if (protector.isFront && !target.isFront)
            return protector.formationLane >= 0 && protector.formationLane == target.formationLane ? 5 : 0;
        return GetProtectionFormationBonus(protector.isFront ? FormationRow.Front : FormationRow.Back,
            target.isFront ? FormationRow.Front : FormationRow.Back);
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
