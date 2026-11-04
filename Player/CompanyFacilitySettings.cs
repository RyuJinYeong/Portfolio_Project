using System;
using UnityEngine;

public enum CompanyFacilityType { Storage, Quarters, QuestOffice, Recruitment, Dispatch, SupplyPouch }

[CreateAssetMenu(menuName = "LL/Company Facilities")]
public class CompanyFacilitySettings : ScriptableObject
{
    [Serializable]
    public class Level
    {
        [Min(0)] public int goldCost;
        public int materialUid;
        [Min(0)] public int materialCount;
        [Min(1)] public int capacity;
        [Min(0)] public int reservationLimit;
        [Range(0, 30)] public int discountPercent;
    }

    [Serializable]
    public class Facility
    {
        public string title;
        [TextArea] public string description;
        public Level[] levels;
    }

    public Facility[] facilities;
    [Min(0)] public int supplyUnitPrice = 5;

    public int CalculateSupplyRefillCost(int remaining, int capacity)
    {
        long missing = Mathf.Max(0, capacity) - Mathf.Clamp(remaining, 0, Mathf.Max(0, capacity));
        return (int)Math.Min(int.MaxValue, missing * Mathf.Max(0, supplyUnitPrice));
    }
    private static CompanyFacilitySettings current;
    public static CompanyFacilitySettings Current => current != null
        ? current : current = Resources.Load<CompanyFacilitySettings>("CompanyFacilities");

    public Level GetLevel(CompanyFacilityType type, int level)
    {
        Level[] levels = facilities[(int)type].levels;
        return levels[Mathf.Clamp(level - 1, 0, levels.Length - 1)];
    }
}
