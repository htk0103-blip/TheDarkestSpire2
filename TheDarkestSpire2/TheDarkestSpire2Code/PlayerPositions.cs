using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  플레이어 위치 번호
//  - 가장 오른쪽(화면 중앙 쪽) = 1번, 가장 왼쪽 = 4번
//  - 기본 자리: 게임의 플레이어 슬롯 순서(로비 자리 순서) → 모든 클라이언트에서 같음
//    전투 밖에서 자리 변경(RunPositionSwap)하면 기본 자리가 바뀌고 '런 끝까지' 유지
//    (게임 저장 파일에는 기록하지 않음 → 저장 후 불러오면 로비 순서로 돌아감)
//  - 전투 중 위치 변경(PositionSwap)으로 바뀐 번호는 '그 전투에서만' 유지
//    (전투 상태 객체마다 따로 저장 → 전투가 끝나면 자동으로 사라지고 다음 전투는 기본값)
//  - 화면 배치(MultiplayerLayoutPatch)도 이 번호 순서로 오른쪽부터 세움
//  - '살아 있는 번호'(GetLiving): 전투 중 죽은 캐릭터를 빼고 앞에서부터 다시 매긴 번호
//    → 화면 표시(머리 위, 왼쪽 위 목록, 위치 변경 버튼)와 몬스터 공격 위치에 사용
//    (화면 배치 순서와 위치 변경은 원래 번호(Get) 그대로 → 시체 자리가 그대로 남음)
// ============================================================================
public static class PlayerPositions
{
    public const int Front = 1; // 가장 오른쪽

    // 전투별 위치 변경 기록: 플레이어 NetId → 위치 번호
    static readonly ConditionalWeakTable<object, Dictionary<ulong, int>> CombatOverrides = new();

    // 런별 기본 자리 변경 기록: 플레이어 NetId → 위치 번호
    static readonly ConditionalWeakTable<object, Dictionary<ulong, int>> RunOverrides = new();

    /// <summary>플레이어의 기본 위치 번호 (전투 밖 자리, 1부터). 알 수 없으면 0.</summary>
    public static int GetDefault(Player? player)
    {
        if (player == null) return 0;
        var run = player.RunState;
        if (run != null && RunOverrides.TryGetValue(run, out var map) && map.TryGetValue(player.NetId, out int pos))
        {
            return pos;
        }
        int slot = run?.GetPlayerSlotIndex(player) ?? -1;
        return slot < 0 ? 0 : slot + 1;
    }

    /// <summary>두 플레이어의 기본 자리를 맞바꿈 (전투 밖, 런 끝까지 유지)</summary>
    public static void SwapDefault(Player a, Player b)
    {
        var run = a.RunState;
        if (run == null || a == b) return;
        var map = RunOverrides.GetValue(run, _ => new Dictionary<ulong, int>());
        int posA = GetDefault(a);
        int posB = GetDefault(b);
        map[a.NetId] = posB;
        map[b.NetId] = posA;
    }

    /// <summary>플레이어의 현재 위치 번호 (1부터). 알 수 없으면 0.</summary>
    public static int Get(Player? player)
    {
        if (player == null) return 0;
        // 전투 중일 때만 전투 기록 사용 (전투가 끝나면 기본 자리)
        var combat = CombatManager.Instance.IsInProgress ? player.Creature?.CombatState : null;
        if (combat != null
            && CombatOverrides.TryGetValue(combat, out var map)
            && map.TryGetValue(player.NetId, out int pos))
        {
            return pos;
        }
        return GetDefault(player);
    }

    /// <summary>플레이어 캐릭터(Creature)의 위치 번호. 플레이어가 아니면 0.</summary>
    public static int Get(Creature? creature)
    {
        return creature is { IsPlayer: true } ? Get(creature.Player) : 0;
    }

    /// <summary>
    /// 살아 있는 캐릭터끼리 앞에서부터 다시 매긴 위치 번호 (1부터).
    /// 전투 중 죽은 캐릭터는 0. 전투 밖에서는 Get과 같음.
    /// </summary>
    public static int GetLiving(Player? player)
    {
        if (player == null) return 0;
        var creature = player.Creature;
        var combat = CombatManager.Instance.IsInProgress ? creature?.CombatState : null;
        if (combat == null) return Get(player);
        if (creature == null || !creature.IsAlive) return 0;
        int mine = Get(player);
        return 1 + combat.Players.Count(p => p != player && p.Creature != null && p.Creature.IsAlive && Get(p) < mine);
    }

    /// <summary>플레이어 캐릭터(Creature)의 살아 있는 위치 번호. 플레이어가 아니거나 죽었으면 0.</summary>
    public static int GetLiving(Creature? creature)
    {
        return creature is { IsPlayer: true } ? GetLiving(creature.Player) : 0;
    }

