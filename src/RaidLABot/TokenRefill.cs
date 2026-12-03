using System;
using Client.ViewModel.Contextes;
using Client.ViewModel.Contextes.LiveArenaDialog.Tabs.Battle;
using RaidLABot.Shared;

namespace RaidLABot;

/// <summary>
/// Uses a Live Arena token refill the player already owns when they run out of tokens.
///
/// Gems are never spent. The bot presses Battle and lets the game open its own refill popup; on that popup
/// it only ever calls ApplyItem (use the owned Inbox item), never Refill or Purchase, and only after
/// checking the popup is offering an owned Live Arena refill. In any other case the bot stops.
/// </summary>
internal static class TokenRefill
{
    const float PopupTimeout = 15f;   // for the game to open its refill popup
    const float ApplyTimeout = 20f;   // for the tokens to arrive after using the refill

    enum Step { None, WaitingForPopup, Applied }

    static readonly Random random = new();
    static Step step;
    static float requestedAt, appliedAt, applyAt;

    public static bool Busy => step != Step.None;

    public static void Reset() => step = Step.None;

    /// <summary>Out of tokens with refills in the Inbox: press Battle so the game offers its refill popup.</summary>
    public static void Begin(LiveArenaBattleTabContext lobby, int ownedRefills, float now)
    {
        Bot.Note($"out of tokens: using one of your {ownedRefills} refill{(ownedRefills == 1 ? "" : "s")} from the Inbox");
        step = Step.WaitingForPopup;
        requestedAt = now;
        applyAt = 0;
        lobby.MatchMakingClick();
    }

    /// <summary>Advances a refill in progress. Returns true while the bot should keep waiting.</summary>
    public static bool Tick(BotSettings settings, float now)
    {
        switch (step)
        {
            case Step.WaitingForPopup:
                var popup = GameState.RefillPopup;
                if (!GameState.IsAlive(popup) || GameState.RefillPopupShownAt < requestedAt)
                {
                    if (now - requestedAt < PopupTimeout) return true;
                    return Fail("out of tokens, and the game didn't offer a refill");
                }
                if (applyAt == 0) applyAt = now + (float)settings.NextActionDelay(random);
                if (now < applyAt) return true;

                if (!OffersOwnedRefill(popup))
                    return Fail("out of tokens: the refill popup only offers a gem purchase, so the bot left it alone");
                Bot.Note("using an owned refill");
                step = Step.Applied;
                appliedAt = now;
                popup.ApplyItem();
                return true;

            case Step.Applied:
                if (GameData.LiveArenaTokens() is double tokens && tokens >= 1)
                {
                    Bot.Note($"refill used, {tokens:0} tokens");
                    step = Step.None;
                    return false;
                }
                if (now - appliedAt < ApplyTimeout) return true;
                return Fail("used a refill, but the tokens didn't arrive");

            default:
                return false;
        }
    }

    /// <summary>True only if the popup is set to use an owned Inbox item that is a Live Arena token refill.</summary>
    static bool OffersOwnedRefill(ResourceRefillOverlayContext popup)
    {
        try { return popup._ownedResource.Value && GameData.IsOwnedTokenRefill(popup._ownedItem); }
        catch (Exception e) { Plugin.Logger.LogWarning("refill popup check: " + e.Message); return false; }
    }

    static bool Fail(string reason)
    {
        step = Step.None;
        Bot.SetRunning(false, reason);
        return false;
    }
}
