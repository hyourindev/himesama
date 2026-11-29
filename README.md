# Himesama

A small Dalamud plugin for FINAL FANTASY XIV: **how many blue quests can I do right now?**

Blue quests are the feature unlock quests (the blue "+" marker). Himesama lists the ones that are

- **at or under your level** (for a quest tied to a class, the level of that class),
- **inside the expansion you are playing** — at level 53 in the A Realm Reborn patches you see no Heavensward quests,
- **not done yet**,

split into three tabs:

| Tab | What is in it |
| --- | --- |
| **Unlocks** | Dungeons, trials, raids, aether currents, levequests, sightseeing, allied societies, the Gold Saucer… |
| **Jobs** | Class, job and role quests of the combat jobs, and the quests that unlock a new job |
| **Craft** | Everything for Disciples of the Hand and Land |

Each tab has two lists:

- **Available now** — you can go and accept it.
- **Needs unlock** — your level is fine, but something is missing: a main scenario quest (shown in gold as `MSQ: …`),
  another quest, a duty, or an allied society reputation rank.

Click a quest to flag its quest giver on the map. The total is also shown in the server info bar (`Blue 12`).

## Use

- `/himesama` or `/hime` opens the window.
- **Expansion** follows your main scenario by default; pick one by hand if you want to look ahead.
- **Hide chain follow-ups** hides locked quests that only wait for another blue quest already on the list.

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

Inspired by [Tsukimichi](https://github.com/xenofei/Tsukimichi), which does far more; this is the short version.

## License

MIT
