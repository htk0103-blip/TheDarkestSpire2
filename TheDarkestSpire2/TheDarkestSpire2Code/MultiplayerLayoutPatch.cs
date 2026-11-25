using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  [멀티플레이 화면] 플레이어 배치 변경
//  원본(NCombatRoom.PositionPlayersAndPets): 플레이어를 √n 열의 격자로 배치
//    → 4인이면 2줄, 뒷줄은 겹치고 어둡게(Modulate 0.5) 표시됨
//  변경: 모든 플레이어를 앞줄 한 줄로, 겹치지 않게, 화면 밖으로 나가지 않게 배치
//    1) 기본 간격 20으로 촘촘하게 배치
//    2) 공간이 부족하면 간격을 0까지 줄임
//    3) 그래도 부족하면 플레이어(와 펫)의 크기를 그만큼 줄여서 맞춤
//    4) 가운데 정렬 전투(황제 게 등)는 화면 가운데 절반 폭 안에 모음
//    5) 최종 화면에서 왼쪽 끝을 넘으면 아군 전체를 축소 (아래 AllyLeftEdgePatch)
//  위치 번호(PlayerPositions) 순서로 배치: 1번이 가장 오른쪽(중앙 쪽), 4번이 가장 왼쪽
//  (원본은 '내 캐릭터'를 항상 맨 앞에 세웠지만, 이제 모든 화면에서 같은 순서)
//  위치 변경(PositionSwap) 후에도 이 함수가 다시 호출되어 새 순서로 재배치됨
//  1인 플레이는 원본 그대로 사용
// ============================================================================
[HarmonyPatch(typeof(NCombatRoom), nameof(NCombatRoom.PositionPlayersAndPets))]
public static class MultiplayerLayoutPatch
{
    const float RowY = 200f;          // 앞줄 높이 (원본 앞줄과 같음)
    const float CenterPadding = 150f; // 화면 중앙 여백 (카드 사용 공간, 원본과 같음)
    const float EdgePadding = 80f;    // 화면 왼쪽 끝 여백
    const float DefaultGap = 20f;     // 기본 캐릭터 간격 (원본 70보다 좁게)
    const float MinGap = 0f;          // 최소 캐릭터 간격 (판정 영역끼리 맞닿는 정도)
    const float CenteredMaxRatio = 1f; // 가운데 정렬 전투(황제 게 등)에서 쓸 최대 폭 = 화면 폭의 절반
    const float OstyExtraWidth = 70f; // 골골이가 있는 네크로바인더가 추가로 차지하는 폭 (오른쪽)

    class Entry
    {
        public NCreature Player = null!;
        public List<NCreature> Pets = new();
        public NCreature? Osty;       // 네크로바인더의 골골이 (항상 오른쪽 아래, OstyPlacement 참고)
        public float Width;           // 플레이어 자신의 폭 (크기 조정 전, 골골이 제외)
        public float Extra;           // 골골이 자리로 추가하는 폭 (공간이 남을 때만 적용)
    }

