using System.Runtime.CompilerServices;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Runs;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  전투 밖 자리 변경 (왼쪽 위 캐릭터 목록 아래 ▲▼ 버튼) — 요청 → 수락
//  - ▲: 내 자리 번호 -1 (한 칸 위)의 플레이어에게 교환 요청
//    ▼: 내 자리 번호 +1 (한 칸 아래)의 플레이어에게 교환 요청
//  - 요청을 받은 플레이어: [n번 요청 수락] 버튼 → 누르면 교환
//  - 요청한 플레이어: [요청 취소] 버튼
//  - 무료, 무제한. 바뀐 자리는 런 끝까지 기본 자리로 유지 (PlayerPositions.SwapDefault)
//  - 전투 중에는 버튼이 숨겨짐 (전투 중 교환은 PositionSwapButton)
//  - 요청/수락/취소 모두 게임 행동 대기열로 동기화 (전투 밖 행동 = NonCombat)
// ============================================================================

// ---------------------------------------------------------------- 요청 기록 (런별)
public static class RunPositionSwapRequests
{
    class Request { public ulong Target; public long Order; }

    static readonly ConditionalWeakTable<object, Dictionary<ulong, Request>> Table = new();
    static long _order;

    static Dictionary<ulong, Request>? Map(Player p, bool create)
    {
        var run = p.RunState;
        if (run == null) return null;
        if (create) return Table.GetValue(run, _ => new Dictionary<ulong, Request>());
        return Table.TryGetValue(run, out var map) ? map : null;
    }

    public static void Set(Player requester, Player target)
    {
        var map = Map(requester, true);
        if (map != null) map[requester.NetId] = new Request { Target = target.NetId, Order = ++_order };
    }

    public static void Remove(Player requester) => Map(requester, false)?.Remove(requester.NetId);

    /// <summary>전투가 시작되면 대기 중인 요청을 모두 지움</summary>
    public static void ClearAll(IRunState? run)
    {
        if (run != null && Table.TryGetValue(run, out var map)) map.Clear();
    }

    public static bool Has(Player requester, Player target)
    {
        var map = Map(requester, false);
        return map != null && map.TryGetValue(requester.NetId, out var r) && r.Target == target.NetId;
    }

    public static Player? GetOutgoing(Player me)
    {
        var map = Map(me, false);
        if (map == null || !map.TryGetValue(me.NetId, out var r)) return null;
        return me.RunState.Players.FirstOrDefault(p => p.NetId == r.Target);
    }

    public static Player? GetIncoming(Player me)
    {
        var map = Map(me, false);
        if (map == null) return null;
        return map.Where(kv => kv.Value.Target == me.NetId)
            .OrderByDescending(kv => kv.Value.Order)
            .Select(kv => me.RunState.Players.FirstOrDefault(p => p.NetId == kv.Key))
            .FirstOrDefault(p => p != null);
    }

    public static Player? FindPlayer(Player any, ulong netId) =>
        any.RunState?.Players.FirstOrDefault(p => p.NetId == netId);
}

// ---------------------------------------------------------------- 행동: 요청
public class RunPositionSwapRequestAction : GameAction
{
    private readonly Player _player;
    private readonly ulong _targetNetId;

    public RunPositionSwapRequestAction(Player player, ulong targetNetId) { _player = player; _targetNetId = targetNetId; }

    public override ulong OwnerId => _player.NetId;
    public override GameActionType ActionType => GameActionType.NonCombat;

    protected override Task ExecuteAction()
    {
        var target = RunPositionSwapRequests.FindPlayer(_player, _targetNetId);
        if (target == null || target == _player || CombatManager.Instance.IsInProgress)
        {
            MainFile.Logger.Info($"[RunPositionSwap] 요청 무시: {_player.NetId} → {_targetNetId}");
            return Task.CompletedTask;
        }
        RunPositionSwapRequests.Set(_player, target);
        MainFile.Logger.Info($"[RunPositionSwap] 요청: {_player.NetId} → {target.NetId}");
        return Task.CompletedTask;
    }

    public override INetAction ToNetAction() => new NetRunPositionSwapRequestAction { targetNetId = _targetNetId };
    public override string ToString() => $"RunPositionSwapRequestAction {_player.NetId} -> {_targetNetId}";
}

public struct NetRunPositionSwapRequestAction : INetAction, IPacketSerializable
{
    public ulong targetNetId;
    public GameAction ToGameAction(Player player) => new RunPositionSwapRequestAction(player, targetNetId);
    public void Serialize(PacketWriter writer) => writer.WriteULong(targetNetId);
    public void Deserialize(PacketReader reader) => targetNetId = reader.ReadULong();
    public override string ToString() => $"NetRunPositionSwapRequestAction target: {targetNetId}";
}

