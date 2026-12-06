using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models.Monsters;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  잊힌 자(TheForgotten) - 불쾌한 기운(MIASMA): 플레이어 민첩 감소 2 → 3
//  - 원본: 플레이어들의 민첩을 2 빼앗고(감소), 잊힌 자가 민첩 2를 얻음 + 방어도 8
//  - 변경: 플레이어 민첩 감소만 3으로. 잊힌 자가 얻는 민첩은 원본 그대로 2
//  - 모드 꺼짐(1~3인)은 원본 그대로
// ============================================================================
[HarmonyPatch]
public static class ForgottenMiasmaPatch
{
    const int PlayerDexLoss = 3;

    static readonly MethodInfo OriginalAmount =
        AccessTools.PropertyGetter(typeof(TheForgotten), "DebilitatingSmogDexStealAmount");
    static readonly Func<TheForgotten, int> GetOriginalAmount =
        AccessTools.MethodDelegate<Func<TheForgotten, int>>(OriginalAmount);

    static MethodBase TargetMethod() =>
        AccessTools.AsyncMoveNext(AccessTools.Method(typeof(TheForgotten), "MiasmaMove"));

    // 처음 나오는 '빼앗는 양'(플레이어에게 마이너스로 주는 쪽)만 교체. 두 번째(잊힌 자가 얻는 양)는 그대로
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var replacement = AccessTools.Method(typeof(ForgottenMiasmaPatch), nameof(DexLossForPlayers));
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
        if (!replaced) MainFile.Logger.Error("[잊힌 자 불쾌한 기운] 패치 위치를 찾지 못함 → 원본 수치 사용");
        return codes;
    }

    public static int DexLossForPlayers(TheForgotten monster) =>
        MultiplayerMode.Active ? PlayerDexLoss : GetOriginalAmount(monster);
}
