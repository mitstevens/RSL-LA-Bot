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
    const float TurnTimeout = 6f;     // after tapping the target, the turn should have gone through by then
    const float AutoToggleRetry = 2f; // between presses of the Auto/Manual toggle

    enum Step { Choosing, SkillTapped, TargetTapped }

    static readonly Random random = new();
    static IntPtr battle;              // the BattleContext this state belongs to
    static bool playing;               // the bot plays this battle's turns
    static bool gaveUp;                // a turn couldn't be played: Auto for the rest of the battle
    static bool autoTurnedOff;         // the bot has turned Auto off in this battle
    static readonly HashSet<int> heroesActed = new(); // for the opener: champions that have had a turn
    static string turnKey = "";
    static Step step;
    static float nextActionAt, targetTappedAt, lastAutoToggle = float.MinValue;
    static TurnAction move;            // this turn's move, once chosen

    /// <summary>
    /// One tick of a Live Arena battle. Returns false when the battle should run on Auto instead:
    /// no champion on the team has a skill plan, or a turn couldn't be played.
    /// </summary>
    public static bool Tick(BattleHUDContext hud, BotSettings settings, float now)
    {
        var mode = GameState.LiveBattle?._mode;
        if (!GameState.IsAlive(mode)) return false;
        var context = mode.Context;
        if (context == null) return false;
        long userId = mode._generator._userId;
        if (context.Pointer != battle) BeginBattle(context, userId, settings);
        if (!playing || gaveUp) return false;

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
            nextActionAt = now + Between(SkillTapDelayMin, SkillTapDelayMax);
        }
        if (now < nextActionAt) return true;

        try
        {
            switch (step)
            {
                case Step.Choosing:
                    move = ChooseMove(context, hero, hud, settings);
                    if (move == null) return GiveUp($"no move found for {ChampionName(hero)}");
                    var button = SkillButton(hud, move.Skill.TypeId);
                    if (button == null) return GiveUp($"the {GameData.SkillName(move.Skill.TypeId)} button isn't on screen");
                    button.OnClick(); // the same call a tap on the skill button makes
                    if (!button._isSelected.Value) return GiveUp($"tapping {GameData.SkillName(move.Skill.TypeId)} didn't select it");
                    step = Step.SkillTapped;
                    nextActionAt = now + Between(TargetTapDelayMin, TargetTapDelayMax);
                    break;

                case Step.SkillTapped:
                    if (!mode.TrySelectTarget(move.Target.Id)) // the same call a tap on a champion makes
                        return GiveUp($"couldn't target {ChampionName(move.Target)} with {GameData.SkillName(move.Skill.TypeId)}");
                    heroesActed.Add(hero.Id);
                    Bot.Note($"{ChampionName(hero)}: {GameData.SkillName(move.Skill.TypeId)} on {ChampionName(move.Target)}");
                    step = Step.TargetTapped;
                    targetTappedAt = now;
                    break;

                case Step.TargetTapped:
                    if (now - targetTappedAt > TurnTimeout) return GiveUp("the move didn't go through");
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

    static void BeginBattle(BattleContext context, long userId, BotSettings settings)
    {
        battle = context.Pointer;
        gaveUp = autoTurnedOff = false;
        heroesActed.Clear();
        turnKey = "";

        var planned = new List<string>();
        foreach (var team in new[] { context.State.FirstTeam, context.State.SecondTeam })
        {
            var heroes = team?.Heroes;
            for (int i = 0; i < (heroes?.Count ?? 0); i++)
            {
                var hero = heroes[i];
                if (hero.OwnerUserId == userId && settings.SkillPlanOf(ChampionName(hero)) != null) planned.Add(ChampionName(hero));
            }
        }
        playing = planned.Count > 0;
        if (playing) Bot.Note($"skill plans for {string.Join(", ", planned)}: the bot plays your turns");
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
    /// </summary>
    static TurnAction AskAi(BattleContext context, BattleHero hero, IEnumerable<BattleSkill> skills)
    {
        var list = new Il2CppSystem.Collections.Generic.List<BattleSkill>();
        foreach (var skill in skills) list.Add(skill);

        var aiRandom = context.GetRandom();
        var battleRandom = context.State.Random;
        var aiSaved = aiRandom.Clone();
        var battleSaved = battleRandom.Clone();
        try
        {
            return context.DecisionMaker.MakeDecision(context.State, context.Setup.Stage, hero,
                list.Cast<Il2CppSystem.Collections.Generic.IEnumerable<BattleSkill>>(), context.State.FocusedHeroId, true);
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


    public static void LogDiagnostics()
    {
        var mode = GameState.LiveBattle?._mode;
        if (!GameState.IsAlive(mode) || mode.Context == null) return;
        var state = mode.Context.State;
        var hero = state.ActiveHero;
        Plugin.Logger.LogInfo($"  turns: playing={playing} gaveUp={gaveUp} step={step} key={turnKey} round={state.CurrentRound} turn={state.CurrentTurn} " +
                              $"active={(hero == null ? "-" : ChampionName(hero))} ours={hero?.OwnerUserId == mode._generator._userId} " +
                              $"waiting={GameState.BattleHud?._isWaitingForUserInput} manualWait={mode._generator.IsWaitingForManualCommand} form={hero?.CurrentFormIndex} turnCount={hero?.TurnCount}");
    }
}
