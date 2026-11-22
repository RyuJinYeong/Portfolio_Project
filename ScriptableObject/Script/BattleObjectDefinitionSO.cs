using System;
using UnityEngine;

[CreateAssetMenu(menuName = "GameData/Battle Object")]
public class BattleObjectDefinitionSO : ScriptableObject
{
    public int uid;
    public string objectName;
    [TextArea] public string description;
    public SpawnPointManager.TerrainKind kind;
    public bool blocksMovement = true;
    public bool destructible = true;
    [Min(1)] public int baseHealth = 1;
    public bool healthUsesEnemyPower = true;
    [Min(0)] public float healthMultiplier = 1f;
    public GameObject model;
    [Serializable] public struct RegionModel { public string stageKey; public GameObject[] models; public float modelScale; }
    public RegionModel[] regionModels = Array.Empty<RegionModel>();
    public GameObject unidentifiedModel;
    [Range(.1f, 1f)] public float tileWidth = .8f;
    [Min(.1f)] public float modelScale = 1f;
    [Min(.1f)] public float modelHeightScale = 1f;
    public Vector2Int footprint = Vector2Int.one;
    public bool hidePlacement;
    [Range(0,100)] public int detectionBase = 25;
    public float detectionPerInsight = 2f;
    [Range(0,100)] public int detectionMaximum = 90;
    public bool naturalSpawn = true;
    [Min(0)] public int spawnWeight = 1;
    [Min(1)] public int maxPerBattle = 1;
    public string[] stages = Array.Empty<string>();
    public int requiredMonsterBase;
    public int requiredMonsterRole;
    public bool stageOrMonster;
    public string requiredEncounter;
    [Min(0)] public float damageMultiplier;
    [Range(0,1)] public float maxHealthDamage;
    public SkillType damageType;
    public SkillAttribute damageAttribute;
    [Min(0)] public int radius = 1;
    public bool includeDiagonals;
    public bool affectsAllies;
    public bool affectsEnemies = true;
    public StatusEffectDefinitionSO status;
    [Min(1)] public int statusStacks = 1;
    public bool consumeOnEntry;
    [Range(0,1)] public float coverReduction;
    public float enemyDamageBonus;
    [Min(1)] public int activationRounds = 1;
    public bool chainReaction;
    [Min(1)] public int spawnInterval = 2;
    [Min(0)] public int spawnLimit = 4;
    public int spawnMonsterRole = 11200;
}
