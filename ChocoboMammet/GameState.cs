using System;
using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;

namespace ChocoboMammet;

/// <summary>
/// Reads what the plan needs from game memory. Read only, except <see cref="AskForCount"/> and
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
        watchedItems = data.Registrations.Keys.ToHashSet();
    }

    /// <summary>The bird the game holds right now, for the Checks tab; null if it hasn't loaded one.</summary>
    public Bird? GameBird { get; private set; }
    public string BirdStatus { get; private set; } = "not read yet";

    // The last bird taken from the game, so hand edits survive until the game's data changes, and the previous
    // character's bird isn't given to the next one if the game still holds it after a character switch.
    private Bird? lastTaken;
    private Bird? leftover;
    private ulong leftoverOwner;

    /// <summary>Forget the character: logged out.</summary>
    public void Invalidate()
    {
        if (!Valid)
            return;
        leftover = GameBird;
        leftoverOwner = ContentId;
        Valid = false;
        ContentId = 0;
        Snapshot = new Snapshot();
        Links.Clear();
        GameBird = null;
        lastTaken = null;
        BirdStatus = "not read yet";
    }

    /// <summary>The logged-in character's content id right now, 0 if none.</summary>
    public static ulong CurrentContentId()
    {
        var ps = PlayerState.Instance();
        return ps == null ? 0 : ps->ContentId;
    }

    public bool Read(Func<ulong, CharacterData> memFor)
    {
        var ps = PlayerState.Instance();
        var inv = InventoryManager.Instance();
        var ui = UIState.Instance();
        if (ps == null || ps->ContentId == 0 || inv == null || ui == null)
        {
            Invalidate();
            return false;
        }
        if (Valid && ContentId != ps->ContentId)
            Invalidate();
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
        try
        {
            ReadBird(mem);
        }
        catch (Exception e)
        {
            // After a patch the rest of the plan should still work.
            GameBird = null;
            BirdStatus = "couldn't be read: " + e.Message;
        }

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
        if (mem.AchievementsKnown && mem.AchievementsDone.SetEquals(done))
            return;
        mem.AchievementsDone = done;
        mem.AchievementsKnown = true;
        Plugin.MarkDirty();
    }

    /// <summary>
    /// Copies the racing chocobo once the game has loaded it. Never asks for it. The game's own rating has to match
    /// <see cref="Rules.Rating"/>, otherwise something was misread and the bird stays as the player entered it.
    /// </summary>
    private void ReadBird(CharacterData mem)
    {
        GameBird = null;
        var m = RaceChocoboManager.Instance();
        if (m == null || m->State != RaceChocoboManager.RaceChocoboState.Loaded || m->Rank == 0)
        {
            BirdStatus = "the game hasn't loaded your racing chocobo";
            return;
        }
        RaceChocoboAttributeValues stars;
        m->GetAttributesStars(&stars);
        var bird = new Bird
        {
            Name = data.BirdName(m->NameFirst, m->NameLast),
            Sex = m->IsFemale ? Sex.Female : Sex.Male,
            Pedigree = m->GetPedigreeLevel(),
            Rank = m->Rank,
            Stars = [(int)stars.MaximumSpeed + 1, (int)stars.Acceleration + 1, (int)stars.Endurance + 1, (int)stars.Stamina + 1, (int)stars.Cunning + 1],
            LearnedAbility = m->AbilityLearned,
            HereditaryAbility = m->AbilityHereditary,
        };
        GameBird = bird;
        var rating = m->GetRating();
        if (!Rules.Plausible(bird) || Rules.Rating(bird.Pedigree, bird.StarTotal, bird.Rank) != rating)
        {
            BirdStatus = $"ignored: the values don't add up to the game's rating {rating}";
            return;
        }
        if (leftover != null && leftoverOwner != ContentId && bird.SameAs(leftover))
        {
            BirdStatus = "ignored: still the previous character's chocobo";
            return;
        }
        leftover = null;
        BirdStatus = $"read from the game, rating {rating}";
        if (bird.SameAs(lastTaken))
            return;
        lastTaken = bird;
        mem.Bird = bird.Copy();
        mem.BirdSeenUtc = DateTime.UtcNow;
        Plugin.MarkDirty();
    }

    /// <summary>
    /// The top achievement of each unfinished count chain. All tiers share one counter, and only the top one is sure
    /// to still be open, whatever the plugin knows about the lower ones.
    /// </summary>
    public IEnumerable<uint> CountProbes(CharacterData mem) =>
        new[] { ChocoData.OffToTheRaces4, ChocoData.WinningestJockey }.Where(id => !mem.AchievementsDone.Contains(id));

    public static void AskForCount(uint id)
    {
        var a = Achievement.Instance();
        if (a != null)
            a->RequestAchievementProgress(id);
    }

    public static void AskForAchievements()
    {
        var a = Achievement.Instance();
        if (a != null && !a->IsLoaded())
            a->RequestCompletedAchievements();
    }
}
