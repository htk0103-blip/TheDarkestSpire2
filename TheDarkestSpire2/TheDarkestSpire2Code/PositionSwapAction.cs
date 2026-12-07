using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Nodes.Rooms;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  위치 변경 (요청 → 수락) — 멀티플레이 동기화
//  흐름
//   1) 요청: A가 B를 선택 → PositionSwapRequestAction (모든 화면에 'A→B 요청' 기록)
//   2) 수락: B가 [수락] → PositionSwapAcceptAction
//            → A의 에너지 1 소모, A↔B 자리 교환, 요청 삭제
//   취소: A가 [요청 취소] → PositionSwapCancelAction
//  세 행동 모두 게임의 행동 대기열(카드 사용, 턴 종료와 같은 방식)로 실행되므로
//  호스트가 순서를 정하고 모든 플레이어의 게임에서 똑같이 처리됨.
//  요청은 요청한 플레이어의 '그 턴' 동안만 유효 (턴이 바뀌면 자동 무효)
//  요청은 동시에 1개만: 누군가의 요청이 대기 중이면 다른 사람의 새 요청은 무시
//  (요청자·요청받은 사람이 아닌 나머지는 버튼 글자가 빨간색, 누를 수 없음)
//  ※ 에너지는 수락될 때 요청자에게서 소모. 그때 에너지가 없으면 수락 실패
//  ※ 모든 플레이어가 이 모드를 설치해야 함
// ============================================================================

// ---------------------------------------------------------------- 요청 기록
public static class PositionSwapRequests
{
    public const int EnergyCost = 1;

    public class Request
    {
        public ulong Target;
        public int Turn;    // 요청 당시 요청자의 턴 번호
        public long Order;  // 최신 요청 판별용
    }

    // 전투별: 요청자 NetId → 요청 (요청자당 1개, 새 요청이 이전 요청을 덮어씀)
    static readonly ConditionalWeakTable<object, Dictionary<ulong, Request>> Table = new();
    static long _order;

    static Dictionary<ulong, Request>? Map(Player p, bool create)
    {
        var combat = p.Creature?.CombatState;
        if (combat == null) return null;
        if (create) return Table.GetValue(combat, _ => new Dictionary<ulong, Request>());
        return Table.TryGetValue(combat, out var map) ? map : null;
    }

    static bool IsValid(Player requester, Request r)
    {
        return requester.PlayerCombatState != null && requester.PlayerCombatState.TurnNumber == r.Turn;
    }

    public static void Set(Player requester, Player target)
    {
        var map = Map(requester, true);
        if (map == null) return;
        map[requester.NetId] = new Request
        {
            Target = target.NetId,
            Turn = requester.PlayerCombatState?.TurnNumber ?? 0,
            Order = ++_order,
        };
    }

    public static void Remove(Player requester)
    {
        Map(requester, false)?.Remove(requester.NetId);
    }

    /// <summary>requester → target 요청이 유효하게 있는지</summary>
    public static bool Has(Player requester, Player target)
    {
        var map = Map(requester, false);
        return map != null && map.TryGetValue(requester.NetId, out var r)
               && r.Target == target.NetId && IsValid(requester, r);
    }

    /// <summary>내가 보낸 유효한 요청의 대상 (없으면 null)</summary>
    public static Player? GetOutgoing(Player me)
    {
        var map = Map(me, false);
        if (map == null || !map.TryGetValue(me.NetId, out var r) || !IsValid(me, r)) return null;
        return me.Creature.CombatState?.Players.FirstOrDefault(p => p.NetId == r.Target);
    }

    /// <summary>지금 대기 중인 유효한 요청 (요청자, 대상). 없으면 null</summary>
    public static (Player requester, Player target)? GetActive(Player any)
    {
        var map = Map(any, false);
        var combat = any.Creature?.CombatState;
        if (map == null || combat == null) return null;
        foreach (var kv in map.OrderBy(kv => kv.Value.Order))
        {
            var requester = combat.Players.FirstOrDefault(p => p.NetId == kv.Key);
            var target = combat.Players.FirstOrDefault(p => p.NetId == kv.Value.Target);
            if (requester != null && target != null && IsValid(requester, kv.Value)) return (requester, target);
        }
        return null;
    }

