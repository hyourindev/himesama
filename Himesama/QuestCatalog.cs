using System;
using System.Collections.Generic;
using System.Linq;
using Lumina.Data;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace Himesama;

public enum Bucket
{
    Unlocks,
    Jobs,
    Craft,
    GoldSaucer,
}

/// <summary>One blue quest, read once from the game sheets.</summary>
public sealed class BlueQuest
{
    public uint RowId;
    public string Name = string.Empty;
    public string Category = string.Empty;

    /// <summary>JournalCategory row; 0 when the quest is filed nowhere.</summary>
    public uint JournalCategory;
    public Bucket Bucket;
    public byte Expansion;

    /// <summary>
    /// A job's own quests: the job opens at a level, not with the expansion's story (Samurai and Red Mage at 50,
    /// Gunbreaker and Dancer at 60…), so these follow the level alone.
    /// </summary>
    public bool IgnoresExpansion;

    public ushort Level;
    public uint JobCategory;
    public ushort Level1;
    public uint JobCategory1;

    public uint[] Previous = [];
    public bool PreviousAny;
    public uint[] Locks = [];
    public bool LocksAny;
    public uint[] Instances = [];
    public bool InstancesAny;
    public byte GrandCompany;
    public byte GrandCompanyRank;
    public byte Society;
    public byte SocietyRank;
    public string SocietyName = string.Empty;

    /// <summary>Quests the game also wants done that the sheet does not list (curated).</summary>
    public uint[] Extra = [];

    /// <summary>Only offered to a character with a retainer hired (An Ill-conceived Venture).</summary>
    public bool NeedsRetainer;

    /// <summary>A check the game runs that no sheet records; null for almost every quest.</summary>
    public GameGate? Gate;

    /// <summary>Exp array index of the class this quest hands out; -1 when it hands out none.</summary>
    public int UnlocksClassIndex = -1;
    public uint UnlocksJob;

    public string Location = string.Empty;
    public uint Territory;
    public uint Map;
    public float X;
    public float Z;
}

/// <summary>Name and kind of any quest, for naming a missing prerequisite.</summary>
public readonly record struct QuestInfo(string Name, bool IsMainScenario, byte Expansion);

/// <summary>
/// The static side: every blue quest (journal icon family 8, and 10 which shares the icon), which tab it belongs to,
/// the main scenario quests (to tell the expansion being played) and which jobs each ClassJobCategory holds.
/// </summary>
public sealed class QuestCatalog
{
    private const uint MainScenarioIcon = 3;
    private const uint FeatureIcon = 8;
    private const uint QuasiQuestIcon = 10;
    private const uint ClassJobSection = 6;
    private const uint SeasonalCategory = 97;
    private const uint SocietySectionA = 4;
    private const uint SocietySectionB = 5;
    private const uint AllClasses = 1;
    private const ushort TrackerPrerequisiteLevel = 50;

    /// <summary>The issuer the game parks a removed quest on.</summary>
    private const uint PlaceholderIssuer = 1034221;

    // JournalCategory rows of the "Class & Job Quests" section that belong to crafters and gatherers:
    // Disciple of the Hand, Disciple of the Land, Crystalline Mean, Studium, Wachumeqimeqi.
    private static readonly HashSet<uint> CraftCategories = [88, 89, 90, 91, 92];

    // The Gold Saucer and Chocobo Square (TerritoryType rows).
    private static readonly HashSet<uint> GoldSaucerTerritories = [144, 388];

    private const uint DiscipleOfTheHand = 33;

    // "Melding Materia Muchly": the sheet says any class at 25, the game asks for a Disciple of the Hand at 19.
    private const uint MateriaMelding = 66176;
    private const ushort MateriaMeldingLevel = 19;

    // "An Ill-conceived Venture", one row per city.
    private static readonly HashSet<uint> RetainerQuests = [66968, 66969, 66970];

    // "It Could Happen to You": starts in Ul'dah, but it is the way into the Gold Saucer.
    private const uint GoldSaucerEntrance = 65970;

    // "Disciple of War Job Quests" and "Disciple of Magic Job Quests".
    private static readonly HashSet<uint> JobCategories = [93, 94];

    public List<BlueQuest> Blue { get; } = [];
    public Dictionary<uint, BlueQuest> BlueById { get; } = [];
    public Dictionary<uint, QuestInfo> Info { get; } = [];
    public List<(uint RowId, byte Expansion, uint[] Previous, bool PreviousAny)> MainScenario { get; } = [];

