using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Hooking;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace ChocoboMammet;

public sealed unsafe class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IDtrBar DtrBar { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IUnlockState UnlockState { get; private set; } = null!;
    [PluginService] internal static IGameInventory GameInventory { get; private set; } = null!;
    [PluginService] internal static IAddonLifecycle AddonLifecycle { get; private set; } = null!;
    [PluginService] internal static IGameInteropProvider GameInterop { get; private set; } = null!;

    private const string Command = "/chocorace";
    private const string ResultAddon = "RaceChocoboResult";
    private const string ParameterAddon = "RaceChocoboParameter";

    private static readonly TimeSpan FallbackInterval = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(500);

    /// <summary>After a race the server needs a moment to count it.</summary>
    private static readonly TimeSpan AfterRace = TimeSpan.FromSeconds(4);

    /// <summary>Don't ask for counts on window open more often than this.</summary>
    private static readonly TimeSpan CountsStale = TimeSpan.FromMinutes(10);

    public Configuration Config { get; }
    public ChocoData Data { get; }
    public GameState State { get; }
    public List<Step> Steps { get; private set; } = new();

    /// <summary>AtkValues of the last RaceChocoboParameter window, for working out where the chocobo's stats live.</summary>
    public List<string> ParameterProbe { get; } = new();
    public DateTime? ParameterProbeUtc { get; private set; }
    public string LastProgress { get; private set; } = "none yet";

    private readonly WindowSystem windows = new("ChocoboMammet");
    private readonly MainWindow mainWindow;
    private readonly IDtrBarEntry dtrEntry;
    private readonly Hook<ReceiveProgressDelegate>? progressHook;
    private DateTime? pendingSince = DateTime.MinValue;
    private DateTime lastRead = DateTime.MinValue;
    private DateTime? askAt;
    private DateTime lastAsk = DateTime.MinValue;
    private bool readFailed;
    private bool wasOpen;

    private delegate void ReceiveProgressDelegate(Achievement* self, uint id, uint current, uint max);

    public Plugin()
    {
        Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Data = new ChocoData(new DalamudSheets(DataManager));
        State = new GameState(Data);
        foreach (var p in Data.Problems)
            Log.Warning($"Chocobo Mammet: {p}");

        try
        {
            progressHook = GameInterop.HookFromAddress<ReceiveProgressDelegate>(Achievement.Addresses.ReceiveAchievementProgress.Value, OnProgress);
            progressHook.Enable();
        }
        catch (Exception e)
        {
            Log.Warning(e, "Chocobo Mammet: couldn't hook achievement progress; race and win counts won't update");
        }

        mainWindow = new MainWindow(this);
        windows.AddWindow(mainWindow);
        CommandManager.AddHandler(Command, new CommandInfo(OnCommand) { HelpMessage = "Open Chocobo Mammet: chocobo racing achievements, your chocobo's rating and the next breeding step." });

        dtrEntry = DtrBar.Get("Chocobo Mammet");
        dtrEntry.OnClick = _ => mainWindow.Toggle();

        PluginInterface.UiBuilder.Draw += windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi += mainWindow.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi += mainWindow.Toggle;
        Framework.Update += OnUpdate;
        ClientState.Login += Request;
        UnlockState.Unlock += OnUnlock;
        GameInventory.InventoryChanged += OnInventoryChanged;
        Condition.ConditionChange += OnConditionChange;
        AddonLifecycle.RegisterListener(AddonEvent.PostSetup, ResultAddon, OnResult);
        AddonLifecycle.RegisterListener(AddonEvent.PostSetup, ParameterAddon, OnParameter);
        AddonLifecycle.RegisterListener(AddonEvent.PostRefresh, ParameterAddon, OnParameter);
    }

    public void Dispose()
    {
        AddonLifecycle.UnregisterListener(OnResult);
        AddonLifecycle.UnregisterListener(OnParameter);
        Condition.ConditionChange -= OnConditionChange;
        GameInventory.InventoryChanged -= OnInventoryChanged;
        UnlockState.Unlock -= OnUnlock;
        ClientState.Login -= Request;
        Framework.Update -= OnUpdate;
        PluginInterface.UiBuilder.Draw -= windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= mainWindow.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi -= mainWindow.Toggle;
        CommandManager.RemoveHandler(Command);
        progressHook?.Dispose();
        dtrEntry.Remove();
        windows.RemoveAllWindows();
        Config.Save();
    }

    /// <summary>This character's remembered state (created on first sight).</summary>
    public CharacterData Character => CharacterFor(State.ContentId);

    private CharacterData CharacterFor(ulong id)
    {
        if (!Config.Characters.TryGetValue(id, out var c))
            Config.Characters[id] = c = new CharacterData();
        return c;
    }

    public void Request() => pendingSince ??= DateTime.UtcNow;
    private void OnUnlock(Lumina.Excel.RowRef rowRef) => Request();
    private void OnInventoryChanged(IReadOnlyCollection<Dalamud.Game.Inventory.InventoryEventArgTypes.InventoryEventArgs> events) => Request();

    private void OnConditionChange(ConditionFlag flag, bool value)
    {
        if (!value && flag is ConditionFlag.OccupiedInQuestEvent or ConditionFlag.OccupiedInCutSceneEvent or ConditionFlag.OccupiedInEvent or ConditionFlag.BoundByDuty)
            Request();
    }