    /// <summary>다른 두 사람 사이의 요청이 대기 중이라 나는 요청할 수 없는지</summary>
    public static bool BlockedFor(Player me) =>
        GetActive(me) is { } a && a.requester != me && a.target != me;

    /// <summary>나에게 온 가장 최근의 유효한 요청을 보낸 플레이어 (없으면 null)</summary>
    public static Player? GetIncoming(Player me)
    {
        var map = Map(me, false);
        var combat = me.Creature?.CombatState;
        if (map == null || combat == null) return null;
        return map
            .Where(kv => kv.Value.Target == me.NetId)
            .OrderByDescending(kv => kv.Value.Order)
            .Select(kv => combat.Players.FirstOrDefault(p => p.NetId == kv.Key))
            .FirstOrDefault(p => p != null && map.TryGetValue(p.NetId, out var r) && IsValid(p, r));
    }
}

// ---------------------------------------------------------------- 1) 요청
public class PositionSwapRequestAction : GameAction
{
    private readonly Player _player;
    private readonly ulong _targetNetId;

    public PositionSwapRequestAction(Player player, ulong targetNetId)
    {
        _player = player;
        _targetNetId = targetNetId;
    }

    public override ulong OwnerId => _player.NetId;
    public override GameActionType ActionType => GameActionType.CombatPlayPhaseOnly;

    protected override Task ExecuteAction()
    {
        var target = _player.Creature?.CombatState?.Players.FirstOrDefault(p => p.NetId == _targetNetId);
        // 다른 사람의 요청이 이미 대기 중이면 무시 (요청은 동시에 1개만)
        bool otherPending = PositionSwapRequests.GetActive(_player) is { } a && a.requester != _player;
        if (target == null || target == _player || !_player.Creature!.IsAlive || !target.Creature.IsAlive || otherPending)
        {
            MainFile.Logger.Info($"[PositionSwap] 요청 무시: {_player.NetId} → {_targetNetId}");
            return Task.CompletedTask;
        }
        PositionSwapRequests.Set(_player, target);
        MainFile.Logger.Info($"[PositionSwap] 요청: {_player.NetId} → {target.NetId}");
        return Task.CompletedTask;
    }

    public override INetAction ToNetAction() => new NetPositionSwapRequestAction { targetNetId = _targetNetId };
    public override string ToString() => $"PositionSwapRequestAction {_player.NetId} -> {_targetNetId}";
}

public struct NetPositionSwapRequestAction : INetAction, IPacketSerializable
{
    public ulong targetNetId;
    public GameAction ToGameAction(Player player) => new PositionSwapRequestAction(player, targetNetId);
    public void Serialize(PacketWriter writer) => writer.WriteULong(targetNetId);
    public void Deserialize(PacketReader reader) => targetNetId = reader.ReadULong();
    public override string ToString() => $"NetPositionSwapRequestAction target: {targetNetId}";
}

// ---------------------------------------------------------------- 요청 취소
public class PositionSwapCancelAction : GameAction
{
    private readonly Player _player;

    public PositionSwapCancelAction(Player player) { _player = player; }

    public override ulong OwnerId => _player.NetId;
    public override GameActionType ActionType => GameActionType.CombatPlayPhaseOnly;

    protected override Task ExecuteAction()
    {
        PositionSwapRequests.Remove(_player);
        MainFile.Logger.Info($"[PositionSwap] 요청 취소: {_player.NetId}");
        return Task.CompletedTask;
    }

    public override INetAction ToNetAction() => new NetPositionSwapCancelAction();
    public override string ToString() => $"PositionSwapCancelAction {_player.NetId}";
}

public struct NetPositionSwapCancelAction : INetAction, IPacketSerializable
{
    public GameAction ToGameAction(Player player) => new PositionSwapCancelAction(player);
    public void Serialize(PacketWriter writer) { }
    public void Deserialize(PacketReader reader) { }
    public override string ToString() => "NetPositionSwapCancelAction";
}

// ---------------------------------------------------------------- 2) 수락
public class PositionSwapAcceptAction : GameAction
{
    private readonly Player _player;          // 수락하는 플레이어 (요청 받은 쪽)
    private readonly ulong _requesterNetId;   // 요청한 플레이어

