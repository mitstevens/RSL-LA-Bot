using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace RaidLABot;

/// <summary>
/// Unity component that drives <see cref="Bot"/> every frame. Kept minimal: IL2CPP-registered types
/// should only expose simple signatures, so all logic lives in plain static classes.
/// </summary>
public sealed class BotRunner : MonoBehaviour
{
    public BotRunner(IntPtr ptr) : base(ptr) { }

    const int VK_F7 = 0x76, VK_F8 = 0x77;
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);

    // Errors in a row before the bot stops itself: one error can be a passing glitch, but repeated
    // ones mean something is wrong (e.g. the game changed), and carrying on blindly could misbehave.
    const int MaxErrorsInARow = 5;

    bool f7WasDown, f8WasDown;
    float errorPauseUntil;
    int errorsInARow;

    void Update()
    {
        float now = Time.realtimeSinceStartup;
        try
        {
            if (Pressed(VK_F8, ref f8WasDown)) Bot.SetRunning(!Bot.Running, "F8");
            if (Pressed(VK_F7, ref f7WasDown)) Bot.LogDiagnostics();
            if (now >= errorPauseUntil)
            {
                Bot.Update(now);
                errorsInARow = 0;
            }
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError(e);
            Bot.Note("error: " + e.Message, showInStatus: false);
            errorPauseUntil = now + 2f; // don't spam the log every frame
            if (++errorsInARow >= MaxErrorsInARow && Bot.Running)
                Bot.SetRunning(false, $"stopped after {MaxErrorsInARow} errors in a row; details are in BepInEx\\LogOutput.log");
        }
    }

    // Hotkeys only count while Raid is the active window.
    static bool Pressed(int key, ref bool wasDown)
    {
        bool down = Application.isFocused && (GetAsyncKeyState(key) & 0x8000) != 0;
        bool pressed = down && !wasDown;
        wasDown = down;
        return pressed;
    }
}
