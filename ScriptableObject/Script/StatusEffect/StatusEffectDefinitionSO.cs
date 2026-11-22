using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "GameData/Status Effect")]
public class StatusEffectDefinitionSO : ScriptableObject
{
    public int id;
    public string statusName;

    [TextArea]
    public string description;

    public Sprite icon;

    public bool isDebuff = true;

    public StatusDurationType durationType =
        StatusDurationType.FullTurn;

    public StatusEffectType effectType =
        StatusEffectType.None;

    [Tooltip("0이면 스택 제한 없음")]
    public int maxStack;

    [Header("Effect Value")]
    public int fixedDamagePerStack;

    public SkillType damageType = SkillType.Physical;
    public float damagePerStackAttackMultiplier;

    [Tooltip("대응 성공률 감소 공식에서 사용하는 스택당 위력")]
    public int counterPenaltyPerStack;

    [Tooltip("스택당 이동력 증감. 이동력은 지구력 1당 이동 칸 수")]
    public int movementPerStack;

    public int automaticResultStatusId;
    public int immunityStatusId;
    public int remainingRoundsOnApply;

    [Header("Status Apply Power")]
    [Tooltip("공격자가 이 상태이상을 부여할 때 사용하는 능력치 공식")]
    public List<StatusStatWeightData> attackerStatWeights = new();

    [Header("Expedition Modifier")]
    public bool expeditionTargetsEnemies;
    public bool expeditionTargetsBothSides;
    public CharacterStats expeditionFlatStats = new();
    public CharacterStats expeditionPercentStats = new();
    public int hpRecoveryPercentPerStack;
    public int potionEffectPercentPerStack;
    public string expeditionEffectFormat;
    public int[] greedChoiceStacks = new int[3];

    [Header("Quest Condition")]
    [Tooltip("의뢰와 노드맵에만 표시하고 캐릭터 상태 칸에서는 숨깁니다.")]
    public bool mapOnlyDisplay;
    [Range(0, 100)] public int mapDetectionReductionPercent;
    public string removalNodeName;
    [Range(0, 2)] public int eliteNodeEliteCount;
    [Range(0, 1)] public int bossNodeEliteCount;
    [Tooltip("쌍두 군림에서 허용하는 보스 UID 쌍. 같은 종류 두 마리도 지정 가능")]
    public List<Vector2Int> bossPairs = new();
}
