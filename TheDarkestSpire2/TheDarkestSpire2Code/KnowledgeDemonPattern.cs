using HarmonyLib;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  지식의 악마(KnowledgeDemon) 패턴
//  - 원본: 지식의 저주 → 때리기 → 압도적인 지식 → 숙고 → (지식의 저주를 3번 쓸 때까지) 지식의 저주 …
//  - 변경: 지식의 저주(CURSE_OF_KNOWLEDGE_MOVE)는 1턴에만 사용
//          → 지식의 저주 → 때리기 → 압도적인 지식 → 숙고 → 때리기 → 압도적인 지식 → 숙고 → …
//  - 모드 꺼짐(1~3인)은 원본 그대로
// ============================================================================
[HarmonyPatch(typeof(KnowledgeDemon), "GenerateMoveStateMachine")]
public static class KnowledgeDemonPattern_CurseOncePatch
{
    const string Slap = "SLAP_MOVE";
    const string Ponder = "PONDER_MOVE";

    static void Postfix(MonsterMoveStateMachine __result)
    {
        if (!MultiplayerMode.Active) return;

        // 숙고 다음을 '지식의 저주 분기' 대신 항상 '때리기'로
        if (__result.States.GetValueOrDefault(Ponder) is MoveState ponder
            && __result.States.GetValueOrDefault(Slap) is MoveState slap)
        {
            ponder.FollowUpState = slap;
        }
        else
        {
            MainFile.Logger.Error("[지식의 악마] 숙고/때리기 기술을 찾지 못함 → 원본 패턴 사용");
        }
    }
}
