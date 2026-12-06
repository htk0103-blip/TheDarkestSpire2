using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  몬스터 공격 패턴 적용 (표: MonsterPatterns.xlsx, 읽기: MonsterPatternTable.cs)
//
//  원본: 몬스터 공격은 항상 '모든 플레이어'를 공격
//  변경: 표에 있는 기술은
//    1) 의도가 정해지면(MonsterModel.NextMove가 바뀌면) 곧바로 '공격할 위치 번호'를 정해 고정
//       (화면 표시가 매 프레임 확인하므로 의도가 보이는 그 프레임에 정해짐)
//       - 고정: 적힌 위치 전부 / 무작위: 적힌 위치 중 N곳을 무작위로 (이때 한 번만 뽑음)
//       - 대상은 '위치' 기준 → 공격하는 순간 그 위치에 서 있는 캐릭터가 맞음
//         (위치를 바꾸면 새로 그 자리에 선 캐릭터가 맞음, 화살표도 그 자리를 가리킴)
//       - 위치 번호 = 살아 있는 캐릭터끼리 앞에서부터 다시 매긴 번호 (PlayerPositions.GetLiving)
//         → 누가 죽으면 뒤 캐릭터들이 앞 번호로 당겨짐
//       - 빈 위치(그 번호의 캐릭터가 없음):
//         고정 → 한 명이라도 맞으면 빈 위치 공격은 없음.
//                아무도 없으면 위치 수만큼 무작위 캐릭터 (같은 사람 두 번 없음, 살아 있는 수까지)
//         무작위 → 빈 위치는 무작위 캐릭터로 대신 (아직 대상이 아닌 사람 우선, 모두 대상이면 중복)
//    2) 실제 공격(AttackCommand)의 대상을 1)의 대상으로 교체
//    3) 기술의 부가 효과(약화 등)를 받는 대상(MoveState.PerformMove의 targets)도 교체
//       → 예: 기름 분사의 약화는 맞은 사람에게만
//    4) 피해량 = 원래 피해 × 배수 (의도 표시와 실제 피해 모두). 힘/약화/취약 등은 그 뒤 원래대로
//  - 무작위는 런 시드 + 몬스터 + 라운드 + 기술로 정해지는 값이라 멀티플레이 모든 화면에서 같음
//  - 1인 플레이와 표에 없는 기술은 원래 게임 그대로
// ============================================================================
public static class MonsterPatterns
{
    public sealed class TargetLock
    {
        public MoveState Move = null!;
        public MonsterModel Monster = null!; // 이 기술을 쓰는 몬스터
        public int LogCount; // 기술 기록 개수: 의도를 새로 뽑을 때마다 늘어남 (같은 기술이 연속이어도 구분)
        public MonsterPatternRule? Rule; // null = 표에 없는 기술 (원래대로)
        public List<int> Positions = new(); // 공격할 위치 번호 (의도가 정해질 때 고정)
        public ulong Seed;
    }

    static readonly ConditionalWeakTable<MonsterModel, TargetLock> Locks = new();
    static readonly ConditionalWeakTable<MoveState, MonsterModel> MoveOwners = new();

    /// <summary>지금 기술을 쓰는 중인 몬스터 (MonsterModel.PerformMove 시작 시 기록)</summary>
    public static MonsterModel? CurrentPerformer;

    /// <summary>전투의 전체 플레이어 수 (죽은 사람 포함 → 표의 시트 선택에 사용)</summary>
    public static int PlayerCount(ICombatState? combat) => combat?.Players.Count ?? 0;

    /// <summary>이 몬스터의 이 기술에 적용할 규칙 (없으면 null)</summary>
    public static MonsterPatternRule? RuleFor(MonsterModel monster, MoveState move)
    {
        int n = PlayerCount(monster.CombatState);
        if (!MultiplayerMode.Active || n <= 1) return null;
        return MonsterPatternTable.Find(n, monster.Id.Entry, move.StateId);
    }