// ---------------------------------------------------------------- 행동: 요청 취소
public class RunPositionSwapCancelAction : GameAction
{
    private readonly Player _player;
    public RunPositionSwapCancelAction(Player player) { _player = player; }

    public override ulong OwnerId => _player.NetId;
    public override GameActionType ActionType => GameActionType.NonCombat;

    protected override Task ExecuteAction()
    {
        RunPositionSwapRequests.Remove(_player);
        return Task.CompletedTask;
    }

    public override INetAction ToNetAction() => new NetRunPositionSwapCancelAction();
    public override string ToString() => $"RunPositionSwapCancelAction {_player.NetId}";
}

public struct NetRunPositionSwapCancelAction : INetAction, IPacketSerializable
{
    public GameAction ToGameAction(Player player) => new RunPositionSwapCancelAction(player);
    public void Serialize(PacketWriter writer) { }
    public void Deserialize(PacketReader reader) { }
    public override string ToString() => "NetRunPositionSwapCancelAction";
}

// ---------------------------------------------------------------- 행동: 수락
public class RunPositionSwapAcceptAction : GameAction
{
    private readonly Player _player;         // 수락하는 플레이어
    private readonly ulong _requesterNetId;

    public RunPositionSwapAcceptAction(Player player, ulong requesterNetId) { _player = player; _requesterNetId = requesterNetId; }

    public override ulong OwnerId => _player.NetId;
    public override GameActionType ActionType => GameActionType.NonCombat;

    protected override Task ExecuteAction()
    {
        var requester = RunPositionSwapRequests.FindPlayer(_player, _requesterNetId);
        if (requester == null || CombatManager.Instance.IsInProgress
            || !RunPositionSwapRequests.Has(requester, _player))
        {
            MainFile.Logger.Info($"[RunPositionSwap] 수락 실패: {_requesterNetId} → {_player.NetId}");
            return Task.CompletedTask;
        }
        RunPositionSwapRequests.Remove(requester);
        RunPositionSwapRequests.Remove(_player); // 수락한 쪽이 보낸 요청도 정리 (자리가 바뀌었으므로)
        PlayerPositions.SwapDefault(requester, _player);
        MainFile.Logger.Info($"[RunPositionSwap] 교환: {requester.NetId} ↔ {_player.NetId}");
        return Task.CompletedTask;
    }

    public override INetAction ToNetAction() => new NetRunPositionSwapAcceptAction { requesterNetId = _requesterNetId };
    public override string ToString() => $"RunPositionSwapAcceptAction {_requesterNetId} -> {_player.NetId}";
}

public struct NetRunPositionSwapAcceptAction : INetAction, IPacketSerializable
{
    public ulong requesterNetId;
    public GameAction ToGameAction(Player player) => new RunPositionSwapAcceptAction(player, requesterNetId);
    public void Serialize(PacketWriter writer) => writer.WriteULong(requesterNetId);
    public void Deserialize(PacketReader reader) => requesterNetId = reader.ReadULong();
    public override string ToString() => $"NetRunPositionSwapAcceptAction requester: {requesterNetId}";
}

// ---------------------------------------------------------------- UI: ▲▼ 버튼
//  목록(NMultiplayerPlayerStateContainer)의 자식으로 넣으면 원본 코드가 목록 항목으로
//  착각할 수 있어서, 목록의 부모에 따로 붙이고 매 프레임 목록 바로 아래로 위치를 맞춤
public static class RunPositionSwapUi
{
    const string RootName = "TDS_RunPositionSwapUi";
    static readonly Vector2 ArrowSize = new(44f, 34f);
    static readonly Color ColorAccept = new(0.5f, 1f, 0.5f);
    static readonly Color ColorWaiting = new(0.7f, 0.8f, 1f);

    class Ui
    {
        public Control Root = null!;
        public Button Up = null!, Down = null!, Action = null!;
        public Player? Incoming;
        public bool Waiting;
    }

    static readonly ConditionalWeakTable<NMultiplayerPlayerStateContainer, Ui> Uis = new();

    public static void Create(NMultiplayerPlayerStateContainer container)
    {
        var parent = container.GetParent<Control>();
        if (parent == null || parent.GetNodeOrNull(RootName) != null) return;

        var root = new VBoxContainer { Name = RootName, MouseFilter = Control.MouseFilterEnum.Ignore };
        root.AddThemeConstantOverride("separation", 4);
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 6);
        var arrows = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        arrows.AddThemeConstantOverride("separation", 4);

