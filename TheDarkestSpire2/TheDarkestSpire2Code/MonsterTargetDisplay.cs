using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  몬스터 공격 대상 표시: 몬스터 의도 → 대상 캐릭터 머리 위로 빨간 곡선 화살표
//  - 패턴 표(MonsterPatterns.xlsx)가 적용된 기술만 표시
//  - 화살표는 '정해 둔 위치'에 지금 서 있는 캐릭터를 가리킴
//    → 위치를 바꾸면 화살표는 그 자리에 새로 선 캐릭터를 가리킴 (실제 공격도 같음)
//  - 누가 죽어 번호가 당겨지거나 빈 위치가 생기면, 실제로 맞을 캐릭터를 가리킴
//  - 같은 사람이 두 번 맞으면 화살표 끝에 "×2" 표시
//  - 0.1초마다 확인, 바뀐 것만 다시 계산 (플레이어 머리 위 위치 번호·우피 위치도 여기서 같이 갱신)
//  - 모양: 몬스터 의도 아이콘 위 → 높이 솟는 아치 → 대상 머리 위 번호로 내려오며 색칠된 삼각형 화살촉
//  - 몬스터마다 색이 다름 (ArrowColors 순서대로, 한 몬스터는 전투 내내 한 색)
//  - 테두리 계단 현상 줄이기: 게임 렌더러(Forward+)에서는 Line2D 자체 안티앨리어싱이 안 먹음
//    → 선에 '양쪽 끝이 투명하게 흐려지는 세로 그라데이션 그림'을 입혀서 가장자리를 부드럽게 함
//    → 색칠된 화살촉도 같은 선으로 테두리를 둘러서 가장자리를 부드럽게 함
//  - 모양 조절: 아래 상수 (색, 두께, 휘어짐, 화살촉 크기, 시작/끝 위치)
// ============================================================================
[HarmonyPatch(typeof(NCombatRoom), nameof(NCombatRoom._Ready))]
public static class MonsterTargetDisplay
{
    const string ArrowsName = "TDS_TargetArrows";
    const string LayerName = "TDS_TargetArrowLayer";
    // 몬스터별 화살표 색 (순서대로 사용, 5번째 몬스터부터는 처음 색부터 다시)
    static readonly Color[] ArrowColors =
    {
        Color.FromHtml("#ff0000"),
        Color.FromHtml("#ff3d86"),
        Color.FromHtml("#ff7400"),
        Color.FromHtml("#fad705"),
    };
    const float ArrowAlpha = 1f;      // 화살표 불투명도 (1보다 낮추면 선·화살촉 겹치는 곳이 진하게 보임)
    const float SoftEdge = 1.2f;      // 가장자리가 흐려지는 폭 (화면 픽셀, 선 한쪽 기준). 클수록 더 부드럽고 흐림
    const float HeadEdgeWidth = 1.5f; // 화살촉 테두리 선의 진한 부분 두께
    const float LineWidth = 3f;
    const int CurveSegments = 28;     // 곡선을 몇 조각으로 그릴지 (많을수록 매끄러움)
    const float ArcBase = 15f;       // 기본 휘어짐 높이 (화면 픽셀) — 높이 솟는 아치
    const float ArcPerDistance = 0.1f;  // 거리에 비례해 더 휘어짐
    const float ArcPerMonster = 5f;  // 몬스터마다 높이를 조금씩 달리해서 화살표가 겹치지 않게
    const float HeadLength = 30f;     // 화살촉(삼각형) 길이
    const float HeadWidth = 13f;      // 화살촉(삼각형) 밑변 절반 폭
    const float EndAboveHead = 25f;   // (번호가 없을 때) 화살표 끝을 머리 위로 얼마나 띄울지
    const float EndAboveLabel = 4f;   // 화살표 끝을 머리 위 위치 번호 위로 얼마나 띄울지
    const float StartAboveIntent = 4f; // 화살표 시작을 의도 아이콘 위로 얼마나 띄울지

