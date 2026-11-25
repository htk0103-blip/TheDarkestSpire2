using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  이 모드는 '플레이어가 4명인 런'에서만 작동 (필요 인원: 아래 MinPlayers)
//  - 새 런/이어하기로 런 정보가 만들어지는 순간 플레이어 수로 켜고 끔
//  - 런이 끝나면 꺼짐 → 메인 메뉴·도감·1~3인 런은 원래 게임 그대로
//  - 모든 PC가 같은 플레이어 수를 보므로 멀티플레이에서 어긋나지 않음
//  - 새 패치를 만들면 맨 앞에서 MultiplayerMode.Active를 확인할 것
//
//  일반 패치와 다르게 처리하는 것
//   1) 포석 비용, 부양·반항 수치: 게임이 원본 카드에 한 번 읽어 저장해 둠
//      → 켜고 끌 때 저장된 값을 비워서 그 런의 설정으로 다시 읽게 함
//   2) 카드 설명: 게임 시작 때 원문을 덮어쓰지 않고 따로 보관
//      → 켜져 있을 때만 모드 설명을 보여 줌 (cards.json은 그대로 사용)
// ============================================================================
public static class MultiplayerMode
{
    /// 모드가 켜지는 최소 플레이어 수 (4 = 4인 런에서만)
    public const int MinPlayers = 4;

    public static bool Active { get; private set; }

    static readonly AccessTools.FieldRef<CardModel, DynamicVarSet?> CachedVars =
        AccessTools.FieldRefAccess<CardModel, DynamicVarSet?>("_dynamicVars");
    static readonly AccessTools.FieldRef<CardModel, CardEnergyCost?> CachedCost =
        AccessTools.FieldRefAccess<CardModel, CardEnergyCost?>("_energyCost");
    static readonly Func<RunManager, RunState?> CurrentRun =
        AccessTools.MethodDelegate<Func<RunManager, RunState?>>(AccessTools.PropertyGetter(typeof(RunManager), "State"));

    public static void Set(bool active)
    {
        if (Active == active) return;
        Active = active;
        ResetCard(ModelDb.Card<TheGambit>());
        ResetCard(ModelDb.Card<Lift>());
        ResetCard(ModelDb.Card<Defy>());
        MainFile.Logger.Info($"[4인 전용] 모드 {(active ? "켜짐" : "꺼짐")}");
    }

    /// <summary>지금 진행 중인 런의 플레이어 수에 맞춤 (런이 없으면 꺼짐)</summary>
    public static void SyncToCurrentRun()
    {
        var run = CurrentRun(RunManager.Instance);
        Set(run != null && run.Players.Count >= MultiplayerMode.MinPlayers);
    }

    public static bool HasCurrentRun => CurrentRun(RunManager.Instance) != null;

    static void ResetCard(CardModel canonical)
    {
        CachedVars(canonical) = null;
        CachedCost(canonical) = null;
    }
}

// 새 런: 플레이어 카드가 런에 들어가기 전에 켜고 끔
[HarmonyPatch(typeof(RunState), nameof(RunState.CreateForNewRun))]
public static class MultiplayerMode_NewRunPatch
{
    static void Prefix(IReadOnlyList<Player> players) => MultiplayerMode.Set(players.Count >= MultiplayerMode.MinPlayers);
}

// 이어하기: 저장된 카드를 만들기 전에 켜고 끔
[HarmonyPatch(typeof(RunState), nameof(RunState.FromSerializable))]
public static class MultiplayerMode_LoadRunPatch
{
    static void Prefix(SerializableRun save) => MultiplayerMode.Set(save.Players.Count >= MultiplayerMode.MinPlayers);
}

// 멀티 로비에서 저장 파일을 미리 읽는 경우: 아직 런이 시작된 게 아니므로 원래 상태로 되돌림
[HarmonyPatch(typeof(RunManager), nameof(RunManager.CanonicalizeSave))]
public static class MultiplayerMode_CanonicalizeSavePatch
{
    static void Finalizer() => MultiplayerMode.SyncToCurrentRun();
}

// 런 종료: 실제로 정리할 런이 있었을 때만 끔
// (이전 화면이 늦게 닫히며 빈 정리를 호출해도 새 런의 상태를 건드리지 않게)
[HarmonyPatch(typeof(RunManager), nameof(RunManager.CleanUp))]
public static class MultiplayerMode_CleanUpPatch
{
    static void Prefix(out bool __state) => __state = MultiplayerMode.HasCurrentRun;

    static void Finalizer(bool __state)
    {
        if (__state) MultiplayerMode.Set(false);
    }
}

// 카드 설명 보관: 이 모드의 cards.json은 원문에 합치지 않고 언어별로 따로 저장
[HarmonyPatch(typeof(LocManager), "LoadTable")]
public static class MultiplayerMode_LoadCardTextPatch
{
    static readonly string Prefix_ = $"res://{MainFile.ModId}/localization/";
    const string Suffix = "/cards.json";

    public static readonly Dictionary<string, Dictionary<string, string>> Texts = new();

    static void Postfix(string path, ref Dictionary<string, string> __result)
    {
        if (!path.StartsWith(Prefix_, StringComparison.Ordinal) || !path.EndsWith(Suffix, StringComparison.Ordinal)) return;
        string language = path.Substring(Prefix_.Length, path.Length - Prefix_.Length - Suffix.Length);
        Texts[language] = __result;
        __result = new Dictionary<string, string>();
    }
}

// 카드 설명 읽기: 모드가 켜져 있으면 보관해 둔 모드 설명을 사용
[HarmonyPatch(typeof(LocTable), nameof(LocTable.GetRawText))]
public static class MultiplayerMode_CardTextPatch
{
    static bool Prefix(string key, string ____name, ref string __result)
    {
        if (!MultiplayerMode.Active || ____name != "cards") return true;
        var language = LocManager.Instance?.Language;
        if (language == null
            || !MultiplayerMode_LoadCardTextPatch.Texts.TryGetValue(language, out var texts)
            || !texts.TryGetValue(key, out var text))
        {
            return true;
        }
        __result = text;
        return false;
    }
}
