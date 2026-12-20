using System;
using System.Collections.Generic;
using System.Linq;
using ECS.ViewModel;
using ECS.ViewModel.BattleView.BattleAccess;
using RaidLABot.Shared;
using SharedModel.Battle.AI.TurnActionGeneration;
using SharedModel.Battle.Core;
using SharedModel.Battle.Core.Hero;
using SharedModel.Battle.Core.Skill;
using HudSkill = Client.ViewModel.Contextes.BattleHUD.SkillContext;

namespace RaidLABot;

/// <summary>
/// Plays the player's battle turns when a champion on the team has a skill plan, the way a player
/// playing manually does: tap a skill button, then tap a target. Moves are sent as normal manual moves.
///
/// Each turn: the skills the game says the champion can use now are ordered by its plan
/// (<see cref="SkillPlanner"/>), and the game's own AI picks the target for the best of them. The AI
/// draws from the battle's random generator, so its state is copied before and restored after: asking
/// for advice changes nothing in the battle. If a turn can't be played (no move found, a tap doesn't
/// register), Auto takes over for the rest of the battle; the game's turn timer is a final safety net.
/// </summary>
internal static class BattleActions
{
    const float SkillTapDelayMin = 0.8f, SkillTapDelayMax = 1.8f;   // thinking time before tapping the skill
    const float TargetTapDelayMin = 0.4f, TargetTapDelayMax = 1.0f; // before tapping the target
    const float SelectTimeout = 2f;   // after tapping the skill, the battle has it selected by then
    const float TurnTimeout = 6f;     // for the game to wait for a manual move, and for a tapped move to go through
    const float AutoToggleRetry = 2f; // between presses of the Auto/Manual toggle

    enum Step { Choosing, SkillTapped, TargetTapped }

    static readonly Random random = new();
    static IntPtr battle;              // the BattleContext this state belongs to
    static bool playing;               // the bot plays this battle's turns
    static bool gaveUp;                // a turn couldn't be played: Auto for the rest of the battle
    static bool autoTurnedOff;         // the bot has turned Auto off in this battle
    static IntPtr warnedNoTeam;        // the battle already logged as having none of the player's champions
    static string lastWaitingFor;      // what the bot last waited for before it could play a battle (logged when it changes)
    static readonly HashSet<int> heroesActed = new(); // for the opener: champions that have had a turn
    static string turnKey = "";
    static Step step;
    static float turnStartedAt, nextActionAt, skillTappedAt, targetTappedAt, lastAutoToggle = float.MinValue;
    static TurnAction move;            // this turn's move, once chosen

    /// <summary>
    /// One tick of a Live Arena battle. Returns false when the battle should run on Auto instead:
    /// no champion on the team has a skill plan, or a turn couldn't be played.
    /// </summary>
    public static bool Tick(BattleHUDContext hud, BotSettings settings, float now)
    {
        var mode = LiveMode();
        if (mode == null) return false;
        var context = mode.Context;
        long userId = mode._generator._userId;
        if (context.Pointer != battle && !BeginBattle(context, userId, settings)) return false;
        if (!playing || gaveUp) return false;
        if (hud == null) return true; // the battle screen is still opening

        // The bot plays the turns, so Auto must be off. Pressed like the player would, and not too often.
        // Once off, Auto coming back on means the player or the game turned it on: leave it to Auto then.
        if (hud._isAutoEnabled.Value)
        {
            if (autoTurnedOff) return GiveUp("Auto was turned back on");
            if (hud._isAutoModeInteractable.Value && now - lastAutoToggle >= AutoToggleRetry)
            {
                lastAutoToggle = now;
                Bot.Note("turning Auto off to play your skill plans");
                hud.OnChangeModeHit();
            }
            return true;
        }
        autoTurnedOff = true;

        // Our turn: the game is waiting for input for one of our champions.
        var generator = mode._generator;
        var hero = context.State.ActiveHero;
        bool ourTurn = hud._isWaitingForUserInput && hero != null && hero.OwnerUserId == userId;
        if (!ourTurn)
        {
            if (step == Step.TargetTapped) turnKey = ""; // the move went through
            return true;
        }

        string key = $"{context.State.CurrentRound}/{context.State.CurrentTurn}/{hero.Id}/{hero.TurnCount}";
        if (key != turnKey)
        {
            turnKey = key;
            step = Step.Choosing;
            move = null;
            turnStartedAt = now;
            nextActionAt = now + Between(SkillTapDelayMin, SkillTapDelayMax);
        }
        if (now < nextActionAt) return true;

        try
        {
            switch (step)
            {
                case Step.Choosing:
                {
                    // A tap on a target only makes a move once the game waits for a manual one.
                    if (!generator.IsWaitingForManualCommand || generator.ModeType != PlayModeType.Manual)
                    {
                        if (now - turnStartedAt <= TurnTimeout) break;
                        return GiveUp($"the game didn't wait for a manual move (mode {generator.ModeType})");
                    }
                    move = ChooseMove(context, hero, hud, settings);
                    if (move == null) return GiveUp($"no move found for {ChampionName(hero)}");
                    var button = SkillButton(hud, move.Skill.TypeId);
                    if (button == null) return GiveUp($"the {SkillName(move)} button isn't on screen");
                    button.OnClick(); // what a tap on the skill button calls
                    step = Step.SkillTapped;
                    skillTappedAt = now;
                    nextActionAt = now + Between(TargetTapDelayMin, TargetTapDelayMax);
                    break;
                }

                case Step.SkillTapped:
                {
                    // The tap selects the skill in the battle mode, which the target tap then uses. (The button's
                    // highlight is set by a separate path, so it isn't what tells the tap worked.)
                    var selected = mode._selectedSkillData;
                    if (selected?.TypeId != move.Skill.TypeId)
                    {
                        if (now - skillTappedAt <= SelectTimeout) break;
                        string current = selected == null ? "nothing" : GameData.SkillName(selected.TypeId);
                        return GiveUp($"tapping {SkillName(move)} didn't select it (selected: {current})");
                    }
                    // The game only accepts a target from this list; the AI's choice should always be on it.
                    if (!mode.GetAcceptableTargets(selected).ContainsKey(move.Target.Id))
                        return GiveUp($"{ChampionName(move.Target)} isn't a target {SkillName(move)} can be used on");
                    GameState.BattleView.OnTargetActorSelectedInView(move.Target.Id); // what a tap on a champion calls
                    heroesActed.Add(hero.Id);
                    Bot.Note($"{ChampionName(hero)}: {SkillName(move)} on {ChampionName(move.Target)}");
                    step = Step.TargetTapped;
                    targetTappedAt = now;
                    break;
                }

                case Step.TargetTapped:
                    // Making the move ends the game's wait for a manual one.
                    if (generator.IsWaitingForManualCommand && now - targetTappedAt > TurnTimeout)
                        return GiveUp("the move didn't go through");
                    break;
            }
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError(e);
            return GiveUp("error while playing the turn: " + e.Message);
        }
        return true;
    }

