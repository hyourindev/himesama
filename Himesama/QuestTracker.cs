using System;
using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;

namespace Himesama;

public sealed record QuestRow(BlueQuest Quest, bool Accepted, string Missing, bool MissingMainScenario);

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
    public int HiddenFollowUps;
    public Dictionary<Bucket, BucketView> Buckets { get; } = new()
    {
        [Bucket.Unlocks] = new BucketView(),
        [Bucket.Jobs] = new BucketView(),
        [Bucket.Craft] = new BucketView(),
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
        var open = new List<(BlueQuest Quest, List<uint> MissingQuests, List<string> MissingOther)>();
        var notDone = new HashSet<uint>();

        foreach (var quest in catalog.Blue)
        {
            if (IsComplete(quest.RowId))
            {
                continue;
            }

            if (quest.Expansion > snapshot.Expansion
                || quest.Level > BestLevel(quest.JobCategory)
                || (quest.JobCategory1 != 0 && quest.Level1 > BestLevel(quest.JobCategory1))
                || (quest.GrandCompany != 0 && quest.GrandCompany != grandCompany)
                || IsLockedOut(quest))
            {
                continue;
            }

            var missingQuests = Missing(quest.Previous, quest.PreviousAny, IsComplete);
            if (missingQuests.Any(id => catalog.Info.TryGetValue(id, out var info) && info.Expansion > snapshot.Expansion))
            {
                continue;
            }

            var missingOther = Missing(quest.Instances, quest.InstancesAny, UIState.IsInstanceContentCompleted)
                .Select(id => $"Duty: {catalog.InstanceNames.GetValueOrDefault(id, $"#{id}")}")
                .ToList();
            if (quest.Society != 0 && quest.SocietyRank > 0)
            {
                var reputation = questManager->GetBeastReputationById(quest.Society);
                var rank = reputation == null ? 0 : reputation->Rank & 0x7F;
                if (rank < quest.SocietyRank)
                {
                    missingOther.Add($"Reputation rank {quest.SocietyRank} (now {rank})");
                }
            }

            open.Add((quest, missingQuests, missingOther));
            notDone.Add(quest.RowId);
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

            // The next step of a chain already on the list: doing the first quest leads straight to it.
            if (config.HideChainFollowUps && missingQuests.Any(notDone.Contains))
            {
                snapshot.HiddenFollowUps++;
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
            view.Available.Sort(Compare);
            view.Locked.Sort(Compare);
        }

        this.Current = snapshot;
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
