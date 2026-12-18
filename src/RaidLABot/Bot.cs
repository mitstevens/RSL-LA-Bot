using System;
using Client.ViewModel.Contextes.LiveArenaDialog.Enums;
using Client.ViewModel.Contextes.LiveArenaDialog.Tabs.Battle;
using RaidLABot.Shared;

namespace RaidLABot;

/// <summary>The bot's main loop. Called every frame from <see cref="BotRunner"/> on Unity's main thread.</summary>
internal static class Bot
{
    const float PollInterval = 1f;          // settings / control / status
    const float TickInterval = 0.4f;        // game actions
    const float RosterRetry = 5f;           // while the account is still loading
    const float RosterRefresh = 120f;       // keep the app's roster fresh
    const float MatchIdleTimeout = 90f;     // match considered over if nothing match-related is on screen this long
    const float AutoRetry = 2f;             // between attempts to turn on Auto
    const float BattleButtonWait = 15f;     // how long the Battle button may stay unavailable before the bot stops
    const float DailyRewardWait = 20f;      // for the tokens to arrive after collecting the daily reward
    const int DailyRewardTries = 2;
    const int RecentLines = 40;

    public static bool Running { get; private set; }
    static readonly BotStatus status = new() { PluginVersion = BuildInfo.Version };
    static readonly Random random = new();

    static float nextPoll, nextTick, nextRosterExport;

    // Current match. A match runs from pressing Start until its result screens are closed.
    static bool matchInProgress;
    static float matchStartedAt, lastMatchActivityAt, lobbyIdleSince = float.MinValue, nextMatchDelay;
    static float battleButtonUnavailableSince = float.MinValue;
    static int matchesCompleted;

    // The free daily reward (see TryCollectDailyReward)
    static float dailyRewardCollectedAt;
    static int dailyRewardTries;
    static bool dailyRewardGaveUp;

    // Season points: read from the account; whether a season is on comes from the Live Arena screen.
    static bool seasonOn;
    static long? seasonPointsAtStart;

    // Auto battle
    static IntPtr autoLoggedForHud;
    static float lastAutoAttempt = float.MinValue, lastHudWarning = float.MinValue;
    static int autoAttempts;

    public static void Note(string text, bool showInStatus = true)
    {
        Plugin.Logger.LogInfo(text);
        status.Recent.Add($"{DateTime.Now:HH:mm:ss}  {text}");
        if (status.Recent.Count > RecentLines) status.Recent.RemoveAt(0);
        if (showInStatus) status.Message = text;
    }

    public static void SetRunning(bool run, string reason)
    {
        if (run == Running) return;
        if (run && Plugin.HooksFailed > 0)
        {
            Note("Can't start: Raid has changed since this version of the bot was made. Update the bot first.");
            return;
        }
        Running = run;
        TokenRefill.Reset();
        if (run)
        {
            status.MatchesStarted = 0;
            matchesCompleted = 0;
            GameState.ResetResults();
            matchInProgress = false;
            lobbyIdleSince = float.MinValue;
            battleButtonUnavailableSince = float.MinValue;
            dailyRewardTries = 0;
            dailyRewardGaveUp = false;
            seasonPointsAtStart = status.SeasonPoints = null;
            DraftActions.Reset();
        }
        Note((run ? "Bot started" : "Bot stopped") + (reason != null ? $" ({reason})" : ""));
    }

    public static void Update(float now)
    {
        if (now >= nextPoll)
        {
            nextPoll = now + PollInterval;
            Poll(now);
        }
        if (Running && now >= nextTick)
        {
            nextTick = now + TickInterval;
            Tick(now);
        }
    }

    static void Poll(float now)
    {
        Ipc.ReloadSettingsIfChanged();
        if (Ipc.TakeControlRequest() is bool run) SetRunning(run, "from app");
        if (Ipc.TakeRosterRequest()) nextRosterExport = 0;
        if (now >= nextRosterExport)
        {
            int count;
            try { count = GameData.ExportRoster(); }
            catch (Exception e) { count = -1; Plugin.Logger.LogError("roster export failed: " + e); }
            nextRosterExport = now + (count > 0 ? RosterRefresh : RosterRetry);
            if (count > 0) status.RosterCount = count;
        }

        status.Running = Running;
        status.HooksFailed = Plugin.HooksFailed;
        status.Stage = GameState.StageName();
        status.Wins = GameState.Wins;
        status.Losses = GameState.Losses;
        status.Updated = DateTime.Now;
        Ipc.TryWrite(DataPaths.Status, status);
    }

