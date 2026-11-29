using System;
using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Data;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace Himesama;

/// <summary>One step of a relic series' quest chain (two sheet rows when the game keeps two copies of a quest).</summary>
public sealed record RelicStep(uint[] RowIds, string Name);

/// <summary>One upgrade stage: the weapon each job holds at it.</summary>
public sealed class RelicStage
{
    public Dictionary<uint, (uint ItemId, string Name)> ByJob { get; } = [];
}

public sealed class RelicSeries
{
    public uint Genre;
    public string Name = string.Empty;
    public ushort Level;
    public List<RelicStep> Chain { get; } = [];
    public List<RelicStage> Stages { get; } = [];

    /// <summary>Jobs that have a weapon in this series, in ClassJob order.</summary>
    public List<uint> Jobs { get; } = [];
}

/// <summary>
/// The relic series, read from the sheets: the quest chain is the journal genre in its own order, and the stages are
/// the per-job rewards of those quests (QuestClassJobReward). The Zodiac weapons are traded up at an NPC instead, so
/// their stages come from RelicItem.
/// </summary>
public sealed class RelicCatalog
{
    private const uint ZodiacGenre = 88;

    // Zodiac, Anima, Resistance, Manderville, Phantom weapons, then the Splendorous tools.
    private static readonly uint[] Genres = [88, 89, 91, 86, 92, 102];

    public List<RelicSeries> Series { get; } = [];
    public Dictionary<uint, string> JobNames { get; } = [];
    public Dictionary<uint, int> JobExpIndex { get; } = [];

    public static RelicCatalog Load(ExcelModule excel, Language language, QuestCatalog quests)
    {
        var catalog = new RelicCatalog();
        foreach (var job in excel.GetSheet<ClassJob>(language))
        {
            if (job.RowId != 0 && !job.Abbreviation.IsEmpty)
            {
                catalog.JobNames[job.RowId] = job.Abbreviation.ExtractText();
                catalog.JobExpIndex[job.RowId] = job.ExpArrayIndex;
            }
        }

        var questSheet = excel.GetSheet<Quest>(language);
        var genres = excel.GetSheet<JournalGenre>(language);
        var items = excel.GetSheet<Item>(language);
        var rewards = excel.GetSubrowSheet<QuestClassJobReward>(language);

        foreach (var genre in Genres)
        {
            if (genres.GetRowOrDefault(genre) is not { } genreRow)
            {
                continue;
            }

            var series = new RelicSeries { Genre = genre, Name = genreRow.Name.ExtractText() };
            var rows = questSheet.Where(q => !q.Name.IsEmpty && q.JournalGenre.RowId == genre && !q.Unknown12).OrderBy(q => q.SortKey).ToList();
            if (rows.Count == 0)
            {
                continue;
            }

            // The first quest's level: the Resistance genre also files the lower level Bozja story under it.
            series.Level = rows[0].ClassJobLevel[0];
            var seenRewards = new HashSet<uint>();
            foreach (var group in rows.GroupBy(q => q.SortKey))
            {
                var first = group.First();
                series.Chain.Add(new RelicStep(group.Select(q => q.RowId).ToArray(), QuestCatalog.Clean(first.Name.ExtractText())));
                if (genre == ZodiacGenre)
                {
                    continue;
                }

                foreach (var reward in first.Reward)
                {
                    if (reward.RowId == 0 || reward.RowType != typeof(QuestClassJobReward) || !seenRewards.Add(reward.RowId)
                        || !rewards.TryGetRow(reward.RowId, out var perJob))
                    {
                        continue;
                    }

                    var stage = new RelicStage();
                    foreach (var row in perJob)
                    {
                        var itemId = row.RewardItem.FirstOrDefault(i => i.RowId != 0).RowId;
                        if (itemId == 0 || items.GetRowOrDefault(itemId) is not { } item)
                        {
                            continue;
                        }

                        foreach (var job in quests.JobsOf(row.ClassJobCategory.RowId))
                        {
                            stage.ByJob[job] = (itemId, item.Name.ExtractText());
                        }
                    }

                    // A repeatable copy of a step hands out the same weapons through a row of its own: one stage.
                    var same = series.Stages.Count > 0
                        && stage.ByJob.All(w => series.Stages[^1].ByJob.TryGetValue(w.Key, out var last) && last.ItemId == w.Value.ItemId);
                    if (stage.ByJob.Count > 0 && !same)
                    {
                        series.Stages.Add(stage);
                    }
                }
            }

            if (genre == ZodiacGenre)
            {
                ReadZodiacStages(excel, language, items, series);
            }

            series.Jobs.AddRange(series.Stages.SelectMany(s => s.ByJob.Keys).Distinct().OrderBy(j => j));
            if (series.Stages.Count > 0)
            {
                catalog.Series.Add(series);
            }
        }

        return catalog;
    }