    public PositionSwapAcceptAction(Player player, ulong requesterNetId)
    {
        _player = player;
        _requesterNetId = requesterNetId;
    }

    public override ulong OwnerId => _player.NetId;
    public override GameActionType ActionType => GameActionType.CombatPlayPhaseOnly;

    protected override Task ExecuteAction()
    {
        var requester = _player.Creature?.CombatState?.Players.FirstOrDefault(p => p.NetId == _requesterNetId);
        var energy = requester?.PlayerCombatState;

        // 모든 클라이언트에서 같은 조건으로 검사 → 결과도 같음
        if (requester == null || energy == null
            || !PositionSwapRequests.Has(requester, _player)
            || !requester.Creature.IsAlive || !_player.Creature!.IsAlive
            || energy.Energy < PositionSwapRequests.EnergyCost)
        {
            MainFile.Logger.Info($"[PositionSwap] 수락 실패: {_requesterNetId} → {_player.NetId}");
            if (requester != null) PositionSwapRequests.Remove(requester);
            return Task.CompletedTask;
        }

        PositionSwapRequests.Remove(requester);
        energy.LoseEnergy(PositionSwapRequests.EnergyCost);
        PlayerPositions.Swap(requester, _player);
        MainFile.Logger.Info($"[PositionSwap] 교환: {requester.NetId} ↔ {_player.NetId}");

        PositionSwapVisuals.Refresh();
        return Task.CompletedTask;
    }

    public override INetAction ToNetAction() => new NetPositionSwapAcceptAction { requesterNetId = _requesterNetId };
    public override string ToString() => $"PositionSwapAcceptAction {_requesterNetId} -> {_player.NetId}";
}

public struct NetPositionSwapAcceptAction : INetAction, IPacketSerializable
{
    public ulong requesterNetId;
    public GameAction ToGameAction(Player player) => new PositionSwapAcceptAction(player, requesterNetId);
    public void Serialize(PacketWriter writer) => writer.WriteULong(requesterNetId);
    public void Deserialize(PacketReader reader) => requesterNetId = reader.ReadULong();
    public override string ToString() => $"NetPositionSwapAcceptAction requester: {requesterNetId}";
}

// ---------------------------------------------------------------- 화면 재배치
// 위치가 바뀐 뒤 아군 캐릭터를 새 순서로 다시 배치 (짧게 미끄러지듯 이동)
public static class PositionSwapVisuals
{
    const double MoveDuration = 0.3;

    public static void Refresh()
    {
        var room = NCombatRoom.Instance;
        if (room == null) return;

        var allies = room.CreatureNodes
            .Where(n => GodotObject.IsInstanceValid(n) && (n.Entity.IsPlayer || n.Entity.PetOwner != null))
            .ToList();
        if (allies.Count == 0) return;

        var oldPositions = allies.ToDictionary(n => n, n => n.Position);

        // 원래 배치 함수(= MultiplayerLayoutPatch)를 같은 인자로 다시 호출
        float scaling = room.SceneContainer.Scale.X;
        bool fullyCenter = false;
        try
        {
            var encounter = Traverse.Create(room).Field("_visuals").Property("Encounter").GetValue();
            if (encounter != null)
            {
                fullyCenter = Traverse.Create(encounter).Property("FullyCenterPlayers").GetValue<bool>();
            }
        }
        catch (Exception e)
        {
            MainFile.Logger.Warn($"[PositionSwap] FullyCenterPlayers 읽기 실패: {e.Message}");
        }
        NCombatRoom.PositionPlayersAndPets(allies, scaling, fullyCenter);
        AccessTools.Method(typeof(NCombatRoom), "AdjustCreatureScaleForAspectRatio")?.Invoke(room, null);

        foreach (var node in allies)
        {
            Vector2 target = node.Position;
            node.Position = oldPositions[node];
            node.CreateTween()
                .TweenProperty(node, "position", target, MoveDuration)
                .SetEase(Tween.EaseType.Out)
                .SetTrans(Tween.TransitionType.Cubic);
        }
    }
}
