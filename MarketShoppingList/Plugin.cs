using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using MarketShoppingList.Services;
using MarketShoppingList.Windows;

namespace MarketShoppingList;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService]
    internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;

    [PluginService]
    internal static ICommandManager CommandManager { get; private set; } = null!;

    [PluginService]
    internal static IDataManager DataManager { get; private set; } = null!;

    [PluginService]
    internal static IPluginLog Log { get; private set; } = null!;

    private const string CommandName = "/mshop";

    private readonly WindowSystem windowSystem = new("MarketShoppingList");
    private readonly UniversalisClient universalis = new();
    private readonly MainWindow mainWindow;

    public Configuration Configuration { get; }

    public Plugin()
    {
        this.Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();

        var lookup = ItemLookup.FromGameData(DataManager);
        var scopes = new ScopeData(DataManager);
        this.mainWindow = new MainWindow(this, lookup, scopes, this.universalis);
        this.windowSystem.AddWindow(this.mainWindow);

        CommandManager.AddHandler(CommandName, new CommandInfo(this.OnCommand)
        {
            HelpMessage = "Open the Market Shopping List window.",
        });

        PluginInterface.UiBuilder.Draw += this.windowSystem.Draw;
        PluginInterface.UiBuilder.OpenMainUi += this.ToggleMainWindow;
        PluginInterface.UiBuilder.OpenConfigUi += this.ToggleMainWindow;
    }

    public void Dispose()
    {
        PluginInterface.UiBuilder.Draw -= this.windowSystem.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= this.ToggleMainWindow;
        PluginInterface.UiBuilder.OpenConfigUi -= this.ToggleMainWindow;
        CommandManager.RemoveHandler(CommandName);
        this.windowSystem.RemoveAllWindows();
        this.mainWindow.Dispose();
        this.universalis.Dispose();
    }

    private void OnCommand(string command, string args) => this.ToggleMainWindow();

    private void ToggleMainWindow() => this.mainWindow.Toggle();
}
