namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  [풀] 즉시 방어도 스킬 → 플레이어 1명(나 포함) 대상
//  공통 동작은 AnyPlayerBlockCards.cs 참고. 방어도 외 부가 효과(멜로디, 파워,
//  카드 생성, 자동 사용 등)는 모두 사용자에게 적용되므로 개별 패치 없음.
//  ※ 와-초(WahCho), 와-초-키(WahChoKi)는 적 1명을 고르는 공격 카드라 제외
// ============================================================================
public static class Fool_AnyPlayerBlockCards
{
    public static readonly Type[] Cards =
    {
        typeof(MegaCrit.Sts2.Core.Models.Cards.ChoBarbs),        // 파워(ChoBarbsPower)는 나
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
