using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Multiplayer;
using MegaCrit.Sts2.Core.Runs;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  전투 밖 자리 변경 (왼쪽 위 캐릭터 목록 아래 버튼) — 요청 → 수락
//  버튼 상태 (위에서부터 우선)
//   [n번 요청 수락] 다른 플레이어가 나에게 요청함 → 누르면 교환
//   [요청 취소]     내가 보낸 요청이 대기 중 → 누르면 취소
//   [취소]          대상 선택 중 → 누르면 선택 취소
//   [위치 변경]     누르면 대상 선택 시작
//  - 대상 선택: 목록에서 다른 플레이어 클릭 → 그 플레이어에게 요청 (몇 칸 떨어져 있어도 가능)
//               내 항목 클릭 / [취소] / 마우스 오른쪽 클릭 → 선택 취소
//  - 대상 선택 중이 아니면 목록 클릭은 원본 그대로 (플레이어 정보 화면)
//  - 무료, 무제한. 바뀐 자리는 런 끝까지 기본 자리로 유지 (PlayerPositions.SwapDefault)
//  - 전투 중에는 버튼이 숨겨짐 (전투 중 교환은 PositionSwapButton)
//  - 요청/수락/취소 모두 게임 행동 대기열로 동기화 (전투 밖 행동 = NonCombat)
//  - 요청은 동시에 1개만: 다른 두 사람 사이의 요청이 대기 중이면 [위치 변경] 글자가 빨간색, 누를 수 없음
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

    /// <summary>지금 대기 중인 요청 (요청자, 대상). 없으면 null</summary>
    public static (Player requester, Player target)? GetActive(Player any)
    {
        var map = Map(any, false);
        if (map == null) return null;
        foreach (var kv in map.OrderBy(kv => kv.Value.Order))
        {
            var requester = FindPlayer(any, kv.Key);
            var target = FindPlayer(any, kv.Value.Target);
            if (requester != null && target != null) return (requester, target);
        }
        return null;
    }

    /// <summary>다른 두 사람 사이의 요청이 대기 중이라 나는 요청할 수 없는지</summary>
    public static bool BlockedFor(Player me) =>
        GetActive(me) is { } a && a.requester != me && a.target != me;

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
        // 다른 사람의 요청이 이미 대기 중이면 무시 (요청은 동시에 1개만)
        bool otherPending = RunPositionSwapRequests.GetActive(_player) is { } a && a.requester != _player;
        if (target == null || target == _player || CombatManager.Instance.IsInProgress || otherPending)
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

// ---------------------------------------------------------------- 대상 선택 중 목록 클릭 → 교환 요청
[HarmonyPatch(typeof(NMultiplayerPlayerState), "OnRelease")]
public static class RunPositionSwapListClickPatch
{
    static bool Prefix(NMultiplayerPlayerState __instance)
    {
        if (!MultiplayerMode.Active) return true; // 모드 꺼짐(1~3인): 원본 정보 화면
        // 카드/포션 대상 고르는 중이면 원본에 맡김
        var targeting = NTargetManager.Instance;
        if (targeting.IsInSelection || targeting.LastTargetingFinishedFrame == __instance.GetTree().GetFrame())
            return true;
        return !RunPositionSwapUi.TryHandleListClick(__instance); // 처리했으면 원본 정보 화면을 열지 않음
    }
}

// ---------------------------------------------------------------- UI: 수락/취소 버튼
//  목록(NMultiplayerPlayerStateContainer)의 자식으로 넣으면 원본 코드가 목록 항목으로
//  착각할 수 있어서, 목록의 부모에 따로 붙이고 매 프레임 목록 바로 아래로 위치를 맞춤
public static class RunPositionSwapUi
{
    const string RootName = "TDS_RunPositionSwapUi";
    static readonly Color ColorNormal = Colors.White;
    static readonly Color ColorSelecting = new(1f, 0.85f, 0.3f);
    static readonly Color ColorAccept = new(0.5f, 1f, 0.5f);
    static readonly Color ColorWaiting = new(0.7f, 0.8f, 1f);
    static readonly Color ColorBlockedText = new(1f, 0.2f, 0.2f); // 다른 사람 요청 대기 중 (글자색)

