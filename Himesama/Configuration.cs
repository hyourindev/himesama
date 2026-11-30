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
    /// Characters (content id) seen with a retainer: the game only sends the retainer list at a summoning bell,
    /// so it is remembered from then on.
    /// </summary>
    public HashSet<ulong> HasRetainer { get; set; } = [];

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