    /// <summary>해당 위치 번호의 플레이어 (없으면 null)</summary>
    public static Player? GetPlayerAt(IEnumerable<Player> players, int position)
    {
        return players.FirstOrDefault(p => Get(p) == position);
    }

    /// <summary>
    /// 살아 있는 플레이어를 맨 뒤 위치로 보내고, 그 뒤에 있던 사람들은 한 칸씩 앞으로 당김
    /// (현재 전투에서만 유지, 시체 자리는 그대로). 실제로 움직였으면 true
    /// </summary>
    public static bool MoveToLast(Player player) =>
        MoveWithinLiving(player, (_, count) => count - 1);

    /// <summary>
    /// 살아 있는 플레이어를 '지금과 다른' 무작위 위치로 옮기고, 나머지는 순서를 유지한 채 밀리거나 당겨짐
    /// (현재 전투에서만 유지, 시체 자리는 그대로). random은 모든 PC에서 같은 값이어야 함
    /// </summary>
    public static bool MoveToRandomOther(Player player, ulong random) =>
        MoveWithinLiving(player, (current, count) =>
        {
            int pick = (int)(random % (ulong)(count - 1)); // 내 자리를 뺀 나머지 중에서 고름
            return pick >= current ? pick + 1 : pick;
        });

    /// <summary>
    /// 살아 있는 플레이어들을 steps칸 뒤로 밀고, 그 자리의 사람들은 앞으로 당겨짐
    /// 맨 뒤를 넘으면 맨 뒤까지만. 함께 밀리는 사람들끼리의 앞뒤 순서는 유지
    /// (현재 전투에서만 유지, 시체 자리는 그대로). 실제로 움직였으면 true
    /// </summary>
    public static bool PushBack(IEnumerable<Player> players, int steps)
    {
        bool moved = false;
        int limit = int.MaxValue; // 이번 사람이 갈 수 있는 가장 뒤 순번 (이미 밀린 사람을 넘지 않게)
        foreach (var player in players.OrderByDescending(Get).ToList()) // 뒤쪽 사람부터
        {
            moved |= MoveWithinLiving(player, (current, count) =>
            {
                int target = Math.Min(current + steps, Math.Min(count - 1, limit));
                limit = target - 1;
                return target;
            });
        }
        return moved;
    }

    /// <summary>
    /// 살아 있는 플레이어들을 steps칸 앞으로 당기고, 그 자리의 사람들은 뒤로 밀림
    /// 맨 앞을 넘으면 맨 앞까지만. 함께 당겨지는 사람들끼리의 앞뒤 순서는 유지
    /// (현재 전투에서만 유지, 시체 자리는 그대로). 실제로 움직였으면 true
    /// </summary>
    public static bool PullForward(IEnumerable<Player> players, int steps)
    {
        bool moved = false;
        int limit = 0; // 이번 사람이 갈 수 있는 가장 앞 순번 (이미 당겨진 사람을 넘지 않게)
        foreach (var player in players.OrderBy(Get).ToList()) // 앞쪽 사람부터
        {
            moved |= MoveWithinLiving(player, (current, _) =>
            {
                int target = Math.Max(current - steps, limit);
                limit = target + 1;
                return target;
            });
        }
        return moved;
    }

    /// <summary>chooseIndex(현재 순번, 살아 있는 수) = 새 순번 (0부터). 실제로 움직였으면 true</summary>
    static bool MoveWithinLiving(Player player, Func<int, int, int> chooseIndex)
    {
        var combat = player.Creature?.CombatState;
        if (combat == null || player.Creature is not { IsAlive: true }) return false;

        var living = combat.Players
            .Where(p => p.Creature != null && p.Creature.IsAlive)
            .OrderBy(Get)
            .ToList();
        if (living.Count <= 1) return false;

        int current = living.IndexOf(player);
        int target = chooseIndex(current, living.Count);
        if (current < 0 || target == current) return false;

        // 살아 있는 사람들이 쓰던 자리 번호는 그대로 두고, 그 자리에 서는 순서만 바꿈
        var slots = living.Select(Get).ToList();
        living.RemoveAt(current);
        living.Insert(target, player);

        var map = CombatOverrides.GetValue(combat, _ => new Dictionary<ulong, int>());
        for (int i = 0; i < living.Count; i++) map[living[i].NetId] = slots[i];
        return true;
    }

    /// <summary>두 플레이어의 위치를 맞바꿈 (현재 전투에서만 유지)</summary>
    public static void Swap(Player a, Player b)
    {
        var combat = a.Creature?.CombatState;
        if (combat == null || a == b) return;

        var map = CombatOverrides.GetValue(combat, _ => new Dictionary<ulong, int>());
        int posA = Get(a);
        int posB = Get(b);
        map[a.NetId] = posB;
        map[b.NetId] = posA;
    }
}