    static bool Prefix(List<NCreature> creatureNodes, float scaling, bool fullyCenterPlayers)
    {
        // ---- 플레이어와 펫 묶기 (위치 번호 순서: 1번이 가장 오른쪽) ----
        var entries = creatureNodes
            .Where(node => node.Entity.IsPlayer)
            .Select(node => new Entry { Player = node })
            .OrderBy(e => PlayerPositions.Get(e.Player.Entity))
            .ToList();
        if (!MultiplayerMode.Active || entries.Count <= 1) return true; // 모드 꺼짐(1~3인): 원본 배치 사용

        foreach (var node in creatureNodes)
        {
            if (node.Entity.IsPlayer) continue;
            var owner = entries.FirstOrDefault(e => e.Player.Entity.Player == node.Entity.PetOwner);
            if (owner == null) continue;
            bool isOsty = node.Entity.Monster is Osty;
            if (isOsty && owner.Osty == null) owner.Osty = node;
            else owner.Pets.Add(node);
        }

        foreach (var e in entries)
        {
            e.Width = e.Player.Visuals.Bounds.Size.X;
            e.Extra = e.Osty != null ? OstyExtraWidth : 0f;
        }

        // ---- 사용할 수 있는 폭 계산 ----
        // 원본과 같은 좌표계: 화면 중앙 = 0, 왼쪽 끝 = halfWidth (왼쪽으로 갈수록 값이 커짐)
        float halfWidth = 960f / scaling;
        int n = entries.Count;
        float sumWidth = entries.Sum(e => e.Width);
        float available = fullyCenterPlayers
            ? Math.Min(halfWidth * 2f - EdgePadding * 2f, halfWidth * CenteredMaxRatio) // 가운데 정렬 전투
            : halfWidth - CenterPadding - EdgePadding;

        // ---- 간격 / 크기 결정 (플레이어 폭만으로 계산 → 골골이는 다른 캐릭터 크기에 영향 없음) ----
        float scale = 1f;
        float gap = DefaultGap;
        if (sumWidth + gap * (n - 1) > available)
        {
            gap = (available - sumWidth) / (n - 1);
            if (gap < MinGap)
            {
                gap = MinGap;
                scale = Math.Max((available - gap * (n - 1)) / sumWidth, 0.3f);
            }
        }
        // 골골이 자리: 남는 공간이 있을 때만, 남는 만큼까지 추가 (부족하면 골골이가 이웃과 겹침)
        float leftover = Math.Max(available - (sumWidth * scale + gap * (n - 1)), 0f);
        float sumExtra = entries.Sum(e => e.Extra) * scale;
        float extraRatio = sumExtra > 0f ? Math.Min(leftover / sumExtra, 1f) : 0f;
        float totalWidth = sumWidth * scale + gap * (n - 1) + sumExtra * extraRatio;

        // 시작 위치 (중앙에서 왼쪽으로 떨어진 거리)
        float x;
        if (fullyCenterPlayers)
        {
            x = -totalWidth * 0.5f;
        }
        else
        {
            x = Math.Max((halfWidth - totalWidth) * 0.5f, CenterPadding);
            x = Math.Min(x, halfWidth - EdgePadding - totalWidth); // 왼쪽 끝 넘지 않게
        }

        // ---- 배치 ----
        foreach (var e in entries)
        {
            var player = e.Player;
            float playerW = player.Visuals.Bounds.Size.X * scale;
            player.Scale = Vector2.One * scale;

            // 골골이가 있으면 오른쪽(중앙 쪽)에 골골이 자리를 비워 두고 플레이어를 그 왼쪽에
            float shift = e.Extra * scale * extraRatio;
            player.Position = new Vector2(-x - shift - playerW * 0.5f, RowY);
            if (e.Osty != null) OstyPlacement.Place(e.Osty, player);

            // 그 밖의 펫은 플레이어 발밑에 (원본과 같은 방식)
            float petSpacing = e.Pets.Count > 1 ? playerW / (e.Pets.Count - 1) : 0f;
            for (int i = 0; i < e.Pets.Count; i++)
            {
                var pet = e.Pets[i];
                pet.Scale = Vector2.One * scale;
                float petW = pet.Visuals.Bounds.Size.X * scale;
                pet.Position = new Vector2(-x - shift + 20f * scale - i * petSpacing - petW * 0.5f, RowY + 10f * scale);
            }

            // 뒷줄 어둡게 표시 제거 (모두 앞줄이므로 원래 밝기)
            player.Visuals.Modulate = Colors.White;
            foreach (var pet in e.Pets) pet.Visuals.Modulate = Colors.White;
            if (e.Osty != null) e.Osty.Visuals.Modulate = Colors.White;

            x += e.Width * scale + shift + gap;
        }

        // ---- 그리기 순서 / 다른 플레이어 펫 바운드 숨김 (원본과 같음) ----
        foreach (var e in entries)
        {
            e.Player.GetParent().MoveChildSafely(e.Player, 0);
            // 골골이는 플레이어 바로 앞(오른쪽 아래이므로 앞에 그려짐)
            var pets = e.Osty != null ? e.Pets.Prepend(e.Osty).ToList() : e.Pets;
            for (int i = 0; i < pets.Count; i++)
            {
                var pet = pets[i];
                pet.GetParent().MoveChildSafely(pet, i + 1);
                if (!LocalContext.IsMe(e.Player.Entity))
                {
                    pet.Visuals.Bounds.Visible = false;
                }
            }
        }

        return false; // 원본 배치 실행 안 함
    }
}

