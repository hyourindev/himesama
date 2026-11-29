using System.Collections.Generic;
using Dalamud.Configuration;

namespace Himesama;

public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>-1 follows the main scenario; 0..5 forces an expansion (0 = A Realm Reborn).</summary>
    public int ExpansionOverride { get; set; } = -1;

    /// <summary>Show the count in the server info bar.</summary>
    public bool ShowInServerBar { get; set; } = true;

    /// <summary>
    /// Per character (content id), the furthest relic stage ever seen for "genre:job": an upgraded weapon often sits
    /// in the glamour dresser or on a retainer, where the plugin cannot look.
    /// </summary>
    public Dictionary<ulong, Dictionary<string, int>> RelicSeen { get; set; } = [];

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
