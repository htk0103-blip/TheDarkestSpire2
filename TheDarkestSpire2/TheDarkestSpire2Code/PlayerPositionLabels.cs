using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  [테스트용] 플레이어 머리 위에 위치 번호(1~4) 표시  — 버전 3 (공통 높이)
//  - 모든 플레이어의 숫자를 같은 높이에 표시
//    높이 = 가장 키가 큰 플레이어의 머리(몸 그림 범위 윗변) - AboveHead
//  - 가로 위치는 각 캐릭터의 가운데
//  - 캐릭터 판정 영역이 늦게 잡히는 경우를 대비해, 어느 플레이어든 영역이 바뀌면
//    전체를 다시 계산 (계산 결과는 항상 모두 같은 높이)
//  - 번호 = 죽은 캐릭터를 빼고 다시 매긴 번호 (죽은 캐릭터는 숫자 숨김)
//    매 프레임 MonsterTargetDisplay에서 RefreshTexts 호출 → 죽음/위치 변경 즉시 반영
//  - 끄려면 Show = false 로 바꾸고 빌드
// ============================================================================
[HarmonyPatch(typeof(NCombatRoom), nameof(NCombatRoom.PositionPlayersAndPets))]
public static class PlayerPositionLabels
{
    public static bool Show = true;

    public const string NodeName = "TDS_PositionLabel";
    const float LabelWidth = 80f;
    const float AboveHead = 70f; // 가장 키 큰 캐릭터의 머리 위로 얼마나 띄울지 (화면 픽셀)

    static void Postfix(List<NCreature> creatureNodes)
    {
        if (!Show || !MultiplayerMode.Active) return;
        var players = creatureNodes.Where(c => c.Entity.IsPlayer && PlayerPositions.Get(c.Entity) > 0).ToList();
        if (players.Count == 0) return;

        foreach (var creature in players)
        {
            var label = creature.GetNodeOrNull<Label>(NodeName);
            if (label != null) continue;

            label = new Label
            {
                Name = NodeName,
                HorizontalAlignment = HorizontalAlignment.Center,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                CustomMinimumSize = new Vector2(LabelWidth, 0f),
                ZIndex = 10,
            };
            label.AddThemeFontSizeOverride("font_size", 48);
            label.AddThemeColorOverride("font_color", new Color(1f, 0.85f, 0.2f));
            label.AddThemeColorOverride("font_outline_color", Colors.Black);
            label.AddThemeConstantOverride("outline_size", 10);
            creature.AddChild(label);

            // 어느 플레이어의 판정 영역이 바뀌어도 모든 숫자를 다시 정렬
            creature.Hitbox.Connect(Control.SignalName.ItemRectChanged, Callable.From(() => PlaceAll(players)));
        }
        PlaceAll(players);
    }

    public static void PlaceAll(List<NCreature> players)
    {
        var alive = players.Where(c => GodotObject.IsInstanceValid(c)).ToList();
        if (alive.Count == 0) return;

        // 모든 플레이어 중 가장 높은 머리 위치 (화면 좌표, 위로 갈수록 값이 작음)
        // 플레이어 머리 높이만 사용 (우피는 번호 위에 따로 올림 → WuppyPlacement)
        var heads = alive.Select(c => WuppyPlacement.HeadTopGlobal(c)).Where(h => h != null).Select(h => h!.Value.Y).ToList();
        if (heads.Count == 0) return; // 아직 크기가 안 잡힘
        float top = heads.Min();
        float labelY = top - AboveHead;

        foreach (var creature in alive)
        {
            var label = creature.GetNodeOrNull<Label>(NodeName);
            if (label == null) continue;
            SetText(label, creature);
            float centerX = WuppyPlacement.HeadTopGlobal(creature)?.X
                ?? creature.Hitbox.GetGlobalRect().GetCenter().X;
            Vector2 scale = label.GetGlobalTransform().Scale;
            label.GlobalPosition = new Vector2(centerX - LabelWidth * 0.5f * scale.X, labelY);
        }
    }

    static void SetText(Label label, NCreature creature)
    {
        int n = PlayerPositions.GetLiving(creature.Entity);
        string text = n > 0 ? n.ToString() : "";
        if (label.Text != text) label.Text = text;
        label.Visible = Show && n > 0;
    }

    /// <summary>번호 글자만 갱신 (위치는 PlaceAll에서). 매 프레임 호출됨.</summary>
    public static void RefreshTexts(IEnumerable<NCreature> nodes)
    {
        foreach (var creature in nodes)
        {
            if (creature.Entity is not { IsPlayer: true }) continue;
            var label = creature.GetNodeOrNull<Label>(NodeName);
            if (label != null) SetText(label, creature);
        }
    }
}
