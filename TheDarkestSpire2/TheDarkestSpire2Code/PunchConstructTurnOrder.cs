using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models.Monsters;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  권투형 구조체 행동 순서
//  - 같은 턴에 한 마리는 강한 펀치, 다른 한 마리는 FAST_PUNCH_MOVE를 쓰면
//    FAST_PUNCH_MOVE를 먼저 실행 (강한 펀치의 위치 이동이 다른 공격의 대상을 바꾸지 않게)
//  - 그 턴의 실행 순서만 바꿈. 몬스터 목록·화면 배치는 그대로
//  - 순서는 몬스터 의도로만 정해지므로 모든 PC에서 같음
// ============================================================================
[HarmonyPatch]
public static class PunchConstructTurnOrderPatch
{
    const string StrongPunch = "STRONG_PUNCH_MOVE";
    const string FastPunch = "FAST_PUNCH_MOVE";

    static MethodBase TargetMethod() =>
        AccessTools.AsyncMoveNext(AccessTools.Method(typeof(CombatManager), "ExecuteEnemyTurn"));

    // 몬스터 턴 반복문이 쓰는 'Enemies.ToList()'를 아래 OrderForTurn으로 교체
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var toList = AccessTools.Method(typeof(Enumerable), nameof(Enumerable.ToList)).MakeGenericMethod(typeof(Creature));
        var orderForTurn = AccessTools.Method(typeof(PunchConstructTurnOrderPatch), nameof(OrderForTurn));

        var codes = instructions.ToList();
        int replaced = 0;
        foreach (var code in codes)
        {
            if (!code.Calls(toList)) continue;
            code.opcode = OpCodes.Call;
            code.operand = orderForTurn;
            replaced++;
        }
        if (replaced != 1) MainFile.Logger.Error($"[권투형 구조체] 행동 순서 패치 위치 {replaced}곳 (1곳이어야 함)");
        return codes;
    }

    public static List<Creature> OrderForTurn(IEnumerable<Creature> enemies)
    {
        var order = enemies.ToList();
        for (int i = 0; i < order.Count; i++)
        {
            if (!Uses(order[i], StrongPunch)) continue;
            int fast = order.FindIndex(i + 1, c => Uses(c, FastPunch));
            if (fast < 0) continue;

            (order[i], order[fast]) = (order[fast], order[i]);
            MainFile.Logger.Info("[권투형 구조체] FAST_PUNCH_MOVE를 먼저 실행");
        }
        return order;
    }

    static bool Uses(Creature creature, string moveId) =>
        creature.Monster is PunchConstruct monster && monster.NextMove?.StateId == moveId;
}
