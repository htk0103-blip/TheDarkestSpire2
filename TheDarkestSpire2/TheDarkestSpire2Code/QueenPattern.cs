using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  여왕(Queen) + 하수인(횃불머리 아말감, TorchHeadAmalgam) 패턴
//  - 1턴: 여왕 너는 내 것이다(YOU_ARE_MINE)      / 하수인 광선(BEAM)
//  - 2턴: 여왕 꼭두각시 줄(PUPPET_STRINGS)       / 하수인 박치기(TACKLE_2)
//  - 3턴: 여왕 꼭두각시 줄                        / 하수인 약한 박치기(TACKLE_3)
//  - 4턴 이후: 3턴 행동 반복
//  - 하수인이 죽으면 여왕은 원래대로 격노 → 목을 베어라 → 처형 → 격노 … (높은 승천 첫 기술도 안 씀)
//  - 모드 꺼짐(1~3인)은 원본 그대로
// ============================================================================
[HarmonyPatch(typeof(Queen), "GenerateMoveStateMachine")]
public static class QueenPattern_QueenPatch
{
    public const string YoureMine = "YOU_ARE_MINE_MOVE";
    public const string Puppet = "PUPPET_STRINGS_MOVE";
    const string OffWithHead = "OFF_WITH_YOUR_HEAD_MOVE";
    const string Branch = "TDS_QUEEN_PUPPET_BRANCH";

    static readonly AccessTools.FieldRef<Queen, bool> HasAmalgamDied =
        AccessTools.FieldRefAccess<Queen, bool>("_hasAmalgamDied");

    static void Postfix(Queen __instance, ref MonsterMoveStateMachine __result)
    {
        if (!MultiplayerMode.Active) return;

        var states = __result.States;
        if (states.GetValueOrDefault(YoureMine) is not MoveState youreMine
            || states.GetValueOrDefault(Puppet) is not MoveState puppet
            || states.GetValueOrDefault(OffWithHead) is not MoveState offWithHead)
        {
            MainFile.Logger.Error("[여왕 패턴] 기술을 찾지 못함 → 원본 패턴 사용");
            return;
        }

        // 하수인이 살아 있으면 꼭두각시 줄, 죽었으면 목을 베어라
        var queen = __instance;
        var branch = new ConditionalBranchState(Branch);
        branch.AddState(puppet, () => !HasAmalgamDied(queen));
        branch.AddState(offWithHead, () => HasAmalgamDied(queen));

        youreMine.FollowUpState = branch;
        puppet.FollowUpState = branch;

        // 1턴 기술을 '너는 내 것이다'로 하는 새 기술 목록
        var list = states.Values.ToList();
        list.Add(branch);
        __result = new MonsterMoveStateMachine(list, youreMine);
    }
}

// 하수인이 죽었을 때 여왕의 다음 기술이 꼭두각시 줄이면 → 격노로 바로 바꿈
// (원본에서 환하게 타올라라를 격노로 바꾸는 것과 같은 방식)
[HarmonyPatch(typeof(Queen), nameof(Queen.AfterDeath))]
public static class QueenPattern_AmalgamDeathPatch
{
    static readonly AccessTools.FieldRef<Queen, MoveState> EnragedState =
        AccessTools.FieldRefAccess<Queen, MoveState>("_enragedState");

    static void Postfix(Queen __instance, Creature creature)
    {
        if (!MultiplayerMode.Active) return;
        if (creature.Monster is not TorchHeadAmalgam || !__instance.Creature.IsAlive) return;
        if (__instance.NextMove?.StateId != QueenPattern_QueenPatch.Puppet) return;
        __instance.SetMoveImmediate(EnragedState(__instance));
    }
}

[HarmonyPatch(typeof(TorchHeadAmalgam), "GenerateMoveStateMachine")]
public static class QueenPattern_AmalgamPatch
{
    static void Postfix(ref MonsterMoveStateMachine __result)
    {
        if (!MultiplayerMode.Active) return;

        var states = __result.States;
        if (states.GetValueOrDefault("BEAM_MOVE") is not MoveState beam
            || states.GetValueOrDefault("TACKLE_2_MOVE") is not MoveState tackle2
            || states.GetValueOrDefault("TACKLE_3_MOVE") is not MoveState tackle3)
        {
            MainFile.Logger.Error("[여왕 하수인 패턴] 기술을 찾지 못함 → 원본 패턴 사용");
            return;
        }

        beam.FollowUpState = tackle2;
        tackle2.FollowUpState = tackle3;
        tackle3.FollowUpState = tackle3;
        __result = new MonsterMoveStateMachine(states.Values.ToList(), beam);
    }
}
