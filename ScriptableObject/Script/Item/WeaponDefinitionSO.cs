using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "GameData/Equipment/Weapon")]
public class WeaponDefinitionSO : EquipmentDefinitionSO
{
    public WeaponCategory weaponCategory;
    public WeaponType weaponType;
    [Tooltip("전투 연출용 접근 거리 보정(m). 양수는 더 멀리, 음수는 더 가까이 접근합니다. 공격 가능 범위에는 영향이 없습니다.")]
    public float meleeDistanceOffset;

    public List<WeaponTag> weaponTags = new();
    public List<SkillAttribute> attributes = new();
}
