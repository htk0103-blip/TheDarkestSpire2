using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.ValueProps;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  [공통] '방어도 카드를 플레이어 1명(나 포함) 대상으로' 바꾸는 공통 패치
//
//  캐릭터별 대상 카드 목록과 개별 카드 수정은 아래 파일에 있습니다.
//   - Ironclad_AnyPlayerBlockCards.cs
//   - Silent_AnyPlayerBlockCards.cs
//  새 캐릭터를 추가하면 그 파일의 Cards 목록을 아래 Types에 합쳐 주세요.
//
//  게임의 카드 시스템은 AnyPlayer 대상을 지원하지 않기 때문에 이렇게 구현합니다.
//   1) 카드의 대상 타입: 살아 있는 다른 플레이어가 있으면 AnyAlly, 없으면 Self
//      (AnyAlly는 게임이 이미 지원하는 '아군 1명 선택' 대상이고, 대상 검사에서 나도 허용됨)
//   2) 마우스로 대상을 고를 때만 AnyAlly → AnyPlayer로 바꿔서 '나'도 선택 가능하게 함
//   3) 방어도 지급(CreatureCmd.GainBlock)의 받는 사람을 '카드 사용자' → '고른 대상'으로 바꿈
//      → 방어도 외의 부가 효과(체력 손실, 파워, 드로우 등)는 원래대로 카드 사용자에게 적용됨
// ============================================================================
public static class AnyPlayerBlockCards
{
    public static readonly HashSet<Type> Types = new(
        Ironclad_AnyPlayerBlockCards.Cards
            .Concat(Silent_AnyPlayerBlockCards.Cards)
            .Concat(Regent_AnyPlayerBlockCards.Cards)
            .Concat(Necrobinder_AnyPlayerBlockCards.Cards)
            .Concat(Defect_AnyPlayerBlockCards.Cards)
            .Concat(Colorless_AnyPlayerBlockCards.Cards)
            .Concat(Fool_AnyPlayerBlockCards.Cards));

    public static bool Is(CardModel? card) => MultiplayerMode.Active && card != null && Types.Contains(card.GetType());

    /// 전투 중이고, 나 말고 살아 있는 플레이어가 있는지
    public static bool HasOtherLivingPlayer(CardModel card)
    {
        try
        {
            var combat = card.CombatState;
            if (combat == null) return false;
            return combat.PlayerCreatures.Count(c => c.IsAlive) > 1;
        }
        catch
        {
            // 덱/보상 화면의 원본(읽기 전용) 카드 등은 여기로 옴
            return false;
        }
    }

    /// 방어도를 받을 사람: 고른 플레이어, 없으면(혼자일 때 등) 카드 사용자
    public static Creature BlockTarget(CardModel card, CardPlay cardPlay)
    {
        var target = cardPlay.Target;
        if (target != null && target.IsPlayer && target.IsAlive) return target;
        return card.Owner.Creature;
    }
}

// 1) 대상 타입: 다른 플레이어가 있으면 AnyAlly(선택), 혼자면 Self(선택 없이 나에게)
[HarmonyPatch(typeof(CardModel), nameof(CardModel.TargetType), MethodType.Getter)]
public static class AnyPlayerBlockCards_TargetTypePatch
{
    static void Postfix(CardModel __instance, ref TargetType __result)
    {
        if (!AnyPlayerBlockCards.Is(__instance)) return;
        __result = AnyPlayerBlockCards.HasOtherLivingPlayer(__instance) ? TargetType.AnyAlly : TargetType.Self;
    }
}

// 2) 마우스 대상 선택: 이 카드들을 끌 때는 '나'도 고를 수 있게 AnyPlayer로 바꿔서 화살표를 띄움
[HarmonyPatch]
public static class AnyPlayerBlockCards_TargetingPatch
{
    static System.Reflection.MethodBase TargetMethod() =>
        AccessTools.Method(typeof(NTargetManager), nameof(NTargetManager.StartTargeting),
            new[] { typeof(TargetType), typeof(Control), typeof(TargetMode), typeof(Func<bool>), typeof(Func<Node, bool>) });

    static void Prefix(ref TargetType validTargetsType, Control control)
    {
        if (validTargetsType == TargetType.AnyAlly && control is NCard nCard && AnyPlayerBlockCards.Is(nCard.Model))
        {
            validTargetsType = TargetType.AnyPlayer;
        }
    }
}

// 3) 방어도를 '카드 사용자' 대신 '고른 플레이어'에게
//    (BlockVar 버전은 내부에서 decimal 버전을 다시 부르므로 decimal 버전만 고치면 둘 다 적용됨)
[HarmonyPatch(typeof(CreatureCmd), nameof(CreatureCmd.GainBlock),
    new[] { typeof(Creature), typeof(decimal), typeof(ValueProp), typeof(CardPlay), typeof(bool) })]
public static class AnyPlayerBlockCards_GainBlockPatch
{
    static void Prefix(ref Creature creature, CardPlay? cardPlay)
    {
        var card = cardPlay?.Card;
        if (!AnyPlayerBlockCards.Is(card)) return;
        if (creature == card!.Owner.Creature)
        {
            creature = AnyPlayerBlockCards.BlockTarget(card, cardPlay!);
        }
    }
}
