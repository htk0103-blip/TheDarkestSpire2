using System.Reflection;
using System.Runtime.CompilerServices;
using System.Reflection.Emit;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  여왕(Queen)의 속박의 사슬(ChainsOfBindingPower)
//  - 한 번에 3 → 5 부여 (꼭두각시 줄, 높은 승천의 첫 기술 모두)
//  - 원래는 전투 끝까지 남지만, 플레이어 턴이 한 번 끝나면 사라짐 (1턴만 지속)
//  - 꼭두각시 줄(PUPPET_STRINGS_MOVE)을 쓸 때 하수인(여왕 말고 같은 편 전부)에게 힘 2 (의도에 버프 아이콘 추가)
//  - 모드 꺼짐(1~3인)은 원본 그대로
// ============================================================================
public static class QueenChains
{
    const int Modded = 5;

    // 여왕의 원래 수치(ChainsOfBindingAmount, 3)를 읽는 함수
    static readonly Func<Queen, int> OriginalAmount =
        AccessTools.MethodDelegate<Func<Queen, int>>(AccessTools.PropertyGetter(typeof(Queen), "ChainsOfBindingAmount"));

    public static int Amount(Queen queen) => MultiplayerMode.Active ? Modded : OriginalAmount(queen);

    // 여왕 기술 본문에서 '원래 수치 읽기'를 Amount(여왕)으로 바꿔치기
    // (getter가 너무 작아서 직접 패치하지 않고 부르는 쪽을 고침)
    public static IEnumerable<CodeInstruction> ReplaceAmount(IEnumerable<CodeInstruction> instructions, string where)
    {
        var getter = AccessTools.PropertyGetter(typeof(Queen), "ChainsOfBindingAmount");
        var amount = AccessTools.Method(typeof(QueenChains), nameof(Amount));
        var codes = instructions.ToList();
        int replaced = 0;
        foreach (var code in codes)
        {
            if (code.operand is MethodInfo m && m == getter)
            {
                code.opcode = OpCodes.Call;
                code.operand = amount;
                replaced++;
            }
        }
        if (replaced != 1) MainFile.Logger.Error($"[여왕 속박의 사슬] {where} 패치 위치 {replaced}곳 (1곳이어야 함)");
        return codes;
    }
}

// 1턴: 꼭두각시 줄
[HarmonyPatch]
public static class QueenChains_PuppetStringsPatch
{
    static MethodBase TargetMethod() =>
        AccessTools.AsyncMoveNext(AccessTools.Method(typeof(Queen), "PuppetStringsMove"));

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        QueenChains.ReplaceAmount(instructions, "꼭두각시 줄");
}

// 높은 승천(Dread) 1턴: 꼭두각시 줄 + 너는 내 것이다를 합친 기술
[HarmonyPatch]
public static class QueenChains_DreadInitialPatch
{
    static MethodBase TargetMethod() =>
        AccessTools.AsyncMoveNext(AccessTools.Method(typeof(Queen), "DreadInitialMove"));

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        QueenChains.ReplaceAmount(instructions, "높은 승천 첫 기술");
}

// 플레이어 턴이 끝날 때: 원래 하던 일(구속 해제)을 마친 뒤 속박의 사슬을 없앰
[HarmonyPatch(typeof(ChainsOfBindingPower), nameof(ChainsOfBindingPower.BeforeSideTurnEnd))]
public static class QueenChains_OneTurnPatch
{
    static void Postfix(ChainsOfBindingPower __instance, IEnumerable<Creature> participants, ref Task __result)
    {
        if (!MultiplayerMode.Active) return;
        if (!participants.Contains(__instance.Owner)) return;
        QueenChainsPriority.RecordRemoved(__instance.Owner);
        __result = RemoveAfter(__result, __instance);
    }

    static async Task RemoveAfter(Task original, ChainsOfBindingPower power)
    {
        await original;
        await PowerCmd.Remove(power);
    }
}

// 꼭두각시 줄: 원래 효과 뒤에 하수인들에게 힘 2
[HarmonyPatch(typeof(Queen), "PuppetStringsMove")]
public static class QueenChains_MinionStrengthPatch
{
    const int Strength = 2;