    /// <summary>A race just ended: the counts change, ask for them shortly.</summary>
    private void OnResult(AddonEvent type, AddonArgs args)
    {
        if (Config.AskServer)
            askAt = DateTime.UtcNow + AfterRace;
        Request();
    }

    private void OnParameter(AddonEvent type, AddonArgs args)
    {
        var unit = (AtkUnitBase*)args.Addon.Address;
        if (unit == null)
            return;
        ParameterProbe.Clear();
        for (var i = 0; i < unit->AtkValuesCount; i++)
        {
            var v = unit->AtkValues[i];
            var text = v.Type switch
            {
                AtkValueType.Int => v.Int.ToString(),
                AtkValueType.UInt => v.UInt.ToString(),
                AtkValueType.Bool => v.Byte != 0 ? "true" : "false",
                AtkValueType.String or AtkValueType.ManagedString
                    or AtkValueType.ConstString => (v.String.Value != null ? "\"" + v.String.ToString() + "\"" : "\"\""),
                _ => $"({v.Type})",
            };
            ParameterProbe.Add($"[{i}] {text}");
        }
        ParameterProbeUtc = DateTime.UtcNow;
        Log.Information($"Chocobo Mammet: {ParameterAddon} {type}, {ParameterProbe.Count} values: {string.Join(" ", ParameterProbe.Take(80))}");
    }

    private void OnProgress(Achievement* self, uint id, uint current, uint max)
    {
        progressHook!.Original(self, id, current, max);
        try
        {
            var ach = Data.Achievements.FirstOrDefault(a => a.Id == id);
            if (ach == null || ach.Chain == Chain.None || !State.Valid)
                return;
            var c = Character;
            if (ach.Chain == Chain.Races) c.Races = (int)current;
            else c.Wins = (int)current;
            c.CountsSeenUtc = DateTime.UtcNow;
            LastProgress = $"{ach.Name}: {current}/{max} at {DateTime.Now:HH:mm:ss}";
            Config.Save();
            Request();
        }
        catch (Exception e)
        {
            Log.Error(e, "Chocobo Mammet: progress update failed");
        }
    }

    /// <summary>Ask the server for the race and win counts now (button, after a race, window open).</summary>
    public void AskForCounts()
    {
        if (!State.Valid)
            return;
        lastAsk = DateTime.UtcNow;
        GameState.AskForCounts(State.CountProbes(Character).ToList());
    }

    private void OnUpdate(IFramework framework)
    {
        if (!ClientState.IsLoggedIn)
        {
            dtrEntry.Shown = false;
            return;
        }
        var now = DateTime.UtcNow;

        // Window just opened: refresh the achievement list and stale counts.
        if (mainWindow.IsOpen && !wasOpen && State.Valid && Config.AskServer)
        {
            GameState.AskForAchievements();
            if (Character.CountsSeenUtc is not { } seen || now - seen > CountsStale)
                askAt ??= now;
        }
        wasOpen = mainWindow.IsOpen;
        if (askAt is { } at && now >= at && now - lastAsk > TimeSpan.FromSeconds(2))
        {
            askAt = null;
            AskForCounts();
        }

        var due = pendingSince is { } since && now - since >= Debounce
                  || now - lastRead >= FallbackInterval
                  || mainWindow.IsOpen && now - lastRead >= TimeSpan.FromSeconds(5);
        if (due)
        {
            lastRead = now;
            pendingSince = null;
            try
            {
                if (State.Read(CharacterFor))
                {
                    var mem = Character;
                    if (mem.Name.Length == 0)
                        mem.Name = PlayerState.Instance()->CharacterNameString;
                    Steps = Rules.Plan(Data, State.Snapshot, mem.Bird);
                }
                readFailed = false;
            }
            catch (Exception e)
            {
                if (!readFailed)
                    Log.Error(e, "Chocobo Mammet: failed to read character state");
                readFailed = true;
            }
        }

        var s = State.Snapshot;
        dtrEntry.Shown = Config.ShowServerInfoBar && State.Valid && (s.Races != null || s.Wins != null);
        if (dtrEntry.Shown)
        {
            var nextRace = Data.Achievements.Where(a => a.Chain == Chain.Races && s.AchievementDone(a.Id) != true).OrderBy(a => a.Target).FirstOrDefault();
            var nextWin = Data.Achievements.Where(a => a.Chain == Chain.Wins && s.AchievementDone(a.Id) != true).OrderBy(a => a.Target).FirstOrDefault();
            var parts = new List<string>();
            if (s.Races is { } r) parts.Add(nextRace != null ? $"Races {r:N0}/{nextRace.Target:N0}" : $"Races {r:N0}");
            if (s.Wins is { } w) parts.Add(nextWin != null ? $"Wins {w:N0}/{nextWin.Target:N0}" : $"Wins {w:N0}");
            dtrEntry.Text = string.Join(" · ", parts);
            dtrEntry.Tooltip = (Steps.FirstOrDefault(x => x.Kind == StepKind.Now) is { } st ? $"Next: {st.Title}\n" : "") + "Click: open Chocobo Mammet";
        }
    }

    private void OnCommand(string command, string args) => mainWindow.Toggle();
}