    private static void ReadZodiacStages(ExcelModule excel, Language language, ExcelSheet<Item> items, RelicSeries series)
    {
        foreach (var row in excel.GetSheet<RelicItem>(language))
        {
            // The sheet's columns are the classes; the weapon belongs to the job of each.
            (uint Job, uint Item)[] columns =
            [
                (19, row.GladiatorItem.RowId), (20, row.PugilistItem.RowId), (21, row.MarauderItem.RowId),
                (22, row.LancerItem.RowId), (23, row.ArcherItem.RowId), (24, row.ConjurerItem.RowId),
                (25, row.ThaumaturgeItem.RowId), (27, row.ArcanistSMNItem.RowId), (28, row.ArcanistSCHItem.RowId),
                (30, row.RogueItem.RowId),
            ];

            var stage = new RelicStage();
            foreach (var (job, itemId) in columns)
            {
                if (itemId != 0 && items.GetRowOrDefault(itemId) is { } item)
                {
                    stage.ByJob[job] = (itemId, item.Name.ExtractText());
                }
            }

            if (stage.ByJob.Count > 0)
            {
                series.Stages.Add(stage);
            }
        }
    }
}

public sealed record RelicJobRow(string Job, int Level, int Stage, int Stages, string Weapon, bool HeldNow);

public sealed class RelicSeriesView
{
    public RelicSeries Series = null!;
    public int StepsDone;
    public string NextStep = string.Empty;
    public bool[] StepDone = [];
    public List<RelicJobRow> Jobs { get; } = [];
}

/// <summary>
/// Where each job stands in each series. A stage is known from the weapon itself (equipped, Armoury Chest, inventory,
/// saddlebag); the furthest stage ever seen is remembered per character, since an upgraded weapon often ends up in
/// the glamour dresser or on a retainer where the plugin cannot look.
/// </summary>
public sealed unsafe class RelicTracker(RelicCatalog catalog, Configuration config)
{
    private static readonly InventoryType[] Containers =
    [
        InventoryType.EquippedItems, InventoryType.ArmoryMainHand, InventoryType.ArmoryOffHand,
        InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4,
        InventoryType.SaddleBag1, InventoryType.SaddleBag2, InventoryType.PremiumSaddleBag1, InventoryType.PremiumSaddleBag2,
    ];

    public List<RelicSeriesView> Current { get; private set; } = [];

    public void Reset() => this.Current = [];

    /// <summary>Must run on the framework thread.</summary>
    public void Refresh()
    {
        var player = PlayerState.Instance();
        var inventory = InventoryManager.Instance();
        if (player == null || inventory == null || player->ContentId == 0)
        {
            this.Current = [];
            return;
        }

        var held = new HashSet<uint>();
        foreach (var type in Containers)
        {
            var container = inventory->GetInventoryContainer(type);
            if (container == null)
            {
                continue;
            }

            for (var i = 0; i < container->Size; i++)
            {
                var slot = container->GetInventorySlot(i);
                if (slot != null && slot->ItemId != 0)
                {
                    held.Add(slot->ItemId);
                }
            }
        }

        if (!config.RelicSeen.TryGetValue(player->ContentId, out var seen))
        {
            seen = [];
            config.RelicSeen[player->ContentId] = seen;
        }

        var levels = player->ClassJobLevels.ToArray();
        var changed = false;
        var views = new List<RelicSeriesView>();
        foreach (var series in catalog.Series)
        {
            var view = new RelicSeriesView { Series = series, StepDone = new bool[series.Chain.Count] };
            for (var i = 0; i < series.Chain.Count; i++)
            {
                view.StepDone[i] = series.Chain[i].RowIds.Any(id => QuestManager.IsQuestComplete((ushort)(id & 0xFFFF)));
                if (view.StepDone[i])
                {
                    view.StepsDone++;
                }
                else if (view.NextStep.Length == 0)
                {
                    view.NextStep = series.Chain[i].Name;
                }
            }

            foreach (var job in series.Jobs)
            {
                var index = catalog.JobExpIndex.GetValueOrDefault(job, -1);
                var level = index >= 0 && index < levels.Length ? levels[index] : 0;

                var heldStage = 0;
                for (var s = series.Stages.Count - 1; s >= 0; s--)
                {
                    if (series.Stages[s].ByJob.TryGetValue(job, out var weapon) && held.Contains(weapon.ItemId))
                    {
                        heldStage = s + 1;
                        break;
                    }
                }

                var key = $"{series.Genre}:{job}";
                var best = Math.Max(heldStage, seen.GetValueOrDefault(key));
                if (best > seen.GetValueOrDefault(key))
                {
                    seen[key] = best;
                    changed = true;
                }

                if (best == 0 && level < series.Level)
                {
                    continue;
                }

                var name = best > 0 && series.Stages[Math.Min(best, series.Stages.Count) - 1].ByJob.TryGetValue(job, out var current)
                    ? current.Name
                    : string.Empty;
                view.Jobs.Add(new RelicJobRow(catalog.JobNames.GetValueOrDefault(job, "?"), level, best, series.Stages.Count, name, heldStage == best && best > 0));
            }

            views.Add(view);
        }

        if (changed)
        {
            config.Save();
        }

        this.Current = views;
    }
}
