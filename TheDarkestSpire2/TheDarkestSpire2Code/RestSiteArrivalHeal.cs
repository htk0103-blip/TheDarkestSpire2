using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  휴식 장소에 도착하면 모든 플레이어의 체력을 최대 체력의 10% 회복 (멀티 전용)
//  - 소수점은 버림 (원본 휴식 회복과 같은 방식). 예: 최대 체력 75 → 7 회복
//  - 체력이 가득 찬 플레이어와 죽어 있는 플레이어는 회복하지 않음
//  - 게임은 휴식 장소에 들어가기 전의 체력을 저장함
//    → 도중에 나갔다가 이어하면 저장된 체력에서 다시 10%가 회복되어 결과가 같음
//  - 방 입장은 모든 PC에서 같이 실행되고 체력 값도 같으므로 결과가 똑같음
//  - 회복량 조절: 아래 HealRatio
// ============================================================================
[HarmonyPatch(typeof(RestSiteRoom), nameof(RestSiteRoom.EnterInternal))]
public static class RestSiteArrivalHealPatch
{
    const decimal HealRatio = 0.1m;

    static void Postfix(IRunState? runState, ref Task __result)
    {
        if (!MultiplayerMode.Active || runState == null) return;
        __result = HealAfterEnter(__result, runState);
    }

    static async Task HealAfterEnter(Task enterRoom, IRunState runState)
    {
        await enterRoom; // 휴식 장소 화면이 뜬 뒤에 회복

        foreach (var player in runState.Players)
        {
            var creature = player.Creature;
            if (creature == null || creature.IsDead || creature.CurrentHp >= creature.MaxHp) continue;
            await CreatureCmd.Heal(creature, creature.MaxHp * HealRatio);
        }
    }
}
