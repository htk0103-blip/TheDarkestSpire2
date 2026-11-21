using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

//You're recommended but not required to keep all your code in this package and all your assets in the TheDarkestSpire2 folder.
[ModInitializer(nameof(Initialize))]
public partial class MainFile : Node
{
    public const string ModId = "TheDarkestSpire2"; //At the moment, this is used only for the Logger and harmony names.

    public static MegaCrit.Sts2.Core.Logging.Logger Logger { get; } =
        new(ModId, MegaCrit.Sts2.Core.Logging.LogType.Generic);

    public static void Initialize()
    {
        var assembly = Assembly.GetExecutingAssembly();

        //If you want to use scripts defined in your mod for Godot scenes, uncomment the following line.
        //Godot.Bridge.ScriptManagerBridge.LookupScriptsInAssembly(assembly);

        Harmony harmony = new(ModId);

        // 패치 클래스를 하나씩 적용: 게임 업데이트로 한 패치가 실패해도 나머지는 계속 적용됨
        // (PatchAll은 첫 실패에서 멈춰서, 그 뒤 패치들이 모두 빠지는 문제가 있었음)
        int ok = 0, failed = 0;
        foreach (var type in AccessTools.GetTypesFromAssembly(assembly))
        {
            if (!type.GetCustomAttributes(typeof(HarmonyPatch), true).Any()) continue;
            try
            {
                harmony.CreateClassProcessor(type).Patch();
                ok++;
            }
            catch (Exception e)
            {
                failed++;
                Logger.Error($"패치 실패: {type.Name} — {e.InnerException?.Message ?? e.Message}");
            }
        }
        Logger.Info($"패치 적용 완료: 성공 {ok}, 실패 {failed}");
    }
}