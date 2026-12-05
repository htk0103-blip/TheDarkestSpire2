using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  진듸기(Myte)의 유독성 풍요(TOXIC_MOVE): 유독성 카드를 2장 → 3장
//  - 실제로 넣는 장수와 의도 아이콘에 보이는 숫자를 모두 바꿈
//  - 모드 꺼짐(1~3인)은 원본 그대로 2장
// ============================================================================
public static class MyteToxicCount
{
    const int Original = 2;
    const int Modded = 3;

    public static int Count() => MultiplayerMode.Active ? Modded : Original;
}

// 실제로 카드를 넣는 부분: AddToCombatAndPreview<Toxic>(대상, 더미 종류, 장수, 만든 이, 위치)의 '장수'를 교체
[HarmonyPatch]
public static class MyteToxicCount_MovePatch
{
    static MethodBase TargetMethod() =>
        AccessTools.AsyncMoveNext(AccessTools.Method(typeof(Myte), "ToxicMove"));

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var count = AccessTools.Method(typeof(MyteToxicCount), nameof(MyteToxicCount.Count));
        var codes = instructions.ToList();
        int replaced = 0;
        for (int i = 3; i < codes.Count; i++)
        {
            if (codes[i].operand is not MethodInfo m || m.Name != "AddToCombatAndPreview") continue;
            // 호출 바로 앞: 장수(2), 만든 이(null), 위치 순서로 쌓임 → 3칸 앞이 장수
            var countCode = codes[i - 3];
            if (!countCode.LoadsConstant(2L)) continue;
            countCode.opcode = OpCodes.Call;
            countCode.operand = count;
            replaced++;
        }
        if (replaced != 1) MainFile.Logger.Error($"[진듸기 유독성] 카드 장수 패치 위치 {replaced}곳 (1곳이어야 함)");
        return codes;
    }

}

// 의도 아이콘 숫자: 기술 목록을 만들 때 new StatusIntent(2)의 2를 교체
[HarmonyPatch(typeof(Myte), "GenerateMoveStateMachine")]
public static class MyteToxicCount_IntentPatch
{
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var count = AccessTools.Method(typeof(MyteToxicCount), nameof(MyteToxicCount.Count));
        var statusCtor = AccessTools.Constructor(typeof(StatusIntent), new[] { typeof(int) });
        var codes = instructions.ToList();
        int replaced = 0;
        for (int i = 1; i < codes.Count; i++)
        {
            if (codes[i].opcode != OpCodes.Newobj || !Equals(codes[i].operand, statusCtor)) continue;
            if (!codes[i - 1].LoadsConstant(2L)) continue;
            codes[i - 1].opcode = OpCodes.Call;
            codes[i - 1].operand = count;
            replaced++;
        }
        if (replaced != 1) MainFile.Logger.Error($"[진듸기 유독성] 의도 숫자 패치 위치 {replaced}곳 (1곳이어야 함)");
        return codes;
    }
}