    /// <summary>
    /// Decides once per battle whether the bot plays its turns. Returns false while the game hasn't
    /// placed the champions yet, so it's decided again on the next tick instead of too early.
    /// </summary>
    static bool BeginBattle(BattleContext context, long userId, BotSettings settings)
    {
        var ours = new List<string>();
        var owners = new HashSet<long>();
        foreach (var team in new[] { context.State?.FirstTeam, context.State?.SecondTeam })
        {
            var heroes = team?.Heroes;
            for (int i = 0; i < (heroes?.Count ?? 0); i++)
            {
                owners.Add(heroes[i].OwnerUserId);
                if (heroes[i].OwnerUserId == userId) ours.Add(ChampionName(heroes[i]));
            }
        }
        if (ours.Count == 0)
        {
            if (owners.Count > 0 && warnedNoTeam != context.Pointer)
            {
                warnedNoTeam = context.Pointer;
                Plugin.Logger.LogWarning($"battle: none of the champions belong to you (you {userId}, owners {string.Join(", ", owners)}); Auto plays");
            }
            return false;
        }

        battle = context.Pointer;
        gaveUp = autoTurnedOff = false;
        heroesActed.Clear();
        turnKey = "";
        var planned = ours.Where(name => settings.SkillPlanOf(name) != null).ToList();
        playing = planned.Count > 0;
        Plugin.Logger.LogInfo($"  your team: {string.Join(", ", ours)}; skill plans: {(playing ? string.Join(", ", planned) : "none")}");
        if (playing) Bot.Note($"skill plans for {string.Join(", ", planned)}: the bot plays your turns");
        return true;
    }

    /// <summary>The move for this turn, or null if the game finds none.</summary>
    static TurnAction ChooseMove(BattleContext context, BattleHero hero, BattleHUDContext hud, BotSettings settings)
    {
        // The skills the game's AI may use right now, each also checked explicitly against the battle
        // and its button, so the bot only ever taps a skill a player could tap.
        var usable = EnemyTurnActionGenerator.PickSkills(hero);
        var skills = new List<BattleSkill>();
        for (int i = 0; i < usable.Length; i++)
        {
            var skill = usable[i];
            if (WhyNotUsable(skill, SkillButton(hud, skill.TypeId)) is string reason)
                Plugin.Logger.LogInfo($"  {GameData.SkillName(skill.TypeId)} left out: {reason}");
            else
                skills.Add(skill);
        }
        if (skills.Count == 0) return null;

        int form = hero.CurrentFormIndex;
        var formIds = GameData.SkillsOf(hero.Type).Ids;
        var slots = skills.Select(s => form < formIds.Count && formIds[form].IndexOf(s.TypeId) is int slot and >= 0 ? slot : (int?)null).ToList();
        var plan = settings.SkillPlanOf(ChampionName(hero));
        bool firstTurn = !heroesActed.Contains(hero.Id);
        Plugin.Logger.LogInfo($"  {ChampionName(hero)}: form {form + 1}, first turn {firstTurn} (turn count {hero.TurnCount}), plan {(plan != null ? "yes" : "no")}, " +
                              $"usable: {string.Join(", ", skills.Select((s, i) => $"{GameData.SkillName(s.TypeId)} (A{(slots[i] is int slot ? slot + 1 : 0)})"))}");

        foreach (var group in SkillPlanner.CandidateGroups(plan, form, slots, firstTurn))
        {
            var action = AskAi(context, hero, group.Select(i => skills[i]));
            if (action?.Skill != null && action.Target != null) return action;
            Plugin.Logger.LogInfo($"  no move with {string.Join(", ", group.Select(i => GameData.SkillName(skills[i].TypeId)))}, trying the next skills");
        }
        return null;
    }