        var ui = new Ui
        {
            Root = root,
            Up = MakeButton("▲", ArrowSize, 22),
            Down = MakeButton("▼", ArrowSize, 22),
            Action = MakeButton("", new Vector2(96f, 72f), 18),
        };
        ui.Up.Pressed += () => OnArrow(-1);
        ui.Down.Pressed += () => OnArrow(+1);
        ui.Action.Pressed += () => OnAction(ui);

        arrows.AddChild(ui.Up);
        arrows.AddChild(ui.Down);
        row.AddChild(arrows);
        row.AddChild(ui.Action);
        root.AddChild(row);
        parent.AddChild(root);
        Uis.AddOrUpdate(container, ui);
    }

    static Button MakeButton(string text, Vector2 size, int fontSize)
    {
        var b = new Button { Text = text, CustomMinimumSize = size, FocusMode = Control.FocusModeEnum.None };
        b.AddThemeFontSizeOverride("font_size", fontSize);
        return b;
    }

    static Player? GetMe(NMultiplayerPlayerStateContainer container)
    {
        var states = container.GetChildren().OfType<NMultiplayerPlayerState>();
        return states.Select(s => s.Player).FirstOrDefault(p => LocalContext.IsMe(p));
    }

    /// <summary>매 프레임 호출: 위치/표시/버튼 상태 갱신</summary>
    public static void Update(NMultiplayerPlayerStateContainer container)
    {
        if (!Uis.TryGetValue(container, out var ui) || !GodotObject.IsInstanceValid(ui.Root)) return;

        bool inCombat = CombatManager.Instance.IsInProgress;
        if (inCombat)
        {
            var anyMe = GetMe(container);
            if (anyMe != null) RunPositionSwapRequests.ClearAll(anyMe.RunState); // 전투 시작 시 요청 정리
        }

        bool show = !inCombat && container.IsVisibleInTree() && container.Modulate.A > 0.5f;
        ui.Root.Visible = show;
        if (!show) return;

        // 위치: 목록 바로 아래, 번호 칸만큼 왼쪽 (목록 항목들의 실제 범위 기준)
        var states = container.GetChildren().OfType<NMultiplayerPlayerState>().ToList();
        if (states.Count == 0) { ui.Root.Visible = false; return; }
        float bottom = states.Max(s => s.GetGlobalRect().End.Y);
        float left = container.GetGlobalRect().Position.X - PlayerListPositionPatch.NumberSpace;
        ui.Root.GlobalPosition = new Vector2(Math.Max(left, 4f), bottom + 6f);

        var me = GetMe(container);
        if (me == null) { ui.Root.Visible = false; return; }

        int myPos = PlayerPositions.Get(me);
        int count = states.Count;
        ui.Incoming = RunPositionSwapRequests.GetIncoming(me);
        var outgoing = RunPositionSwapRequests.GetOutgoing(me);
        ui.Waiting = outgoing != null;

        ui.Up.Disabled = ui.Waiting || myPos <= 1;
        ui.Down.Disabled = ui.Waiting || myPos >= count;

        if (ui.Incoming != null)
        {
            SetAction(ui, $"{PlayerPositions.Get(ui.Incoming)}번 요청\n수락", ColorAccept);
        }
        else if (outgoing != null)
        {
            SetAction(ui, "요청\n취소", ColorWaiting);
        }
        else
        {
            ui.Action.Visible = false;
        }
    }

    static void SetAction(Ui ui, string text, Color color)
    {
        ui.Action.Visible = true;
        if (ui.Action.Text != text) ui.Action.Text = text;
        ui.Action.Modulate = color;
    }

    static void OnArrow(int delta)
    {
        foreach (var (container, ui) in Uis)
        {
            if (!GodotObject.IsInstanceValid(container) || !ui.Root.Visible) continue;
            var me = GetMe(container);
            if (me == null) return;
            var target = PlayerPositions.GetPlayerAt(me.RunState.Players, PlayerPositions.Get(me) + delta);
            if (target == null || target == me) return;
            RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue(new RunPositionSwapRequestAction(me, target.NetId));
            return;
        }
    }

    static void OnAction(Ui ui)
    {
        foreach (var (container, u) in Uis)
        {
            if (u != ui || !GodotObject.IsInstanceValid(container)) continue;
            var me = GetMe(container);
            if (me == null) return;
            var sync = RunManager.Instance.ActionQueueSynchronizer;
            if (ui.Incoming != null) sync.RequestEnqueue(new RunPositionSwapAcceptAction(me, ui.Incoming.NetId));
            else if (ui.Waiting) sync.RequestEnqueue(new RunPositionSwapCancelAction(me));
            return;
        }
    }
}
