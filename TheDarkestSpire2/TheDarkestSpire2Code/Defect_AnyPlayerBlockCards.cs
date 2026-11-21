namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  [디펙트] 즉시 방어도 스킬 → 플레이어 1명(나 포함) 대상
//  공통 동작은 AnyPlayerBlockCards.cs 참고. 방어도 외 부가 효과(영창, 카드 추가,
//  다음 턴 에너지 등)는 모두 사용자에게 적용되므로 개별 패치 없음.
// ============================================================================
public static class Defect_AnyPlayerBlockCards
{
    public static readonly Type[] Cards =
    {
        typeof(MegaCrit.Sts2.Core.Models.Cards.BoostAway),        // 가속 이탈 (어지러움은 나)
        typeof(MegaCrit.Sts2.Core.Models.Cards.BootSequence),     // 부팅 과정
        typeof(MegaCrit.Sts2.Core.Models.Cards.ChargeBattery),    // 배터리 충전 (다음 턴 에너지는 나)
        typeof(MegaCrit.Sts2.Core.Models.Cards.Compact),          // 압축 (변화는 내 손)
        typeof(MegaCrit.Sts2.Core.Models.Cards.DefendDefect),     // 수비
        typeof(MegaCrit.Sts2.Core.Models.Cards.FightThrough),     // 강행 돌파 (부상은 나)
        typeof(MegaCrit.Sts2.Core.Models.Cards.GeneticAlgorithm), // 유전 알고리즘 (영구 증가는 카드)
        typeof(MegaCrit.Sts2.Core.Models.Cards.Glacier),          // 빙하 (냉기 영창은 나)
        typeof(MegaCrit.Sts2.Core.Models.Cards.Glasswork),        // 유리 공예 (유리 영창은 나)
        typeof(MegaCrit.Sts2.Core.Models.Cards.Hologram),         // 홀로그램 (카드 회수는 나)
        typeof(MegaCrit.Sts2.Core.Models.Cards.Leap),             // 도약
        typeof(MegaCrit.Sts2.Core.Models.Cards.LightningRod),     // 피뢰침 (전기 영창은 나)
        typeof(MegaCrit.Sts2.Core.Models.Cards.ShadowShield),     // 그림자 방패 (암흑 영창은 나)
    };
}
