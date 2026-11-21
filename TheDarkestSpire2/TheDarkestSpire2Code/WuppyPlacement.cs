using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  우피(Wuppy, v0.113 신규 펫) 위치: 캐릭터 → (머리 위) 위치 번호 → 그 위에 우피
//  - 원본은 다른 펫처럼 주인 발밑에 배치 → 머리 위로 이동
//  - 적용 시점: 플레이어 배치(1인/멀티 모두, 위치 변경 후 재배치 포함), 우피 소환 직후,
//    그리고 전투 중 플레이어 배치가 바뀔 때(MonsterTargetDisplay, 0.1초마다 확인) → 판정 영역이 늦게 잡혀도 맞춰짐
//  - 우피가 죽은 뒤(시체) 위치는 따로 처리하지 않음
//  - 높이 조절: HeadGap (머리 꼭대기와 우피 발 사이 간격)
// ============================================================================
public static class WuppyPlacement
{
    public const float HeadGap = 10f;
    public const float AboveLabelGap = 45f; // 위치 번호 윗변과 우피 발밑 사이 (몬스터 화살표 끝이 들어갈 자리)

    public static bool IsWuppy(Creature? creature) =>
        creature?.Monster is MegaCrit.Sts2.Core.Models.Monsters.Wuppy;

    /// <summary>
    /// 캐릭터 머리 꼭대기 가운데 (화면 좌표). 판정 영역(Hitbox) 윗변을 우선 사용,
    /// 없으면 몸 그림 범위(Visuals.Bounds) 윗변. 둘 다 아직 크기가 없으면 null.
    /// (몸 그림 범위는 네크로바인더처럼 낫 등이 포함돼 너무 높게 잡히는 경우가 있어 보조로만 사용)
    /// 위치 번호·몬스터 화살표도 같은 기준을 씀
    /// </summary>
    public static Vector2? HeadTopGlobal(NCreature creature)
    {
        Rect2 h = creature.Hitbox.GetGlobalRect();
        if (h.Size.Y > 1f) return new Vector2(h.Position.X + h.Size.X * 0.5f, h.Position.Y);
        var bounds = creature.Visuals?.Bounds;
        if (bounds != null && GodotObject.IsInstanceValid(bounds))
        {
            Rect2 b = bounds.GetGlobalRect();
            if (b.Size.Y > 1f) return new Vector2(b.Position.X + b.Size.X * 0.5f, b.Position.Y);
        }
        return null;
    }

    /// <summary>우피 몸이 실제로 그려지는 범위 (화면 좌표). 몸 그림 범위 우선, 없으면 판정 영역</summary>
    static Rect2? BodyRect(NCreature wuppy)
    {
        var bounds = wuppy.Visuals?.Bounds;
        if (bounds != null && GodotObject.IsInstanceValid(bounds))
        {
            Rect2 b = bounds.GetGlobalRect();
            if (b.Size.Y > 1f) return b;
        }
        Rect2 h = wuppy.Hitbox.GetGlobalRect();
        return h.Size.Y > 1f ? h : null;
    }

    /// <summary>
    /// 우피 발밑이 올 자리 (화면 좌표): 주인 머리 위 위치 번호의 바로 위.
    /// 번호가 없으면(1인 등) 주인 머리 바로 위
    /// </summary>
    static Vector2? TargetFeet(NCreature owner)
    {
        var label = owner.GetNodeOrNull<Label>(PlayerPositionLabels.NodeName);
        var head = HeadTopGlobal(owner);
        if (label != null && label.IsVisibleInTree() && head != null)
        {
            Rect2 r = label.GetGlobalRect();
            return new Vector2(head.Value.X, r.Position.Y - AboveLabelGap);
        }
        return head == null ? null : new Vector2(head.Value.X, head.Value.Y - HeadGap);
    }

