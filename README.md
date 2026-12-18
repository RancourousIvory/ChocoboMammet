# Chocobo Mammet

> [!NOTE]
> **AI disclosure:** This plugin was created with the use of AI (Anthropic's Claude).

A Dalamud plugin for Gold Saucer chocobo racing: it tracks all twelve chocobo racing achievements (75 points), keeps your race and win counts, works out your racing chocobo's rating, and tells you the next step toward a pedigree 9 bird, Training Day and the Chocobo Challenge.

## Commands

`/chocorace` opens the window. The server info bar shows `Races 1,234/3,000 · Wins 210/500` once the counts are known; click it to open the window.

## Tabs

| Tab | What it shows |
|---|---|
| Plan | What to do now (unlock quests, race to rank 40, retire and cover, collect or register a fledgling), what's coming up (Training Day, Challenge, race and win counts) and what's done |
| Achievements | All twelve with done/to do, progress bars for the race and win chains, and rewards |
| My chocobo | Enter your bird (name, sex, pedigree, rank, stars, abilities). Shows rating, class, peak rating, stat caps, whether it can reach 285 and 271, and what Grade 3 feeding would cost |
| Breeding | Registrations, permissions and proofs of covering in your bags; permission prices and covering fees by grade; inheritance rules |
| Challenge | The 15 Chocobo Challenge races with the rating each needs and the manuals it unlocks; tick the ones you've cleared |
| Abilities | Every racing ability from the game data, active or passive, and its manual price |
| Checks | Raw readings, plus a capture of the race chocobo parameter window (see below) |

## What it reads

- **Achievements**: once the game has loaded the achievement list (it loads when the Achievements window opens). Remembered per character after that.
- **Race and win counts**: from the progress of the next unfinished achievement in each chain (Off to the Races, Winning Jockey). The plugin catches the progress whenever the game receives it. With "Auto-refresh after races" on, it asks for it after each race and when its window opens, using the same request the Achievements window sends when you look at an achievement.
- **Quests**: the three racing quests and Gold Saucer access.
- **Bags and opened saddlebag**: registrations, covering permissions, Proof of Covering, Grade 3 feeds, MGP.
- **Challenge clears**: races 4, 6, 8, 10 and 12 unlock training manuals, so their clears are read from those unlocks; tick the others yourself.

The racing chocobo itself (pedigree, stars, rank) isn't in any known memory structure, so you enter it on the My chocobo tab. To help wire it up later, the Checks tab captures every value in the RaceChocoboParameter window when you open your chocobo's parameters at the Race Chocobo Trainer (also written to the Dalamud log).

## Game data facts (from the installed game, checked by the harness)

- Achievements 1089–1099 and 1512; Ride to the Challenge II does not exist.
- Covering permissions are sold for **every** grade G1–G9 (640, 845, 1,050, 1,240, 1,480, 2,100, 2,350, 2,650, 2,950 MGP), so the fastest path to pedigree 9 is the starter plus 7 more birds, each retired at rank 40 and covered with a same-grade permission.
- Covering fees 440 → 3,480 gil by grade; Grade 3 feed 1,345 MGP.
- Challenge ratings 41, 61, 81 … 221, then 231, 241, 251, 261, 271.
- Rating = ⌊(10 × pedigree + 2 × stars − 5) ÷ 25 × (10 + rank)⌋. Training Day (285) needs pedigree 9 with 17+ stars; challenge race 15 (271) needs P9 with 14+ or P8 with 19+.

## Language support

English game clients only, for now. Want another language? [Open an issue](https://github.com/RancourousIvory/ChocoboMammet/issues/new) and say which one you play in.

## Install

Chocobo Mammet isn't in the official Dalamud plugin list. Add its custom repository instead:

1. In game, type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, paste this URL into an empty row, click **+**, tick **Enabled**, and **Save**:
   ```
   https://raw.githubusercontent.com/RancourousIvory/ChocoboMammet/main/repo.json
   ```
3. Type `/xlplugins`, search for **Chocobo Mammet** and install it. Updates arrive through the plugin installer like any other plugin.

Custom repositories aren't reviewed by the Dalamud team. Only add repositories you trust.

## Building from source

1. Build: `dotnet build -c Release` in `ChocoboMammet/` (needs the .NET 10 SDK and XIVLauncher installed).
2. In game: `/xlsettings` → **Experimental** → **Dev Plugin Locations** → add
   the full path to `ChocoboMammet\bin\Release\ChocoboMammet.dll` in your clone → Save.
3. `/xlplugins` → **Dev Tools** → **Installed Dev Plugins** → enable **Chocobo Mammet**.

After a rebuild, disable and re-enable the plugin (or turn on auto-reload in the dev plugin list).

## Releasing

Push a version tag such as `v0.1.0.0`. The Release workflow builds the plugin with that version, attaches `latest.zip` to a GitHub release, and updates `repo.json` on `main`.

## Tests

```
dotnet build ChocoboMammet/ChocoboMammet.csproj -c Release
cd tests/ChocoboHarness && dotnet run
```

The harness loads every table from the installed game (pass another sqpack folder as the first argument, or set `FFXIV_SQPACK`), checks the fixed ids and prices, and runs the rules and the plan on made-up characters. It exits 1 if a check fails.

## License

Chocobo Mammet is licensed under the [GNU Affero General Public License v3.0](LICENSE).