    /// <summary>Main scenario quest -> the level it asks for.</summary>
    public Dictionary<uint, ushort> MainScenarioLevel { get; } = [];
    public string[] ExpansionNames { get; private set; } = [];
    public Dictionary<uint, string> InstanceNames { get; } = [];

    /// <summary>Allied society rank -> the reputation that fills it (the rank's story quest is offered then).</summary>
    public Dictionary<byte, ushort> ReputationToFill { get; } = [];

    /// <summary>ClassJobCategory row -> the exp array indexes of its jobs (what the level lookup needs).</summary>
    private readonly Dictionary<uint, int[]> categoryExpIndexes = [];
    private readonly HashSet<uint> craftOnlyCategories = [];
    private readonly Dictionary<uint, bool> jobIsCraft = [];
    private readonly Dictionary<uint, int> baseClassIndex = [];

    public int[] ExpIndexesOf(uint jobCategory) =>
        this.categoryExpIndexes.TryGetValue(jobCategory, out var indexes) ? indexes : [];

    public static QuestCatalog Load(ExcelModule excel, Language language)
    {
        var catalog = new QuestCatalog();
        var curated = Curated.Load();
        var retired = curated.Retired.ToHashSet();
        catalog.ReadJobs(excel, language);
        catalog.ExpansionNames = excel.GetSheet<ExVersion>(language).Select(e => e.Name.ExtractText()).ToArray();

        foreach (var rank in excel.GetSheet<BeastReputationRank>(language))
        {
            catalog.ReputationToFill[(byte)rank.RowId] = rank.RequiredReputation;
        }

        var quests = excel.GetSheet<Quest>(language);
        foreach (var quest in quests)
        {
            if (quest.Name.IsEmpty)
            {
                continue;
            }

            var icon = quest.EventIconType.RowId;
            var expansion = (byte)Math.Min(quest.Expansion.RowId, byte.MaxValue);
            catalog.Info[quest.RowId] = new QuestInfo(Clean(quest.Name.ExtractText()), icon == MainScenarioIcon, expansion);

            if (icon == MainScenarioIcon)
            {
                catalog.MainScenario.Add((quest.RowId, expansion, NonZero(quest.PreviousQuest), quest.PreviousQuestJoin == 2));
                catalog.MainScenarioLevel[quest.RowId] = quest.ClassJobLevel.Count > 0 ? quest.ClassJobLevel[0] : (ushort)0;
                continue;
            }

            if (icon is not (FeatureIcon or QuasiQuestIcon) || quest.IsRepeatable || quest.Festival.RowId != 0)
            {
                continue;
            }

            // Removed from the game: the hidden flag (Lumina's Unknown12), the placeholder issuer, or the curated list.
            if (quest.Unknown12 || quest.IssuerStart.RowId == PlaceholderIssuer || retired.Contains(quest.RowId))
            {
                continue;
            }

            // A hidden progress marker, not a quest: level 1, open to everyone, behind a level 50+ quest
            // (the YoRHa, Resistance and Ishgardian Restoration phase rows).
            if (quest.ClassJobLevel[0] <= 1 && quest.ClassJobCategory0.RowId == AllClasses && quest.JournalGenre.RowId == 0
                && quest.PreviousQuest.Any(p => p.RowId != 0 && p.ValueNullable is { } lender && lender.ClassJobLevel[0] >= TrackerPrerequisiteLevel))
            {
                continue;
            }

            var genre = quest.JournalGenre.ValueNullable;
            var category = genre?.JournalCategory.ValueNullable;
            if (category?.RowId == SeasonalCategory)
            {
                continue;
            }

            var entry = new BlueQuest
            {
                RowId = quest.RowId,
                Name = Clean(quest.Name.ExtractText()),
                Category = genre is { RowId: not 0 } g ? Clean(g.Name.ExtractText()) : string.Empty,
                Expansion = expansion,
                Level = quest.ClassJobLevel.Count > 0 ? quest.ClassJobLevel[0] : (ushort)0,
                JobCategory = quest.ClassJobCategory0.RowId,
                Level1 = quest.ClassJobLevel.Count > 1 ? quest.ClassJobLevel[1] : (ushort)0,
                JobCategory1 = quest.ClassJobCategory1.RowId,
                Previous = NonZero(quest.PreviousQuest),
                PreviousAny = quest.PreviousQuestJoin == 2,
                Locks = NonZero(quest.QuestLock),
                LocksAny = quest.QuestLockJoin != 1,
                // Duties to clear once before the quest is offered: the normal dungeon before the quest of its hard
                // mode (The Wrath of Qarn -> the Sunken Temple of Qarn), the last turn before the closing quest.
                Instances = quest.InstanceContent.Where(i => i.RowId != 0).Select(i => i.RowId).Distinct().ToArray(),
                InstancesAny = quest.InstanceContentJoin == 2,
                GrandCompany = (byte)quest.GrandCompany.RowId,
                GrandCompanyRank = (byte)quest.GrandCompanyRank.RowId,
                Society = (byte)quest.BeastTribe.RowId,
                SocietyRank = (byte)quest.BeastReputationRank.RowId,
                Extra = curated.Extra.GetValueOrDefault(quest.RowId, []),
                Gate = curated.Gates.GetValueOrDefault(quest.RowId),
                UnlocksJob = quest.ClassJobUnlock.RowId,
                NeedsRetainer = RetainerQuests.Contains(quest.RowId),
            };

            if (entry.GrandCompany == 0 && curated.Gc.TryGetValue(quest.RowId, out var company))
            {
                entry.GrandCompany = company;
            }

            // Allied society story quests are all filed under a genre called "Main Quests": the society's name says more.
            if (category is { } society && society.JournalSection.RowId is SocietySectionA or SocietySectionB)
            {
                entry.Category = Clean(society.Name.ExtractText());
            }

            if (entry.Society != 0)
            {
                entry.SocietyName = Clean(quest.BeastTribe.ValueNullable?.Name.ExtractText() ?? string.Empty);
            }

            entry.JournalCategory = category?.RowId ?? 0;
            if (entry.RowId == MateriaMelding)
            {
                entry.JobCategory = DiscipleOfTheHand;
                entry.Level = MateriaMeldingLevel;
            }

            entry.Bucket = entry.RowId == MateriaMelding ? Bucket.Craft : catalog.BucketOf(in quest, category);
            entry.IgnoresExpansion = category is { } filed && JobCategories.Contains(filed.RowId);
            ReadLocation(in quest, entry);
            if (entry.Bucket == Bucket.Unlocks && (GoldSaucerTerritories.Contains(entry.Territory) || entry.RowId == GoldSaucerEntrance))
            {
                entry.Bucket = Bucket.GoldSaucer;
            }

            foreach (var instance in quest.InstanceContent)
            {
                if (instance.RowId != 0 && !catalog.InstanceNames.ContainsKey(instance.RowId))
                {
                    var name = instance.ValueNullable?.ContentFinderCondition.ValueNullable?.Name.ExtractText();
                    catalog.InstanceNames[instance.RowId] = string.IsNullOrEmpty(name) ? $"Duty #{instance.RowId}" : Clean(name);
                }
            }

            catalog.Blue.Add(entry);
            catalog.BlueById[entry.RowId] = entry;
        }

        catalog.InheritBuckets();
        catalog.FollowCraftSocieties();
        return catalog;
    }