    /// <summary>
    /// 캐릭터 위 → 위치 번호 → 그 위에 우피 순서로 쌓음.
    /// 우피 노드의 기준점과 실제 그림 사이에 간격이 있어서(우피는 떠 있는 펫),
    /// '실제 그려진 몸의 아랫변'을 목표 자리에 맞추는 방식으로 이동 (화면 좌표 기준)
    /// </summary>
    public static void Place(NCreature wuppy, NCreature owner)
    {
        if (!GodotObject.IsInstanceValid(wuppy) || !GodotObject.IsInstanceValid(owner)) return;
        if (wuppy.Entity.IsDead) return; // 시체는 원본 그대로
        if (wuppy.Entity.Monster?.IsPerformingMove == true) return; // 우피가 기술 쓰는 중(공격 동작 등)엔 건드리지 않음

        wuppy.Scale = owner.Scale;
        wuppy.Visuals.Modulate = Colors.White; // 원본 뒷줄 어둡게 처리 무효화
        var feet = TargetFeet(owner);
        var body = BodyRect(wuppy);
        if (feet == null || body == null) return; // 아직 크기가 안 잡힘 → 다음 확인 때 다시

        Rect2 b = body.Value;
        Vector2 bottomCenter = new(b.Position.X + b.Size.X * 0.5f, b.End.Y);
        wuppy.GlobalPosition += feet.Value - bottomCenter;

        // [진단] 위치가 이상할 때 원인 확인용 (godot.log에서 [우피] 검색)
        MainFile.Logger.Info($"[우피] 주인={owner.Entity?.Player?.Character?.Id.Entry} 판정={owner.Hitbox.GetGlobalRect()} " +
            $"몸범위={owner.Visuals?.Bounds?.GetGlobalRect()} 목표발밑={feet} 우피몸(이동전)={b} 우피위치={wuppy.GlobalPosition}");

        // 주인보다 앞에 그림
        var parent = wuppy.GetParent();
        if (parent == owner.GetParent() && wuppy.GetIndex() < owner.GetIndex())
        {
            parent.MoveChildSafely(wuppy, owner.GetIndex());
        }
    }

    public static void PlaceAll(IEnumerable<NCreature> nodes)
    {
        var room = NCombatRoom.Instance;
        foreach (var node in nodes)
        {
            if (!IsWuppy(node.Entity)) continue;
            var owner = room?.GetCreatureNode(node.Entity.PetOwner?.Creature)
                        ?? nodes.FirstOrDefault(n => n.Entity == node.Entity.PetOwner?.Creature);
            if (owner != null) Place(node, owner);
        }
    }
}

// 플레이어 배치 직후 (1인 원본 배치 / 멀티 한 줄 배치 모두)
[HarmonyPatch(typeof(NCombatRoom), nameof(NCombatRoom.PositionPlayersAndPets))]
public static class WuppyLayoutPatch
{
    [HarmonyPriority(Priority.Low)] // 위치 번호 라벨을 먼저 놓은 뒤 → 우피를 번호 위에
    static void Postfix(List<NCreature> creatureNodes) => WuppyPlacement.PlaceAll(creatureNodes);
}

// 우피 소환 직후 (전투 시작 시 유물이 소환)
[HarmonyPatch(typeof(NCombatRoom), nameof(NCombatRoom.AddCreature))]
public static class WuppySummonPatch
{
    static void Postfix(NCombatRoom __instance, Creature creature)
    {
        if (!WuppyPlacement.IsWuppy(creature)) return;
        var wuppy = __instance.GetCreatureNode(creature);
        var owner = __instance.GetCreatureNode(creature.PetOwner?.Creature);
        if (wuppy != null && owner != null) WuppyPlacement.Place(wuppy, owner);
    }
}

// ============================================================================
//  우피 사망 시: 시체를 남기지 않고 몬스터처럼 가루가 되어 사라짐
//  원본 흐름 (CreatureCmd.Kill):
//    - 펫은 '전투에서 제거하지 않음'으로 판정 → StartDeathAnim(false) → 시체로 남음
//    - 몬스터는 StartDeathAnim(true) → 죽는 동작 후 NMonsterDeathVfx(가루 효과)로 사라짐
//                 + 바로 이어서 NCombatRoom.RemoveCreatureNode(노드 목록에서 제거)
//  변경: 우피일 때만 StartDeathAnim의 shouldRemove를 true로 바꾸고,
//        몬스터와 똑같이 RemoveCreatureNode까지 호출 (데이터상 우피는 그대로 둠)
// ============================================================================
[HarmonyPatch(typeof(NCreature), nameof(NCreature.StartDeathAnim))]
public static class WuppyDeathPatch
{
    static void Prefix(NCreature __instance, ref bool shouldRemove, out bool __state)
    {
        __state = WuppyPlacement.IsWuppy(__instance.Entity) && !shouldRemove;
        if (__state) shouldRemove = true;
    }

    static void Postfix(NCreature __instance, bool __state)
    {
        if (!__state) return;
        var room = NCombatRoom.Instance;
        if (room != null && room.CreatureNodes.Contains(__instance))
        {
            room.RemoveCreatureNode(__instance);
        }
    }
}
