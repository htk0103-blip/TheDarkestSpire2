using HarmonyLib;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Monsters;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  몬스터 기술에 맞으면 곧바로 위치 이동
//  - 마지막 위치로 이동: 아래 IsMoveToLastAttack에 한 줄씩 추가
//  - 무작위 위치로 이동: 아래 IsMoveToRandomAttack에 한 줄씩 추가
//    (지금과 다른 위치로 가고, 나머지는 순서를 유지한 채 밀리거나 당겨짐)
//    무작위 값은 모든 PC에서 같음 (MonsterPatterns.SeededRandom)
//  - 몇 칸 밀기/당기기: 아래 ShiftSteps에 칸 수와 함께 한 줄씩 추가 (양수 = 뒤로, 음수 = 앞으로)
//    (맨 끝을 넘으면 맨 끝까지만, 그 자리의 사람들은 반대쪽으로 한 칸씩 움직임)
//  - 방어도로 피해를 전부 막아도 '맞은 것'으로 봄
//  - 골골이·우피가 대신 맞아도 원래 대상이었던 플레이어가 이동
//  - 맞고 죽은 플레이어는 이동하지 않음
//  - 여러 명이 맞으면 그 사람들끼리의 앞뒤 순서를 유지한 채 뒤로 이동
//  - 이동한 위치는 그 전투에서만 유지
//  - 공격이 끝나는 시점은 모든 PC에서 같은 순서로 실행되므로 위치도 똑같이 바뀜
//  - 밀어내는 공격의 행동 순서는 MonsterTurnOrder.cs 참고
// ============================================================================
[HarmonyPatch(typeof(Hook), nameof(Hook.AfterAttack))]
public static class MoveToLastOnHitPatch
{
    static bool IsMoveToLastAttack(MonsterModel monster) => monster switch
    {
        CeremonialBeast => monster.NextMove?.StateId == "STOMP_MOVE",        // 의식의 신수 - 발구르기
        PunchConstruct => monster.NextMove?.StateId == "STRONG_PUNCH_MOVE",  // 권투형 구조체 - 강한 펀치
        TerrorEel => monster.NextMove?.StateId == "CRASH_MOVE",              // 공포 장어 - 충돌
        _ => false,
    };

    static bool IsMoveToRandomAttack(MonsterModel monster) => monster switch
    {
        WaterfallGiant => monster.NextMove?.StateId == "PRESSURE_GUN_MOVE",  // 폭포 거인 - 압축포
        _ => false,
    };

    /// <summary>맞은 사람을 몇 칸 옮길지 (양수 = 뒤로, 음수 = 앞으로, 0 = 옮기지 않음)</summary>
    static int ShiftSteps(MonsterModel monster) => monster switch
    {
        HauntedShip when monster.NextMove?.StateId == "SWIPE_MOVE" => 2,     // 유령선 - 밀쳐내기
        BruteRubyRaider when monster.NextMove?.StateId == "BEAT_MOVE" => 1,  // 난폭한 습격자 - 때리기
        DampCultist when monster.NextMove?.StateId == "DARK_STRIKE_MOVE" => -2, // 흠뻑 젖은 광신자 - 어둠의 타격
        DevotedSculptor when monster.NextMove?.StateId == "SAVAGE_MOVE" => 3, // 열정적인 조각가 - 흉포한 공격
        Axebot when monster.NextMove?.StateId == "HAMMER_UPPERCUT_MOVE" => 3, // 잘라봇 - 망치 올려치기
        FrogKnight when monster.NextMove?.StateId == "TONGUE_LASH" => -3,    // 개구리 기사 - 혓바닥 채찍 (기술 ID에 _MOVE 없음)
        MechaKnight when monster.NextMove?.StateId == "HEAVY_CLEAVE_MOVE" => 2, // 기계 기사 - 묵직한 절단
        Aeonglass when monster.NextMove?.StateId == "EBB_MOVE" => 3,         // 영겁의 모래시계 - 감쇠
        FakeMerchantMonster when monster.NextMove?.StateId == "SWIPE_MOVE" => 2, // 상?인 - 밀쳐내기
        _ => 0,
    };

    static void Prefix(AttackCommand command)
    {
        var monster = command.Attacker?.Monster;
        if (!MultiplayerMode.Active || monster == null || !monster.IsPerformingMove) return;
        bool toLast = IsMoveToLastAttack(monster);
        bool toRandom = IsMoveToRandomAttack(monster);
        int shiftSteps = ShiftSteps(monster);
        if (!toLast && !toRandom && shiftSteps == 0) return;

        List<Player> hitPlayers = command.Results
            .SelectMany(hit => hit)
            .Select(result => result.OriginalTarget)
            .Where(target => target is { IsPlayer: true, IsAlive: true })
            .Select(target => target.Player!)
            .Distinct()
            .OrderBy(PlayerPositions.Get)
            .ToList();

        bool moved = false;
        if (shiftSteps > 0)
        {
            moved = PlayerPositions.PushBack(hitPlayers, shiftSteps);
        }
        else if (shiftSteps < 0)
        {
            moved = PlayerPositions.PullForward(hitPlayers, -shiftSteps);
        }
        else
        {
            foreach (var player in hitPlayers)
            {
                moved |= toLast
                    ? PlayerPositions.MoveToLast(player)
                    : PlayerPositions.MoveToRandomOther(player, MonsterPatterns.SeededRandom(monster, player.NetId));
            }
        }
        if (!moved) return;

        string kind = shiftSteps > 0 ? $"{shiftSteps}칸 뒤로"
            : shiftSteps < 0 ? $"{-shiftSteps}칸 앞으로"
            : toLast ? "마지막" : "무작위";
        MainFile.Logger.Info($"[{kind} 위치 이동] {monster.Id.Entry} {monster.NextMove?.StateId}: {string.Join(",", hitPlayers.Select(p => p.NetId))}");
        PositionSwapVisuals.Refresh();
    }
}
