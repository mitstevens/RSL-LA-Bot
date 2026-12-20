# Raid LA Bot

Plays Raid: Shadow Legends **Live Arena** matches for you: starts a match, drafts from your pick
order, bans from your ban list, picks your leader, turns on Auto, closes the result screen and
starts the next match. It does not play the battle itself; the game's own Auto does that.

> **Account risk.** Plarium neither endorses nor officially approves third-party tools, and using one
> could result in a ban. Use it at your own risk.

## Installing

1. Download `RaidLABot-win-Setup.exe` from the [latest release](https://github.com/mitstevens/RSL-LA-Bot/releases/latest) and run it.
   The app isn't code-signed, so Windows SmartScreen warns about it: click **More info**, then **Run anyway**.
   (If Windows **Smart App Control** is on, it blocks unsigned apps entirely and has to be turned off.)
2. Close Raid, then click **Install** in the app's yellow bar. This adds the mod loader
   ([BepInEx](https://github.com/BepInEx/BepInEx)) and the bot to Raid's folder.
3. Start Raid. The **first** start takes a few minutes longer while BepInEx prepares, and Raid may look
   frozen. After that the app connects by itself.

**Updates:** the app checks GitHub for new versions and shows an **Update now** button. After an update,
it brings the bot inside Raid up to date the next time Raid is closed. The window title shows the version.

**Removing:** *Uninstall from Raid* (top right) takes the bot and BepInEx out of Raid. Uninstalling the app
from Windows Settings does the same.

## How it works

| Part | What it is |
|---|---|
| `src/RaidLABot` | In-game plugin, loaded into Raid by [BepInEx 6](https://github.com/BepInEx/BepInEx) (IL2CPP). Hooks the Live Arena screens and presses the same buttons a player would. |
| `src/RaidLABotApp` | Desktop app (WinForms): roster, pick/leader/ban lists, options, start/stop, live status, match history, mod on/off switch, installing the mod into Raid, app updates. |
| `src/Shared` | Settings/status file formats, compiled into both programs so they can't drift apart. |
| `src/RaidLABot.Tests` | Unit tests for the app's pure logic (champion search, settings repair, mod switch, mod install/update/removal, match history and stats). |
| `tools/Dump` | Developer tool: lists class/method names from BepInEx's generated interop assemblies. |

### Versions and the mod in Raid
The version is set once, in `Directory.Build.props`; the plugin and the app are both built with it.
The app carries its own copy of everything it puts in Raid's folder (`mod\` beside the app: the pinned
BepInEx build plus the plugin), and keeps Raid's copy identical to it (`ModPayload`, `RaidInstall`):
- a first install only happens when the user clicks Install;
- after that, whenever Raid is closed and any file differs, the app replaces it (`MainForm.CheckMod`);
- the plugin reports its version in `status.json`; the app won't start a plugin whose version differs from its own;
- if any game hook fails to install (Raid changed), the plugin refuses to start and the app says so;
- five errors in a row stop the bot rather than letting it carry on blindly.

The two programs talk only through files in `%USERPROFILE%\RaidLABot\data`, where the plugin also keeps the match history:

| File | Written by | Purpose |
|---|---|---|
| `settings.json` | app | pick order, team tags, skill plans, leaders, bans, limits, delays |
| `control.json` | app | start / stop requests |
| `status.json` | plugin | current screen, counts, recent activity (about once a second) |
| `roster.json`, `champions.json` | plugin | your champions and their skills; every champion name (for the ban search) |
| `matches.csv` | plugin | match history: time, result, both teams, the bans; one row per Live Arena match (`MatchLog.cs`). The app's Match history window shows totals and win rates from it (`MatchStats`) |

### Bot loop (`Bot.cs`)
A match runs from pressing Start until its result screens are closed:
search -> draft (`DraftActions.cs`) -> battle (Auto, or your skill plans) -> close results -> random pause -> next match.
It stops at the match limit, when out of tokens, or when Live Arena closes. If the Battle button is
unavailable it waits up to 15 s first, since the button can be briefly off while the screen loads.
**F8** in game starts/stops.

Out of tokens, the bot first collects the free reward Raid gives for the day's first battles, if it is
ready (`Bot.TryCollectDailyReward`, tapping it on the Live Arena screen). Otherwise, with "use refills" on,
`TokenRefill.cs` uses a refill the player already owns (Inbox), through the game's own refill popup. It only
ever calls the popup's ApplyItem, never Purchase: it never spends gems.

Results are counted in `GameState.RecordResult`, once per match: a battle fought to the end reports
through the battle summary, a match the opponent leaves through the result overlay. While a Live Arena
season is on, the status also shows the season points gained or lost since Start (`Bot.UpdateSeasonPoints`,
from the player's season points; overall Live Arena points aren't counted).

### Draft (`DraftActions.cs`)
On each of your turns it waits a random delay (min/max in Options), then:
- **Pick:** taps champions from your pick order until the turn's slots are filled, skipping taken/locked ones.
  With team minimums set (see below), it may take a champion further down the order instead.
- **Ban:** taps the first enemy champion found in your ban list; otherwise the game's suggested ban stays.
- **Leader:** taps the first of your leader list on your team; otherwise the game's choice stays.

Every selection is verified before confirming. If it can't complete a selection, it confirms anyway and
the game's auto-pick fills the rest, so a turn is never left to time out.

**Team tags** ("Tags..." under the pick order): champions get tags (built-in Nuker, Support, Reviver,
plus your own; several per champion), and each tag gets a minimum for the team of 5. `TeamPlanner`
keeps the pick order unless the next champion would leave the team further from its minimums than it
could otherwise end up; then it takes the first champion further down that keeps the best reachable
team. If a minimum can't be met any more, it gets as close as it can. Tags are stored by champion name,
so every copy of a champion shares them.

### Battle (`BattleActions.cs`)
Without skill plans, the battle runs on the game's Auto. With a plan for any champion on the team
("Skills..." under the pick order), Auto is turned off and the bot plays your turns like a player
playing manually: it taps a skill button, then taps a target, so each move is sent as a normal manual move.

A plan sets each skill (per form for Mythicals, by its position, so it fits every copy) to AI decides,
1st to 4th, or Don't use, plus an optional opener for the champion's first turn. Each turn, `SkillPlanner`
orders the skills the game says are usable now (each also checked: ready, no cooldown, not blocked, its
button on screen without a cooldown or block showing): opener (first turn), then each rank, then "AI decides";
"Don't use" skills only if nothing else is usable, so a turn is never skipped. The A1 can't be "Don't use".
The game's own AI then picks the target for the first group it finds a move for. The AI draws from the
battle's random generator, so its state is copied before asking and restored after (checked by hash):
asking for advice changes nothing in the battle. If a turn can't be played (no move, a tap that doesn't
register, a move that doesn't go through), Auto takes over for the rest of that battle; the game's turn
timer is a final safety net.

### Logs
`<Raid>\build\BepInEx\LogOutput.log`. Draft actions are labelled `[bot]` or `[you]`;
**F7** in game writes a status snapshot.

## Building

Requires the .NET 8 SDK, and Raid with the bot installed, launched once so BepInEx has generated
`BepInEx\interop` (the plugin compiles against those, which is also why releases are built locally
rather than on GitHub).

```powershell
.\build.ps1     # runs the tests, puts a "-dev" build of the app in .\app
```

Opening `.\app\RaidLABot.exe` puts its dev copy of the bot into Raid (when Raid is closed). Opening the
installed app afterwards puts the released version back. Only run one of the two at a time.

## Releasing

Needs [GitHub CLI](https://cli.github.com/) (signed in) and `dotnet tool install -g vpk` (same version as
the Velopack package in `RaidLABotApp.csproj`).

1. Raise `VersionPrefix` in `Directory.Build.props`.
2. Commit and push.
3. `.\release.ps1 -Notes "What changed"`

The script refuses to release uncommitted or unpushed code, builds from the pushed commit, packages it with
Velopack, and publishes it as a GitHub release. Installed apps offer it as an update.

## Third-party software

The app bundles BepInEx (LGPL-2.1, see `licenses/BepInEx-LICENSE.txt`; source at
https://github.com/BepInEx/BepInEx) and Velopack (MIT).

## Notes for maintainers

- Hooks only attach to methods **declared** on the exact type (`Plugin.InstallHooks`). Patching an
  inherited method hooks a shared base class and breaks every screen in the game.
- Hooks run inside the game's own calls: they must never throw.
- Il2Cpp nullable properties (e.g. `SelectedSlotIndex`) throw when empty; read plain flags instead.
- Keep C# sources plain ASCII (build symbols from code points).
