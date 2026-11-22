using System.Collections.Generic;
using Jorjouto.AnimComposerSystem;
using UnityEngine;

[CreateAssetMenu(menuName = "GameData/Monster Base")]
public class MonsterBaseSO : ScriptableObject
{
    public int id;
    public string monsterName;

    [TextArea]
    public string description;

    [Header("Visual")]
    public GameObject modelPrefab;
    public ScriptableObject_AnimComposer guardComposer;
    public ScriptableObject_AnimComposer evadeComposer;
    [Min(0f)] public float movementSpeedAtUnitScale;
    [Min(0.1f)] public float movementAnimationSpeed = 1.5f;

    [Header("Stage Tags")]
    public List<string> tags = new();

    [Header("Base Stats")]
    public CharacterStats baseStats = new CharacterStats();
    public CharacterSpecialStats baseSpecialStats = new CharacterSpecialStats();

    [Header("Level Growth Weights")]
    public List<StatGrowthWeightData> levelUpStatWeights = new();

    [Header("Base Traits")]
    public List<int> baseTraitIds = new();
}