    /// <summary>One step of the Live Arena loop: handles whichever screen is currently up.</summary>
    static void Tick(float now)
    {
        var settings = Ipc.Settings;
        bool resultUp = GameState.IsAlive(GameState.ResultOverlay) || GameState.IsAlive(GameState.ResultDialog);
        // "battle started" (LiveBattleContext) is the reliable signal; the HUD instance is captured by its own hooks.
        bool inBattle = GameState.InLiveBattle && GameState.IsAlive(GameState.BattleHud);
        if (GameState.InLiveBattle && !inBattle && now - lastHudWarning > 10f)
        {
            lastHudWarning = now;
            Plugin.Logger.LogWarning("battle is running but the battle HUD hasn't been detected yet (can't turn on Auto)");
        }
        bool matchActivity = resultUp || GameState.InLiveBattle || GameState.DraftActive
                             || GameState.Searching || GameState.IsAlive(GameState.MatchFailed);
        if (matchActivity) lastMatchActivityAt = now;

        // 1) Result screens: close after a short pause.
        if (resultUp)
        {
            if (now - GameState.ResultShownAt < settings.ResultDelaySeconds) return;
            if (GameState.IsAlive(GameState.ResultOverlay))
            {
                var overlay = GameState.ResultOverlay;
                GameState.ResultOverlay = null;
                Note("closing result screen");
                overlay.Close();
            }
            else
            {
                var dialog = GameState.ResultDialog;
                GameState.ResultDialog = null;
                Note("closing battle summary");
                dialog.CloseImpl();
            }
            return;
        }

        // 2) Battle: the bot plays the turns if the team has skill plans; otherwise Auto does.
        if (inBattle)
        {
            if (!BattleActions.Tick(GameState.BattleHud, settings, now)) KeepAutoOn(now);
            return;
        }

        // 3) Draft.
        if (GameState.DraftActive && GameState.IsAlive(GameState.Draft))
        {
            DraftActions.Tick(GameState.Draft, settings, now);
            return;
        }

        // 4) Searching, or the battle is loading: wait.
        if (GameState.Searching && TokenRefill.Busy)
        {
            // Pressing Battle for a refill started a search instead: the game had a token after all.
            TokenRefill.Reset();
            MarkMatchStarted(settings, now);
        }
        if (GameState.Searching || GameState.InLiveBattle) return;

        if (GameState.IsAlive(GameState.MatchFailed))
        {
            var dialog = GameState.MatchFailed;
            GameState.MatchFailed = null;
            Note("no opponent found, searching again");
            dialog.RetrySearch();
            return;
        }

        // 5) Using an owned token refill.
        if (TokenRefill.Busy && (TokenRefill.Tick(settings, now) || !Running)) return;

        // 6) Nothing match-related on screen: is the current match over?
        if (matchInProgress)
        {
            bool sawResult = GameState.ResultShownAt >= matchStartedAt;
            if (sawResult) FinishMatch("finished");
            else if (now - lastMatchActivityAt > MatchIdleTimeout) FinishMatch("ended without a result screen");
            else return; // e.g. between draft and battle loading
        }

        // 7) Live Arena screen: start the next match after a short random pause.
        if (!Running || !GameState.IsAlive(GameState.Lobby))
        {
            lobbyIdleSince = battleButtonUnavailableSince = float.MinValue;
            return;
        }
        if (lobbyIdleSince == float.MinValue)
        {
            lobbyIdleSince = now;
            nextMatchDelay = (float)settings.NextActionDelay(random);
        }
        if (now - lobbyIdleSince >= nextMatchDelay) StartNextMatch(settings, now);
    }

    static void FinishMatch(string how)
    {
        matchInProgress = false;
        matchesCompleted++;
        lobbyIdleSince = float.MinValue;
        UpdateSeasonPoints();
        Note($"match {matchesCompleted} {how} (wins {GameState.Wins}, losses {GameState.Losses})");
        var max = Ipc.Settings.MaxMatches;
        if (max > 0 && matchesCompleted >= max) SetRunning(false, $"finished {max} match{(max == 1 ? "" : "es")}");
    }

