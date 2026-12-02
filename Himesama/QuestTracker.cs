using System;
using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;

namespace Himesama;

public sealed record QuestRow(BlueQuest Quest, bool Accepted, string Missing, bool MissingMainScenario)
{
    /// <summary>Where to take it; several places when the same quest is offered in more than one city.</summary>
    public string Where { get; set; } = Quest.Location;
}

public sealed class BucketView
{
    public List<QuestRow> Available { get; } = [];
    public List<QuestRow> Locked { get; } = [];
}

/// <summary>What the window shows: rebuilt from the character's state every couple of seconds.</summary>
public sealed class Snapshot
{
    public bool Ready;
    public int Expansion;
    public bool ExpansionIsAuto;
    public uint CurrentJob;
    public int CurrentLevel;
    public Dictionary<Bucket, BucketView> Buckets { get; } = new()
    {
        [Bucket.Unlocks] = new BucketView(),
        [Bucket.Jobs] = new BucketView(),
        [Bucket.Craft] = new BucketView(),
        [Bucket.GoldSaucer] = new BucketView(),
    };

    public int TotalAvailable => this.Buckets.Values.Sum(b => b.Available.Count);
}

public sealed unsafe class QuestTracker(QuestCatalog catalog, Configuration config)
{
    public Snapshot Current { get; private set; } = new();

    public void Reset() => this.Current = new Snapshot();

