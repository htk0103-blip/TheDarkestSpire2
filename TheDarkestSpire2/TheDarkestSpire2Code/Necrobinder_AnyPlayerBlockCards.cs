using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  [네크로바인더] 즉시 방어도 카드 → 플레이어 1명(나 포함) 대상
//  공통 동작은 AnyPlayerBlockCards.cs 참고. 방어도 외 부가 효과는 사용자에게.
//  - 반항: 약화는 무작위 적 1명에게, 약화 수치 1 → 2 (개별 수정 아래)
//  - 뼛조각: 공격 카드지만 포함 (골골이 피해·죽음은 그대로, 방어도만 고른 대상에게)
//  - 비관적인 맥박: 종말은 원래대로 모든 적에게
//  - 희생: 골골이 최대 체력 x3 방어도를 고른 대상에게
// ============================================================================
public static class Necrobinder_AnyPlayerBlockCards
{
    public static readonly Type[] Cards =
    {
        typeof(BoneShards),         // 뼛조각 (공격)
        typeof(DeathsDoor),         // 죽음의 문턱 (추가 방어도도 같은 대상에게)
        typeof(DefendNecrobinder),  // 수비
        typeof(Defy),               // 반항 (개별 수정 아래)
        typeof(Delay),              // 지연 (다음 턴 에너지는 나)
        typeof(GraveWarden),        // 무덤지기 (영혼은 나)
        typeof(Melancholy),         // 비애
        typeof(NegativePulse),      // 비관적인 맥박
        typeof(PullAggro),          // 시선 유도 (소환은 나)
        typeof(Sacrifice),          // 희생
        typeof(Undeath),            // 불사 (복사본은 나)
    };
}

// 반항: 고른 플레이어에게 방어도, 무작위 적 1명에게 약화
[HarmonyPatch(typeof(Defy), "OnPlay")]
public static class Necrobinder_Defy_OnPlayPatch
{
    static bool Prefix(Defy __instance, PlayerChoiceContext choiceContext, CardPlay cardPlay, ref Task __result)
    {
        if (!MultiplayerMode.Active) return true; // 모드 꺼짐(1~3인): 원본 효과
        __result = NewOnPlay(__instance, choiceContext, cardPlay);
        return false;
    }

    static async Task NewOnPlay(Defy card, PlayerChoiceContext choiceContext, CardPlay cardPlay)
    {
        var owner = card.Owner.Creature;
        await CreatureCmd.TriggerAnim(owner, "Cast", card.Owner.Character.CastAnimDelay);
        await CreatureCmd.GainBlock(AnyPlayerBlockCards.BlockTarget(card, cardPlay), card.DynamicVars.Block, cardPlay);
        var enemies = card.CombatState?.HittableEnemies.ToList();
        if (enemies == null || enemies.Count == 0) return;
        // 멀티 동기화를 위해 게임의 전투 대상 RNG 사용 (교활 자동 사용과 같은 RNG)
        var enemy = card.Owner.RunState.Rng.CombatTargets.NextItem(enemies);
        if (enemy != null)
        {
            await PowerCmd.Apply<WeakPower>(choiceContext, enemy, card.DynamicVars.Weak.BaseValue, owner, card);
        }
    }
}

// 반항: 약화 수치 1 → 2 (방어도 6, 강화 +3은 원본 그대로)
// 카드 수치 정의(CanonicalVars)를 바꾸므로 카드 설명의 숫자도 자동으로 2로 표시됨
[HarmonyPatch(typeof(Defy), "CanonicalVars", MethodType.Getter)]
public static class Necrobinder_Defy_VarsPatch
{
    static void Postfix(ref IEnumerable<DynamicVar> __result)
    {
        if (!MultiplayerMode.Active) return; // 모드 꺼짐(1~3인): 원본 수치
        __result = new DynamicVar[]
        {
            new BlockVar(6m, ValueProp.Move),
            new PowerVar<WeakPower>(2m),
        };
    }
}
