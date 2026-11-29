using Dalamud.Configuration;

namespace Himesama;

public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>-1 follows the main scenario; 0..5 forces an expansion (0 = A Realm Reborn).</summary>
    public int ExpansionOverride { get; set; } = -1;

    /// <summary>Hide locked quests whose missing quest is itself a blue quest on the list (the next step of a chain).</summary>
    public bool HideChainFollowUps { get; set; } = true;

    /// <summary>Show the count in the server info bar.</summary>
    public bool ShowInServerBar { get; set; } = true;

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
