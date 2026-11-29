# Himesama

A small Dalamud plugin for FINAL FANTASY XIV: **how many blue quests can I do right now?**

Blue quests are the feature unlock quests (the blue "+" marker). Himesama lists the ones that are

- **at or under your level** (for a quest tied to a class, the level of that class),
- **inside the expansion you are playing** — at level 53 in the A Realm Reborn patches you see no Heavensward quests,
- **not done yet**,

(a job's own quests are the exception to the expansion rule: Samurai and Red Mage open at level 50, Gunbreaker and
Dancer at 60, and so on, whatever the story says, so they follow the level alone)

split into three tabs:

| Tab | What is in it |
| --- | --- |
| **Unlocks** | Dungeons, trials, raids, aether currents, levequests, sightseeing, allied societies, the Gold Saucer… |
| **Jobs** | Class, job and role quests of the combat jobs, and the quests that unlock a new job |
| **Craft** | Everything for Disciples of the Hand and Land |

A fourth tab, **Relics**, follows the relic weapons (Zodiac, Anima, Resistance, Manderville, Phantom) and the
Splendorous tools: the quest chain of each series ("step 3 of 13", with the next quest) and, for every job, the stage
its weapon has reached ("2 / 8") with the weapon's name. A stage is read from the weapon you carry and remembered
afterwards; weapons that only ever sat in the glamour dresser or on a retainer are not seen.

Each quest tab has two lists:

- **Available now** — you can go and accept it.
- **Needs unlock** — your level is fine, but something is missing: a main scenario quest (shown in gold as `MSQ: …`),
  another quest, a duty, or an allied society reputation rank.

Click a quest to flag its quest giver on the map. The total is also shown in the server info bar (`Blue 12`).

## Use

- `/himesama` or `/hime` opens the window.
- **Expansion** follows your main scenario by default; pick one by hand if you want to look ahead.
- Only the blue icons you can see right now are listed, accepted ones included. The next quest of a chain
  (Hildibrand, a job's quests) appears once the one before it is done.

## Install

Add this custom plugin repository in `/xlsettings` → Experimental → Custom Plugin Repositories:

```
https://raw.githubusercontent.com/hyourindev/himesama/main/repo.json
```

Then install **Himesama** from `/xlplugins`.

## Build

Needs the .NET 10 SDK and XIVLauncher with Dalamud (API 15) installed.

```
dotnet build -c Release
```

The plugin is written to `Himesama/bin/x64/Release/`. To load it as a dev plugin, add the full path of
`Himesama.dll` in `/xlsettings` → Experimental → Dev Plugin Locations.

## How it works

Everything is read from the game's own sheets at load, nothing is hard-coded per quest and there is no network code:

- a blue quest is a `Quest` row with `EventIconType` 8 or 10, not repeatable and not seasonal;
- the tab comes from the journal section ("Class & Job Quests") and from the classes the quest accepts;
- the expansion being played is the highest one with a main scenario quest that is done, accepted or ready to accept.

A few things no sheet records are kept in `Himesama/Data/curated.json`: quests removed from the game, prerequisites
the sheet leaves out, and checks the game runs by script (a relic weapon equipped, a deep dungeon floor cleared).
A quest behind a check the plugin cannot read is listed under **Needs unlock** with `(not checked)`.

Also left out or held back, so the list matches what the game offers:

- the intro and "Way of" quests of a class you already have (the one you started as never gets them);
- another Grand Company's version of a quest, and quests above your Grand Company rank;
- the other city's copy of a quest you can only do once (shown as one row with every place).

## Credits

Inspired by [Tsukimichi](https://github.com/xenofei/Tsukimichi) (MIT, Copyright (c) 2026 Michiru Tsukikage), which
does far more; this is the short version. `curated.json` is reduced from Tsukimichi's hand-checked data files
(`retired_quests.json`, `extra_prerequisites.json`, `game_gates.json`, `path_choices.json`).

## License

MIT
