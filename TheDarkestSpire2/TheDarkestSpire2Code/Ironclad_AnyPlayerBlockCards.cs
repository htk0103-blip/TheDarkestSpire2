using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Powers;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  [아이언클래드] 즉시 방어도 스킬 → 플레이어 1명(나 포함) 대상
//  공통 동작은 AnyPlayerBlockCards.cs 참고. 악마의 방패는 이미 아군 대상이라 제외.
// ============================================================================
public static class Ironclad_AnyPlayerBlockCards
{
    public static readonly Type[] Cards =
    {
        typeof(Armaments),      // 전투장비
        typeof(BloodWall),      // 피의 벽
        typeof(Colossus),       // 거상
        typeof(DefendIronclad), // 수비
        typeof(EvilEye),        // 악마의 눈
        typeof(ExpectAFight),   // 싸움 준비
        typeof(FlameBarrier),   // 화염 장벽
        typeof(Impervious),     // 무적
        typeof(SecondWind),     // 기사회생
        typeof(ShrugItOff),     // 흘려보내기
        typeof(Taunt),          // 도발 (개별 수정 아래)
        typeof(TrueGrit),       // 진정한 끈기
    };
}

// 도발: 고른 플레이어에게 방어도, '모든 적'에게 취약
[HarmonyPatch(typeof(Taunt), "OnPlay")]
public static class Ironclad_Taunt_OnPlayPatch
{
    static bool Prefix(Taunt __instance, PlayerChoiceContext choiceContext, CardPlay cardPlay, ref Task __result)
    {
        if (!MultiplayerMode.Active) return true; // 모드 꺼짐(1~3인): 원본 효과
        __result = NewOnPlay(__instance, choiceContext, cardPlay);
        return false; // 원본 OnPlay는 실행하지 않음
    }

    static async Task NewOnPlay(Taunt card, PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        var owner = card.Owner.Creature;
        await CreatureCmd.TriggerAnim(owner, "Cast", card.Owner.Character.CastAnimDelay);
        await CreatureCmd.GainBlock(AnyPlayerBlockCards.BlockTarget(card, cardPlay), card.DynamicVars.Block, cardPlay);
        var enemies = card.CombatState?.HittableEnemies.ToList() ?? new List<Creature>();
        if (enemies.Count > 0)
        {
            await PowerCmd.Apply<VulnerablePower>(choiceContext, enemies, card.DynamicVars.Vulnerable.BaseValue, owner, card);
        }
    }
}