    static bool _selecting; // 대상 선택 중 (버튼을 누른 뒤 목록 클릭을 기다리는 상태)

    class Ui
    {
        public Control Root = null!;
        public Button Action = null!;
        public Player? Incoming;
        public bool Waiting;
        public bool Blocked; // 다른 두 사람 사이의 요청이 대기 중
    }

    static readonly ConditionalWeakTable<NMultiplayerPlayerStateContainer, Ui> Uis = new();

    public static void Create(NMultiplayerPlayerStateContainer container)
    {
        var parent = container.GetParent<Control>();
        if (parent == null || parent.GetNodeOrNull(RootName) != null) return;

        var root = new VBoxContainer { Name = RootName, MouseFilter = Control.MouseFilterEnum.Ignore };
        root.AddThemeConstantOverride("separation", 4);

        var ui = new Ui
        {
            Root = root,
            Action = MakeButton("", new Vector2(96f, 72f), 18),
        };
        ui.Action.Pressed += () => OnAction(ui);

        root.AddChild(ui.Action);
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
        if (!show) { _selecting = false; return; }

        // 위치: 목록 바로 아래, 번호 칸만큼 왼쪽 (목록 항목들의 실제 범위 기준)
        var states = container.GetChildren().OfType<NMultiplayerPlayerState>().ToList();
        if (states.Count == 0) { ui.Root.Visible = false; return; }
        float bottom = states.Max(s => s.GetGlobalRect().End.Y);
        float left = container.GetGlobalRect().Position.X - PlayerListPositionPatch.NumberSpace;
        ui.Root.GlobalPosition = new Vector2(Math.Max(left, 4f), bottom + 6f);

        var me = GetMe(container);
        if (me == null) { ui.Root.Visible = false; return; }

        ui.Incoming = RunPositionSwapRequests.GetIncoming(me);
        var outgoing = RunPositionSwapRequests.GetOutgoing(me);
        ui.Waiting = outgoing != null;
        ui.Blocked = ui.Incoming == null && outgoing == null && RunPositionSwapRequests.BlockedFor(me);

        // 요청이 오가면 대상 선택은 끝냄, 오른쪽 클릭도 선택 취소
        if (ui.Incoming != null || outgoing != null || ui.Blocked || Input.IsMouseButtonPressed(MouseButton.Right))
            _selecting = false;

        if (ui.Incoming != null)
        {
            SetAction(ui, $"{PlayerPositions.Get(ui.Incoming)}번 요청\n수락", ColorAccept);
        }
        else if (outgoing != null)
        {
            SetAction(ui, "요청\n취소", ColorWaiting);
        }
        else if (ui.Blocked)
        {
            SetAction(ui, "위치\n변경", ColorNormal, ColorBlockedText);
        }
        else if (_selecting)
        {
            SetAction(ui, "취소", ColorSelecting);
        }
        else
        {
            SetAction(ui, "위치\n변경", ColorNormal);
        }
    }

    static void SetAction(Ui ui, string text, Color color, Color? textColor = null)
    {
        if (ui.Action.Text != text) ui.Action.Text = text;
        ui.Action.Modulate = color;
        ui.Action.Disabled = textColor != null; // 빨간 글자 = 누를 수 없음
        PositionSwapButton.SetTextColor(ui.Action, textColor);
    }

    /// <summary>목록 클릭 처리. 대상 선택 중일 때만 동작하고, true면 원본 정보 화면을 열지 않음</summary>
    public static bool TryHandleListClick(NMultiplayerPlayerState state)
    {
        if (!_selecting) return false;
        _selecting = false;
        if (CombatManager.Instance.IsInProgress) return false;

        var target = state.Player;
        if (LocalContext.IsMe(target)) return true; // 내 항목 클릭 = 선택 취소

        var me = target.RunState.Players.FirstOrDefault(p => LocalContext.IsMe(p));
        if (me != null && RunPositionSwapRequests.GetOutgoing(me) == null)
            RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue(new RunPositionSwapRequestAction(me, target.NetId));
        return true;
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
            else if (ui.Blocked) _selecting = false;
            else _selecting = !_selecting; // [위치 변경] ↔ [취소]
            return;
        }
    }
}