    static void Postfix(NCombatRoom __instance)
    {
        if (!MultiplayerMode.Active) return; // 모드 꺼짐(1~3인): 화살표·위치 번호 갱신 없음
        var room = __instance;
        var tree = room.GetTree();
        _lastLayoutKey = ""; // 새 전투: 처음 한 번은 꼭 배치
        ColorOf.Clear();     // 새 전투: 색 배정 초기화
        _lastCheck = 0;
        Action onFrame = () => Update(room);
        tree.ProcessFrame += onFrame;
        room.TreeExiting += () => tree.ProcessFrame -= onFrame;
    }

    // ---- 부담 줄이기 ----
    //  1) 매 프레임이 아니라 CheckIntervalMs 마다 한 번만 확인 (0.1초면 눈으로는 즉시 반응)
    //  2) 우피/위치 번호 배치는 '플레이어 판정 영역·번호·우피 상태'가 바뀌었을 때만 다시 계산
    //  3) 화살표는 시작/끝 점이 그대로면 다시 그리지 않음
    const ulong CheckIntervalMs = 100;
    static ulong _lastCheck;
    static string _lastLayoutKey = "";

    // 몬스터(화면 노드 번호) → 색 번호. 처음 화살표가 생길 때 정하고 전투 내내 유지
    static readonly Dictionary<ulong, int> ColorOf = new();

    static Color MonsterColor(NCreature node, List<NCreature> nodes)
    {
        ulong id = node.GetInstanceId();
        if (!ColorOf.TryGetValue(id, out int index))
        {
            // 지금 살아 있는 다른 몬스터가 쓰는 색은 피해서, 앞 순서의 색부터 배정
            var inUse = nodes.Where(n => n.Entity is { IsAlive: true } && ColorOf.ContainsKey(n.GetInstanceId()))
                             .Select(n => ColorOf[n.GetInstanceId()]).ToHashSet();
            index = Enumerable.Range(0, ArrowColors.Length).FirstOrDefault(c => !inUse.Contains(c), ColorOf.Count % ArrowColors.Length);
            ColorOf[id] = index;
        }
        var c = ArrowColors[index];
        return new Color(c.R, c.G, c.B, ArrowAlpha);
    }

    static void Update(NCombatRoom room)
    {
        ulong now = Time.GetTicksMsec();
        if (now - _lastCheck < CheckIntervalMs) return;
        _lastCheck = now;

        if (!GodotObject.IsInstanceValid(room)) return;
        List<NCreature> nodes;
        try { nodes = room.CreatureNodes.Where(GodotObject.IsInstanceValid).ToList(); }
        catch { return; }

        // 플레이어 배치 상태가 바뀌었을 때만 우피·위치 번호를 다시 놓음
        string layoutKey = LayoutKey(nodes);
        if (layoutKey != _lastLayoutKey)
        {
            _lastLayoutKey = layoutKey;
            // 순서: 위치 번호(캐릭터 머리 위) → 우피(번호 위)
            PlayerPositionLabels.RefreshTexts(nodes);
            PlayerPositionLabels.PlaceAll(nodes.Where(n => n.Entity is { IsPlayer: true }).ToList());
            WuppyPlacement.PlaceAll(nodes);
        }

        // 화살표 그릇: 전투 화면(NCombatRoom)의 맨 마지막 자식 → 전투 화면 안에서는 가장 위,
        // 지도·덱 보기·설정 같은 화면(전투 화면 밖, 더 나중에 그려짐)보다는 아래
        var layer = ArrowLayer(room);
        var used = new HashSet<Node>();

        int monsterIndex = 0;
        foreach (var node in nodes)
        {
            var monster = node.Entity?.Monster;
            if (monster == null) continue;

            string arrowsName = ArrowsName + "_" + node.GetInstanceId();
            var arrows = layer.GetNodeOrNull<Node2D>(arrowsName);
            var lk = node.Entity!.IsAlive ? MonsterPatterns.GetLock(monster) : null;
            var combat = monster.CombatState;
            if (lk == null || combat == null)
            {
                if (arrows != null) arrows.Visible = false;
                continue;
            }

            if (arrows == null)
            {
                arrows = new Node2D { Name = arrowsName };
                layer.AddChild(arrows);
            }
            used.Add(arrows);
            arrows.Visible = true;

            var targets = MonsterPatterns.CurrentTargets(lk, combat)
                .GroupBy(c => c)
                .Select(g => (creature: g.Key, count: g.Count()))
                .ToList();

            Vector2 start = StartPoint(node);
            Color color = MonsterColor(node, nodes);
            int i = 0;
            foreach (var (creature, count) in targets)
            {
                var targetNode = room.GetCreatureNode(creature);
                if (targetNode == null || !GodotObject.IsInstanceValid(targetNode)) continue;
                Vector2 end = EndPoint(targetNode);
                DrawArrow(arrows, i, start, end, count, ArcPerMonster * monsterIndex, color);
                i++;
            }
            // 남는 화살표는 숨김
            for (; i < arrows.GetChildCount(); i++) SetArrowVisible(arrows, i, false);
            monsterIndex++;
        }

        // 사라진 몬스터(또는 화살표 없는 몬스터)의 화살표 정리
        foreach (var child in layer.GetChildren())
        {
            if (used.Contains(child)) continue;
            if (child is CanvasItem item) item.Visible = false;
            if (!nodes.Any(n => child.Name == ArrowsName + "_" + n.GetInstanceId())) child.QueueFree();
        }
    }

