using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Interface.Windowing;
using Lumina.Excel.Sheets;

namespace Himesama;

public sealed class MainWindow : Window
{
    private static readonly Vector4 Blue = new(0.45f, 0.75f, 1f, 1f);
    private static readonly Vector4 Dim = new(0.65f, 0.65f, 0.65f, 1f);
    private static readonly Vector4 Gold = new(1f, 0.82f, 0.4f, 1f);

    private readonly QuestCatalog catalog;
    private readonly QuestTracker tracker;
    private readonly RelicTracker relics;
    private readonly Configuration config;
    private string filter = string.Empty;

    public MainWindow(QuestCatalog catalog, QuestTracker tracker, RelicTracker relics, Configuration config)
        : base("Himesama - Blue Quests###HimesamaMain")
    {
        this.catalog = catalog;
        this.tracker = tracker;
        this.relics = relics;
        this.config = config;
        this.Size = new Vector2(720, 520);
        this.SizeCondition = ImGuiCond.FirstUseEver;
        this.SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(480, 260),
            MaximumSize = new Vector2(4000, 4000),
        };
    }

    public override void Draw()
    {
        var snapshot = this.tracker.Current;
        if (!snapshot.Ready)
        {
            ImGui.TextColored(Dim, "Log in to a character to see your blue quests.");
            return;
        }

        this.DrawHeader(snapshot);
        ImGui.Separator();

        if (!ImGui.BeginTabBar("##buckets"))
        {
            return;
        }

        this.DrawTab("Unlocks", snapshot.Buckets[Bucket.Unlocks]);
        this.DrawTab("Jobs", snapshot.Buckets[Bucket.Jobs]);
        this.DrawTab("Craft", snapshot.Buckets[Bucket.Craft]);
        this.DrawRelics(snapshot);
        ImGui.EndTabBar();
    }

    private void DrawHeader(Snapshot snapshot)
    {
        var job = Plugin.Data.GetExcelSheet<ClassJob>().GetRowOrDefault(snapshot.CurrentJob)?.Abbreviation.ExtractText() ?? "?";
        ImGui.TextColored(Blue, $"{snapshot.TotalAvailable}");
        ImGui.SameLine();
        ImGui.TextUnformatted($"blue quests available   |   {job} Lv {snapshot.CurrentLevel}   |   Expansion:");
        ImGui.SameLine();

        ImGui.SetNextItemWidth(210 * ImGui.GetIO().FontGlobalScale);
        var preview = snapshot.ExpansionIsAuto
            ? $"Auto ({this.ExpansionName(snapshot.Expansion)})"
            : this.ExpansionName(snapshot.Expansion);
        if (ImGui.BeginCombo("##expansion", preview))
        {
            if (ImGui.Selectable("Auto (follow the main scenario)", this.config.ExpansionOverride < 0))
            {
                this.SetExpansion(-1);
            }

            for (var i = 0; i < this.catalog.ExpansionNames.Length; i++)
            {
                if (ImGui.Selectable(this.catalog.ExpansionNames[i], this.config.ExpansionOverride == i))
                {
                    this.SetExpansion(i);
                }
            }

            ImGui.EndCombo();
        }

        ImGui.SetNextItemWidth(200 * ImGui.GetIO().FontGlobalScale);
        ImGui.InputTextWithHint("##filter", "Filter by name, category, place", ref this.filter, 64);

        ImGui.SameLine();
        var bar = this.config.ShowInServerBar;
        if (ImGui.Checkbox("Server bar count", ref bar))
        {
            this.config.ShowInServerBar = bar;
            this.config.Save();
            Plugin.RequestRefresh();
        }
    }

    private void SetExpansion(int value)
    {
        this.config.ExpansionOverride = value;
        this.config.Save();
        Plugin.RequestRefresh();
    }

    private string ExpansionName(int expansion) =>
        expansion >= 0 && expansion < this.catalog.ExpansionNames.Length ? this.catalog.ExpansionNames[expansion] : $"#{expansion}";

    private void DrawTab(string name, BucketView view)
    {
        var label = view.Locked.Count > 0
            ? $"{name} ({view.Available.Count} + {view.Locked.Count} locked)###{name}"
            : $"{name} ({view.Available.Count})###{name}";
        if (!ImGui.BeginTabItem(label))
        {
            return;
        }

        if (ImGui.BeginChild($"##scroll{name}"))
        {
            if (view.Available.Count == 0 && view.Locked.Count == 0)
            {
                ImGui.TextColored(Dim, "Nothing left here at your level. Nice.");
            }

            if (view.Available.Count > 0 && ImGui.CollapsingHeader($"Available now ({view.Available.Count})###avail", ImGuiTreeNodeFlags.DefaultOpen))
            {
                this.DrawTable($"##a{name}", view.Available, false);
            }

            if (view.Locked.Count > 0 && ImGui.CollapsingHeader($"Needs unlock ({view.Locked.Count})###locked", ImGuiTreeNodeFlags.DefaultOpen))
            {
                this.DrawTable($"##l{name}", view.Locked, true);
            }
        }

        ImGui.EndChild();
        ImGui.EndTabItem();
    }

    public override void OnOpen() => Plugin.RequestRefresh();

    private void DrawRelics(Snapshot snapshot)
    {
        if (!ImGui.BeginTabItem("Relics"))
        {
            return;
        }

        if (ImGui.BeginChild("##scrollRelics"))
        {
            var views = this.relics.Current;
            if (views.Count == 0)
            {
                ImGui.TextColored(Dim, "Reading your relics...");
            }

            foreach (var view in views)
            {
                var series = view.Series;
                var started = view.StepsDone > 0 || view.Jobs.Exists(j => j.Stage > 0);
                var header = $"{series.Name}  (Lv {series.Level})  -  quests {view.StepsDone}/{series.Chain.Count}###relic{series.Genre}";
                var flags = started ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None;
                if (!ImGui.CollapsingHeader(header, flags))
                {
                    continue;
                }

                ImGui.Indent();
                if (view.StepsDone >= series.Chain.Count)
                {
                    ImGui.TextColored(Blue, "Quest chain complete");
                }
                else
                {
                    ImGui.TextUnformatted($"Quest chain: step {view.StepsDone + 1} of {series.Chain.Count}");
                    ImGui.SameLine();
                    ImGui.TextColored(Gold, $"next: {view.NextStep}");
                }

                if (ImGui.TreeNode($"All {series.Chain.Count} steps###steps{series.Genre}"))
                {
                    for (var i = 0; i < series.Chain.Count; i++)
                    {
                        var done = view.StepDone[i];
                        ImGui.TextColored(done ? Dim : Blue, $"{(done ? "[x]" : "[  ]")} {i + 1}. {series.Chain[i].Name}");
                    }

                    ImGui.TreePop();
                }

                this.DrawRelicJobs(view);
                ImGui.Unindent();
                ImGui.Spacing();
            }

            ImGui.TextColored(Dim, "A stage is read from the weapon you carry (equipped, Armoury Chest, inventory, saddlebag)\n"
                + "and remembered afterwards. Weapons only in the glamour dresser or on a retainer are not seen.");
        }

        ImGui.EndChild();
        ImGui.EndTabItem();
    }

    private void DrawRelicJobs(RelicSeriesView view)
    {
        if (view.Jobs.Count == 0)
        {
            ImGui.TextColored(Dim, $"No job at level {view.Series.Level} yet.");
            return;
        }

        const ImGuiTableFlags flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.SizingStretchProp;
        if (!ImGui.BeginTable($"##jobs{view.Series.Genre}", 4, flags))
        {
            return;
        }

        var scale = ImGui.GetIO().FontGlobalScale;
        ImGui.TableSetupColumn("Job", ImGuiTableColumnFlags.WidthFixed, 70 * scale);
        ImGui.TableSetupColumn("Stage", ImGuiTableColumnFlags.WidthFixed, 60 * scale);
        ImGui.TableSetupColumn("Progress", ImGuiTableColumnFlags.WidthStretch, 2f);
        ImGui.TableSetupColumn("Weapon", ImGuiTableColumnFlags.WidthStretch, 3f);
        ImGui.TableHeadersRow();

        foreach (var job in view.Jobs)
        {
            if (this.filter.Length > 0
                && !job.Job.Contains(this.filter, StringComparison.OrdinalIgnoreCase)
                && !job.Weapon.Contains(this.filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{job.Job} {job.Level}");
            ImGui.TableNextColumn();
            ImGui.TextColored(job.Stage >= job.Stages ? Gold : job.Stage > 0 ? Blue : Dim, $"{job.Stage} / {job.Stages}");
            ImGui.TableNextColumn();
            ImGui.ProgressBar(job.Stages == 0 ? 0f : (float)job.Stage / job.Stages, new Vector2(-1, 0), string.Empty);
            ImGui.TableNextColumn();
            if (job.Stage == 0)
            {
                ImGui.TextColored(Dim, "not started");
            }
            else
            {
                ImGui.TextUnformatted(job.HeldNow ? job.Weapon : $"{job.Weapon} (seen before)");
            }
        }

        ImGui.EndTable();
    }

    private void DrawTable(string id, List<QuestRow> rows, bool locked)
    {
        const ImGuiTableFlags flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingStretchProp;
        if (!ImGui.BeginTable(id, locked ? 5 : 4, flags))
        {
            return;
        }

        ImGui.TableSetupColumn("Lv", ImGuiTableColumnFlags.WidthFixed, 32 * ImGui.GetIO().FontGlobalScale);
        ImGui.TableSetupColumn("Quest", ImGuiTableColumnFlags.WidthStretch, 3f);
        ImGui.TableSetupColumn("Category", ImGuiTableColumnFlags.WidthStretch, 2f);
        ImGui.TableSetupColumn("Where", ImGuiTableColumnFlags.WidthStretch, 2f);
        if (locked)
        {
            ImGui.TableSetupColumn("Missing", ImGuiTableColumnFlags.WidthStretch, 3.5f);
        }

        ImGui.TableHeadersRow();

        foreach (var row in rows)
        {
            var quest = row.Quest;
            if (!this.Matches(row))
            {
                continue;
            }

            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(quest.Level.ToString());

            ImGui.TableNextColumn();
            var label = row.Accepted ? $"{quest.Name}  (accepted)" : quest.Name;
            if (ImGui.Selectable($"{label}##{quest.RowId}", false, ImGuiSelectableFlags.SpanAllColumns))
            {
                OpenMap(quest);
            }

            if (ImGui.IsItemHovered() && quest.Territory != 0)
            {
                ImGui.SetTooltip("Click to flag the quest giver on the map");
            }

            ImGui.TableNextColumn();
            ImGui.TextColored(Dim, quest.Category);
            ImGui.TableNextColumn();
            ImGui.TextColored(Dim, row.Where);

            if (locked)
            {
                ImGui.TableNextColumn();
                ImGui.PushTextWrapPos(0f);
                ImGui.TextColored(row.MissingMainScenario ? Gold : Dim, row.Missing);
                ImGui.PopTextWrapPos();
            }
        }

        ImGui.EndTable();
    }

    private bool Matches(QuestRow row)
    {
        if (this.filter.Length == 0)
        {
            return true;
        }

        const StringComparison cmp = StringComparison.OrdinalIgnoreCase;
        return row.Quest.Name.Contains(this.filter, cmp)
            || row.Quest.Category.Contains(this.filter, cmp)
            || row.Where.Contains(this.filter, cmp)
            || row.Missing.Contains(this.filter, cmp);
    }

    private static void OpenMap(BlueQuest quest)
    {
        if (quest.Territory == 0 || quest.Map == 0)
        {
            return;
        }

        try
        {
            Plugin.GameGui.OpenMapWithMapLink(new MapLinkPayload(quest.Territory, quest.Map, (int)(quest.X * 1000f), (int)(quest.Z * 1000f)));
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Could not open the map for quest {Quest}", quest.RowId);
        }
    }
}
