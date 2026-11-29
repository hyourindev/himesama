using System;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Dalamud.Utility;

namespace Himesama;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/himesama";
    private const string ShortCommand = "/hime";
    private static readonly TimeSpan RefreshEvery = TimeSpan.FromSeconds(2);

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager Commands { get; private set; } = null!;
    [PluginService] internal static IDataManager Data { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static IDtrBar DtrBar { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    private static bool refreshRequested;

    private readonly Configuration config;
    private readonly QuestTracker tracker;
    private readonly RelicTracker relics;
    private readonly WindowSystem windows = new("Himesama");
    private readonly MainWindow mainWindow;
    private readonly IDtrBarEntry? barEntry;
    private DateTime nextRefresh = DateTime.MinValue;

    public Plugin()
    {
        this.config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        var catalog = QuestCatalog.Load(Data.Excel, Data.Language.ToLumina());
        Log.Information("Himesama: {Blue} blue quests, {Msq} main scenario quests", catalog.Blue.Count, catalog.MainScenario.Count);

        this.tracker = new QuestTracker(catalog, this.config);
        this.relics = new RelicTracker(RelicCatalog.Load(Data.Excel, Data.Language.ToLumina(), catalog), this.config);
        this.mainWindow = new MainWindow(catalog, this.tracker, this.relics, this.config);
        this.windows.AddWindow(this.mainWindow);

        var info = new CommandInfo(this.OnCommand) { HelpMessage = "Open the blue quest list." };
        Commands.AddHandler(Command, info);
        Commands.AddHandler(ShortCommand, info);

        try
        {
            this.barEntry = DtrBar.Get("Himesama");
            this.barEntry.Shown = false;
            this.barEntry.OnClick = _ => this.mainWindow.Toggle();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "No server info bar entry");
        }

        PluginInterface.UiBuilder.Draw += this.windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi += this.mainWindow.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi += this.mainWindow.Toggle;
        Framework.Update += this.OnUpdate;
    }

    /// <summary>Asks for a refresh on the next frame instead of waiting for the timer (a setting changed).</summary>
    internal static void RequestRefresh() => refreshRequested = true;

    public void Dispose()
    {
        Framework.Update -= this.OnUpdate;
        PluginInterface.UiBuilder.Draw -= this.windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= this.mainWindow.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi -= this.mainWindow.Toggle;
        this.windows.RemoveAllWindows();
        this.barEntry?.Remove();
        Commands.RemoveHandler(Command);
        Commands.RemoveHandler(ShortCommand);
    }

    private void OnCommand(string command, string arguments) => this.mainWindow.Toggle();

    private void OnUpdate(IFramework framework)
    {
        var now = DateTime.UtcNow;
        if (!refreshRequested && now < this.nextRefresh)
        {
            return;
        }

        refreshRequested = false;
        this.nextRefresh = now + RefreshEvery;

        try
        {
            if (ClientState.IsLoggedIn)
            {
                this.tracker.Refresh();

                // The relic table is only read while the window is open.
                if (this.mainWindow.IsOpen)
                {
                    this.relics.Refresh();
                }
            }
            else if (this.tracker.Current.Ready)
            {
                this.tracker.Reset();
                this.relics.Reset();
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Refreshing the blue quests failed");
        }

        this.UpdateBar();
    }

    private void UpdateBar()
    {
        if (this.barEntry is null)
        {
            return;
        }

        var snapshot = this.tracker.Current;
        this.barEntry.Shown = this.config.ShowInServerBar && snapshot.Ready;
        if (!this.barEntry.Shown)
        {
            return;
        }

        var unlocks = snapshot.Buckets[Bucket.Unlocks].Available.Count;
        var jobs = snapshot.Buckets[Bucket.Jobs].Available.Count;
        var craft = snapshot.Buckets[Bucket.Craft].Available.Count;
        this.barEntry.Text = $"Blue {snapshot.TotalAvailable}";
        this.barEntry.Tooltip = $"Blue quests available\nUnlocks {unlocks}  |  Jobs {jobs}  |  Craft {craft}\nClick to open";
    }
}
