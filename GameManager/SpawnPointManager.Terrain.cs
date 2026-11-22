using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public partial class SpawnPointManager
{
    public enum TerrainKind { Cover, Barrel, Altar, Crystal, Spikes, Nest, Snare }
    [Serializable]
    public class TerrainPiece
    {
        public TerrainKind kind;
        public int definitionId, cell, model, hp, maxHp, power, spawned, activationRound;
        public string stageKey;
        public bool ownerIsAlly;
        public bool lit, identified;
        public string installerId;
        public bool spottedByEnemies;
    }
    [SerializeField] private BattleObjectDefinitionSO[] terrainDefinitions;
    internal BattleObjectDefinitionSO Definition(TerrainPiece p) => p == null ? null :
        terrainDefinitions?.FirstOrDefault(d => d != null && d.uid == p.definitionId) ??
        GameDataRegistry.Instance?.skills?.Select(s => s != null ? s.installedObject : null).FirstOrDefault(d => d != null && d.uid == p.definitionId);
    internal readonly List<TerrainPiece> terrain = new();
    private readonly Dictionary<int, GameObject> terrainViews = new();
    internal int roundsElapsed;
    internal string retreatActor;
    private int terrainSeed;

    internal void ClearTerrain()
    {
        foreach (var view in terrainViews.Values)
            if (view) { view.SetActive(false); Destroy(view); }
        terrainViews.Clear();
        terrain.Clear();
        roundsElapsed = 0;
        retreatActor = null;
    }

    internal IEnumerable<int> TerrainCells(TerrainPiece p)
    {
        var size = Definition(p)?.footprint ?? Vector2Int.one;
        for (int x = 0; x < Mathf.Max(1, size.x); x++)
            for (int y = 0; y < Mathf.Max(1, size.y); y++)
            {
                int depth = p.cell / FormationUtility.LaneCount + x;
                int lane = p.cell % FormationUtility.LaneCount + y;
                yield return p.cell >= 0 && depth < FormationUtility.Depth && lane < FormationUtility.LaneCount
                    ? depth * FormationUtility.LaneCount + lane : -1;
            }
    }

    internal bool BlocksMovement(int cell) => terrain.Exists(p => TerrainCells(p).Contains(cell) && (Definition(p)?.blocksMovement ?? !IsFloor(p.kind)));
    private static bool IsFloor(TerrainKind kind) => kind == TerrainKind.Spikes || kind == TerrainKind.Snare;
    private static int SquareDistance(int a, int b) => Mathf.Max(Mathf.Abs(a / 4 - b / 4), Mathf.Abs(a % 4 - b % 4));

    internal bool TerrainAffectsCell(TerrainPiece piece, int cell)
    {
        var definition = Definition(piece);
        return definition != null && cell >= 0 && cell < FormationUtility.CellCount &&
            (definition.includeDiagonals ? SquareDistance(cell, piece.cell) : FormationUtility.Distance(cell, piece.cell)) <= definition.radius;
    }

    internal List<TerrainPiece> BlastChain(TerrainPiece first)
    {
        var chain = new List<TerrainPiece> { first };
        for (int i = 0; i < chain.Count; i++)
        {
            var source = chain[i];
            if (source.kind != TerrainKind.Barrel || Definition(source)?.chainReaction != true) continue;
            foreach (var other in terrain)
                if (other.kind == TerrainKind.Barrel && !chain.Contains(other) && TerrainAffectsCell(source, other.cell)) chain.Add(other);
        }
        return chain;
    }

    internal void GenerateTerrain(List<CharacterManager> units)
    {
        ClearTerrain();
        var quest = QuestManager.Instance?.active;
        var node = QuestManager.Instance?.GetCurrentRouteNode();
        if (quest?.def == null || node == null || MultiplayerSession.Instance?.IsFriendlyMatch == true) return;
        terrainSeed = unchecked(quest.def.seed + node.id * 131 + 337);
        var rng = new System.Random(terrainSeed);
        bool nest = terrainDefinitions?.Any(d => d != null && d.naturalSpawn && d.spawnWeight > 0 &&
            !string.IsNullOrEmpty(d.requiredEncounter) && d.requiredEncounter == node.encounterId) == true;
        bool dungeon = quest.stageKey == "Dungeon" || GreedDungeon.IsActive;
        var enemies = units.Where(u => u?.character != null && !u.character.IsMine).ToList();
        if (enemies.Count == 0 || !units.Any(u => u?.character?.IsMine == true)) return;
        int power = Mathf.Max(1, Mathf.RoundToInt((float)enemies.Average(u => Mathf.Max(u.character.FinalStats.PhysicalAttack, u.character.FinalStats.MagicalAttack))));
        int roll = rng.Next(100);
        int count = nest ? 1 : roll < 20 ? 1 : roll < 60 ? 2 : roll < 85 ? 3 : roll < 97 ? 4 : 5;
        var eligible = (terrainDefinitions ?? Array.Empty<BattleObjectDefinitionSO>()).Where(d => d != null && d.naturalSpawn && d.spawnWeight > 0 &&
            (string.IsNullOrEmpty(d.requiredEncounter) ? !nest : nest && d.requiredEncounter == node.encounterId) &&
            (d.requiredMonsterBase == 0 || enemies.Any(u => GameDataRegistry.Instance.GetMonsterRole(u.character.monsterRoleId)?.baseMonster?.id == d.requiredMonsterBase)) &&
            (d.stageOrMonster
                ? d.stages.Contains(dungeon ? "Dungeon" : quest.stageKey) || enemies.Any(u => u.character.monsterRoleId == d.requiredMonsterRole)
                : (d.stages.Length == 0 || d.stages.Contains(dungeon ? "Dungeon" : quest.stageKey)) &&
                  (d.requiredMonsterRole == 0 || enemies.Any(u => u.character.monsterRoleId == d.requiredMonsterRole)))).ToList();
        var choices = eligible.SelectMany(d => Enumerable.Repeat(d, d.spawnWeight)).ToList();
        if (choices.Count == 0) return;
        var special = choices.Where(d => d.kind != TerrainKind.Cover && d.kind != TerrainKind.Altar).ToList();
        bool chain = count == 2 && eligible.Any(d => d.kind == TerrainKind.Barrel && d.chainReaction && d.maxPerBattle >= 2) && rng.Next(4) == 0;
        for (int i = 0; i < count; ++i)
        {
            var candidates = (nest ? choices : chain ? choices.Where(d => d.kind == TerrainKind.Barrel).ToList() :
                count >= 2 && special.Count > 0 ? (i == 0 ? choices.Where(d => d.kind == TerrainKind.Cover).ToList() :
                    i == 1 ? special : choices) : choices)
                .Where(d => terrain.Count(p => p.definitionId == d.uid) < d.maxPerBattle).ToList();
            if (candidates.Count == 0 && !nest && !chain)
                candidates = choices.Where(d => terrain.Count(p => p.definitionId == d.uid) < d.maxPerBattle).ToList();
            if (candidates.Count == 0) break;
            var definition = candidates[rng.Next(candidates.Count)];
            TerrainKind kind = definition.kind;
            if (i > 0 && terrain.Count == 0) break;
            var cells = Enumerable.Range(8, 16).OrderBy(_ => rng.Next());
            foreach (int cell in cells)
            {
                if (!IsOpenCell(cell) || IsOccupied(cell, null) || terrain.Exists(p => TerrainCells(p).Contains(cell)) ||
                    (nest && cell / 4 < 4) || (kind == TerrainKind.Barrel && units.Any(u => u != null && SquareDistance(u.BattleCell, cell) <= 1)) ||
                    (chain && i == 1 && SquareDistance(cell, terrain[0].cell) != 1)) continue;
                var piece = new TerrainPiece { definitionId = definition.uid, kind = kind, cell = cell, power = power,
                    stageKey = dungeon ? "Dungeon" : quest.stageKey,
                    maxHp = Mathf.Max(1, Mathf.CeilToInt((definition.healthUsesEnemyPower ? power : definition.baseHealth) * definition.healthMultiplier)) };
                piece.hp = piece.maxHp;
                if (kind == TerrainKind.Nest) piece.activationRound = Mathf.Max(1, definition.spawnInterval);
                if (TerrainCells(piece).Any(c => !IsOpenCell(c) || IsOccupied(c, null) ||
                    terrain.Exists(p => TerrainCells(p).Contains(c)))) continue;
                var variants = definition.regionModels.FirstOrDefault(r => r.stageKey == piece.stageKey).models;
                piece.model = variants?.Length > 0 ? rng.Next(variants.Length) : 0;
                terrain.Add(piece);
                if (!HasSafeCrossing(units)) { terrain.Remove(piece); continue; }
                if (definition.hidePlacement)
                {
                    int insight = units.Where(u => u?.character?.IsMine == true && u.character.IsAlive)
                        .Select(u => u.character.FinalStats.Insight + u.character.FinalStats.Detection).DefaultIfEmpty().Max();
                    piece.identified = rng.Next(100) < Mathf.Clamp(definition.detectionBase + insight * definition.detectionPerInsight, 0, definition.detectionMaximum);
                }
                DrawTerrain(piece);
                break;
            }
            if (nest) break;
        }
    }

    private bool HasSafeCrossing(List<CharacterManager> units)
    {
        foreach (var actor in units)
        {
            if (actor?.character?.IsAlive != true) continue;
            var open = new Queue<int>(); var seen = new HashSet<int> { actor.BattleCell };
            open.Enqueue(actor.BattleCell);
            bool reachable = false;
            while (open.Count > 0 && !reachable)
            {
                int cell = open.Dequeue();
                if (!IsOccupied(cell, actor) && units.Any(u => u?.character?.IsAlive == true && u.character.IsMine != actor.character.IsMine && IsInMeleeRange(cell, u.BattleCell, 1)))
                { reachable = true; break; }
                foreach (int step in NeighbourSteps)
                {
                    int next = cell + step;
                    if (IsOpenCell(next) && FormationUtility.Distance(cell,next) == 1 && !IsHazardous(next) && seen.Add(next)) open.Enqueue(next);
                }
            }
            if (!reachable) return false;
        }
        return true;
    }

    internal void SyncTerrain(List<TerrainPiece> incoming)
    {
        foreach (var old in terrain.ToArray())
            if (incoming == null || !incoming.Exists(p => p.cell == old.cell && p.definitionId == old.definitionId && p.model == old.model && p.identified == old.identified && p.lit == old.lit))
                RemovePiece(old);
        terrain.Clear();
        if (incoming == null) return;
        terrain.AddRange(incoming);
        foreach (var p in terrain) if (!terrainViews.ContainsKey(p.cell)) DrawTerrain(p);
    }

    private void DrawTerrain(TerrainPiece p)
    {
        var definition = Definition(p);
        if (definition == null || !TryCellPosition(p.cell, out var at)) return;
        var cells = TerrainCells(p).ToArray();
        if (cells.Any(c => c < 0 || !TryCellPosition(c, out _))) return;
        if (cells.Length > 1)
        {
            at = Vector3.zero;
            foreach (int cell in cells) { TryCellPosition(cell, out var position); at += position; }
            at /= cells.Length;
        }
        var variants = definition.regionModels.FirstOrDefault(r => r.stageKey == p.stageKey).models;
        var model = variants?.Length > 0 ? variants[Mathf.Clamp(p.model, 0, variants.Length - 1)] : definition.model;
        if (definition.hidePlacement && !p.identified && definition.unidentifiedModel != null) model = definition.unidentifiedModel;
        if (model == null) return;
        var root = new GameObject(definition.objectName);
        root.transform.SetParent(transform, true);
        root.transform.position = at;
        var view = Instantiate(model, root.transform);
        foreach (var col in view.GetComponentsInChildren<Collider>(true)) col.enabled = false;
        var renderers = view.GetComponentsInChildren<Renderer>();
        if (renderers.Length > 0 && TryCellPosition(0, out var origin) && TryCellPosition(4, out var next) && TryCellPosition(1, out var side))
        {
            var bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            float width = Mathf.Min(Vector3.Distance(origin,next),Vector3.Distance(origin,side)) * definition.tileWidth;
            float ratio = width / Mathf.Max(.01f, bounds.size.x,bounds.size.z);
            if (cells.Length > 1)
            {
                bool rotate = bounds.size.x > bounds.size.z;
                float modelWidth = rotate ? bounds.size.z : bounds.size.x;
                float modelLength = rotate ? bounds.size.x : bounds.size.z;
                ratio = Mathf.Min(Vector3.Distance(origin, next) * Mathf.Max(1, definition.footprint.x) * definition.tileWidth / Mathf.Max(.01f, modelWidth),
                    Vector3.Distance(origin, side) * Mathf.Max(1, definition.footprint.y) * definition.tileWidth / Mathf.Max(.01f, modelLength));
                view.transform.rotation = Quaternion.LookRotation(side - origin, transform.up) * Quaternion.Euler(0, rotate ? 90 : 0, 0) * view.transform.rotation;
            }
            float regionScale = definition.regionModels.FirstOrDefault(r => r.stageKey == p.stageKey).modelScale;
            view.transform.localScale *= ratio * Mathf.Max(.1f, definition.modelScale) * (regionScale > 0f ? regionScale : 1f);
            view.transform.localScale = Vector3.Scale(view.transform.localScale, new Vector3(1f, Mathf.Max(.1f, definition.modelHeightScale), 1f));
            bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            view.transform.position += at - new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
            bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            var collider = root.AddComponent<BoxCollider>();
            collider.center = root.transform.InverseTransformPoint(bounds.center);
            collider.size = root.transform.InverseTransformVector(bounds.size);
            collider.isTrigger = true;
            if (p.lit)
                foreach (var r in renderers) { var color = new MaterialPropertyBlock(); r.GetPropertyBlock(color); color.SetColor("_BaseColor", Color.red); color.SetColor("_Color", Color.red); r.SetPropertyBlock(color); }
        }
        terrainViews[p.cell] = root;
    }

    internal bool TryStrikeTerrain(CharacterManager actor, SkillDefinitionSO skill, int cell)
    {
        var turn = TurnManager.Instance;
        var p = terrain.Find(item => TerrainCells(item).Contains(cell));
        if (!turn || !turn.IsBattleInProgress || turn.FormationMoveInProgress || turn.currentCharacter != actor ||
            actor?.character?.IsAlive != true || !actor.isPlayerTurn || actor.GetSkillQueue().Count != 0 ||
            p == null || p.lit || Definition(p)?.destructible != true ||
            skill == null || skill.isCounterSkill || !skill.CanBeUsedBy(actor.character) ||
            !actor.character.Skills.Exists(s => s.skillUid == skill.uid && s.canUse) ||
            (actor.isInMeleeCombat && skill.isRangedSkill) || skill.damageComponents == null) return false;
        var session = MultiplayerSession.Instance;
        if (session?.IsBattleReplica == true ? session.Battle?.phase != MultiplayerSession.SharedBattlePhase.Attack : !turn.IsAttackPhase) return false;
        int damage = skill.damageComponents.Where(c => c != null).Sum(c =>
            actor.combatHandler.CalculateComponentDamage(skill,c,c.damageMultiplier) * Mathf.Max(1,c.hitCount));
        if (damage <= 0) return false;
        var route = skill.isRangedSkill ? new List<int>() : TerrainCells(p)
            .Select(c => FindPath(actor,actor.BattleCell,c,Mathf.Max(1,skill.meleeTileRange),true))
            .Where(path => path != null).OrderBy(path => path.Count).FirstOrDefault();
        cell = p.cell;
        if (route == null || !terrainViews.TryGetValue(cell,out var visual) || !visual) return false;
        int stamina = skill.staminaCost + skill.GetApproachStamina(route.Count,actor);
        if (actor.character.CurrentStamina < stamina || actor.character.CurrentMentality < skill.mentalCost) return false;
        if (session?.RouteBattleCommand("strikeTerrain",actor,skill,index:cell) == true) return true;
        if (session?.IsBattleReplica == true) return false;
        actor.character.CurrentStamina -= stamina;
        actor.character.CurrentMentality -= skill.mentalCost;
        actor.UpdateCharacterUI();
        turn.StartTerrainStrike(actor, route, skill, visual.transform, () =>
        {
            if (!terrain.Contains(p)) return;
            p.hp = Mathf.Max(0,p.hp - damage);
            if (p.hp == 0 && p.kind == TerrainKind.Barrel)
            {
                p.lit = true;
                p.activationRound = roundsElapsed + Mathf.Max(1, Definition(p).activationRounds);
                if (!skill.isRangedSkill) retreatActor = actor.character.ID;
                var old = terrainViews[cell];
                old.SetActive(false); Destroy(old);
                DrawTerrain(p);
                UIManager.Instance?.ShowCombatResult("점화 · 라운드 종료 시 폭발",terrainViews[cell].transform.position);
            }
            else if (p.hp == 0 && p.kind == TerrainKind.Crystal) Burst(p,false);
            else if (p.hp == 0) RemovePiece(p);
        });
        return true;
    }

    internal bool CanPlaceSnare(CharacterManager actor, SkillDefinitionSO skill, int cell)
    {
        var turn = TurnManager.Instance;
        var session = MultiplayerSession.Instance;
        if (actor?.character?.IsAlive != true || !actor.character.IsMine || !actor.isPlayerTurn ||
            turn == null || !turn.IsBattleInProgress || turn.currentCharacter != actor || turn.FormationMoveInProgress ||
            session?.IsFriendlyMatch == true || actor.GetSkillQueue().Count != 0 || skill == null || skill.installedObject == null || skill.placementRange <= 0) return false;
        if (session?.IsBattleReplica == true ? session.Battle?.phase != MultiplayerSession.SharedBattlePhase.Attack : !turn.IsAttackPhase) return false;
        return TerrainCells(new TerrainPiece { definitionId = skill.installedObject.uid, cell = cell })
            .All(c => IsOpenCell(c) && !IsOccupied(c, null) && !terrain.Exists(p => TerrainCells(p).Contains(c))) &&
            FormationUtility.Distance(actor.BattleCell, cell) <= skill.placementRange &&
            actor.character.CurrentStamina >= skill.staminaCost && actor.character.CurrentMentality >= skill.mentalCost &&
            actor.character.Skills.Exists(s => s.skillUid == skill.uid && s.canUse) && skill.CanBeUsedBy(actor.character);
    }

    internal bool PlaceSnare(CharacterManager actor, SkillDefinitionSO skill, int cell)
    {
        if (!CanPlaceSnare(actor, skill, cell)) return false;
        var session = MultiplayerSession.Instance;
        if (session?.RouteBattleCommand("placeSnare", actor, skill, index: cell) == true) return true;
        if (session?.IsBattleReplica == true) return false;
        var definition = skill.installedObject;
        var existing = terrain.Where(p => p.definitionId == definition.uid && p.installerId == actor.character.ID).ToList();
        while (existing.Count >= Mathf.Max(1, skill.placementLimit)) { RemovePiece(existing[0]); existing.RemoveAt(0); }
        int insight = GameManager.Instance.GetAllCharacters().Where(u => u?.character?.IsAlive == true && u.character.IsMine != actor.character.IsMine)
            .Select(u => u.character.FinalStats.Insight + u.character.FinalStats.Detection).DefaultIfEmpty().Max();
        var snare = new TerrainPiece { definitionId = definition.uid, kind = definition.kind, cell = cell, identified = true,
            stageKey = GreedDungeon.IsActive ? "Dungeon" : QuestManager.Instance?.active?.stageKey,
            ownerIsAlly = actor.character.IsMine, power = Mathf.Max(actor.character.FinalStats.PhysicalAttack, actor.character.FinalStats.MagicalAttack),
            installerId = actor.character.ID, spottedByEnemies = !definition.hidePlacement || UnityEngine.Random.Range(0, 100) <
                Mathf.Clamp(definition.detectionBase + insight * definition.detectionPerInsight, 0, definition.detectionMaximum) };
        snare.maxHp = snare.hp = Mathf.Max(1, Mathf.CeilToInt((definition.healthUsesEnemyPower ? snare.power : definition.baseHealth) * definition.healthMultiplier));
        terrain.Add(snare);
        DrawTerrain(snare);
        UIManager.Instance?.ShowCombatResult(skill.skillName, actor.transform.position);
        actor.character.CurrentStamina -= skill.staminaCost;
        actor.character.CurrentMentality -= skill.mentalCost;
        actor.character.Skills.Find(s => s.skillUid == skill.uid).useCount++;
        actor.UpdateCharacterUI();
        session?.PublishBattleState(MultiplayerSession.SharedBattlePhase.Attack);
        return true;
    }

    private void RemovePiece(TerrainPiece p)
    {
        terrain.Remove(p);
        if (terrainViews.TryGetValue(p.cell, out var root) && root) { root.SetActive(false); Destroy(root); }
        terrainViews.Remove(p.cell);
    }

    internal Transform TerrainTarget(int cell)
    {
        var piece = terrain.Find(p => TerrainCells(p).Contains(cell));
        return piece != null && terrainViews.TryGetValue(piece.cell, out var root) && root ? root.transform : null;
    }

    internal TerrainPiece HitTerrain(Transform hit) => terrain.Find(p => terrainViews.TryGetValue(p.cell, out var root) && root && hit == root.transform);
    internal string Describe(TerrainPiece p)
    {
        var d = Definition(p);
        if (d == null) return "알 수 없는 오브젝트";
        if (d.hidePlacement && !p.identified) return "수상한 흔적 · 종류 미확인";
        string text = d.objectName + (d.destructible ? $" · 내구도 {p.hp}/{p.maxHp}" : "");
        int occupied = TerrainCells(p).Count();
        if (occupied > 1) text += $" · {occupied}칸 점유";
        if (d.coverReduction > 0) text += $" · 바로 뒤에서 투사체 피해 {d.coverReduction:P0} 감소";
        if (d.enemyDamageBonus > 0) text += $" · 적 피해 +{d.enemyDamageBonus:P0}";
        if (d.maxHealthDamage > 0) text += $" · 최대 체력 {d.maxHealthDamage:P0} 피해";
        if (p.lit) text += $"\n폭발: {Mathf.Max(1, p.activationRound - roundsElapsed)}번의 라운드 종료 후 · 연쇄 폭발 포함";
        if (d.kind == TerrainKind.Crystal) text += "\n파괴 즉시 주변에 피해";
        if (d.kind == TerrainKind.Nest)
        {
            int next = p.activationRound > 0 ? p.activationRound : (p.spawned + 1) * Mathf.Max(1, d.spawnInterval);
            text += $"\n다음 증원: {Mathf.Max(1, next - roundsElapsed)}번의 라운드 종료 후 · 남은 증원 {Mathf.Max(0, d.spawnLimit - p.spawned)}마리";
            text += "\n인접한 빈 칸에 출현 · 막히면 다음 라운드에 재시도";
        }
        if (d.status != null) text += " · 진입 시 " + d.status.statusName;
        if (!string.IsNullOrEmpty(d.description)) text += "\n" + d.description;
        return text;
    }

    internal float TerrainDamageFactor(CharacterManager attacker, CharacterManager target, SkillDefinitionSO skill, bool coverOnly = false)
    {
        if (terrain.Count == 0) return 1f;
        if (!coverOnly) return !attacker.character.IsMine ? 1f + terrain.Select(p => Definition(p)?.enemyDamageBonus ?? 0f).DefaultIfEmpty().Max() : 1f;
        float factor = 1f;
        if (skill.deliveryType == SkillDeliveryType.Projectile && !skill.ignoresTerrainCover && terrain.Exists(p => p.kind == TerrainKind.Cover))
        {
            var path = ProjectilePath(attacker.BattleCell,target.BattleCell);
            var cover = path.Count > 1 ? terrain.Find(p => p.kind == TerrainKind.Cover && TerrainCells(p).Contains(path[path.Count - 2])) : null;
            if (cover != null) factor *= 1f - Definition(cover).coverReduction;
        }
        return factor;
    }

    internal bool EnterTerrain(CharacterManager actor, int cell)
    {
        if (actor?.character?.IsAlive != true) return false;
        var p = terrain.Find(item => item.cell == cell && IsFloor(item.kind));
        if (p == null) return false;
        var definition = Definition(p);
        if (definition == null) return false;
        bool friendly = !string.IsNullOrEmpty(p.installerId) && actor.character.IsMine == p.ownerIsAlly;
        if (friendly ? !definition.affectsAllies : !definition.affectsEnemies) return false;
        if (MultiplayerSession.Instance?.IsBattleReplica == true) return true;
        if (definition.consumeOnEntry) RemovePiece(p);
        if (definition.damageMultiplier > 0) Hurt(actor, p.power * definition.damageMultiplier, definition.damageType, definition.damageAttribute);
        if (actor.character.IsAlive && definition.status != null)
        {
            StatusEffectProcessor.ApplyStatus(actor.character, new StatusEffectApplyData
            {
                statusEffectId = definition.status.id, stackAmount = definition.statusStacks
            }, p.installerId);
            actor.UpdateCharacterUI();
            UIManager.Instance?.ShowCombatResult(definition.objectName + " · " + definition.status.statusName, actor.transform.position);
        }
        return true;
    }

    private static void Hurt(CharacterManager unit, float raw, SkillType type, SkillAttribute attr)
    {
        unit.TakeDamage(Mathf.RoundToInt(raw),type,attr);
        if (!unit.character.IsAlive) unit.battlePresentationHandler?.SetDeadState(true);
    }

    private void Burst(TerrainPiece p, bool fire)
    {
        var definition = Definition(p);
        if (definition == null) return;
        RemovePiece(p);
        foreach (var unit in GameManager.Instance.GetAllCharacters())
            if (unit?.character?.IsAlive == true &&
                (unit.character.IsMine == p.ownerIsAlly ? definition.affectsAllies : definition.affectsEnemies) &&
                TerrainAffectsCell(p, unit.BattleCell))
            {
                if (!fire) Hurt(unit,p.power * definition.damageMultiplier,definition.damageType,definition.damageAttribute);
                else
                {
                    var data = unit.character;
                    int previousHp = data.CurrentHp;
                    StatusEffectProcessor.ApplyFixedDamage(unit, Mathf.Max(1, Mathf.RoundToInt(data.FinalStats.MaxHp * definition.maxHealthDamage)), "화약통");
                    int damage = previousHp - data.CurrentHp;
                    UIManager.Instance?.ShowDamage(damage,unit.transform.position);
                    if (!data.IsAlive) unit.battlePresentationHandler?.SetDeadState(true);
                }
            }
        if (fire && definition.chainReaction)
            foreach (var other in terrain)
                if (other.kind == TerrainKind.Barrel && TerrainAffectsCell(p, other.cell)) { other.lit = true; other.activationRound = roundsElapsed; }
    }

    internal void EndTerrainRound()
    {
        roundsElapsed++;
        TerrainPiece barrel;
        while ((barrel = terrain.Find(p => p.kind == TerrainKind.Barrel && p.lit && p.activationRound <= roundsElapsed)) != null) Burst(barrel,true);
        if (!GameManager.Instance.GetAllCharacters().Any(u => u?.character?.IsAlive == true && u.character.IsMine)) return;
        foreach (var nest in terrain.Where(p => p.kind == TerrainKind.Nest).ToArray())
        {
            var definition = Definition(nest);
            if (definition == null) continue;
            if (nest.spawned >= definition.spawnLimit) { RemovePiece(nest); continue; }
            int interval = Mathf.Max(1, definition.spawnInterval);
            if (nest.activationRound <= 0) nest.activationRound = (nest.spawned + 1) * interval;
            if (roundsElapsed < nest.activationRound) continue;
            nest.activationRound = roundsElapsed + 1;
            foreach (int cell in TerrainCells(nest).SelectMany(c => NeighbourSteps.Select(step => c + step)
                .Where(next => next >= 0 && next < FormationUtility.CellCount && FormationUtility.Distance(c, next) == 1)).Distinct())
            {
                if (!IsOpenCell(cell) || IsOccupied(cell,null)) continue;
                if (GameManager.Instance.SpawnNestRat(cell, terrainSeed + roundsElapsed, definition.spawnMonsterRole))
                {
                    nest.spawned++;
                    nest.activationRound = roundsElapsed + interval;
                    if (nest.spawned >= definition.spawnLimit) RemovePiece(nest);
                    break;
                }
            }
        }
    }
}