    /// <summary>
    /// 현재 의도(NextMove)의 대상 정보. 의도를 새로 뽑았거나 처음이면 지금 정함.
    /// 표에 없는 기술이면 null.
    /// </summary>
    public static TargetLock? GetLock(MonsterModel? monster)
    {
        if (monster == null) return null;
        var move = monster.NextMove;
        var combat = monster.CombatState;
        if (move == null || combat == null) return null;
        int logCount = monster.MoveStateMachine?.StateLog.Count ?? 0;

        if (!Locks.TryGetValue(monster, out var lk) || lk.Move != move || lk.LogCount != logCount)
        {
            lk = Lock(monster, move, combat, logCount);
            Locks.AddOrUpdate(monster, lk);
            MoveOwners.AddOrUpdate(move, monster);
        }
        return lk.Rule != null ? lk : null;
    }

    public static MonsterModel? OwnerOf(MoveState move) => MoveOwners.TryGetValue(move, out var m) ? m : null;

    // ---- 대상 정하기 ----------------------------------------------------------

    /// <summary>살아 있는 플레이어 캐릭터, 위치 번호 순서 (1번부터)</summary>
    public static List<Creature> LivingInOrder(ICombatState combat) =>
        combat.Players
            .Where(p => p.Creature != null && p.Creature.IsAlive)
            .OrderBy(p => PlayerPositions.Get(p))
            .Select(p => p.Creature!)
            .ToList();

    static TargetLock Lock(MonsterModel monster, MoveState move, ICombatState combat, int logCount)
    {
        var lk = new TargetLock { Move = move, Monster = monster, LogCount = logCount };
        MonsterPatternRule? rule;
        try { rule = RuleFor(monster, move); }
        catch (Exception e) { MainFile.Logger.Error($"[패턴] 규칙 찾기 실패: {e.Message}"); return lk; }
        if (rule == null) return lk;

        lk.Rule = rule;
        lk.Seed = MakeSeed(monster, move, combat, logCount);
        var rng = new SplitMix(lk.Seed);

        // 공격할 위치 고르기 (무작위는 여기서 한 번만 뽑고 고정)
        lk.Positions = rule.Mode == PatternMode.Random
            ? rule.Positions.OrderBy(_ => rng.Next()).Take(rule.RandomCount).OrderBy(p => p).ToList()
            : rule.Positions.ToList();

        MainFile.Logger.Info($"[패턴] {monster.Id.Entry} {move.StateId} (라운드 {combat.RoundNumber}): " +
            $"공격 위치 [{string.Join(",", lk.Positions)}] (×{rule.Multiplier}, {rule.Source})");
        return lk;
    }

    /// <summary>
    /// 지금 공격할 대상 = 정해 둔 위치에 '지금' 서 있는 캐릭터.
    /// 빈 위치는 무작위 캐릭터 (같은 상황이면 항상 같은 캐릭터 → 화살표와 실제 공격이 일치)
    /// </summary>
    public static List<Creature> CurrentTargets(TargetLock lk, ICombatState combat) =>
        QueenChainsPriority.Apply(lk, combat, TargetsByPosition(lk, combat));

    static List<Creature> TargetsByPosition(TargetLock lk, ICombatState combat)
    {
        var living = LivingInOrder(combat);
        var result = new List<Creature>();
        if (living.Count == 0) return result;

        // 위치에 서 있는 캐릭터
        foreach (int pos in lk.Positions)
        {
            if (pos >= 1 && pos <= living.Count) result.Add(living[pos - 1]);
        }
        var rng = new SplitMix(lk.Seed ^ 0xD1B54A32D192ED03UL);
        int empty = lk.Positions.Count(pos => pos < 1 || pos > living.Count);

        if (lk.Rule?.Mode == PatternMode.Fixed)
        {
            // 고정: 한 명이라도 맞으면 빈 위치 공격은 버림.
            //       아무도 없으면 위치 수만큼 무작위 캐릭터 (같은 사람 중복 없음)
            if (result.Count == 0)
            {
                int n = Math.Min(lk.Positions.Count, living.Count);
                for (int i = 0; i < n; i++) result.Add(PickRandom(living, result, rng));
            }
            return result;
        }

        // 무작위: 빈 위치는 무작위 캐릭터로 채움 (아직 대상이 아닌 사람 우선, 모두 대상이면 중복)
        for (int i = 0; i < empty; i++) result.Add(PickRandom(living, result, rng));
        return result;
    }