// ============================================================================
//  화면 왼쪽 끝 안전장치
//  원본 AdjustCreatureScaleForAspectRatio는 '오른쪽 끝'을 넘을 때만 축소함.
//  그 뒤에 아군이 '왼쪽 끝'을 넘는지 실제 화면 좌표로 확인하고,
//  넘으면 아군 컨테이너를 중앙 쪽 기준점으로 축소해서 화면 안으로 넣음.
//  (캐릭터 그림은 판정 영역보다 넓으므로 여백을 넉넉히 둠)
// ============================================================================
[HarmonyPatch(typeof(NCombatRoom), "AdjustCreatureScaleForAspectRatio")]
public static class AllyLeftEdgePatch
{
    const float ScreenMargin = 60f; // 화면 왼쪽 끝에서 띄울 거리 (픽셀)

    static readonly AccessTools.FieldRef<NCombatRoom, Control> AllyContainer =
        AccessTools.FieldRefAccess<NCombatRoom, Control>("_allyContainer");

    static void Postfix(NCombatRoom __instance)
    {
        if (!MultiplayerMode.Active) return; // 모드 꺼짐(1~3인): 원본 크기
        var container = AllyContainer(__instance);
        if (container == null) return;

        float originX = container.GlobalPosition.X;
        float screenLeft = __instance.GetGlobalRect().Position.X + ScreenMargin;
        float leftmost = float.MaxValue;
        foreach (var child in container.GetChildren())
        {
            // 플레이어만 기준 (골골이 등 펫은 아군 전체 크기에 영향 없음)
            if (child is not NCreature creature || !creature.Visible || !creature.Entity.IsPlayer) continue;
            float halfW = creature.Visuals.Bounds.Size.X * 0.5f * creature.GetGlobalTransform().Scale.X;
            leftmost = Math.Min(leftmost, creature.GlobalPosition.X - halfW);
        }
        if (leftmost == float.MaxValue || leftmost >= screenLeft || originX <= screenLeft) return;

        float k = (originX - screenLeft) / (originX - leftmost);
        container.Scale *= k;
    }
}

// ============================================================================
//  골골이(Osty) 위치/크기 고정
//  - 항상 주인 네크로바인더의 '오른쪽 아래' 대각선, 크기는 OstyScale배
//  - 적용 시점
//    1) 플레이어 배치(위 MultiplayerLayoutPatch, 위치 변경 후 재배치 포함)
//    2) 골골이 소환/부활 (NCombatRoom.AddCreature 직후)
//    3) 골골이 체력 변화로 크기가 바뀔 때 원본이 쓰는 위치 계산(GetOstyOffsetFromPlayer)
//  - 오프셋/크기는 아래 상수로 조절 (플레이어 배치 크기 조정에 비례)
// ============================================================================
public static class OstyPlacement
{
    public const float OffsetX = 110f;  // 네크로바인더 중심에서 오른쪽으로
    public const float OffsetY = 45f;   // 네크로바인더 발 위치에서 아래로
    public const float OstyScale = 0.75f;

    public static Vector2 Offset(NCreature owner) => new Vector2(OffsetX, OffsetY) * owner.Scale.X;

    public static void Place(NCreature osty, NCreature owner)
    {
        osty.Scale = owner.Scale * OstyScale;
        osty.Position = owner.Position + Offset(owner);
        FixVisualSize(osty);
        osty.Visuals.Modulate = Colors.White;
    }

