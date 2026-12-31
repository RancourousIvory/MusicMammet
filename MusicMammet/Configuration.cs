using System;
using System.Collections.Generic;
using System.IO;
using Dalamud.Configuration;

namespace MusicMammet;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>Show the recipe and where the materials are, below the learned line.</summary>
    public bool ShowCraft { get; set; } = true;

    /// <summary>The string array ItemDetail used last time (27 on 2026-12-09); searched first. -1 = unknown.</summary>
    public int TooltipArray { get; set; } = 27;

    /// <summary>Retainer names by retainer id, remembered from the last time the game listed them.</summary>
    public Dictionary<ulong, string> RetainerNames { get; set; } = new();

    /// <summary>Where the "Rolls to buy" tab looks for the cheapest price...</summary>
    public string DataCenter { get; set; } = "Aether";

    /// <summary>...and the world whose own price is shown beside it.</summary>
    public string HomeWorld { get; set; } = "Siren";

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);

    /// <summary>
    /// Your settings, or on the first start those of Faded Copy Check, this plugin's old name. Dalamud keeps settings
    /// under the plugin's internal name, so it would otherwise start from scratch.
    /// </summary>
    public static Configuration Load()
    {
        if (Plugin.PluginInterface.GetPluginConfig() is Configuration saved)
            return saved;
        var config = new Configuration();
        try
        {
            var old = Path.Combine(Plugin.PluginInterface.ConfigFile.DirectoryName!, "FadedCopyCheck.json");
            if (File.Exists(old))
            {
                OldSettings.Read(File.ReadAllText(old), out var showCraft, out var array, config.RetainerNames);
                config.ShowCraft = showCraft ?? config.ShowCraft;
                config.TooltipArray = array ?? config.TooltipArray;
                Plugin.Log.Information($"Music Mammet: brought over your Faded Copy Check settings ({config.RetainerNames.Count} retainer names)");
            }
            config.Save();
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "Music Mammet: could not bring over the Faded Copy Check settings");
        }
        return config;
    }
}
