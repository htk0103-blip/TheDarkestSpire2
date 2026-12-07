using Godot;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  가장자리가 부드러운 선 만들기 (계단 현상 줄이기)
//  - 게임 렌더러(Forward+)에서는 Line2D.Antialiased 가 안 먹음
//    → 선에 '폭 방향으로 투명 → 불투명 → 투명'인 그라데이션 그림을 입혀서 가장자리를 흐리게 함
//  - core: 진한 부분 두께, softEdge: 양쪽으로 흐려지는 폭 (화면 픽셀, 한쪽 기준)
//  - 색칠된 도형(Polygon2D)도 이 선으로 테두리를 두르면 가장자리가 부드러워짐
// ============================================================================
public static class SoftLine
{
    public static Line2D Create(float core, float softEdge, Color color, bool closed = false) => new()
    {
        Width = core + softEdge * 2f,
        Texture = Texture(core, softEdge),
        TextureMode = Line2D.LineTextureMode.Stretch,
        DefaultColor = color,
        Closed = closed,
        JointMode = Line2D.LineJointMode.Round,
        BeginCapMode = Line2D.LineCapMode.Round,
        EndCapMode = Line2D.LineCapMode.Round,
    };

    // 선 색(DefaultColor)이 곱해져서 칠해지는 흰색 그라데이션 그림 (같은 두께는 하나를 같이 씀)
    static readonly Dictionary<(float, float), Texture2D> Cache = new();
    static Texture2D Texture(float core, float softEdge)
    {
        if (Cache.TryGetValue((core, softEdge), out var cached) && GodotObject.IsInstanceValid(cached)) return cached;
        float edge = softEdge / (core + softEdge * 2f); // 흐려지는 부분이 차지하는 비율
        var gradient = new Gradient
        {
            Offsets = new[] { 0f, edge, 1f - edge, 1f },
            Colors = new[] { new Color(1, 1, 1, 0), Colors.White, Colors.White, new Color(1, 1, 1, 0) },
        };
        var tex = new GradientTexture2D
        {
            Gradient = gradient,
            Width = 4,
            Height = 64,
            Fill = GradientTexture2D.FillEnum.Linear,
            FillFrom = new Vector2(0, 0),
            FillTo = new Vector2(0, 1),
        };
        Cache[(core, softEdge)] = tex;
        return tex;
    }
}
