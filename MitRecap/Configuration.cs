using Dalamud.Configuration;
using Dalamud.Plugin;

namespace MitRecap;

public class Configuration : IPluginConfiguration
{
    public const int CurrentVersion = 6;

    public const int StancesShownVersion = 6;

    private static HashSet<uint>? defaultHidden;

    public int Version { get; set; }

    public HashSet<uint> HiddenActions { get; set; } = [];

    public bool DebugTrace { get; set; }

    public string? LastSeenVersion { get; set; }

    public bool DiscordNoticeDismissed { get; set; }

    public bool ShowHeaderLinks { get; set; } = true;

    public static HashSet<uint> DefaultHidden => defaultHidden ??= Actions.Resolve(
    [
        "Embrace", "Seraphic Veil",
        "Sprint", "Peloton", "Swiftcast", "Lucid Dreaming", "Surecast",
        "Provoke", "Shirk", "Low Blow", "Interject", "Rescue",
        "Shadowstride", "Trajectory", "Aetherial Shift", "Icarus", "Living Shadow", "Summon Eos",
        "Minor Arcana", "Play I", "Play II", "Play III",
        "Fight or Flight", "Requiescat", "Imperator",
        "Berserk", "Inner Release", "Infuriate",
        "Blood Weapon", "Delirium", "Salted Earth",
        "No Mercy", "Bloodfest",
        "Presence of Mind", "Thin Air",
        "Aetherflow", "Chain Stratagem",
        "Lightspeed", "Divination", "Astral Draw", "Umbral Draw", "The Balance", "The Spear",
        "Kardia", "Eukrasia", "Rhizomata",
    ]);

    public static Configuration Load(IDalamudPluginInterface pluginInterface) =>
        pluginInterface.GetPluginConfig() as Configuration ?? new Configuration();

    public void Save() => Services.PluginInterface.SavePluginConfig(this);
}
