using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Powers;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  [사일런트] 즉시 방어도 스킬 → 플레이어 1명(나 포함) 대상
//  공통 동작은 AnyPlayerBlockCards.cs 참고. 공격 카드(돌진)는 제외.
//  - 다리 걸기: 모든 적에게 약화 1 (강화 시 2)
//  - 구르기: 다음 턴 방어도도 고른 대상에게
//  - 흐릿함: 방어도 유지 효과도 고른 대상에게
//  - 범접 불가: 대상 선택 없이 '모든 플레이어'에게 방어도 (결집(Rally)과 같은 방식, 아래 별도 패치)
// ============================================================================
public static class Silent_AnyPlayerBlockCards
{
    public static readonly Type[] Cards =
    {
        typeof(Backflip),       // 공중제비
        typeof(Blur),           // 흐릿함 (개별 수정 아래)
        typeof(CloakAndDagger), // 망토와 단검
        typeof(DefendSilent),   // 수비
        typeof(Deflect),        // 튕겨내기
        typeof(DodgeAndRoll),   // 구르기 (개별 수정 아래)
        typeof(EscapePlan),     // 탈출구
        typeof(HandTrick),      // 손기술
        typeof(LegSweep),       // 다리 걸기 (개별 수정 아래)
        typeof(Mirage),         // 신기루
        typeof(Survivor),       // 생존자
        // 범접 불가(Untouchable)는 '모든 플레이어' 대상이라 이 목록에서 제외 → 아래 개별 패치
    };
}

// 다리 걸기: 고른 플레이어에게 방어도, 모든 적에게 약화 1 (강화 시 2)
[HarmonyPatch(typeof(LegSweep), "OnPlay")]
public static class Silent_LegSweep_OnPlayPatch
{
    static bool Prefix(LegSweep __instance, PlayerChoiceContext choiceContext, CardPlay cardPlay, ref Task __result)
    {
        if (!MultiplayerMode.Active) return true; // 모드 꺼짐(1~3인): 원본 효과
        __result = NewOnPlay(__instance, choiceContext, cardPlay);
        return false;
    }

    static async Task NewOnPlay(LegSweep card, PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        var owner = card.Owner.Creature;
        await CreatureCmd.TriggerAnim(owner, "Cast", card.Owner.Character.CastAnimDelay);
        await CreatureCmd.GainBlock(AnyPlayerBlockCards.BlockTarget(card, cardPlay), card.DynamicVars.Block, cardPlay);
        decimal weak = card.IsUpgraded ? 2m : 1m;
        var enemies = card.CombatState?.HittableEnemies.ToList() ?? new List<Creature>();
        if (enemies.Count > 0)
        {
            await PowerCmd.Apply<WeakPower>(choiceContext, enemies, weak, owner, card);
        }
    }
}

// 구르기: 고른 플레이어에게 방어도 + 같은 양을 다음 턴에도 그 플레이어에게
[HarmonyPatch(typeof(DodgeAndRoll), "OnPlay")]
public static class Silent_DodgeAndRoll_OnPlayPatch
{
    static bool Prefix(DodgeAndRoll __instance, PlayerChoiceContext choiceContext, CardPlay cardPlay, ref Task __result)
    {
        if (!MultiplayerMode.Active) return true; // 모드 꺼짐(1~3인): 원본 효과
        __result = NewOnPlay(__instance, choiceContext, cardPlay);
        return false;
    }

    static async Task NewOnPlay(DodgeAndRoll card, PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        var target = AnyPlayerBlockCards.BlockTarget(card, cardPlay);
        decimal amount = await CreatureCmd.GainBlock(target, card.DynamicVars.Block, cardPlay);
        await PowerCmd.Apply<BlockNextTurnPower>(choiceContext, target, amount, card.Owner.Creature, card);
    }
}

// 흐릿함: 고른 플레이어에게 방어도 + 그 플레이어의 방어도가 다음 턴에 사라지지 않음
[HarmonyPatch(typeof(Blur), "OnPlay")]
public static class Silent_Blur_OnPlayPatch
{
    static bool Prefix(Blur __instance, PlayerChoiceContext choiceContext, CardPlay cardPlay, ref Task __result)
    {
        if (!MultiplayerMode.Active) return true; // 모드 꺼짐(1~3인): 원본 효과
        __result = NewOnPlay(__instance, choiceContext, cardPlay);
        return false;
    }

    static async Task NewOnPlay(Blur card, PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        var target = AnyPlayerBlockCards.BlockTarget(card, cardPlay);
        await CreatureCmd.GainBlock(target, card.DynamicVars.Block, cardPlay);
        await PowerCmd.Apply<BlurPower>(choiceContext, target, card.DynamicVars["Blur"].BaseValue, card.Owner.Creature, card);
    }
}

// 범접 불가: 대상 타입을 '아군 전체'(AllAllies)로 — 선택 없이 모든 플레이어가 대상
[HarmonyPatch(typeof(CardModel), nameof(CardModel.TargetType), MethodType.Getter)]
public static class Silent_Untouchable_TargetTypePatch
{
    static void Postfix(CardModel __instance, ref TargetType __result)
    {
        if (MultiplayerMode.Active && __instance is Untouchable) __result = TargetType.AllAllies;
    }
}

// 범접 불가: 살아 있는 모든 플레이어(나 포함)에게 방어도 — 원본 결집(Rally) 카드와 같은 방식
[HarmonyPatch(typeof(Untouchable), "OnPlay")]
public static class Silent_Untouchable_OnPlayPatch
{
    static bool Prefix(Untouchable __instance, PlayerChoiceContext choiceContext, CardPlay cardPlay, ref Task __result)
    {
        if (!MultiplayerMode.Active) return true; // 모드 꺼짐(1~3인): 원본 효과
        __result = NewOnPlay(__instance, cardPlay);
        return false;
    }

    static async Task NewOnPlay(Untouchable card, CardPlay cardPlay)
    {
        var players = card.CombatState?.GetTeammatesOf(card.Owner.Creature)
            .Where(c => c != null && c.IsAlive && c.IsPlayer)
            .ToList() ?? new List<Creature> { card.Owner.Creature };
        foreach (var player in players)
        {
            await CreatureCmd.GainBlock(player, card.DynamicVars.Block, cardPlay);
        }
    }
}
