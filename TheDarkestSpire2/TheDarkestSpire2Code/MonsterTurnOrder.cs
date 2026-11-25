using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Monsters;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  몬스터 행동 순서 (플레이어를 밀어내는 공격이 다른 공격의 대상을 바꾸지 않게)
//  - 권투형 구조체: 같은 턴에 한 마리는 강한 펀치, 다른 한 마리는 FAST_PUNCH_MOVE를 쓰면
//    FAST_PUNCH_MOVE를 먼저 실행
//  - 난폭한 습격자: BEAT_MOVE는 그 턴의 모든 몬스터 행동 중 가장 마지막에 실행
//    (여러 마리가 함께 쓰면 그들끼리는 원래 순서)
//  - 그 턴의 실행 순서만 바꿈. 몬스터 목록·화면 배치는 그대로
//  - 순서는 몬스터 의도로만 정해지므로 모든 PC에서 같음
// ============================================================================
[HarmonyPatch]
public static class MonsterTurnOrderPatch
{
    const string StrongPunch = "STRONG_PUNCH_MOVE";
    const string FastPunch = "FAST_PUNCH_MOVE";
    const string Beat = "BEAT_MOVE";

    static MethodBase TargetMethod() =>
        AccessTools.AsyncMoveNext(AccessTools.Method(typeof(CombatManager), "ExecuteEnemyTurn"));

    // 몬스터 턴 반복문이 쓰는 'Enemies.ToList()'를 아래 OrderForTurn으로 교체
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var toList = AccessTools.Method(typeof(Enumerable), nameof(Enumerable.ToList)).MakeGenericMethod(typeof(Creature));
        var orderForTurn = AccessTools.Method(typeof(MonsterTurnOrderPatch), nameof(OrderForTurn));

        var codes = instructions.ToList();
        int replaced = 0;
        foreach (var code in codes)
        {
            if (!code.Calls(toList)) continue;
            code.opcode = OpCodes.Call;
            code.operand = orderForTurn;
            replaced++;
        }
        if (replaced != 1) MainFile.Logger.Error($"[몬스터 행동 순서] 패치 위치 {replaced}곳 (1곳이어야 함)");
        return codes;
    }

    public static List<Creature> OrderForTurn(IEnumerable<Creature> enemies)
    {
        var order = enemies.ToList();
        if (!MultiplayerMode.Active) return order; // 모드 꺼짐(1~3인): 원본 순서

        // 권투형 구조체: FAST_PUNCH_MOVE를 강한 펀치보다 먼저
        for (int i = 0; i < order.Count; i++)
        {
            if (!Uses<PunchConstruct>(order[i], StrongPunch)) continue;
            int fast = order.FindIndex(i + 1, c => Uses<PunchConstruct>(c, FastPunch));
            if (fast < 0) continue;

            (order[i], order[fast]) = (order[fast], order[i]);
            MainFile.Logger.Info("[몬스터 행동 순서] FAST_PUNCH_MOVE를 먼저 실행");
        }

        // 난폭한 습격자: BEAT_MOVE를 맨 뒤로
        var last = order.Where(c => Uses<BruteRubyRaider>(c, Beat)).ToList();
        if (last.Count > 0)
        {
            order.RemoveAll(last.Contains);
            order.AddRange(last);
            MainFile.Logger.Info("[몬스터 행동 순서] BEAT_MOVE를 마지막에 실행");
        }
        return order;
    }

    static bool Uses<T>(Creature creature, string moveId) where T : MonsterModel =>
        creature.Monster is T monster && monster.NextMove?.StateId == moveId;
}