    static void Postfix(Queen __instance, ref Task __result)
    {
        if (!MultiplayerMode.Active) return;
        __result = BuffAfter(__result, __instance);
    }

    static async Task BuffAfter(Task original, Queen queen)
    {
        await original;
        var me = queen.Creature;
        var minions = queen.CombatState.GetTeammatesOf(me).Where(c => c != me && c.IsAlive).ToList();
        foreach (var minion in minions)
            await PowerCmd.Apply<StrengthPower>(new ThrowingPlayerChoiceContext(), minion, Strength, me, null);
    }
}

// 꼭두각시 줄 의도에 버프 아이콘 추가 (원래는 카드 방해 아이콘만)
[HarmonyPatch(typeof(Queen), "GenerateMoveStateMachine")]
public static class QueenChains_MinionStrengthIntentPatch
{
    static readonly Action<MoveState, IReadOnlyList<AbstractIntent>> SetIntents =
        AccessTools.MethodDelegate<Action<MoveState, IReadOnlyList<AbstractIntent>>>(
            AccessTools.PropertySetter(typeof(MoveState), nameof(MoveState.Intents)));

    static void Postfix(MonsterMoveStateMachine __result)
    {
        if (!MultiplayerMode.Active) return;
        if (__result.States.GetValueOrDefault("PUPPET_STRINGS_MOVE") is MoveState puppet)
            SetIntents(puppet, puppet.Intents.Append(new BuffIntent()).ToList());
        else
            MainFile.Logger.Error("[여왕] 꼭두각시 줄 기술을 찾지 못함 → 의도 아이콘 원본");
    }
}

// ============================================================================
//  하수인(횃불머리 아말감)은 속박의 사슬에 걸린 캐릭터를 공격
//  - 사슬 걸린 캐릭터가 있으면 표(MonsterPatterns.xlsx)의 공격 위치 대신 그 캐릭터들만 공격 (피해 배수는 표대로)
//  - 아무도 안 걸려 있으면 표대로
//  - '사슬 걸린 캐릭터' 기준:
//      플레이어 턴 = 지금 사슬이 있는 캐릭터 (화살표가 이들을 가리킴)
//      몬스터 턴   = 방금 끝난 플레이어 턴에 사슬이 있던 캐릭터
//                    (사슬은 플레이어 턴 끝에 사라지고, 여왕이 먼저 움직여 새로 걸어도
//                     화살표로 보여 준 대상이 그대로 맞도록)
//  - 표에 없는 기술(원래 게임대로)은 적용 안 됨
// ============================================================================
public static class QueenChainsPriority
{
    sealed class Removed
    {
        public int Round;
        public List<Creature> Creatures = new();
    }

    static readonly ConditionalWeakTable<object, Removed> LastRemoved = new();

    // 플레이어 턴 끝에 사슬이 사라질 때 누가 걸려 있었는지 기록
    public static void RecordRemoved(Creature owner)
    {
        var combat = owner.CombatState;
        if (combat == null) return;
        var rec = LastRemoved.GetValue(combat, _ => new Removed());
        if (rec.Round != combat.RoundNumber)
        {
            rec.Round = combat.RoundNumber;
            rec.Creatures.Clear();
        }
        if (!rec.Creatures.Contains(owner)) rec.Creatures.Add(owner);
    }

    static List<Creature> Chained(ICombatState combat, List<Creature> living)
    {
        if (combat.CurrentSide != CombatSide.Player
            && LastRemoved.TryGetValue(combat, out var rec) && rec.Round == combat.RoundNumber)
        {
            return living.Where(rec.Creatures.Contains).ToList();
        }
        return living.Where(c => c.HasPower<ChainsOfBindingPower>()).ToList();
    }

    public static List<Creature> Apply(MonsterPatterns.TargetLock lk, ICombatState combat, List<Creature> targets)
    {
        if (!MultiplayerMode.Active || lk.Monster is not TorchHeadAmalgam || targets.Count == 0) return targets;

        var living = MonsterPatterns.LivingInOrder(combat);
        var chained = Chained(combat, living);
        if (chained.Count == 0) return targets;

        // 사슬 걸린 캐릭터만 공격 (표의 공격 위치 대신)
        return chained;
    }
}
