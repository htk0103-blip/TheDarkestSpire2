using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Powers;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  [리젠트] 즉시 방어도 스킬 → 플레이어 1명(나 포함) 대상
//  공통 동작은 AnyPlayerBlockCards.cs 참고. 방어도 외 부가 효과는 사용자에게.
//  - 빛의 흐름: 다음 턴 방어도도 고른 대상에게 (사일런트 구르기와 같은 방식)
//  - 반사: 반사 효과도 고른 대상에게 (사일런트 흐릿함과 같은 방식)
//  - 별자리(Constellation): 원래 '다른 플레이어' 대상이라 그대로 둠 (악마의 방패와 같음)
// ============================================================================
public static class Regent_AnyPlayerBlockCards
{
    public static readonly Type[] Cards =
    {
        typeof(Bulwark),            // 보루 (단조는 나)
        typeof(CloakOfStars),       // 별의 망토
        typeof(CosmicIndifference), // 우주적 무관심 (카드 이동은 나)
        typeof(DefendRegent),       // 수비
        typeof(GatherLight),        // 빛 거두기 (별은 나)
        typeof(Glitterstream),      // 빛의 흐름 (개별 수정 아래)
        typeof(IAmInvincible),      // 나는 무적이다
        typeof(ManifestAuthority),  // 권위 행사 (무색 카드는 나)
        typeof(ParticleWall),       // 입자 벽
        typeof(Patter),             // 별무리 (활력은 나)
        typeof(Reflect),            // 반사 (개별 수정 아래)
    };
}

// 빛의 흐름: 고른 플레이어에게 방어도 + 다음 턴 방어도도 그 플레이어에게
// 다음 턴 방어도 수치는 받는 플레이어의 민첩/손상 기준으로 계산
[HarmonyPatch(typeof(Glitterstream), "OnPlay")]
public static class Regent_Glitterstream_OnPlayPatch
{
    static bool Prefix(Glitterstream __instance, PlayerChoiceContext choiceContext, CardPlay cardPlay, ref Task __result)
    {
        if (!MultiplayerMode.Active) return true; // 모드 꺼짐(1~3인): 원본 효과
        __result = NewOnPlay(__instance, choiceContext, cardPlay);
        return false;
    }

    static async Task NewOnPlay(Glitterstream card, PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        var owner = card.Owner.Creature;
        var target = AnyPlayerBlockCards.BlockTarget(card, cardPlay);
        await CreatureCmd.TriggerAnim(owner, "Cast", card.Owner.Character.CastAnimDelay);
        BlockVar nextVar = (BlockVar)card.DynamicVars["BlockNextTurn"];
        decimal nextAmount = Hook.ModifyBlock(card.CombatState!, target, nextVar.BaseValue, nextVar.Props, card, cardPlay, out IEnumerable<AbstractModel> _);
        await CreatureCmd.GainBlock(target, card.DynamicVars.Block, cardPlay);
        await PowerCmd.Apply<BlockNextTurnPower>(choiceContext, target, nextAmount, owner, card);
    }
}

// 반사: 고른 플레이어에게 방어도 + 그 플레이어가 막은 공격 피해를 반사
[HarmonyPatch(typeof(Reflect), "OnPlay")]
public static class Regent_Reflect_OnPlayPatch
{
    static bool Prefix(Reflect __instance, PlayerChoiceContext choiceContext, CardPlay cardPlay, ref Task __result)
    {
        if (!MultiplayerMode.Active) return true; // 모드 꺼짐(1~3인): 원본 효과
        __result = NewOnPlay(__instance, choiceContext, cardPlay);
        return false;
    }

    static async Task NewOnPlay(Reflect card, PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        var owner = card.Owner.Creature;
        var target = AnyPlayerBlockCards.BlockTarget(card, cardPlay);
        await CreatureCmd.TriggerAnim(owner, "Cast", card.Owner.Character.CastAnimDelay);
        await CreatureCmd.GainBlock(target, card.DynamicVars.Block, cardPlay);
        await PowerCmd.Apply<ReflectPower>(choiceContext, target, 1m, owner, card);
    }
}
