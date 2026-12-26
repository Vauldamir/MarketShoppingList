using System;
using Dalamud.Configuration;

namespace MarketShoppingList;

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 0;

    /// <summary>Universalis scope: "world:Name", "dc:Name" or "region:Name".</summary>
    public string Scope { get; set; } = "region:North-America";

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
