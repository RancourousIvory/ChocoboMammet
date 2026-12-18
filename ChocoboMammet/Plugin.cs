using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Hooking;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.UI;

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

    private static readonly TimeSpan FallbackInterval = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(500);

    /// <summary>After a race the server needs a moment to count it.</summary>
    private static readonly TimeSpan AfterRace = TimeSpan.FromSeconds(4);

    /// <summary>Don't ask for counts on window open more often than this.</summary>
    private static readonly TimeSpan CountsStale = TimeSpan.FromMinutes(10);

    /// <summary>Between two requests to the server.</summary>
    private static readonly TimeSpan AskGap = TimeSpan.FromSeconds(1.5);

    /// <summary>The Refresh button rests this long after a press.</summary>
    private static readonly TimeSpan RefreshCooldown = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(1);

    public Configuration Config { get; }
    public ChocoData Data { get; }
    public GameState State { get; }
    public List<Step> Steps { get; private set; } = new();

    public string LastProgress { get; private set; } = "none yet";

    private readonly WindowSystem windows = new("ChocoboMammet");
    private readonly MainWindow mainWindow;
    private readonly IDtrBarEntry dtrEntry;
    private readonly Hook<ReceiveProgressDelegate>? progressHook;
    private DateTime? pendingSince = DateTime.MinValue;
    private DateTime lastRead = DateTime.MinValue;
    private DateTime? askAt;
    private DateTime lastAsk = DateTime.MinValue;
    private DateTime lastRefresh = DateTime.MinValue;
    private readonly Queue<uint> askQueue = new();
    private static DateTime? dirtySince;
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
        PluginInterface.UiBuilder.OpenMainUi += OpenWindow;
        PluginInterface.UiBuilder.OpenConfigUi += OpenWindow;
        Framework.Update += OnUpdate;
        ClientState.Login += Request;
        ClientState.Logout += OnLogout;
        UnlockState.Unlock += OnUnlock;
        GameInventory.InventoryChanged += OnInventoryChanged;
        Condition.ConditionChange += OnConditionChange;
        AddonLifecycle.RegisterListener(AddonEvent.PostSetup, ResultAddon, OnResult);
    }

    public void Dispose()
    {
        AddonLifecycle.UnregisterListener(OnResult);
        Condition.ConditionChange -= OnConditionChange;
        GameInventory.InventoryChanged -= OnInventoryChanged;
        UnlockState.Unlock -= OnUnlock;
        ClientState.Login -= Request;
        ClientState.Logout -= OnLogout;
        Framework.Update -= OnUpdate;
        PluginInterface.UiBuilder.Draw -= windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= OpenWindow;
        PluginInterface.UiBuilder.OpenConfigUi -= OpenWindow;
        CommandManager.RemoveHandler(Command);
        progressHook?.Dispose();
        dtrEntry.Remove();
        windows.RemoveAllWindows();
        dirtySince = null;
        Config.Save();
    }

    private void OpenWindow() => mainWindow.IsOpen = true;

    /// <summary>Set when the game isn't in English: names are matched in English, so the tabs would be wrong.</summary>
    public static bool WrongLanguage => ClientState.ClientLanguage != ClientLanguage.English;

    /// <summary>Save the settings soon. Grouped, so dragging a slider doesn't write the file every frame.</summary>
    public static void MarkDirty() => dirtySince ??= DateTime.UtcNow;

    private void SaveIfDirty(bool now = false)
    {
        if (dirtySince is not { } since || !now && DateTime.UtcNow - since < SaveDelay)
            return;
        dirtySince = null;
        Config.Save();
    }

    /// <summary>Drop everything about the character, so none of it shows or is saved under the next one.</summary>
    private void Forget()
    {
        SaveIfDirty(now: true);
        State.Invalidate();
        Steps = new();
        askAt = null;
        askQueue.Clear();
        lastRefresh = DateTime.MinValue;
        wasOpen = false;
        LastProgress = "none yet";
        dtrEntry.Shown = false;
    }

    private void OnLogout(int type, int code) => Forget();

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

    private void OnProgress(Achievement* self, uint id, uint current, uint max)
    {
        progressHook!.Original(self, id, current, max);
        try
        {
            var ach = Data.Achievements.FirstOrDefault(a => a.Id == id);
            if (ach == null || ach.Chain == Chain.None || !State.Valid || GameState.CurrentContentId() != State.ContentId)
                return;
            LastProgress = $"{ach.Name}: {current}/{max} at {DateTime.Now:HH:mm:ss}";
            var c = Character;
            var top = id is ChocoData.OffToTheRaces4 or ChocoData.WinningestJockey;
            if (Rules.MergeCount(ach.Chain == Chain.Races ? c.Races : c.Wins, (int)current, top) is not { } count)
                return;
            if (ach.Chain == Chain.Races) c.Races = count;
            else c.Wins = count;
            if (top)
                c.CountsSeenUtc = DateTime.UtcNow;
            MarkDirty();
            Request();
        }
        catch (Exception e)
        {
            Log.Error(e, "Chocobo Mammet: progress update failed");
        }
    }

    /// <summary>Seconds until the Refresh button works again, 0 when it's ready.</summary>
    public int RefreshWait => Math.Max(0, (int)Math.Ceiling((lastRefresh + RefreshCooldown - DateTime.UtcNow).TotalSeconds));

    /// <summary>The Refresh button: the achievement list if the game doesn't have it, and both counts.</summary>
    public void Refresh()
    {
        if (!State.Valid || RefreshWait > 0)
            return;
        lastRefresh = DateTime.UtcNow;
        GameState.AskForAchievements();
        AskForCounts();
    }

    /// <summary>Queue the race and win count requests; OnUpdate sends them one at a time.</summary>
    private void AskForCounts()
    {
        foreach (var id in State.CountProbes(Character))
            if (!askQueue.Contains(id))
                askQueue.Enqueue(id);
    }

    private void OnUpdate(IFramework framework)
    {
        if (!ClientState.IsLoggedIn)
        {
            if (State.Valid)
                Forget();
            dtrEntry.Shown = false;
            return;
        }
        var now = DateTime.UtcNow;
        SaveIfDirty();

        // Window just opened: refresh the achievement list and stale counts.
        if (mainWindow.IsOpen && !wasOpen && State.Valid && Config.AskServer)
        {
            GameState.AskForAchievements();
            if (Character.CountsSeenUtc is not { } seen || now - seen > CountsStale)
                askAt ??= now;
        }
        wasOpen = mainWindow.IsOpen && State.Valid;
        if (askAt is { } at && now >= at && State.Valid)
        {
            askAt = null;
            AskForCounts();
        }
        if (State.Valid && now - lastAsk >= AskGap && askQueue.TryDequeue(out var ask))
        {
            lastAsk = now;
            GameState.AskForCount(ask);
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
                    Steps = Data.Usable ? Rules.Plan(Data, State.Snapshot, Character.Bird) : new();
                }
                UpdateServerInfoBar();
                readFailed = false;
            }
            catch (Exception e)
            {
                if (!readFailed)
                    Log.Error(e, "Chocobo Mammet: failed to read character state");
                readFailed = true;
            }
        }
    }

    /// <summary>After each read, and when its setting changes.</summary>
    public void UpdateServerInfoBar()
    {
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

    private void OnCommand(string command, string args)
    {
        if (args.Trim().Equals("checks", StringComparison.OrdinalIgnoreCase))
        {
            Config.ShowChecks = !Config.ShowChecks;
            MarkDirty();
            if (Config.ShowChecks)
                OpenWindow();
            return;
        }
        mainWindow.Toggle();
    }
}
