using System;
using System.Collections.Generic;
using System.Linq;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace ChocoboMammet;

public interface ISheets
{
    ExcelSheet<T> Sheet<T>() where T : struct, IExcelRow<T>;

    /// <summary>A sheet by name, untyped: the racing sheets have no named columns in Lumina.</summary>
    ExcelSheet<RawRow> Raw(string name);
}

#if !CHOCOBO_HARNESS
public sealed class DalamudSheets(Dalamud.Plugin.Services.IDataManager data) : ISheets
{
    public ExcelSheet<T> Sheet<T>() where T : struct, IExcelRow<T> => data.GetExcelSheet<T>();
    public ExcelSheet<RawRow> Raw(string name) => data.Excel.GetSheet<RawRow>(name: name);
}
#endif

public enum Sex { Male, Female }

/// <summary>What a racing chocobo item is (RacingChocoboItem column 1).</summary>
public enum RegKind { Proof = 1, Fledgling = 2, Retired = 3, Permission = 4 }

public sealed record RegItem(uint ItemId, string Name, RegKind Kind, Sex Sex, int Grade);

/// <summary>A chocobo racing achievement. Chain = races or wins (shared progress counter), else none.</summary>
public sealed record Ach(uint Id, string Name, string Description, int Points, int Target, string Reward, Chain Chain);

public enum Chain { None, Races, Wins }

/// <summary>A Chocobo Challenge race. UnlockLink, when not 0, unlocks training manuals in the shop.</summary>
public sealed record ChallengeRace(int Number, string Name, int Rating, uint UnlockLink, uint ClearLink);

public sealed record RatingClass(string Name, int Min, int Max);

public sealed record Ability(uint Id, string Name, string Description, int Type, bool Active);

public sealed record Manual(uint ItemId, string Ability, int Cost, uint UnlockLink);

/// <summary>Everything Chocobo Mammet reads from the game's data sheets.</summary>
public sealed class ChocoData
{
    // Achievements (Gold Saucer category), checked by name in the harness.
    public const uint OffToTheRaces1 = 1092, OffToTheRaces2 = 1093, OffToTheRaces3 = 1094, OffToTheRaces4 = 1095;
    public const uint BreakingTheMaiden = 1096, WinningJockey1 = 1097, WinningJockey2 = 1098, WinningestJockey = 1099;
    public const uint GoForthAndMultiply = 1089, PedigreeChamp = 1090, TrainingDay = 1091, RideToTheChallenge = 1512;
    public const uint HighRoller = 1088;

    // Quests.
    public const uint GoldSaucerQuest = 65970, JockeyQuest = 65972, RideQuest = 66101, BreedingQuest = 66112;

    public const uint Mgp = 29;
    public const uint ProofOfCovering = 9560;
    public const uint LetheWater = 9899;
    public const uint RaceShop = 1769546;
    public const int TrainingDayRating = 285;

    public IReadOnlyList<Ach> Achievements { get; }
    public IReadOnlyList<ChallengeRace> Challenge { get; }
    public IReadOnlyList<RatingClass> Classes { get; }
    public IReadOnlyList<Ability> Abilities { get; }
    public IReadOnlyList<Manual> Manuals { get; }
    public IReadOnlyDictionary<uint, RegItem> Registrations { get; }
    public IReadOnlyList<string> StatNames { get; }

    /// <summary>Learnable manual and the challenge race that unlocks it, by ability id.</summary>
    public IReadOnlyDictionary<uint, (Manual Manual, int Race)> ManualFor { get; }

    /// <summary>Abilities whose manuals each challenge race unlocks, by race number.</summary>
    public IReadOnlyDictionary<int, string> ManualsFromRace { get; }

    /// <summary>True when every table loaded as expected. If not, the window shows the problems instead of the tabs.</summary>
    public bool Usable => Problems.Count == 0;

    /// <summary>Covering fee in gil by the higher parent's grade (pedigree), index 1..9.</summary>
    public int[] CoveringFee { get; } = new int[10];

    /// <summary>MGP price of a covering permission by grade, index 1..9 (0 if the shop doesn't sell it).</summary>
    public int[] PermissionPrice { get; } = new int[10];

    public int Grade3FeedPrice { get; private set; }
    public IReadOnlyList<(uint ItemId, string Name)> Grade3Feeds { get; private set; } = Array.Empty<(uint, string)>();
    public string QuestName(uint id) => questNames.GetValueOrDefault(id, $"quest {id}");

    public List<string> Problems { get; } = new();

    private readonly Dictionary<uint, string> questNames = new();
    private readonly Dictionary<int, string> birdNames = new();