    /// <summary>
    /// The move the game's AI would make with only these skills. The battle's random generator is
    /// restored afterwards, so the battle continues exactly as if the AI had not been asked.
    ///
    /// The AI is given no focused enemy (the target a player can tap to point Auto at), so it chooses the
    /// target itself, as Auto does when none is set. The battle's own focus isn't read: it's a nullable
    /// field, and the interop can't read one that's empty (it throws).
    /// </summary>
    static TurnAction AskAi(BattleContext context, BattleHero hero, IEnumerable<BattleSkill> skills)
    {
        var list = new Il2CppSystem.Collections.Generic.List<BattleSkill>();
        foreach (var skill in skills) list.Add(skill);
        var noFocus = new Il2CppSystem.Nullable<int>(); // HasValue is false

        var aiRandom = context.GetRandom();
        var battleRandom = context.State.Random;
        var aiSaved = aiRandom.Clone();
        var battleSaved = battleRandom.Clone();
        try
        {
            return context.DecisionMaker.MakeDecision(context.State, context.Setup.Stage, hero,
                list.Cast<Il2CppSystem.Collections.Generic.IEnumerable<BattleSkill>>(), noFocus, true);
        }
        finally
        {
            aiRandom.CopyFrom(aiSaved);
            battleRandom.CopyFrom(battleSaved);
            if (aiRandom.CalcHash() != aiSaved.CalcHash() || battleRandom.CalcHash() != battleSaved.CalcHash())
                Plugin.Logger.LogError("the battle's random generator couldn't be restored after asking the AI");
        }
    }

    static bool GiveUp(string reason)
    {
        gaveUp = true;
        Bot.Note($"{reason}; Auto plays the rest of this battle");
        return false;
    }

    /// <summary>
    /// Why a skill can't be used right now, or null if it can: it must be ready and unblocked in the
    /// battle, and its button must be on screen without a cooldown or a block showing.
    /// </summary>
    static string WhyNotUsable(BattleSkill skill, HudSkill button)
    {
        if (button == null) return "no button on screen";
        if (!skill.IsReady) return "not ready";
        if (skill.Cooldown > 0) return $"on cooldown ({skill.Cooldown})";
        if (skill.Blocked) return "blocked";
        if (button._isBlockedSkill.Value) return "button shows it blocked";
        if (button.Cooldown > 0) return $"button shows a cooldown ({button.Cooldown})";
        return null;
    }

    static HudSkill SkillButton(BattleHUDContext hud, int skillTypeId) =>
        GameState.Items(hud._activeSkills).FirstOrDefault(s => s.TypeId == skillTypeId);

    static string ChampionName(BattleHero hero) => GameData.ChampionNames(hero.TypeId)?.Name ?? $"champion {hero.TypeId}";

    static float Between(float min, float max) => min + (float)random.NextDouble() * (max - min);

    static string SkillName(TurnAction action) => GameData.SkillName(action.Skill.TypeId);

    /// <summary>
    /// The running Live Arena battle, from the battle screen that runs it; null while there is none
    /// (the battle screen not shown yet, or its battle not set up). Each reason is logged when it first applies.
    /// </summary>
    static ClientLiveBattleMode LiveMode()
    {
        var view = GameState.BattleView;
        var mode = GameState.IsAlive(view) ? view.Mode : null;
        var live = mode?.TryCast<ClientLiveBattleMode>();
        string waitingFor = !GameState.IsAlive(view) ? "the battle screen to open"
                          : mode == null ? "the battle screen to start its battle"
                          : live == null ? $"a live battle (this one is {mode.GetIl2CppType().Name})"
                          : live.Context == null || live._generator == null ? "the battle to be set up"
                          : null;
        if (waitingFor != null && waitingFor != lastWaitingFor) Plugin.Logger.LogInfo("  battle: waiting for " + waitingFor);
        lastWaitingFor = waitingFor;
        return waitingFor == null ? live : null;
    }

    public static void LogDiagnostics()
    {
        var mode = LiveMode();
        if (mode == null) return;
        var state = mode.Context.State;
        var hero = state.ActiveHero;
        Plugin.Logger.LogInfo($"  turns: playing={playing} gaveUp={gaveUp} step={step} key={turnKey} round={state.CurrentRound} turn={state.CurrentTurn} " +
                              $"active={(hero == null ? "-" : ChampionName(hero))} ours={hero?.OwnerUserId == mode._generator._userId} " +
                              $"waiting={GameState.BattleHud?._isWaitingForUserInput} manualWait={mode._generator.IsWaitingForManualCommand} form={hero?.CurrentFormIndex} turnCount={hero?.TurnCount}");
    }
}
