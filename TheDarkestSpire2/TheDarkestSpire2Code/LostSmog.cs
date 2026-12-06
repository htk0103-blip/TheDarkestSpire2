using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models.Monsters;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  사라진 자(TheLost) - 쇠약의 안개(DEBILITATING_SMOG): 플레이어 힘 감소 2 → 3
//  - 원본: 플레이어들의 힘을 2 빼앗고(감소), 사라진 자가 힘 2를 얻음
//  - 변경: 플레이어 힘 감소만 3으로. 사라진 자가 얻는 힘은 원본 그대로 2
//  - 잊힌 자 불쾌한 기운(ForgottenMiasma.cs)과 같은 방식
//  - 모드 꺼짐(1~3인)은 원본 그대로
// ============================================================================
[HarmonyPatch]
public static class LostSmogPatch
{
    const int PlayerStrengthLoss = 3;

    static readonly MethodInfo OriginalAmount =
        AccessTools.PropertyGetter(typeof(TheLost), "DebilitatingSmogStrengthStealAmount");
    static readonly Func<TheLost, int> GetOriginalAmount =
        AccessTools.MethodDelegate<Func<TheLost, int>>(OriginalAmount);

    static MethodBase TargetMethod() =>
        AccessTools.AsyncMoveNext(AccessTools.Method(typeof(TheLost), "DebilitatingSmogMove"));

    // 처음 나오는 '빼앗는 양'(플레이어에게 마이너스로 주는 쪽)만 교체. 두 번째(사라진 자가 얻는 양)는 그대로
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var replacement = AccessTools.Method(typeof(LostSmogPatch), nameof(StrengthLossForPlayers));
        var codes = instructions.ToList();
        bool replaced = false;
        for (int i = 0; i < codes.Count - 1; i++)
        {
            if (!codes[i].Calls(OriginalAmount) || codes[i + 1].opcode != OpCodes.Neg) continue;
            codes[i].opcode = OpCodes.Call;
            codes[i].operand = replacement;
            replaced = true;
            break;
        }
        if (!replaced) MainFile.Logger.Error("[사라진 자 쇠약의 안개] 패치 위치를 찾지 못함 → 원본 수치 사용");
        return codes;
    }

    public static int StrengthLossForPlayers(TheLost monster) =>
        MultiplayerMode.Active ? PlayerStrengthLoss : GetOriginalAmount(monster);
}
