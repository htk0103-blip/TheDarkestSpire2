using BaseLib.Abstracts;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Powers;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Vfx;
using MegaCrit.Sts2.Core.ValueProps;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  로켓(카이저 게 보스의 오른쪽 집게) - 폭탄 버프
//  - 전투 시작 때 로켓에게 '폭탄' 버프를 붙임 (아이콘은 폭탄 카드의 버프 아이콘)
//  - ROCKET_CLAW_MOVE 공격이 끝나면, 방어도에 막히지 않은 피해만큼
//    2, 3, 4번 위치(살아 있는 캐릭터 기준 번호)의 캐릭터에게 피해를 줌
//    · 집게에 원래 맞은 캐릭터는 폭발에서 빠짐 (골골이 등이 대신 맞아도 원래 대상은 빠짐)
//    · 이 폭발 피해는 힘·취약·포위됨(뒤에서 맞으면 50% 증가) 등의 영향을 받지 않고, 방어도로는 막을 수 있음
//    · 골골이가 살아 있으면 방어도에 막히지 않은 폭발 피해를 골골이가 대신 받음 (공격 피해처럼)
//    · 막히지 않은 피해가 0이면 폭발하지 않음
//  - 모드 꺼짐(1~3인)은 버프를 붙이지 않음 → 원본 그대로
// ============================================================================
public sealed class RocketBombPower : CustomPowerModel
{
    public const string ClawMove = "ROCKET_CLAW_MOVE";
    static readonly int[] HitPositions = { 2, 3, 4 };

    /// <summary>로켓 폭발 피해를 주는 중이면 true</summary>
    public static bool Exploding { get; private set; }

    public override PowerType Type => PowerType.Buff;
    public override PowerStackType StackType => PowerStackType.Single; // 숫자 없이 아이콘만

    // 아이콘: 폭탄 카드가 주는 '폭탄' 버프 그림을 그대로 사용
    public override string? CustomPackedIconPath => ModelDb.Power<TheBombPower>().PackedIconPath;
    public override string? CustomBigIconPath => ModelDb.Power<TheBombPower>().ResolvedBigIconPath;

    // 이름·설명 (한국어 / 그 외 언어는 영어)
    public override List<(string, string)>? Localization => LocManager.Instance?.Language switch
    {
        "kor" => new PowerLoc("폭탄",
            "폭발합니다! 방어도에 막히지 않은 피해만큼 2, 3, 4 열 캐릭터에게 피해를 줍니다.",
            "폭발합니다! 방어도에 막히지 않은 피해만큼 2, 3, 4 열 캐릭터에게 피해를 줍니다."),
        _ => new PowerLoc("Bomb",
            "Explodes! Deals damage equal to the unblocked damage to characters in rows 2, 3 and 4.",
            "Explodes! Deals damage equal to the unblocked damage to characters in rows 2, 3 and 4."),
    };

    public override async Task AfterAttack(PlayerChoiceContext choiceContext, AttackCommand command)
    {
        if (!MultiplayerMode.Active) return;
        var monster = Owner?.Monster;
        if (monster == null || command.Attacker != Owner || !monster.IsPerformingMove) return;
        if (monster.NextMove?.StateId != ClawMove) return;

        // 방어도에 막히지 않은 피해 (골골이 등이 대신 맞은 것도 포함)
        var results = command.Results.SelectMany(hit => hit).ToList();
        int unblocked = results.Sum(result => result.UnblockedDamage);
        if (unblocked <= 0) return;

        // 원래 맞은 캐릭터 (대신 맞은 소환수가 아니라 원래 노렸던 대상)
        var hitCreatures = results.Select(result => result.OriginalTarget).ToHashSet();

        var targets = CombatState.Players
            .Select(player => player.Creature)
            .Where(creature => creature is { IsAlive: true }
                               && !hitCreatures.Contains(creature)
                               && HitPositions.Contains(PlayerPositions.GetLiving(creature)))
            .OrderBy(PlayerPositions.GetLiving)
            .ToList();
        if (targets.Count == 0) return;

        MainFile.Logger.Info($"[로켓 폭탄] 막히지 않은 피해 {unblocked} → 위치 {string.Join(",", targets.Select(PlayerPositions.GetLiving))}");

        // 폭탄 버프와 같은 연출: 아이콘 반짝 → 연기 → 피해
        Flash();
        await Cmd.CustomScaledWait(0.2f, 0.4f);
        foreach (var target in targets)
        {
            NCombatRoom.Instance?.CombatVfxContainer.AddChildSafely(NFireSmokePuffVfx.Create(target));
        }
        await Cmd.CustomScaledWait(0.2f, 0.4f);
        // 피해 주는 쪽을 비워 둠(null) → 포위됨처럼 '누가 때렸는지' 보고 피해를 늘리는 효과가 붙지 않음
        Exploding = true; // 폭발 중에는 골골이가 대신 맞아 줌 (아래 RocketBombPower_OstyPatch)
        try
        {
            await CreatureCmd.Damage(choiceContext, targets, unblocked, ValueProp.Unpowered, null, null, null);
        }
        finally
        {
            Exploding = false;
        }
    }
}

// 전투 시작 때 로켓에게 폭탄 버프 붙이기 (원래 시작 버프들을 붙인 다음)
[HarmonyPatch(typeof(Rocket), nameof(Rocket.AfterAddedToRoom))]
public static class RocketBombPower_AddPatch
{
    static void Postfix(Rocket __instance, ref Task __result)
    {
        if (!MultiplayerMode.Active) return;
        __result = AddBomb(__result, __instance);
    }

    static async Task AddBomb(Task original, Rocket rocket)
    {
        await original;
        var creature = rocket.Creature;
        if (creature == null || !creature.IsAlive) return;
        await PowerCmd.Apply<RocketBombPower>(new ThrowingPlayerChoiceContext(), creature, 1m, creature, null);
    }
}

// 골골이(살신성인)는 원래 '공격 피해'만 대신 받음 → 로켓 폭발 피해도 대신 받게 함
// (원래 규칙과 같이: 골골이가 살아 있고, 맞는 사람이 골골이 주인일 때, 방어도에 막히지 않은 피해만)
[HarmonyPatch(typeof(DieForYouPower), nameof(DieForYouPower.ModifyUnblockedDamageTarget))]
public static class RocketBombPower_OstyPatch
{
    static void Postfix(DieForYouPower __instance, Creature target, ref Creature __result)
    {
        if (!MultiplayerMode.Active || !RocketBombPower.Exploding) return;
        var osty = __instance.Owner;
        if (osty == null || osty.IsDead || target != osty.PetOwner?.Creature) return;
        __result = osty;
    }
}