    // 화면 좌표 그대로 그리는 그릇 (매번 GlobalTransform을 화면 기준으로 맞춤), 그리기 순서는 일부러 올리지 않음(ZIndex 0)
    // ※ TopLevel을 켜면 다른 모든 것 위에 그려져서 지도·설정 화면 위로 튀어나옴 → 켜지 말 것
    static Node2D ArrowLayer(NCombatRoom room)
    {
        var layer = room.GetNodeOrNull<Node2D>(LayerName);
        if (layer == null)
        {
            layer = new Node2D { Name = LayerName, ZIndex = 0, ZAsRelative = false };
            room.AddChild(layer);
        }
        // 나중에 전투 화면에 다른 것이 추가돼도 화살표가 맨 위에 오도록
        if (layer.GetIndex() != room.GetChildCount() - 1) room.MoveChild(layer, -1);
        layer.GlobalTransform = Transform2D.Identity;
        return layer;
    }

    /// <summary>
    /// 배치 상태 요약: 플레이어 판정 영역(화면 위치, 1픽셀 단위)·살아 있는 번호 + 우피 생사.
    /// 이 값이 그대로면 우피/번호를 다시 놓을 필요 없음
    /// </summary>
    static string LayoutKey(List<NCreature> nodes)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var n in nodes)
        {
            var e = n.Entity;
            if (e == null) continue;
            if (e.IsPlayer)
            {
                Rect2 r = n.Hitbox.GetGlobalRect();
                var head = WuppyPlacement.HeadTopGlobal(n);
                if (head != null) sb.Append((int)head.Value.X).Append(',').Append((int)head.Value.Y).Append(',');
                sb.Append((int)r.Position.X).Append(',').Append((int)r.Position.Y).Append(',')
                  .Append((int)r.Size.X).Append(',').Append((int)r.Size.Y).Append(',')
                  .Append(PlayerPositions.GetLiving(e)).Append(';');
            }
            else if (WuppyPlacement.IsWuppy(e))
            {
                sb.Append('w').Append(e.IsAlive ? 1 : 0).Append(e.Monster?.IsPerformingMove == true ? 1 : 0).Append(';');
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// 화살표 시작점: 실제로 보이는 의도 아이콘들의 가운데 위쪽 (없으면 몬스터 머리 위)
    /// ※ 의도 그릇(IntentContainer) 자체는 아이콘보다 훨씬 넓어서 그 왼쪽 끝을 쓰면 허공에서 시작했음
    ///    → 그릇 안의 '보이는 아이콘'들만 모아 범위를 계산
    /// </summary>
    static Vector2 StartPoint(NCreature monster)
    {
        var intents = monster.IntentContainer;
        if (intents != null && GodotObject.IsInstanceValid(intents) && intents.IsVisibleInTree())
        {
            Rect2? box = null;
            foreach (var child in intents.GetChildren().OfType<Control>())
            {
                if (!child.Visible) continue;
                Rect2 r = child.GetGlobalRect();
                if (r.Size.X < 2f || r.Size.Y < 2f) continue;
                box = box?.Merge(r) ?? r;
            }
            if (box is Rect2 b) return new Vector2(b.Position.X + b.Size.X * 0.5f, b.Position.Y - StartAboveIntent);
        }
        Rect2 h = monster.Hitbox.GetGlobalRect();
        return new Vector2(h.Position.X + h.Size.X * 0.5f, h.Position.Y);
    }

    /// <summary>
    /// 화살표 끝점: 대상 머리 위 위치 번호 바로 위 (번호를 위에서 내리꽂듯이)
    /// 번호가 없으면(숨김/1인) 판정 영역 윗변 위
    /// </summary>
    static Vector2 EndPoint(NCreature target)
    {
        var head = WuppyPlacement.HeadTopGlobal(target);
        var label = target.GetNodeOrNull<Label>("TDS_PositionLabel");
        if (label != null && label.IsVisibleInTree())
        {
            Rect2 r = label.GetGlobalRect();
            // 번호가 머리 위 가까이(300픽셀 이내)에 제대로 있을 때만 번호 위를 가리킴
            if (head == null || (r.Position.Y < head.Value.Y && head.Value.Y - r.Position.Y < 300f))
                return new Vector2(r.Position.X + r.Size.X * 0.5f, r.Position.Y - EndAboveLabel);
        }
        if (head != null) return new Vector2(head.Value.X, head.Value.Y - EndAboveHead);
        Rect2 h = target.Hitbox.GetGlobalRect();
        return new Vector2(h.Position.X + h.Size.X * 0.5f, h.Position.Y - EndAboveHead);
    }


    // 화살표 하나 = 그릇(Node2D) 1개, 안에 차례로:
    //   0 곡선 / 1 화살촉 채우기 / 2 화살촉 테두리(가장자리 부드럽게) / 3 "×2" 글자
    static void DrawArrow(Node2D arrows, int index, Vector2 start, Vector2 end, int count, float extraArc, Color color)
    {
        while (arrows.GetChildCount() < index + 1)
        {
            var a = new Node2D();
            a.AddChild(NewLine(LineWidth));
            a.AddChild(new Polygon2D());
            a.AddChild(NewLine(HeadEdgeWidth, closed: true));
            var label = new Label { MouseFilter = Control.MouseFilterEnum.Ignore };
            label.AddThemeFontSizeOverride("font_size", 24);
            label.AddThemeColorOverride("font_outline_color", Colors.Black);
            label.AddThemeConstantOverride("outline_size", 6);
            a.AddChild(label);
            arrows.AddChild(a);
        }
        var arrow = arrows.GetChild<Node2D>(index);
        var curve = arrow.GetChild<Line2D>(0);
        var headFill = arrow.GetChild<Polygon2D>(1);
        var headEdge = arrow.GetChild<Line2D>(2);
        var times = arrow.GetChild<Label>(3);
        SetArrowVisible(arrows, index, true);

        // 지난번과 같은 화살표면 다시 계산하지 않음
        string key = $"{(int)start.X},{(int)start.Y},{(int)end.X},{(int)end.Y},{count},{(int)extraArc},{color.ToHtml()}";
        if (arrow.HasMeta("tds_key") && (string)arrow.GetMeta("tds_key") == key) return;
        arrow.SetMeta("tds_key", key);

        // 색 칠하기
        curve.DefaultColor = color;
        headEdge.DefaultColor = color;
        headFill.Color = color;
        times.AddThemeColorOverride("font_color", color);

        // 높은 아치 곡선(3차): 몬스터에서 위로 높이 솟았다가 대상 머리 위로 가파르게 내려옴
        //   c1: 시작점 위쪽(약간 대상 쪽), c2: 끝점 위쪽(약간 몬스터 쪽) → 끝에서 거의 아래 방향으로 꽂힘
        float distance = start.DistanceTo(end);
        float peakY = Math.Min(start.Y, end.Y) - (ArcBase + distance * ArcPerDistance + extraArc);
        float dx = end.X - start.X;
        Vector2 c1 = new(start.X + dx * 0.15f, peakY);
        Vector2 c2 = new(end.X - dx * 0.12f, peakY);

        var points = new Vector2[CurveSegments + 1];
        for (int k = 0; k <= CurveSegments; k++)
        {
            float t = (float)k / CurveSegments;
            float u = 1f - t;
            points[k] = u * u * u * start + 3f * u * u * t * c1 + 3f * u * t * t * c2 + t * t * t * end;
        }

        // 화살촉: 색칠된 삼각형. 곡선이 삼각형 밑변 가운데에서 끝나도록 곡선 끝을 살짝 당김
        Vector2 dir = (end - points[CurveSegments - 2]).Normalized();
        Vector2 baseCenter = end - dir * HeadLength;
        Vector2 perp = new(-dir.Y, dir.X);
        // 삼각형 안으로 들어가는 곡선 부분은 빼고, 밑변 가운데에서 끝냄
        var body = points.Where(pt => pt.DistanceTo(end) > HeadLength).ToList();
        body.Add(baseCenter);
        var bodyArr = body.ToArray();
        curve.Points = bodyArr;
        var tri = new[] { baseCenter + perp * HeadWidth, end, baseCenter - perp * HeadWidth };
        headFill.Polygon = tri;
        headEdge.Points = tri;

        times.Visible = count > 1;
        if (count > 1)
        {
            times.Text = $"×{count}";
            times.Position = end + new Vector2(10f, -30f);
        }
    }

    // 선 하나: 진한 부분 두께 core + 양쪽으로 SoftEdge 만큼 흐려지는 가장자리
    static Line2D NewLine(float core, bool closed = false) => new()
    {
        Width = core + SoftEdge * 2f,
        Texture = SoftEdgeTexture(core),
        TextureMode = Line2D.LineTextureMode.Stretch,
        Closed = closed,
        JointMode = Line2D.LineJointMode.Round,
        BeginCapMode = Line2D.LineCapMode.Round,
        EndCapMode = Line2D.LineCapMode.Round,
    };

    // 선 폭 방향(세로)으로 투명 → 불투명 → 투명인 그림. 선 색(DefaultColor)이 곱해져서 칠해짐
    static readonly Dictionary<float, Texture2D> SoftTextures = new();
    static Texture2D SoftEdgeTexture(float core)
    {
        if (SoftTextures.TryGetValue(core, out var cached) && GodotObject.IsInstanceValid(cached)) return cached;
        float total = core + SoftEdge * 2f;
        float edge = SoftEdge / total; // 흐려지는 부분이 차지하는 비율
        var gradient = new Gradient();
        gradient.Offsets = new[] { 0f, edge, 1f - edge, 1f };
        gradient.Colors = new[] { new Color(1, 1, 1, 0), Colors.White, Colors.White, new Color(1, 1, 1, 0) };
        var tex = new GradientTexture2D
        {
            Gradient = gradient,
            Width = 4,
            Height = 64,
            Fill = GradientTexture2D.FillEnum.Linear,
            FillFrom = new Vector2(0, 0),
            FillTo = new Vector2(0, 1),
        };
        SoftTextures[core] = tex;
        return tex;
    }

    static void SetArrowVisible(Node2D arrows, int index, bool visible)
    {
        if (arrows.GetChildCount() < index + 1) return;
        var arrow = arrows.GetChild<Node2D>(index);
        arrow.Visible = visible;
        if (!visible) arrow.RemoveMeta("tds_key"); // 다시 보일 때 새로 그리도록
    }
}