    /// <summary>A racing chocobo's name from its two name parts.</summary>
    public string BirdName(int first, int last) =>
        $"{birdNames.GetValueOrDefault(first, "")} {birdNames.GetValueOrDefault(last, "")}".Trim();

    public ChocoData(ISheets sheets)
    {
        var items = sheets.Sheet<Item>();
        string ItemName(uint id) => items.TryGetRow(id, out var r) ? r.Name.ExtractText() : "";

        // A patch can change a racing sheet's columns: report that instead of failing to load.
        void Load(string what, System.Action read)
        {
            try { read(); }
            catch (Exception e) { Problems.Add($"couldn't read {what}: {e.Message}"); }
        }

        // Achievements.
        var ach = sheets.Sheet<Achievement>();
        var list = new List<Ach>();
        void A(uint id, string name, Chain chain)
        {
            if (!ach.TryGetRow(id, out var row) || row.Name.ExtractText() != name)
            {
                Problems.Add($"achievement {id} is not \"{name}\"");
                return;
            }
            var reward = row.Title.RowId != 0 && row.Title.IsValid
                ? "Title: " + Title(row.Title.Value)
                : row.Item.RowId != 0 ? ItemName(row.Item.RowId) : "";
            var target = chain == Chain.None ? 1 : (int)row.Data[0].RowId;
            list.Add(new Ach(id, name, row.Description.ExtractText(), row.Points, target, reward, chain));
        }
        A(OffToTheRaces1, "Off to the Races I", Chain.Races);
        A(BreakingTheMaiden, "Breaking the Maiden", Chain.Wins);
        A(WinningJockey1, "Winning Jockey I", Chain.Wins);
        A(WinningJockey2, "Winning Jockey II", Chain.Wins);
        A(OffToTheRaces2, "Off to the Races II", Chain.Races);
        A(GoForthAndMultiply, "Go Forth and Multiply", Chain.None);
        A(OffToTheRaces3, "Off to the Races III", Chain.Races);
        A(PedigreeChamp, "Pedigree Champ", Chain.None);
        A(TrainingDay, "Training Day", Chain.None);
        A(RideToTheChallenge, "Ride to the Challenge I", Chain.None);
        A(WinningestJockey, "Winningest Jockey", Chain.Wins);
        A(OffToTheRaces4, "Off to the Races IV", Chain.Races);
        Achievements = list;

        var quests = sheets.Sheet<Quest>();
        foreach (var q in new[] { GoldSaucerQuest, JockeyQuest, RideQuest, BreedingQuest })
            questNames[q] = quests.TryGetRow(q, out var r) ? r.Name.ExtractText() : $"quest {q}";

        // Chocobo Challenge: name, clear link?, manual unlock link, rating.
        var ch = new List<ChallengeRace>();
        Load("the Chocobo Challenge", () =>
        {
            foreach (var row in sheets.Raw("ChocoboRaceChallenge"))
            {
                var name = Text(row, 0);
                if (name.Length == 0)
                    continue;
                ch.Add(new ChallengeRace(ch.Count + 1, name, Int(row, 3), (uint)Int(row, 2), (uint)Int(row, 1)));
            }
        });
        Challenge = ch;

        // Rating classes: rows with a rating range, in order, up to the top class.
        var cls = new List<RatingClass>();
        Load("rating classes", () =>
        {
            foreach (var row in sheets.Raw("ChocoboRaceRank"))
            {
                int min = Int(row, 0), max = Int(row, 1);
                if (max == 0 || row.RowId > 14 || (cls.Count > 0 && min <= cls[^1].Max))
                    continue;
                cls.Add(new RatingClass(min == 1 ? "Maiden" : $"R-{max}", min, max));
            }
        });
        Classes = cls;

        Load("covering fees", () =>
        {
            foreach (var row in sheets.Raw("RacingChocoboGrade"))
                if (row.RowId is >= 1 and <= 9)
                    CoveringFee[row.RowId] = Int(row, 0);
        });

        var stats = new List<string>();
        Load("chocobo stats", () => stats.AddRange(sheets.Raw("RacingChocoboParam").Select(r => Text(r, 0)).Where(s => s.Length > 0)));
        StatNames = stats;

        Load("chocobo names", () =>
        {
            foreach (var row in sheets.Raw("RacingChocoboName"))
                if (Text(row, 0).Trim() is { Length: > 0 } part)
                    birdNames[(int)row.RowId] = part;
        });

        // Abilities (type 1-9 active, 10-15 passive in the old set; ChocoboRaceAbilityType says which).
        var activeType = new Dictionary<uint, bool>();
        var abil = new List<Ability>();
        Load("racing abilities", () =>
        {
            foreach (var row in sheets.Raw("ChocoboRaceAbilityType"))
                activeType[row.RowId] = row.ReadColumn(0) is bool b && b;
            foreach (var row in sheets.Raw("ChocoboRaceAbility"))
            {
                var name = Text(row, 0);
                if (name.Length == 0)
                    continue;
                var type = Int(row, 3);
                abil.Add(new Ability(row.RowId, name, Text(row, 1).Replace("\n", " ").Replace("  ", " "), type, activeType.GetValueOrDefault((uint)type)));
            }
        });
        Abilities = abil;

        // Registrations, permissions and the proof of covering.
        var regs = new Dictionary<uint, RegItem>();
        Load("registrations", () =>
        {
            foreach (var row in sheets.Raw("RacingChocoboItem"))
            {
                var id = (uint)Int(row, 0);
                var kind = Int(row, 1);
                if (id == 0 || kind is < 1 or > 4)
                    continue;
                var grade = Int(row, 3);
                // The proof of covering has no grade; everything else must fit the 1..9 tables.
                if ((RegKind)kind != RegKind.Proof && grade is < 1 or > 9)
                {
                    Problems.Add($"registration item {id} has grade {grade}");
                    continue;
                }
                regs[id] = new RegItem(id, ItemName(id), (RegKind)kind, Int(row, 2) == 1 ? Sex.Female : Sex.Male, grade);
            }
        });
        Registrations = regs;

        // Prices from the Gold Saucer shops.
        var manuals = new List<Manual>();
        var feeds = new List<(uint, string)>();
        foreach (var shop in sheets.Sheet<SpecialShop>())
        foreach (var e in shop.Item)
        {
            var id = e.ReceiveItems[0].Item.RowId;
            if (id == 0 || e.ItemCosts[0].ItemCost.RowId != Mgp)
                continue;
            var cost = (int)e.ItemCosts[0].CurrencyCost;
            var name = ItemName(id);
            if (regs.TryGetValue(id, out var reg) && reg.Kind == RegKind.Permission)
                PermissionPrice[reg.Grade] = cost;
            else if (name.StartsWith("Grade 3 Feed"))
            {
                Grade3FeedPrice = cost;
                if (!feeds.Any(f => f.Item1 == id))
                    feeds.Add((id, name));
            }
            else if (name.StartsWith("Chocobo Training Manual - ") && !manuals.Any(m => m.ItemId == id))
                manuals.Add(new Manual(id, name["Chocobo Training Manual - ".Length..], cost, e.Quest.RowId));
        }
        Manuals = manuals;
        Grade3Feeds = feeds;

        var manualFor = new Dictionary<uint, (Manual, int)>();
        foreach (var a in abil)
            if (manuals.FirstOrDefault(x => x.Ability == a.Name || x.Ability == a.Name + " I") is { } m)
                manualFor[a.Id] = (m, m.UnlockLink == 0 ? 0 : ch.FirstOrDefault(c => c.UnlockLink == m.UnlockLink)?.Number ?? 0);
        ManualFor = manualFor;
        ManualsFromRace = ch.Where(c => c.UnlockLink != 0)
            .ToDictionary(c => c.Number, c => string.Join(", ", manuals.Where(m => m.UnlockLink == c.UnlockLink).Select(m => m.Ability)));

        if (Challenge.Count != 15) Problems.Add($"expected 15 Chocobo Challenge races, found {Challenge.Count}");
        if (Classes.Count != 13 || Classes[^1].Max != 300) Problems.Add($"rating classes look wrong ({Classes.Count})");
        if (StatNames.Count != 5) Problems.Add($"expected 5 chocobo stats, found {StatNames.Count}");
        if (PermissionPrice[1] == 0) Problems.Add("covering permission prices not found in the Gold Saucer shop");
        if (CoveringFee[9] == 0) Problems.Add("covering fees not found");
    }

    public RatingClass ClassFor(int rating) =>
        Classes.FirstOrDefault(c => rating >= c.Min && rating <= c.Max) ?? (rating > 300 ? Classes[^1] : Classes[0]);

    public RegItem? Permission(int grade, Sex sex) =>
        Registrations.Values.FirstOrDefault(r => r.Kind == RegKind.Permission && r.Grade == grade && r.Sex == sex);

    private static string Title(Title t)
    {
        var m = t.Masculine.ExtractText();
        var f = t.Feminine.ExtractText();
        return m == f || f.Length == 0 ? m : $"{m} / {f}";
    }

    private static string Text(RawRow row, int col) =>
        row.ReadColumn(col) is Lumina.Text.ReadOnly.ReadOnlySeString s ? s.ExtractText() : "";

    private static int Int(RawRow row, int col) => Convert.ToInt32(row.ReadColumn(col));
}