    private Bucket BucketOf(in Quest quest, JournalCategory? category)
    {
        if (category is { } c && c.JournalSection.RowId == ClassJobSection)
        {
            return CraftCategories.Contains(c.RowId) ? Bucket.Craft : Bucket.Jobs;
        }

        if (quest.ClassJobUnlock.RowId != 0 && this.jobIsCraft.TryGetValue(quest.ClassJobUnlock.RowId, out var craft))
        {
            return craft ? Bucket.Craft : Bucket.Jobs;
        }

        return this.craftOnlyCategories.Contains(quest.ClassJobCategory0.RowId) ? Bucket.Craft : Bucket.Unlocks;
    }

    /// <summary>
    /// A quest filed nowhere in the journal ("So You Want to Be a Carpenter") follows the class quest it leads to.
    /// </summary>
    private void InheritBuckets()
    {
        foreach (var quest in this.Blue)
        {
            if (quest.Bucket == Bucket.Unlocks)
            {
                continue;
            }

            foreach (var previous in quest.Previous)
            {
                if (quest.Bucket == Bucket.GoldSaucer || !this.BlueById.TryGetValue(previous, out var lead) || lead.Category.Length != 0)
                {
                    continue;
                }

                if (lead.Bucket == Bucket.Unlocks)
                {
                    lead.Bucket = quest.Bucket;
                }

                // "So You Want to Be a Machinist" opens with the job it leads to.
                lead.IgnoresExpansion |= quest.IgnoresExpansion;

                // "So You Want to Be a Carpenter" names no class itself; "Way of the Carpenter" after it does.
                // The other way round for the combat classes: the intro names the class, the "Way of" does not.
                if (lead.UnlocksJob == 0)
                {
                    lead.UnlocksJob = quest.UnlocksJob;
                }
                else if (quest.UnlocksJob == 0 && quest.Level <= 1)
                {
                    quest.UnlocksJob = lead.UnlocksJob;
                }
            }
        }

        // A class the character already has is never offered again: its intro and "Way of" quests stay undone for
        // good on the class they started as. Only base classes: a job shares its class's level (Paladin, Gladiator).
        foreach (var quest in this.Blue)
        {
            if (quest.UnlocksJob != 0 && this.baseClassIndex.TryGetValue(quest.UnlocksJob, out var index))
            {
                quest.UnlocksClassIndex = index;
            }
        }
    }

