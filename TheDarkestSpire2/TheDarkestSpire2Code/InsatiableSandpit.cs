using BaseLib.Abstracts;
using BaseLib.Patches.Localization;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Nodes.Audio;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  탐(TheInsatiable) - 모두가 함께 쓰는 모래 구덩이
//  - 원본: 대지 뒤틀기 때 플레이어마다 모래 구덩이 4 (탐에게 붙음) → 매 턴 1 감소,
//          숫자에 따라 캐릭터가 탐 쪽으로 끌려가고, 0이 되면 그 플레이어만 먹힘
//  - 변경: 대지 뒤틀기 때 탐이 '공유 모래 구덩이' 16을 얻음 (플레이어별 모래 구덩이는 없음)
//    · 탐의 턴이 시작될 때마다 3 감소, 그 뒤로 감소량이 매번 1씩 증가 (3 → 4 → 5 …)
//    · 필사적인 도주를 쓰면 누가 쓰든 공유 숫자가 1 증가
//    · 0이 되면 모든 플레이어(와 골골이 등)가 탐에게 먹혀 사망
//    · 캐릭터가 끌려가는 이동은 없음
//  - 필사적인 도주 장수(6장)·탐의 다른 기술은 원본 그대로
//  - 모드 꺼짐(1~3인)은 원본 그대로
// ============================================================================
public sealed class SharedSandpitPower : CustomPowerModel, IAddDumbVariablesToPowerDescription
{
    public const int StartAmount = 16;
    const int FirstDecrease = 3;

    int _decrease = FirstDecrease;

    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Counter;

    // 아이콘: 원래 모래 구덩이 그림
    public override string? CustomPackedIconPath => ModelDb.Power<SandpitPower>().PackedIconPath;
    public override string? CustomBigIconPath => ModelDb.Power<SandpitPower>().ResolvedBigIconPath;

    public override List<(string, string)>? Localization => LocManager.Instance?.Language switch
    {
        "kor" => new PowerLoc("모래 구덩이",
            "탐이 사용하는 파워입니다. 모든 플레이어가 함께 사용합니다.",
            "[gold]탐[/gold]의 턴이 시작될 때마다 [blue]{Decrease}[/blue] 감소하고, 감소량이 1 증가합니다. 0이 되면 모든 플레이어가 탐에게 먹혀 사망합니다."),
        _ => new PowerLoc("Sandpit",
            "A power used by The Insatiable. Shared by all players.",
            "At the start of [gold]The Insatiable[/gold]'s turn, decrease by [blue]{Decrease}[/blue], then the decrease grows by 1. At 0, ALL players are eaten and die."),
    };

    public void AddDumbVariablesToPowerDescription(LocString description)
    {
        description.Add("Decrease", _decrease);
    }

    public override async Task AfterSideTurnStartLate(CombatSide side, IReadOnlyList<Creature> participants, ICombatState combatState)
    {
        if (side != CombatSide.Enemy || Owner == null || Owner.IsDead) return;

        int decrease = Math.Min(_decrease, Amount);
        _decrease++;
        MainFile.Logger.Info($"[탐 모래 구덩이] {Amount} → {Amount - decrease} (다음 감소량 {_decrease})");

        var boss = Owner;
        var combat = boss.CombatState;
        await PowerCmd.ModifyAmount(new ThrowingPlayerChoiceContext(), this, -decrease, boss, null);
        if (Amount <= 0 && combat != null && boss.IsAlive)
        {
            await EatEveryone(boss, combat);
        }
    }

    public override Task AfterPowerAmountChanged(PlayerChoiceContext choiceContext, PowerModel power, decimal amount, Creature? applier, CardModel? cardSource)
    {
        if (power == this)
        {
            // 배경 음악 긴장도: 남은 숫자가 적을수록 높아짐 (원본은 플레이어별 숫자 4 기준)
            int stage = Mathf.Clamp(6 - (int)Math.Ceiling(Amount / 4.0), 0, 5);
            NRunMusicController.Instance?.UpdateMusicParameter(TheInsatiable.TheInsatiableTrackName, stage);
        }
        return Task.CompletedTask;
    }