    static void StartNextMatch(BotSettings settings, float now)
    {
        var lobby = GameState.Lobby;
        // BattleButtonState: 0 = BattleNotAvailable, 1 = BattleAvailable, 2 = HasRegularReward
        int buttonState = lobby._battleButtonState.Value;
        if (buttonState == 2)
        {
            Note("collecting Live Arena reward");
            lobby.CollectRegularRewardClick();
            lobbyIdleSince = now; // give the reward popup time before the next attempt
            return;
        }
        UpdateSeasonPoints();
        double? tokens = GameData.LiveArenaTokens();
        // Out of tokens: first the free daily reward, then (below) a refill the player owns, else stop.
        // Checked before the Battle button, which the game may disable while there are no tokens.
        if (tokens is < 1 && TryCollectDailyReward(lobby, now)) return;

        bool buttonEnabled = lobby._battleButtonEnabled.Value;
        if (buttonState != 1 || !buttonEnabled)
        {
            // The button can be briefly unavailable while the Live Arena screen loads, so give it a moment.
            if (battleButtonUnavailableSince == float.MinValue)
            {
                battleButtonUnavailableSince = now;
                Note($"Battle button not available yet, waiting up to {BattleButtonWait:0} s");
                Plugin.Logger.LogInfo($"  button state={buttonState} enabled={buttonEnabled} tokens={tokens?.ToString("0.##") ?? "unknown"}");
            }
            if (now - battleButtonUnavailableSince < BattleButtonWait) return;
            SetRunning(false, tokens is < 1
                ? "out of Live Arena tokens"
                : $"the Battle button stayed unavailable for {BattleButtonWait:0} s; Live Arena is probably closed");
            return;
        }
        if (battleButtonUnavailableSince != float.MinValue)
        {
            battleButtonUnavailableSince = float.MinValue;
            Note("Battle button is available again");
        }

        // The token count only decides whether to use an owned refill; otherwise Battle is pressed as usual
        // and the game itself decides what happens.
        if (settings.UseOwnedRefills && tokens is < 1)
        {
            int owned = GameData.OwnedTokenRefills();
            if (owned == 0) { SetRunning(false, "out of Live Arena tokens, and no refills in your Inbox (the bot never buys with gems)"); return; }
            lobbyIdleSince = float.MinValue;
            TokenRefill.Begin(lobby, owned, now);
            return;
        }

        Plugin.Logger.LogInfo($"  tokens before match: {tokens?.ToString("0.##") ?? "unknown"}");
        MarkMatchStarted(settings, now);
        lobby.MatchMakingClick();
    }

    /// <summary>
    /// Collects the free reward Raid gives for the day's first Live Arena battles (a token refill), if it
    /// is ready, by tapping it on the Live Arena screen as a player would. Returns true while the bot should
    /// wait for the tokens; false if there's no reward to collect, or collecting it didn't work.
    /// </summary>
    static bool TryCollectDailyReward(LiveArenaBattleTabContext lobby, float now)
    {
        var quest = lobby._dailyQuest;
        if (!GameState.IsAlive(quest) || quest._currentRewardState != QuestRewardState.Available) return false;
        if (dailyRewardTries > 0 && now - dailyRewardCollectedAt < DailyRewardWait) return true;
        if (dailyRewardTries >= DailyRewardTries)
        {
            if (!dailyRewardGaveUp) Note("the free daily reward didn't arrive, so the bot carries on without it");
            dailyRewardGaveUp = true;
            return false;
        }
        dailyRewardTries++;
        dailyRewardCollectedAt = now;
        lobbyIdleSince = float.MinValue;
        Note("out of tokens: collecting the free daily reward");
        try { Plugin.Logger.LogInfo($"  daily reward: {quest._progressText.Value}, {quest._reward._itemName.Value} x{quest._reward._count.Value}"); }
        catch (Exception e) { Plugin.Logger.LogWarning("daily reward details: " + e.Message); }
        quest.RewardClick();
        return true;
    }

    /// <summary>
    /// Updates the season points gained or lost since Start, if a season is on. The first reading after
    /// Start is the starting point.
    /// </summary>
    static void UpdateSeasonPoints()
    {
        var lobby = GameState.Lobby;
        if (GameState.IsAlive(lobby))
            seasonOn = lobby._isLiveArenaSeasonsAvailable.Value && lobby._seasonsEnabledForUser.Value;
        if (!seasonOn || GameData.SeasonPoints() is not long points) return;
        seasonPointsAtStart ??= points;
        status.SeasonPoints = points - seasonPointsAtStart;
    }

    /// <summary>Starts tracking a new match (counted from the moment Battle is pressed).</summary>
    static void MarkMatchStarted(BotSettings settings, float now)
    {
        matchInProgress = true;
        matchStartedAt = lastMatchActivityAt = now;
        lobbyIdleSince = float.MinValue;
        status.MatchesStarted++;
        autoAttempts = 0;
        autoLoggedForHud = IntPtr.Zero;
        DraftActions.Reset();
        Note($"starting match {status.MatchesStarted}" + (settings.MaxMatches > 0 ? $" of {settings.MaxMatches}" : ""));
    }

    /// <summary>
    /// Turns Auto on. First uses the HUD's EnableAutoBattle; if Auto is still off a moment later,
    /// presses the Auto/Manual toggle. Only ever acts while Auto is confirmed off, so it can't switch it back off.
    /// </summary>
    static void KeepAutoOn(float now)
    {
        var hud = GameState.BattleHud;
        bool auto = hud._isAutoEnabled.Value;
        bool allowed = hud._isAutoModeInteractable.Value;

        if (autoLoggedForHud != hud.Pointer)
        {
            autoLoggedForHud = hud.Pointer;
            autoAttempts = 0;
            Plugin.Logger.LogInfo($"  battle HUD: auto={auto} autoAllowed={allowed}");
        }
        if (auto)
        {
            if (autoAttempts > 0) { Note("Auto is on"); autoAttempts = 0; }
            return;
        }
        if (now - lastAutoAttempt < AutoRetry) return;
        lastAutoAttempt = now;

        if (!allowed)
        {
            if (autoAttempts == 0) Note("waiting for the game to allow Auto");
            autoAttempts = Math.Max(autoAttempts, 1);
            return;
        }

        autoAttempts++;
        if (autoAttempts % 2 == 1)
        {
            Note("turning on Auto");
            hud.EnableAutoBattle();
        }
        else
        {
            Note("Auto still off, pressing the Auto toggle");
            hud.OnChangeModeHit();
        }
    }

    public static void LogDiagnostics()
    {
        Plugin.Logger.LogInfo($"STATUS running={Running} stage={GameState.StageName()} matchInProgress={matchInProgress} started={status.MatchesStarted} completed={matchesCompleted} W/L={GameState.Wins}/{GameState.Losses} roster={status.RosterCount}");
        try
        {
            if (GameState.IsAlive(GameState.Lobby))
            {
                var lobby = GameState.Lobby;
                Plugin.Logger.LogInfo($"  lobby: buttonState={lobby._battleButtonState.Value} enabled={lobby._battleButtonEnabled.Value} price={lobby._battlePrice.Value} tokens={GameData.LiveArenaTokens()} ownedRefills={GameData.OwnedTokenRefills()}");
                Plugin.Logger.LogInfo($"  daily reward: {lobby._dailyQuest?._currentRewardState} ({lobby._dailyQuest?._progressText.Value}); season on={lobby._isLiveArenaSeasonsAvailable.Value}/{lobby._seasonsEnabledForUser.Value} points={GameData.SeasonPoints()} change={status.SeasonPoints}");
            }
            if (GameState.IsAlive(GameState.Draft))
                DraftActions.LogDiagnostics(GameState.Draft);
            if (GameState.IsAlive(GameState.BattleHud))
            {
                Plugin.Logger.LogInfo($"  battle: inLiveBattle={GameState.InLiveBattle} auto={GameState.BattleHud._isAutoEnabled.Value} autoAllowed={GameState.BattleHud._isAutoModeInteractable.Value}");
                BattleActions.LogDiagnostics();
            }
        }
        catch (Exception e) { Plugin.Logger.LogWarning("diagnostics: " + e.Message); }
    }
}