    static Creature PickRandom(List<Creature> living, List<Creature> already, SplitMix rng)
    {
        var fresh = living.Where(c => !already.Contains(c)).ToList();
        var pool = fresh.Count > 0 ? fresh : living;
        return pool[(int)(rng.Next() % (ulong)pool.Count)];
    }

    /// <summary>
    /// 무작위 씨앗: 런 시드 + 층 + 몬스터 번호 + 몇 번째 의도인지 + 기술 이름
    /// (정하는 시점의 시간/게임 난수 상태와 무관 → 모든 플레이어 화면에서 같은 결과)
    /// </summary>
    static ulong MakeSeed(MonsterModel monster, MoveState move, ICombatState combat, int logCount)
    {
        ulong seed = monster.RunRng?.Seed ?? 0UL;
        seed ^= ((ulong)(combat.RunState?.TotalFloor ?? 0) + 1UL) * 0xA24BAED4963EE407UL;
        uint id = monster.Creature?.CombatId ?? (uint)combat.Enemies.ToList().IndexOf(monster.Creature!);
        seed ^= (id + 1UL) * 0x9E3779B97F4A7C15UL;
        seed ^= ((ulong)logCount + 1UL) * 0xC2B2AE3D27D4EB4FUL;
        foreach (char ch in move.StateId) seed = (seed ^ ch) * 0x100000001B3UL; // 문자열 해시 (실행마다 같은 값)
        return seed;
    }

    /// <summary>
    /// 지금 쓰는 기술 기준 무작위 값. salt가 같으면 모든 PC에서 같은 값
    /// (게임 난수 흐름은 건드리지 않음)
    /// </summary>
    public static ulong SeededRandom(MonsterModel monster, ulong salt)
    {
        var move = monster.NextMove;
        var combat = monster.CombatState;
        if (move == null || combat == null) return salt;
        int logCount = monster.MoveStateMachine?.StateLog.Count ?? 0;
        ulong seed = MakeSeed(monster, move, combat, logCount) ^ ((salt + 1UL) * 0x8CB92BA72F3D8DD7UL);
        return new SplitMix(seed).Next();
    }

    /// <summary>모든 컴퓨터에서 같은 결과가 나오는 간단한 난수 (게임 난수 흐름은 건드리지 않음)</summary>
    sealed class SplitMix
    {
        ulong _s;
        public SplitMix(ulong seed) { _s = seed; }
        public ulong Next()
        {
            ulong z = _s += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }
}

// 기술을 쓰기 시작한 몬스터 기록 (아래 MoveState.PerformMove에서 주인 찾기용)
[HarmonyPatch(typeof(MonsterModel), nameof(MonsterModel.PerformMove))]
public static class MonsterPatterns_PerformerPatch
{
    static void Prefix(MonsterModel __instance)
    {
        MonsterPatterns.CurrentPerformer = __instance;
        MonsterPatterns.GetLock(__instance); // 아직 대상을 안 정했으면 지금 정함
    }
}

// 2) 실제 공격 대상 교체
[HarmonyPatch(typeof(AttackCommand), "GetPossibleTargets")]
public static class MonsterPatterns_AttackTargetsPatch
{
    static void Postfix(AttackCommand __instance, ref IReadOnlyList<Creature> __result)
    {
        var monster = __instance.Attacker?.Monster;
        if (monster == null || !monster.IsPerformingMove) return;
        var lk = MonsterPatterns.GetLock(monster);
        var combat = monster.CombatState;
        if (lk == null || combat == null) return;
        __result = MonsterPatterns.CurrentTargets(lk, combat);
    }
}

// 2) 공격 준비: 한 명/무작위 대상 지정을 '정해 둔 대상'으로 바꾸고, 4) 피해 배수 적용
[HarmonyPatch(typeof(AttackCommand), nameof(AttackCommand.Execute))]
public static class MonsterPatterns_AttackExecutePatch
{
    static readonly AccessTools.FieldRef<AttackCommand, decimal> DamagePerHit =
        AccessTools.FieldRefAccess<AttackCommand, decimal>("_damagePerHit");
    static readonly AccessTools.FieldRef<AttackCommand, Creature?> SingleTarget =
        AccessTools.FieldRefAccess<AttackCommand, Creature?>("_singleTarget");
    static readonly AccessTools.FieldRef<AttackCommand, ICombatState?> CombatStateRef =
        AccessTools.FieldRefAccess<AttackCommand, ICombatState?>("_combatState");
    static readonly AccessTools.FieldRef<AttackCommand, bool> RandomlyTargeted =
        AccessTools.FieldRefAccess<AttackCommand, bool>("<IsRandomlyTargeted>k__BackingField");

