using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Runs;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  왼쪽 위 멀티플레이 캐릭터 목록 — 자리 번호 표시 + 자리 순서로 정렬
//  - 각 항목의 캐릭터 아이콘 왼쪽에 자리 번호(1~4) 표시 (전투 중 죽은 캐릭터는 빼고 다시 매긴 번호)
//  - 목록 순서 = 자리 번호 순서 (1번이 맨 위). 원본은 '내 캐릭터'가 항상 맨 위
//  - 매 프레임 확인해서 위치 변경, 전투 종료(기본 자리로 복귀) 시 자동으로 다시 정렬
//  - 번호가 들어갈 자리만큼 목록 전체를 오른쪽으로 NumberSpace 만큼 이동
//  - 목록 아래 위치 변경 버튼 (전투 밖). 누른 뒤 목록의 캐릭터를 클릭하면 교환 요청 (RunPositionSwap.cs)
//  - 내 캐릭터 항목의 체력바 오른쪽에 왼쪽을 가리키는 노란 삼각형 (위치를 바꾸면 따라감)
//    크기·색은 아래 Marker 상수로 조절
// ============================================================================
[HarmonyPatch(typeof(NMultiplayerPlayerStateContainer), nameof(NMultiplayerPlayerStateContainer.Initialize))]
public static class PlayerListPositionPatch
{
    public const float NumberSpace = 26f; // 번호 표시 공간 (목록을 오른쪽으로 미는 거리)
    const string LabelName = "TDS_ListPositionLabel";
    const string MarkerName = "TDS_MyHpMarker";
    const float MarkerGap = 6f;       // 체력바 오른쪽 끝과 삼각형 사이 간격
    const float MarkerWidth = 16f;    // 삼각형 가로 길이 (뾰족한 끝 → 오른쪽 변)
    const float MarkerHeight = 22f;   // 삼각형 세로 길이 (오른쪽 변)
    const float MarkerOutline = 2f;   // 테두리 두께
    static readonly Color MarkerColor = Color.FromHtml("#ffc61a");        // 노란색
    static readonly Color MarkerOutlineColor = Color.FromHtml("#7a4a00");  // 어두운 갈색 테두리

    static readonly AccessTools.FieldRef<NMultiplayerPlayerState, NHealthBar> HealthBar =
        AccessTools.FieldRefAccess<NMultiplayerPlayerState, NHealthBar>("_healthBar");

    static readonly AccessTools.FieldRef<NMultiplayerPlayerState, TextureRect> CharacterIcon =
        AccessTools.FieldRefAccess<NMultiplayerPlayerState, TextureRect>("_characterIcon");

    static readonly System.Reflection.MethodInfo? UpdateNavigation =
        AccessTools.Method(typeof(NMultiplayerPlayerStateContainer), "UpdateNavigation");

    static void Postfix(NMultiplayerPlayerStateContainer __instance, RunState runState)
    {
        if (!MultiplayerMode.Active || runState.Players.Count <= 1) return; // 모드 꺼짐(1~3인): 원본 목록

        var container = __instance;
        RunPositionSwapUi.Create(container); // 목록 아래 위치 변경 버튼 (전투 밖)
        var tree = container.GetTree();
        Action onFrame = () => Refresh(container);
        tree.ProcessFrame += onFrame;
        container.TreeExiting += () => tree.ProcessFrame -= onFrame;
    }

    static void Refresh(NMultiplayerPlayerStateContainer container)
    {
        if (!GodotObject.IsInstanceValid(container)) return;

        var states = container.GetChildren().OfType<NMultiplayerPlayerState>().ToList();
        if (states.Count == 0) return;
        RunPositionSwapUi.Update(container);

        // ---- 자리 번호 순서로 정렬 ----
        var sorted = states.OrderBy(s => PlayerPositions.Get(s.Player)).ToList();
        if (!sorted.SequenceEqual(states))
        {
            for (int i = 0; i < sorted.Count; i++)
            {
                container.MoveChild(sorted[i], i);
            }
            try { UpdateNavigation?.Invoke(container, null); } catch { /* 컨트롤러 이동 순서 갱신 실패는 무시 */ }
        }

        // ---- 번호 라벨 ----
        foreach (var state in states)
        {
            var label = state.GetNodeOrNull<Label>(LabelName);
            if (label == null)
            {
                label = new Label
                {
                    Name = LabelName,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                    Size = new Vector2(NumberSpace, 40f),
                };
                label.AddThemeFontSizeOverride("font_size", 30);
                label.AddThemeColorOverride("font_color", Colors.White);
                label.AddThemeColorOverride("font_outline_color", Colors.Black);
                label.AddThemeConstantOverride("outline_size", 8);
                state.AddChild(label);
            }

            int living = PlayerPositions.GetLiving(state.Player); // 죽으면 번호 없음, 나머지는 다시 매긴 번호
            string text = living > 0 ? living.ToString() : "";
            if (label.Text != text) label.Text = text;

            // 캐릭터 아이콘 왼쪽, 아이콘과 같은 높이
            var icon = CharacterIcon(state);
            if (icon != null && GodotObject.IsInstanceValid(icon))
            {
                Rect2 r = icon.GetGlobalRect();
                label.GlobalPosition = new Vector2(
                    r.Position.X - NumberSpace - 2f,
                    r.Position.Y + r.Size.Y * 0.5f - label.Size.Y * 0.5f);
            }

            // ---- 내 캐릭터 표시 (체력바 오른쪽 노란 삼각형) ----
            if (LocalContext.IsMe(state.Player)) UpdateMyMarker(state);
        }
    }

    static void UpdateMyMarker(NMultiplayerPlayerState state)
    {
        var bar = HealthBar(state)?.HpBarContainer;
        if (bar == null || !GodotObject.IsInstanceValid(bar)) return;

        var marker = state.GetNodeOrNull<Node2D>(MarkerName);
        if (marker == null)
        {
            // 왼쪽을 가리키는 삼각형: (0,0)이 뾰족한 끝
            var tri = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(MarkerWidth, -MarkerHeight * 0.5f),
                new Vector2(MarkerWidth, MarkerHeight * 0.5f),
            };
            marker = new Node2D { Name = MarkerName };
            marker.AddChild(new Polygon2D { Polygon = tri, Color = MarkerColor, Antialiased = true });
            marker.AddChild(new Line2D
            {
                Points = tri,
                Closed = true,
                Width = MarkerOutline,
                DefaultColor = MarkerOutlineColor,
                Antialiased = true,
                JointMode = Line2D.LineJointMode.Round,
            });
            state.AddChild(marker);
        }

        // 체력바 오른쪽 끝, 세로 가운데 (위치를 바꿔 목록 순서가 바뀌어도 매 프레임 따라감)
        Rect2 r = bar.GetGlobalRect();
        marker.GlobalPosition = new Vector2(r.End.X + MarkerGap, r.Position.Y + r.Size.Y * 0.5f);
        marker.Visible = bar.IsVisibleInTree();
    }
}

// 번호 공간만큼 목록을 오른쪽으로 이동 (숨김 상태일 때는 원본 그대로)
[HarmonyPatch(typeof(NMultiplayerPlayerStateContainer), "GetTargetPosition")]
public static class PlayerListOffsetPatch
{
    static void Postfix(ref Vector2 __result)
    {
        if (MultiplayerMode.Active && __result.X >= 0f) __result.X += PlayerListPositionPatch.NumberSpace;
    }
}
