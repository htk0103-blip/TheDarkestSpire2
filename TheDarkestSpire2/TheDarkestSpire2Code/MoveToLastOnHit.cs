using HarmonyLib;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Monsters;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  몬스터 기술에 맞으면 곧바로 마지막 위치로 이동
//  - 대상 기술은 아래 IsMoveToLastAttack에 한 줄씩 추가
//  - 방어도로 피해를 전부 막아도 '맞은 것'으로 봄
//  - 골골이·우피가 대신 맞아도 원래 대상이었던 플레이어가 이동
//  - 맞고 죽은 플레이어는 이동하지 않음
//  - 여러 명이 맞으면 그 사람들끼리의 앞뒤 순서를 유지한 채 뒤로 이동
//  - 이동한 위치는 그 전투에서만 유지
//  - 공격이 끝나는 시점은 모든 PC에서 같은 순서로 실행되므로 위치도 똑같이 바뀜
//  - 권투형 구조체 두 마리의 행동 순서는 PunchConstructTurnOrder.cs 참고
// ============================================================================
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterAttack))]
public static class MoveToLastOnHitPatch
{
    static bool IsMoveToLastAttack(MonsterModel monster) => monster switch
    {
        CeremonialBeast => monster.NextMove?.StateId == "STOMP_MOVE",        // 의식의 신수 - 발구르기
        PunchConstruct => monster.NextMove?.StateId == "STRONG_PUNCH_MOVE",  // 권투형 구조체 - 강한 펀치
        _ => false,
    };

    static void Prefix(AttackCommand command)
    {
        var monster = command.Attacker?.Monster;
        if (monster == null || !monster.IsPerformingMove || !IsMoveToLastAttack(monster)) return;

        List<Player> hitPlayers = command.Results
            .SelectMany(hit => hit)
            .Select(result => result.OriginalTarget)
            .Where(target => target is { IsPlayer: true, IsAlive: true })
            .Select(target => target.Player!)
            .Distinct()
            .OrderBy(PlayerPositions.Get)
            .ToList();

        bool moved = false;
        foreach (var player in hitPlayers)
        {
            moved |= PlayerPositions.MoveToLast(player);
        }
        if (!moved) return;

        MainFile.Logger.Info($"[마지막 위치 이동] {monster.Id.Entry} {monster.NextMove?.StateId}: {string.Join(",", hitPlayers.Select(p => p.NetId))}");
        PositionSwapVisuals.Refresh();
    }
}