    static void Prefix(AttackCommand __instance)
    {
        var monster = __instance.Attacker?.Monster;
        if (monster == null || !monster.IsPerformingMove) return;
        var lk = MonsterPatterns.GetLock(monster);
        var combat = monster.CombatState;
        if (lk?.Rule == null || combat == null) return;

        // 대상 목록을 GetPossibleTargets(위 패치)에서 가져가도록 '여러 명 대상'으로 맞춤
        SingleTarget(__instance) = null;
        CombatStateRef(__instance) = combat;
        RandomlyTargeted(__instance) = false;

        decimal dmg = DamagePerHit(__instance);
        if (dmg >= 0m) DamagePerHit(__instance) = dmg * lk.Rule.Multiplier;
    }
}

// 3) 기술의 부가 효과 대상 교체 (예: 기름 분사의 약화 → 맞은 사람에게만)
[HarmonyPatch(typeof(MoveState), nameof(MoveState.PerformMove))]
public static class MonsterPatterns_MoveTargetsPatch
{
    static void Prefix(MoveState __instance, ref IEnumerable<Creature> targets)
    {
        var monster = MonsterPatterns.OwnerOf(__instance);
        if (monster == null && MonsterPatterns.CurrentPerformer?.NextMove == __instance)
        {
            monster = MonsterPatterns.CurrentPerformer;
        }
        var lk = MonsterPatterns.GetLock(monster);
        var combat = monster?.CombatState;
        if (lk == null || combat == null || lk.Move != __instance) return;
        targets = MonsterPatterns.CurrentTargets(lk, combat).Distinct().ToList();
    }
}

// 4) 의도에 표시되는 피해량에도 배수 적용
//    의도 피해 계산(GetSingleDamage)을 하는 동안만 피해 계산식(DamageCalc)을 '× 배수'로 바꿔 끼움
//    (DamageCalc 속성 자체는 너무 작아서 패치가 무시될 수 있어 이 방식 사용)
[HarmonyPatch(typeof(AttackIntent), nameof(AttackIntent.GetSingleDamage))]
public static class MonsterPatterns_IntentDamagePatch
{
    static readonly AccessTools.FieldRef<AttackIntent, Func<decimal>> DamageCalcRef =
        AccessTools.FieldRefAccess<AttackIntent, Func<decimal>>("<DamageCalc>k__BackingField");

    static void Prefix(AttackIntent __instance, Creature owner, out Func<decimal>? __state)
    {
        __state = null;
        var monster = owner?.Monster;
        var move = monster?.NextMove;
        if (monster == null || move == null || !move.Intents.Contains(__instance)) return;
        var lk = MonsterPatterns.GetLock(monster);
        if (lk?.Rule == null || lk.Rule.Multiplier == 1m) return;

        var original = DamageCalcRef(__instance);
        if (original == null) return;
        decimal mult = lk.Rule.Multiplier;
        __state = original;
        DamageCalcRef(__instance) = () => original() * mult;
    }

    static void Finalizer(AttackIntent __instance, Func<decimal>? __state)
    {
        if (__state != null) DamageCalcRef(__instance) = __state;
    }
}
