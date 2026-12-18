using System;
using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;

namespace ChocoboMammet;

/// <summary>
/// Reads what the plan needs from game memory. Read only, except <see cref="AskForCounts"/> and
/// <see cref="AskForAchievements"/>, which send the same requests the Achievements window does.
/// </summary>
public sealed unsafe class GameState
{
    private static readonly InventoryType[] Containers =
    [
        InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4,
        InventoryType.Currency, InventoryType.KeyItems,
        InventoryType.SaddleBag1, InventoryType.SaddleBag2, InventoryType.PremiumSaddleBag1, InventoryType.PremiumSaddleBag2,
    ];

    private readonly ChocoData data;
    private readonly HashSet<uint> watchedItems;

    public bool Valid { get; private set; }
    public ulong ContentId { get; private set; }
    public Snapshot Snapshot { get; private set; } = new();

    /// <summary>Raw unlock-link reads for the Checks tab: link id → set.</summary>
    public Dictionary<uint, bool> Links { get; } = new();

    public GameState(ChocoData data)
    {
        this.data = data;
        watchedItems = data.Registrations.Keys.Concat(data.Grade3Feeds.Select(f => f.ItemId)).Append(ChocoData.LetheWater).ToHashSet();
    }

    public bool Read(Func<ulong, CharacterData> memFor)
    {
        var ps = PlayerState.Instance();
        var inv = InventoryManager.Instance();
        var ui = UIState.Instance();
        if (ps == null || ps->ContentId == 0 || inv == null || ui == null)
        {
            Valid = false;
            return false;
        }
        ContentId = ps->ContentId;
        var mem = memFor(ContentId);

        var counts = new Dictionary<uint, int>();
        foreach (var t in Containers)
        {
            var c = inv->GetInventoryContainer(t);
            if (c == null || !c->IsLoaded)
                continue;
            for (var i = 0; i < c->Size; i++)
            {
                var slot = c->GetInventorySlot(i);
                if (slot == null)
                    continue;
                var id = slot->GetBaseItemId();
                if (id != 0 && watchedItems.Contains(id))
                    counts[id] = counts.GetValueOrDefault(id) + (int)slot->GetQuantity();
            }
        }
        var mgp = (int)inv->GetInventoryItemCount(ChocoData.Mgp);

        var quests = new Dictionary<uint, bool>();
        foreach (var q in new[] { ChocoData.GoldSaucerQuest, ChocoData.JockeyQuest, ChocoData.RideQuest, ChocoData.BreedingQuest })
            quests[q] = QuestManager.IsQuestComplete(q);

        ReadAchievements(mem);

        Links.Clear();
        foreach (var c in data.Challenge)
            foreach (var id in new[] { c.UnlockLink, c.ClearLink })
                if (id != 0)
                    Links[id] = ui->IsUnlockLinkUnlockedOrQuestCompleted(id, 0, false);

        var known = mem.AchievementsKnown;
        var done = mem.AchievementsDone.ToHashSet();
        var ticked = mem.ChallengeCleared.ToHashSet();
        var links = Links.ToDictionary(k => k.Key, v => v.Value);
        Snapshot = new Snapshot
        {
            QuestDone = id => quests.GetValueOrDefault(id),
            AchievementDone = id => known ? done.Contains(id) : done.Contains(id) ? true : null,
            Races = mem.Races,
            Wins = mem.Wins,
            CountsSeenUtc = mem.CountsSeenUtc,
            ItemCount = id => counts.GetValueOrDefault(id),
            Mgp = mgp,
            UnlockLink = id => links.TryGetValue(id, out var v) ? v : null,
            ChallengeTicked = ticked.Contains,
        };
        Valid = true;
        return true;
    }

    /// <summary>Copies the racing achievements' completion once the game has the list (it loads with the Achievements window).</summary>
    private void ReadAchievements(CharacterData mem)
    {
        if (!Plugin.UnlockState.IsAchievementListLoaded)
            return;
        var sheet = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Achievement>();
        var done = new HashSet<uint>();
        foreach (var a in data.Achievements)
            if (sheet.TryGetRow(a.Id, out var row) && Plugin.UnlockState.IsAchievementComplete(row))
                done.Add(a.Id);
        mem.AchievementsDone = done;
        mem.AchievementsKnown = true;
    }

    /// <summary>The lowest unfinished achievement of each count chain: its progress is the race or win count.</summary>
    public IEnumerable<uint> CountProbes(CharacterData mem)
    {
        foreach (var chain in new[] { Chain.Races, Chain.Wins })
        {
            var next = data.Achievements.Where(a => a.Chain == chain && !mem.AchievementsDone.Contains(a.Id)).OrderBy(a => a.Target).FirstOrDefault();
            if (next != null)
                yield return next.Id;
        }
    }

    public static void AskForCounts(IEnumerable<uint> ids)
    {
        var a = Achievement.Instance();
        if (a == null)
            return;
        foreach (var id in ids)
            a->RequestAchievementProgress(id);
    }

    public static void AskForAchievements()
    {
        var a = Achievement.Instance();
        if (a != null && !a->IsLoaded())
            a->RequestCompletedAchievements();
    }
}
