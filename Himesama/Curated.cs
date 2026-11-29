using System.Collections.Generic;
using System.Reflection;
using System.Text.Json;

namespace Himesama;

/// <summary>A check the game runs that no sheet records (a relic weapon equipped, a deep dungeon floor cleared…).</summary>
public sealed class GameGate
{
    public string Gate { get; set; } = string.Empty;

    /// <summary>Quests the game only gives once the gate is passed: one of them done proves it.</summary>
    public uint[] MetBy { get; set; } = [];

    /// <summary>Unlock links that must all be set; empty when the gate cannot be read.</summary>
    public uint[] Links { get; set; } = [];
}

/// <summary>Data\curated.json: the facts the sheets do not hold (credit in the file's note and in the README).</summary>
public sealed class Curated
{
    public uint[] Retired { get; set; } = [];
    public Dictionary<uint, uint[]> Extra { get; set; } = [];
    public Dictionary<uint, GameGate> Gates { get; set; } = [];
    public Dictionary<uint, byte> Gc { get; set; } = [];

    public static Curated Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Himesama.curated.json");
        if (stream is null)
        {
            return new Curated();
        }

        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        return JsonSerializer.Deserialize<Curated>(stream, options) ?? new Curated();
    }
}