    /// <summary>
    /// The quest that introduces a crafting or gathering society ("A Bad Bladder" for the Ixal) is open to every class
    /// on the sheet, but the game gives it to the same crafters and gatherers as the society's other quests.
    /// </summary>
    private void FollowCraftSocieties()
    {
        var societies = this.Blue
            .Where(q => q.Society != 0 && q.JournalCategory != 0 && this.craftOnlyCategories.Contains(q.JobCategory))
            .GroupBy(q => q.JournalCategory)
            .ToDictionary(g => g.Key, g => g.MinBy(q => q.Level)!);

        foreach (var quest in this.Blue)
        {
            if (quest.JobCategory == AllClasses && quest.Society == 0 && societies.TryGetValue(quest.JournalCategory, out var member))
            {
                quest.JobCategory = member.JobCategory;
                quest.Level = Math.Max(quest.Level, member.Level);
                quest.Bucket = Bucket.Craft;
            }
        }
    }

    private void ReadJobs(ExcelModule excel, Language language)
    {
        var jobs = excel.GetSheet<ClassJob>(language).Where(j => j.RowId != 0 && !j.Abbreviation.IsEmpty).ToList();
        foreach (var job in jobs)
        {
            this.jobIsCraft[job.RowId] = IsCraft(in job);
            if (job.ClassJobParent.RowId == job.RowId && job.ExpArrayIndex >= 0)
            {
                this.baseClassIndex[job.RowId] = job.ExpArrayIndex;
            }
        }

        // ClassJobCategory: column 0 is the name, column 1 + n is "job n belongs".
        var categories = excel.GetSheet<RawRow>(language, "ClassJobCategory");
        foreach (var row in categories)
        {
            var indexes = new HashSet<int>();
            var any = false;
            var allCraft = true;
            foreach (var job in jobs)
            {
                var column = (int)job.RowId + 1;
                if (column >= row.Columns.Count || !row.ReadBoolColumn(column))
                {
                    continue;
                }

                any = true;
                allCraft &= this.jobIsCraft[job.RowId];
                if (job.ExpArrayIndex >= 0)
                {
                    indexes.Add(job.ExpArrayIndex);
                }
            }

            this.categoryExpIndexes[row.RowId] = [.. indexes];
            if (any && allCraft)
            {
                this.craftOnlyCategories.Add(row.RowId);
            }
        }
    }

    private static bool IsCraft(in ClassJob job) => job.ClassJobCategory.RowId is 32 or 33;

    private static void ReadLocation(in Quest quest, BlueQuest entry)
    {
        if (quest.IssuerLocation.RowId != 0 && quest.IssuerLocation.ValueNullable is { } level)
        {
            entry.Territory = level.Territory.RowId;
            entry.Map = level.Map.RowId;
            entry.X = level.X;
            entry.Z = level.Z;
            var place = level.Territory.ValueNullable?.PlaceName.ValueNullable?.Name.ExtractText();
            if (!string.IsNullOrEmpty(place))
            {
                entry.Location = place;
                return;
            }
        }

        entry.Location = quest.PlaceName.ValueNullable?.Name.ExtractText() ?? string.Empty;
    }

    private static uint[] NonZero(Collection<RowRef<Quest>> refs) =>
        refs.Where(r => r.RowId != 0).Select(r => r.RowId).Distinct().ToArray();

    /// <summary>Quest names carry a private-use glyph in front (the journal icon); drop it.</summary>
    private static string Clean(string text) =>
        string.Concat(text.Where(c => c is < '' or > '')).Trim();
}
