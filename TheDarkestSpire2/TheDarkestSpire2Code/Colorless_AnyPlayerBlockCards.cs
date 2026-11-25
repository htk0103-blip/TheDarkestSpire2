using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  [무색] 즉시 방어도 스킬 → 플레이어 1명(나 포함) 대상
//  공통 동작은 AnyPlayerBlockCards.cs 참고. 방어도 외 부가 효과는 사용자에게.
//  - 제외: 주먹다짐(공격), 부양·흉내내기·단결(원래 아군 대상 카드)
//  - 포석: 무작위 플레이어 1명(나 포함)에게 방어도, 즉사 효과 삭제 (개별 패치)
//  - 포석: 비용 0 → 1 (개별 패치)
//  - 부양: 대상은 원본 그대로(다른 플레이어), 방어도 +4 (개별 패치)
// ============================================================================
public static class Colorless_AnyPlayerBlockCards
{
    public static readonly Type[] Cards =
    {
        typeof(Equilibrium),    // 평형 (손 보존은 나)
        typeof(Finesse),        // 능숙 (카드 뽑기는 나)
        typeof(PanicButton),    // 비상 단추 (방어도 획득 불가는 나)
        typeof(UltimateDefend), // 궁극의 수비
    };
}

// 포석: 무작위 플레이어 1명에게 방어도. '막히지 않은 공격 피해를 받으면 죽음' 효과 삭제
[HarmonyPatch(typeof(TheGambit), "OnPlay")]
public static class Colorless_TheGambit_OnPlayPatch
{
    static bool Prefix(TheGambit __instance, PlayerChoiceContext choiceContext, CardPlay cardPlay, ref Task __result)
    {
        if (!MultiplayerMode.Active) return true; // 모드 꺼짐(1~3인): 원본 효과
        __result = NewOnPlay(__instance, cardPlay);
        return false;
    }

    static async Task NewOnPlay(TheGambit card, CardPlay cardPlay)
    {
        var owner = card.Owner.Creature;
        var players = card.CombatState?.PlayerCreatures.Where(c => c != null && c.IsAlive).ToList();
        // 멀티 동기화를 위해 게임의 전투 대상 RNG 사용
        var target = players is { Count: > 0 }
            ? card.Owner.RunState.Rng.CombatTargets.NextItem(players) ?? owner
            : owner;
        await CreatureCmd.GainBlock(target, card.DynamicVars.Block, cardPlay);
    }
}

// 포석: 비용 0 → 1
//  카드의 기본 비용(CanonicalEnergyCost, protected 속성)을 1로 바꿈
//  → 카드 생성 시 이 값으로 비용이 만들어지므로 손/보상/도감 등 모든 곳에 적용
[HarmonyPatch(typeof(CardModel), "CanonicalEnergyCost", MethodType.Getter)]
public static class Colorless_TheGambit_CostPatch
{
    public const int Cost = 1;

    static void Postfix(CardModel __instance, ref int __result)
    {
        if (MultiplayerMode.Active && __instance is TheGambit) __result = Cost;
    }
}

// 부양(Lift): 방어도 +4 (원본 11 → 15, 강화 +5는 그대로 → 20)
//  카드의 기본 수치 목록(CanonicalVars)에서 방어도 값만 올림
//  → 모든 카드는 이 목록으로 수치를 만들므로 손/보상/도감/강화 미리보기 모두 적용
//  (게임이 저장해 둔 값은 MultiplayerMode가 켜고 끌 때 비워서 다시 읽게 함)
[HarmonyPatch(typeof(Lift), "CanonicalVars", MethodType.Getter)]
public static class Colorless_Lift_BlockPatch
{
    public const decimal BonusBlock = 4m;

    static void Postfix(IEnumerable<DynamicVar> __result)
    {
        if (!MultiplayerMode.Active) return; // 모드 꺼짐(1~3인): 원본 수치
        foreach (var v in __result)
        {
            if (v is BlockVar block) block.BaseValue += BonusBlock;
        }
    }
}