    /// <summary>골골이 몸 크기 고정 (체력에 따라 커지지 않음, 원본 최소 크기)</summary>
    public static void FixVisualSize(NCreature osty)
    {
        Vector2 v = Vector2.One * Osty.ScaleRange.X * osty.Visuals.DefaultScale;
        var room = NCombatRoom.Instance;
        if (room != null && !room.SceneContainer.IsAncestorOf(osty.Visuals))
        {
            var encounter = osty.Entity.CombatState?.Encounter;
            if (encounter != null) v *= encounter.GetCameraScaling();
        }
        osty.Visuals.Scale = v;
        UpdateBounds?.Invoke(osty, new object[] { osty.Visuals });
    }

    static readonly System.Reflection.MethodInfo? UpdateBounds =
        AccessTools.Method(typeof(NCreature), "UpdateBounds", new[] { typeof(Node) });

    // 1인 플레이(원본 배치)에서는 적용하지 않음
    public static bool Active => MultiplayerMode.Active && NCombatRoom.Instance?.CreatureNodes.Count(n => n.Entity.IsPlayer) > 1;
}

// 원본의 골골이 위치 계산을 '오른쪽 아래 고정'으로 교체 (체력 변화로 크기가 바뀔 때 사용됨)
[HarmonyPatch(typeof(NCreature), nameof(NCreature.GetOstyOffsetFromPlayer))]
public static class OstyOffsetPatch
{
    static bool Prefix(MegaCrit.Sts2.Core.Entities.Creatures.Creature osty, ref Vector2 __result)
    {
        if (!OstyPlacement.Active) return true;
        var owner = NCombatRoom.Instance?.GetCreatureNode(osty.PetOwner?.Creature);
        if (owner == null) return true;
        __result = OstyPlacement.Offset(owner);
        return false;
    }
}

// 골골이 소환/부활 직후 위치/크기/그리기 순서 고정
[HarmonyPatch(typeof(NCombatRoom), nameof(NCombatRoom.AddCreature))]
public static class OstySummonPatch
{
    static void Postfix(NCombatRoom __instance, MegaCrit.Sts2.Core.Entities.Creatures.Creature creature)
    {
        if (creature.Monster is not Osty || !OstyPlacement.Active) return;
        var osty = __instance.GetCreatureNode(creature);
        var owner = __instance.GetCreatureNode(creature.PetOwner?.Creature);
        if (osty == null || owner == null) return;

        OstyPlacement.Place(osty, owner);
        owner.GetParent().MoveChildSafely(osty, owner.GetIndex() + 1); // 주인 바로 앞에 그림
    }
}

// 골골이 크기 변화 차단: 원본은 골골이 최대 체력에 따라 몸이 1~2배로 커지고 위치도 다시 잡음
// → 크기는 고정(최소 크기), 위치는 오른쪽 아래 고정
// 게임 v0.113에서 함수 이름이 OstyScaleToSize → ScaleAndPositionOsty 로 바뀜 (매개변수는 같음: float, double)
// 두 이름을 모두 찾아서 있는 쪽에 적용, 둘 다 없으면 이 패치만 건너뜀
[HarmonyPatch]
public static class OstyFixedSizePatch
{
    static System.Reflection.MethodBase? TargetMethod() =>
        AccessTools.Method(typeof(NCreature), "ScaleAndPositionOsty")
        ?? AccessTools.Method(typeof(NCreature), "OstyScaleToSize");

    static bool Prepare()
    {
        bool found = TargetMethod() != null;
        if (!found) MainFile.Logger.Warn("[Osty] 골골이 크기 함수를 찾지 못해 크기 고정 패치를 건너뜀");
        return found;
    }

    static bool Prefix(NCreature __instance)
    {
        if (!OstyPlacement.Active) return true;
        var owner = NCombatRoom.Instance?.GetCreatureNode(__instance.Entity.PetOwner?.Creature);
        if (owner != null) OstyPlacement.Place(__instance, owner);
        else OstyPlacement.FixVisualSize(__instance);
        return false;
    }
}