    /// <summary>모든 플레이어(와 소환수)를 먹어 치움 (원본 모래 구덩이의 연출을 모두에게)</summary>
    static async Task EatEveryone(Creature boss, ICombatState combat)
    {
        MainFile.Logger.Info("[탐 모래 구덩이] 0 → 모든 플레이어가 먹힘");
        var victims = combat.Players
            .Select(p => p.Creature)
            .Where(c => c is { IsAlive: true })
            .SelectMany(c => new[] { c }.Concat(c.Pets))
            .ToList();

        SfxCmd.Play("event:/sfx/enemy/enemy_attacks/the_insatiable/the_insatiable_finisher");
        await CreatureCmd.TriggerAnim(boss, "EatPlayerTrigger", 0f);
        await Cmd.Wait(0.5f);
        foreach (var victim in victims)
        {
            var node = NCombatRoom.Instance?.GetCreatureNode(victim);
            if (node != null) node.Visuals.Visible = false;
            if (victim.IsPlayer || victim.Monster is Osty)
            {
                await CreatureCmd.Kill(victim, null, force: true);
            }
        }
    }
}

// 대지 뒤틀기: 플레이어별 모래 구덩이 대신 탐이 공유 모래 구덩이 16을 얻음 (나머지는 원본과 같음)
[HarmonyPatch(typeof(TheInsatiable), "LiquifyMove")]
public static class SharedSandpit_LiquifyPatch
{
    static readonly Action<TheInsatiable, bool> SetHasLiquified =
        AccessTools.MethodDelegate<Action<TheInsatiable, bool>>(AccessTools.PropertySetter(typeof(TheInsatiable), "HasLiquified"));

    static bool Prefix(TheInsatiable __instance, IReadOnlyList<Creature> targets, ref Task __result)
    {
        if (!MultiplayerMode.Active) return true;
        __result = Liquify(__instance, targets);
        return false;
    }

    static async Task Liquify(TheInsatiable insatiable, IReadOnlyList<Creature> targets)
    {
        var boss = insatiable.Creature;
        var combat = insatiable.CombatState;

        SfxCmd.Play("event:/sfx/enemy/enemy_attacks/the_insatiable/the_insatiable_liquify_ground");
        await CreatureCmd.TriggerAnim(boss, "LiquifySand", 0f);
        await Cmd.Wait(0.5f);
        VfxCmd.PlayOnCreatureCenter(boss, "vfx/vfx_scream");
        await Cmd.Wait(0.75f);

        await PowerCmd.Apply<SharedSandpitPower>(new ThrowingPlayerChoiceContext(), boss, SharedSandpitPower.StartAmount, boss, null);

        // 필사적인 도주 6장 (뽑을 카드 3장, 버린 카드 3장) - 원본과 같음
        foreach (var target in targets)
        {
            var player = target.Player ?? target.PetOwner;
            if (player == null || combat == null) continue;
            var statusCards = new List<CardPileAddResult>();
            for (int i = 0; i < 6; i++)
            {
                var card = combat.CreateCard<FranticEscape>(player);
                var pile = i < 3 ? PileType.Draw : PileType.Discard;
                statusCards.Add(await CardPileCmd.AddGeneratedCardToCombat(card, pile, null, CardPilePosition.Random));
            }
            if (LocalContext.IsMe(player))
            {
                CardCmd.PreviewCardPileAdd(statusCards);
                await Cmd.Wait(1f);
            }
        }
        SetHasLiquified(insatiable, true);
    }
}

// 필사적인 도주: 공유 모래 구덩이를 1 증가 (원래 효과인 '비용 1 증가'는 그대로)
[HarmonyPatch(typeof(FranticEscape), "OnPlay")]
public static class SharedSandpit_FranticEscapePatch
{
    static void Postfix(FranticEscape __instance, PlayerChoiceContext choiceContext, ref Task __result)
    {
        if (!MultiplayerMode.Active) return;
        __result = AddOne(__result, __instance, choiceContext);
    }

    static async Task AddOne(Task original, FranticEscape card, PlayerChoiceContext choiceContext)
    {
        await original;
        var power = SharedSandpit.Find(card.CombatState);
        if (power != null)
        {
            await PowerCmd.ModifyAmount(choiceContext, power, 1m, power.Owner, card);
        }
    }
}

// 필사적인 도주 카드에 마우스를 올리면 공유 모래 구덩이 설명을 보여 줌
[HarmonyPatch(typeof(FranticEscape), "ExtraHoverTips", MethodType.Getter)]
public static class SharedSandpit_FranticEscapeTipPatch
{
    static void Postfix(FranticEscape __instance, ref IEnumerable<IHoverTip> __result)
    {
        if (!MultiplayerMode.Active) return;
        var power = SharedSandpit.Find(__instance.CombatState);
        __result = power != null ? power.HoverTips : new[] { HoverTipFactory.FromPower<SharedSandpitPower>() };
    }
}

public static class SharedSandpit
{
    public static SharedSandpitPower? Find(ICombatState? combat) =>
        combat?.Enemies.Select(c => c.GetPower<SharedSandpitPower>()).FirstOrDefault(p => p != null);
}