    /// <summary>Must run on the framework thread: it reads the game's quest and player state.</summary>
    public void Refresh()
    {
        var player = PlayerState.Instance();
        var questManager = QuestManager.Instance();
        if (player == null || questManager == null || player->CurrentClassJobId == 0)
        {
            this.Current = new Snapshot();
            return;
        }

        var snapshot = new Snapshot
        {
            Ready = true,
            CurrentJob = player->CurrentClassJobId,
            CurrentLevel = player->CurrentLevel,
            ExpansionIsAuto = config.ExpansionOverride < 0,
        };
        snapshot.Expansion = snapshot.ExpansionIsAuto ? this.DetectExpansion() : config.ExpansionOverride;

        var levels = player->ClassJobLevels.ToArray();
        int BestLevel(uint jobCategory)
        {
            var best = 0;
            foreach (var index in catalog.ExpIndexesOf(jobCategory))
            {
                if (index < levels.Length && levels[index] > best)
                {
                    best = levels[index];
                }
            }

            return best;
        }

        var grandCompany = player->GrandCompany;

        // The retainer list only arrives at a summoning bell: remember the character once it has been seen.
        var contentId = player->ContentId;
        var retainers = RetainerManager.Instance();
        if (retainers != null && retainers->IsReady && retainers->GetRetainerCount() > 0 && config.HasRetainer.Add(contentId))
        {
            config.Save();
        }

        var hasRetainer = config.HasRetainer.Contains(contentId);

        // The story is one line and its levels only go up: a main scenario quest still undone below the level of
        // one that is done belongs to another starting city, and will never be offered.
        var storyLevel = 0;
        foreach (var (id, level) in catalog.MainScenarioLevel)
        {
            if (level > storyLevel && IsComplete(id))
            {
                storyLevel = level;
            }
        }

        bool OtherCity(uint id) => catalog.MainScenarioLevel.TryGetValue(id, out var level) && level < storyLevel;
        var open = new List<(BlueQuest Quest, List<uint> MissingQuests, List<string> MissingOther)>();
        var notDone = new HashSet<uint>();

        // Quests this character will never be offered: whatever waits on one of them is not offered either.
        var never = new HashSet<uint>();

        foreach (var quest in catalog.Blue)
        {
            if (IsComplete(quest.RowId))
            {
                continue;
            }

            // The class it hands out is already owned (the starting class's intro), another Grand Company's version,
            // or the other choice of a pair was taken.
            if ((quest.UnlocksClassIndex >= 0 && quest.UnlocksClassIndex < levels.Length && levels[quest.UnlocksClassIndex] > 0)
                || (quest.GrandCompany != 0 && grandCompany != 0 && quest.GrandCompany != grandCompany)
                || IsLockedOut(quest))
            {
                never.Add(quest.RowId);
                continue;
            }

            if ((quest.Expansion > snapshot.Expansion && !quest.IgnoresExpansion)
                || quest.Level > BestLevel(quest.JobCategory)
                || (quest.JobCategory1 != 0 && quest.Level1 > BestLevel(quest.JobCategory1))
                || (quest.GrandCompany != 0 && quest.GrandCompany != grandCompany))
            {
                continue;
            }

            var missingQuests = Missing(quest.Previous, quest.PreviousAny, IsComplete);
            missingQuests.AddRange(quest.Extra.Where(id => !IsComplete(id) && !missingQuests.Contains(id)));
            // Behind another city's opening story (Leves of Bentbranch for a character who started in Ul'dah).
            if (missingQuests.Count > 0 && (quest.PreviousAny ? missingQuests.All(OtherCity) : missingQuests.Any(OtherCity)))
            {
                never.Add(quest.RowId);
                continue;
            }

            if (missingQuests.Any(id => catalog.Info.TryGetValue(id, out var info) && info.Expansion > snapshot.Expansion
                && !(catalog.BlueById.TryGetValue(id, out var lead) && lead.IgnoresExpansion)))
            {
                continue;
            }

            var missingOther = Missing(quest.Instances, quest.InstancesAny, UIState.IsInstanceContentCompleted)
                .Select(id => $"Clear once: {catalog.InstanceNames.GetValueOrDefault(id, $"#{id}")}")
                .ToList();
            if (quest.Society != 0 && quest.SocietyRank > 0)
            {
                // The story quest of a rank is offered once the rank's reputation is full; until then there is
                // no icon, and dailies are the only way there: not listed at all.
                var reputation = questManager->GetBeastReputationById(quest.Society);
                var rank = reputation == null ? 0 : reputation->Rank & 0x7F;
                var value = reputation == null ? 0 : reputation->Value;
                if (rank < quest.SocietyRank
                    || (rank == quest.SocietyRank && value < catalog.ReputationToFill.GetValueOrDefault(quest.SocietyRank)))
                {
                    never.Add(quest.RowId);
                    continue;
                }
            }

            if (quest.NeedsRetainer && !hasRetainer)
            {
                missingOther.Add("Hire a retainer (then open a summoning bell once)");
            }

            if (quest.GrandCompany != 0 && quest.GrandCompanyRank > 0)
            {
                var rank = player->GetGrandCompanyRank();
                if (rank < quest.GrandCompanyRank)
                {
                    missingOther.Add($"Grand Company rank {quest.GrandCompanyRank} (now {rank})");
                }
            }

            if (quest.Gate is { } gate && !GateIsMet(gate))
            {
                missingOther.Add(gate.Links.Length > 0 ? $"Needs: {gate.Gate}" : $"Needs: {gate.Gate} (not checked)");
            }

            open.Add((quest, missingQuests, missingOther));
            notDone.Add(quest.RowId);
        }

        for (var changed = true; changed;)
        {
            changed = false;
            for (var i = open.Count - 1; i >= 0; i--)
            {
                if (open[i].MissingQuests.Any(never.Contains))
                {
                    never.Add(open[i].Quest.RowId);
                    notDone.Remove(open[i].Quest.RowId);
                    open.RemoveAt(i);
                    changed = true;
                }
            }
        }

        foreach (var (quest, missingQuests, missingOther) in open)
        {
            var view = snapshot.Buckets[quest.Bucket];
            var accepted = questManager->IsQuestAccepted((ushort)(quest.RowId & 0xFFFF));
            if (accepted || (missingQuests.Count == 0 && missingOther.Count == 0))
            {
                view.Available.Add(new QuestRow(quest, accepted, string.Empty, false));
                continue;
            }

            // A later step of a chain already on the list has no blue icon yet: it shows up here by itself
            // once the quest before it is done.
            if (missingQuests.Any(notDone.Contains))
            {
                continue;
            }

            var mainScenario = false;
            var parts = new List<string>();
            foreach (var id in missingQuests)
            {
                if (!catalog.Info.TryGetValue(id, out var info))
                {
                    continue;
                }

                mainScenario |= info.IsMainScenario;
                parts.Add(info.IsMainScenario ? $"MSQ: {info.Name}" : info.Name);
            }

            parts.AddRange(missingOther);
            var separator = (quest.PreviousAny && missingQuests.Count > 1) ? " or " : ", ";
            view.Locked.Add(new QuestRow(quest, false, string.Join(separator, parts), mainScenario));
        }

        foreach (var view in snapshot.Buckets.Values)
        {
            MergeVariants(view.Available);
            MergeVariants(view.Locked);
            view.Available.Sort(Compare);
            view.Locked.Sort(Compare);
        }

        this.Current = snapshot;
    }

    /// <summary>
    /// The same quest offered in several cities (An Ill-conceived Venture: one of three, each locking the others)
    /// is one quest to do: keep one row and list every place.
    /// </summary>
    private static void MergeVariants(List<QuestRow> rows)
    {
        var first = new Dictionary<(string, ushort), QuestRow>();
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var key = (row.Quest.Name, row.Quest.Level);
            if (!first.TryGetValue(key, out var kept))
            {
                first[key] = row;
                continue;
            }

            if (!kept.Quest.Locks.Contains(row.Quest.RowId) || row.Accepted)
            {
                continue;
            }

            if (row.Quest.Location.Length > 0 && !kept.Where.Contains(row.Quest.Location, StringComparison.Ordinal))
            {
                kept.Where = $"{kept.Where} / {row.Quest.Location}";
            }

            rows.RemoveAt(i--);
        }
    }

