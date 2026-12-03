using System;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using RaidLABot.Shared;

namespace RaidLABot;

[BepInPlugin("local.raidlabot", "Raid LA Bot", BuildInfo.Number)]
public sealed class Plugin : BasePlugin
{
    internal static ManualLogSource Logger { get; private set; }

    /// <summary>Hooks that couldn't be installed; any means the game changed and the bot must not run.</summary>
    internal static int HooksFailed { get; private set; }

    public override void Load()
    {
        Logger = Log;
        Ipc.Initialize();
        HooksFailed = InstallHooks();
        AddComponent<BotRunner>();
        Logger.LogInfo($"Raid LA Bot {BuildInfo.Version} loaded. Use the Raid LA Bot app, or F8 = start/stop, F7 = log status.");
        if (HooksFailed > 0)
            Logger.LogError($"{HooksFailed} game hook(s) could not be installed: Raid has changed since this version was made. The bot won't start until it is updated.");
    }

    /// <summary>
    /// Installs each hook in <see cref="Hooks"/> individually, so one failure cannot disable the others.
    /// A hook is only installed on a method declared by the exact target type: patching an inherited
    /// method would hook a shared base class and affect every screen in the game.
    /// Returns the number of hooks that failed.
    /// </summary>
    static int InstallHooks()
    {
        var harmony = new Harmony("local.raidlabot");
        int installed = 0, failed = 0;

        foreach (var hook in typeof(Hooks).GetMethods(BindingFlags.Static | BindingFlags.NonPublic))
        {
            var attrs = hook.GetCustomAttributes<HarmonyPatch>(false).ToList();
            if (attrs.Count == 0) continue;
            try
            {
                var info = HarmonyMethod.Merge(attrs.Select(a => a.info).ToList());
                MethodBase target = info.methodType == MethodType.Constructor
                    ? AccessTools.Constructor(info.declaringType, info.argumentTypes)
                    : AccessTools.DeclaredMethod(info.declaringType, info.methodName, info.argumentTypes);
                if (target == null || target.DeclaringType != info.declaringType)
                    throw new InvalidOperationException($"{info.declaringType?.Name}.{info.methodName} is not declared on that type");

                bool isPrefix = hook.GetCustomAttribute<HarmonyPrefix>() != null;
                harmony.Patch(target,
                    prefix: isPrefix ? new HarmonyMethod(hook) : null,
                    postfix: isPrefix ? null : new HarmonyMethod(hook));
                installed++;
            }
            catch (Exception e)
            {
                failed++;
                Logger.LogWarning($"hook {hook.Name} not installed: {e.Message}");
            }
        }
        Logger.LogInfo($"hooks: {installed} installed, {failed} failed");
        return failed;
    }
}
