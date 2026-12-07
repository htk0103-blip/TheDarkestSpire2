namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  [풀] 즉시 방어도 스킬 → 플레이어 1명(나 포함) 대상
//  공통 동작은 AnyPlayerBlockCards.cs 참고. 방어도 외 부가 효과(멜로디, 파워,
//  카드 생성, 자동 사용 등)는 사용자에게 적용. 예외: 초 미늘의 가시는 고른 플레이어에게 (아래 패치).
//  ※ 와-초(WahCho), 와-초-키(WahChoKi)는 적 1명을 고르는 공격 카드라 제외
// ============================================================================
public static class Fool_AnyPlayerBlockCards
{
    public static readonly Type[] Cards =
    {
        typeof(MegaCrit.Sts2.Core.Models.Cards.ChoBarbs),        // 가시(ChoBarbsPower)도 고른 플레이어 (개별 수정 아래)
        typeof(MegaCrit.Sts2.Core.Models.Cards.ChoChorus),       // 카드 자동 사용은 나
        typeof(MegaCrit.Sts2.Core.Models.Cards.ChoFirm),         // 화살 보유 조건은 나 기준
        typeof(MegaCrit.Sts2.Core.Models.Cards.ChoKi),           // 스트레치 수치/부여는 나
        typeof(MegaCrit.Sts2.Core.Models.Cards.ChoLimbs),
        typeof(MegaCrit.Sts2.Core.Models.Cards.ChoReady),        // 조준(AimPower)은 나
        typeof(MegaCrit.Sts2.Core.Models.Cards.DefendFool),      // 수비
        typeof(MegaCrit.Sts2.Core.Models.Cards.HarmonicShield),  // 방어도 수치 계산은 나 기준
        typeof(MegaCrit.Sts2.Core.Models.Cards.Jest),            // 생성 카드(Sadness)는 내 덱
        typeof(MegaCrit.Sts2.Core.Models.Cards.WhistlingArrows),
    };
}

// 초 미늘: 고른 플레이어가 방어도와 이번 턴 가시를 모두 받음 (멜로디 연출은 나)
[HarmonyLib.HarmonyPatch(typeof(MegaCrit.Sts2.Core.Models.Cards.ChoBarbs), "OnPlay")]
public static class Fool_ChoBarbs_OnPlayPatch
{
    static bool Prefix(MegaCrit.Sts2.Core.Models.Cards.ChoBarbs __instance,
        MegaCrit.Sts2.Core.GameActions.Multiplayer.PlayerChoiceContext choiceContext,
        MegaCrit.Sts2.Core.Entities.Cards.CardPlay cardPlay, ref Task __result)
    {
        if (!MultiplayerMode.Active) return true; // 모드 꺼짐(1~3인): 원본 효과
        __result = NewOnPlay(__instance, choiceContext, cardPlay);
        return false;
    }

    static async Task NewOnPlay(MegaCrit.Sts2.Core.Models.Cards.ChoBarbs card,
        MegaCrit.Sts2.Core.GameActions.Multiplayer.PlayerChoiceContext choiceContext,
        MegaCrit.Sts2.Core.Entities.Cards.CardPlay cardPlay)
    {
        var owner = card.Owner.Creature;
        var target = AnyPlayerBlockCards.BlockTarget(card, cardPlay);
        await MegaCrit.Sts2.Core.Commands.MelodyCmd.PlayMelodyVfx(owner, MegaCrit.Sts2.Core.Entities.Cards.CardTag.Cho);
        await MegaCrit.Sts2.Core.Commands.CreatureCmd.GainBlock(target, card.DynamicVars.Block, cardPlay);
        await MegaCrit.Sts2.Core.Commands.PowerCmd.Apply<MegaCrit.Sts2.Core.Models.Powers.ChoBarbsPower>(
            choiceContext, target, card.DynamicVars["ChoBarbsPower"].BaseValue, owner, card);
    }
}
