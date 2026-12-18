using System;
using System.Collections.Generic;
using Dalamud.Configuration;

namespace ChocoboMammet;

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>Race and win counts in the server info bar.</summary>
    public bool ShowServerInfoBar = true;

    /// <summary>
    /// Ask the server for the race and win counts (the same request the Achievements window sends when you look at
    /// an achievement) after each race and when the window opens, and for the achievement list if the game hasn't
    /// loaded it. Off by default: then only the Refresh button asks, and counts also update when you look at the
    /// racing achievements in the Achievements window.
    /// </summary>
    public bool AskServer = false;

    /// <summary>Show the Checks tab with raw readings (/chocorace checks toggles it).</summary>
    public bool ShowChecks = false;

    /// <summary>Hide finished achievements on the Plan tab.</summary>
    public bool HideDone = false;

    /// <summary>Remembered state per character, by content id.</summary>
    public Dictionary<ulong, CharacterData> Characters = new();

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