    /// <summary>A gate is passed when a quest only given past it is done, or when every unlock link it names is set.</summary>
    private static bool GateIsMet(GameGate gate)
    {
        if (gate.MetBy.Any(IsComplete))
        {
            return true;
        }

        if (gate.Links.Length == 0)
        {
            return false;
        }

        var ui = UIState.Instance();
        return ui != null && gate.Links.All(link => ui->IsUnlockLinkUnlocked(link));
    }

    private static int Compare(QuestRow a, QuestRow b)
    {
        var byLevel = a.Quest.Level.CompareTo(b.Quest.Level);
        return byLevel != 0 ? byLevel : string.Compare(a.Quest.Name, b.Quest.Name, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsComplete(uint questRowId) => QuestManager.IsQuestComplete((ushort)(questRowId & 0xFFFF));

    private static bool IsLockedOut(BlueQuest quest)
    {
        if (quest.Locks.Length == 0)
        {
            return false;
        }

        return quest.LocksAny ? quest.Locks.Any(IsComplete) : quest.Locks.All(IsComplete);
    }

    /// <summary>The entries still to do: with "any" one done entry settles all of them.</summary>
    private static List<uint> Missing(uint[] ids, bool any, Func<uint, bool> done)
    {
        if (ids.Length == 0 || (any && ids.Any(done)))
        {
            return [];
        }

        return ids.Where(id => !done(id)).ToList();
    }

    /// <summary>
    /// The expansion being played: the highest one with a main scenario quest that is done, accepted or ready to accept.
    /// Finishing the last patch quest of an expansion opens the first quest of the next, so it moves on by itself.
    /// </summary>
    private int DetectExpansion()
    {
        var questManager = QuestManager.Instance();
        var expansion = 0;
        foreach (var (rowId, questExpansion, previous, previousAny) in catalog.MainScenario)
        {
            if (questExpansion <= expansion)
            {
                continue;
            }

            var reached = IsComplete(rowId)
                || questManager->IsQuestAccepted((ushort)(rowId & 0xFFFF))
                || (previous.Length > 0 && Missing(previous, previousAny, IsComplete).Count == 0);
            if (reached)
            {
                expansion = questExpansion;
            }
        }

        return expansion;
    }
}
