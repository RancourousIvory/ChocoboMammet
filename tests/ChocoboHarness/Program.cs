// Usage: ChocoboHarness [sqpack dir]   (or set FFXIV_SQPACK). Exits 1 if any check fails.
using System;
using System.Linq;
using ChocoboMammet;
using Lumina;
using Lumina.Excel;

var sqpack = args.Length > 0 ? args[0]
    : Environment.GetEnvironmentVariable("FFXIV_SQPACK") ?? @"C:\Program Files (x86)\SquareEnix\FINAL FANTASY XIV - A Realm Reborn\game\sqpack";
var gd = new GameData(sqpack);
var d = new ChocoData(new LuminaSheets(gd));
var fails = 0;
void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "   ok" : "!! FAIL")} {what}"); if (!ok) fails++; }

Check(d.Problems.Count == 0, "game data loads with no problems" + (d.Problems.Count > 0 ? ": " + string.Join("; ", d.Problems) : ""));

// Achievements.
foreach (var a in d.Achievements) Console.WriteLine($"   {a.Id} {a.Name} ({a.Points}) target {a.Target} {a.Chain} | {a.Reward}");
Check(d.Achievements.Count == 12 && d.Achievements.Sum(a => a.Points) == 75, "12 achievements, 75 points");
Check(d.Achievements.Single(a => a.Id == ChocoData.OffToTheRaces4).Target == 3000 && d.Achievements.Single(a => a.Id == ChocoData.WinningestJockey).Target == 500, "3,000 races and 500 wins");
Check(d.Achievements.Single(a => a.Id == ChocoData.PedigreeChamp).Reward == "Racing Chocobo Mask", "Pedigree Champ gives the Racing Chocobo Mask");
Check(d.Achievements.Single(a => a.Id == ChocoData.RideToTheChallenge).Reward == "Race Barding", "Ride to the Challenge gives the Race Barding");
Check(d.QuestName(ChocoData.JockeyQuest) == "So You Want to Be a Jockey" && d.QuestName(ChocoData.BreedingQuest) == "Like Sire Like Fledgling", "unlock quests");

// Tables.
Console.WriteLine("   classes: " + string.Join(" ", d.Classes.Select(c => $"{c.Name}({c.Min}-{c.Max})")));
Check(d.Classes[0].Name == "Maiden" && d.Classes[0].Max == 20 && d.Classes[^1].Name == "R-300" && d.Classes[^1].Min == 241, "Maiden 1-20 … R-300 241-300");
Console.WriteLine("   challenge: " + string.Join(", ", d.Challenge.Select(c => $"{c.Number}:{c.Rating}{(c.UnlockLink != 0 ? "*" : "")}")));
Check(d.Challenge[0].Rating == 41 && d.Challenge[^1].Rating == 271 && d.Challenge[^1].Name == "Race 15 - Ultimatum", "challenge 41 → 271, Race 15 - Ultimatum");
Check(d.Challenge.Count(c => c.UnlockLink != 0) == 5, "races 4, 6, 8, 10, 12 unlock manuals");
Check(d.CoveringFee[1] == 440 && d.CoveringFee[9] == 3480, "covering fee 440 → 3,480 gil");
Console.WriteLine("   permissions: " + string.Join(" ", Enumerable.Range(1, 9).Select(g => $"G{g}={d.PermissionPrice[g]}")));
Check(d.PermissionPrice[1] == 640 && d.PermissionPrice[9] == 2950, "covering permission G1 640 … G9 2,950 MGP");
Check(d.Grade3FeedPrice == 1345 && d.Grade3Feeds.Count == 5, "five Grade 3 feeds at 1,345 MGP");
Check(d.StatNames.SequenceEqual(new[] { "Maximum Speed", "Acceleration", "Endurance", "Stamina", "Cunning" }), "five stats in order");
Check(d.Abilities.Any(a => a.Name == "Choco Dash III" && a.Active) && d.Abilities.Any(a => a.Name == "Dressage III" && !a.Active), $"{d.Abilities.Count} abilities, Dash active, Dressage passive");
Check(d.Manuals.Count > 60 && d.Manuals.Any(m => m.Ability == "Super Sprint" && m.UnlockLink == 310), $"{d.Manuals.Count} manuals, Super Sprint needs challenge race 4");
Check(d.Registrations.Values.Count(r => r.Kind == RegKind.Retired) == 18 && d.Registrations[9588].Sex == Sex.Female && d.Registrations[9588].Grade == 1, "18 retired registrations, 9588 = G1-F");

// Rules.
Check(Rules.Rating(9, 20, 50) == 300 && Rules.Rating(1, 10, 1) == 11, "rating: P9 20★ r50 = 300, starter r1 = 11");
Check(Rules.StarsFor(285, 9) == 17 && Rules.StarsFor(285, 8) == null, "Training Day needs P9 with 17 stars");
Check(Rules.RankFor(285, 9, 20) == 47, "all 20 stars reaches 285 at rank 47");
Check(Rules.StarsFor(271, 9) == 14 && Rules.StarsFor(271, 8) == 19, "challenge 15: P9 14★ or P8 19★");
Check(Rules.StatCap(1, 2) == 100 && Rules.StatCap(9, 4) == 500, "stat caps 100 / 500");
Check(Rules.ChildPedigree(3, 5) == 4 && Rules.ChildPedigree(9, 9) == 9, "child pedigree = lower + 1, max 9");
Check(Rules.BirdsToPedigree9(1) == 8, "8 birds from the starter to pedigree 9");

Check(Enumerable.Range(1, 9).All(p => Enumerable.Range(5, 16).All(st => Enumerable.Range(1, 50).All(r =>
    Rules.Rating(p, st, r) == (int)Math.Floor((10.0 * p + 2.0 * st - 5) / 25.0 * (10 + r) + 1e-9)))), "rating: whole-number maths gives the same floor everywhere");
Check(Rules.MergeCount(null, 640, true) == 640 && Rules.MergeCount(1, 640, true) == 640 && Rules.MergeCount(null, 0, true) == 0, "counts: the top tier sets the count");
Check(Rules.MergeCount(640, 1, false) == 640 && Rules.MergeCount(640, 0, false) == 640 && Rules.MergeCount(null, 0, false) == null, "counts: a finished lower tier can't lower or invent the count");
Check(Rules.MergeCount(640, 0, true) == 640 && Rules.MergeCount(64, 65, false) == 65, "counts: an empty reply keeps the count, a lower tier can raise it");
Check(Rules.Plausible(new Bird()) && !Rules.Plausible(new Bird { Pedigree = 0 }) && !Rules.Plausible(new Bird { Stars = [5, 1, 1, 1, 1] }), "bird: out-of-range values are refused");
var kweh = new Bird { Name = "Kweh" };
Check(kweh.SameAs(kweh.Copy()) && !kweh.SameAs(new Bird { Name = "Kweh", Rank = 2 }) && !ReferenceEquals(kweh.Stars, kweh.Copy().Stars), "bird: copy and compare");
Check(d.BirdName(3, 0) == "Teioh" && d.BirdName(0, 0) == "", "bird: names come from the game data");
Check(d.ManualsFromRace.Count == 5 && d.ManualsFromRace[4].Contains("Super Sprint"), "race 4 unlocks the Super Sprint manual");
var sprint = d.Abilities.Single(a => a.Name == "Super Sprint");
Check(d.ManualFor[sprint.Id].Race == 4, "Super Sprint's manual points at race 4");

// Plans.
void Show(string label, System.Collections.Generic.List<Step> p) { Console.WriteLine($"   -- {label}"); foreach (var st in p) Console.WriteLine($"      [{st.Kind}] {st.Title} | {st.Detail}"); }
var fresh = Rules.Plan(d, new Snapshot(), null);
Show("fresh", fresh);
Check(d.Achievements.Where(a => a.Chain == Chain.None).All(a => fresh.Any(st => st.AchievementId == a.Id)), "fresh: every achievement outside the race and win chains has a line");
Check(fresh[0].Title.Contains("So You Want to Be a Jockey"), "fresh: unlock first");

var mid = new Snapshot { QuestDone = _ => true, AchievementDone = id => id is ChocoData.OffToTheRaces1 or ChocoData.BreakingTheMaiden, Races = 64, Wins = 9, ItemCount = id => id == 9590 ? 1 : 0 };
var p2 = Rules.Plan(d, mid, new Bird { Name = "Kweh", Sex = Sex.Male, Pedigree = 4, Rank = 22, Stars = [3, 2, 3, 2, 2] });
Show("mid", p2);
Check(p2.Any(st => st.Title.StartsWith("Race Kweh to rank 40 (18 to go)")), "mid: race to 40");
Check(p2.Any(st => st.Title.StartsWith("Cover your retired G3 female with a Covering Permission G3-M")), "mid: cover the held retired G3 female");
Check(p2.Any(st => st.Title == "Winning Jockey I: 9 / 10 wins"), "mid: wins 9 / 10");
Check(p2.Any(st => st.Title == "Off to the Races II: 64 / 100 races"), "mid: races 64 / 100");

var late = new Snapshot { QuestDone = _ => true, AchievementDone = id => id != ChocoData.TrainingDay && id != ChocoData.RideToTheChallenge && id != ChocoData.OffToTheRaces4 && id != ChocoData.WinningestJockey, Races = 1200, Wins = 333, ChallengeTicked = n => n <= 10 };
var p3 = Rules.Plan(d, late, new Bird { Name = "Nine", Pedigree = 9, Rank = 30, Stars = [4, 4, 4, 3, 3] });
Show("late", p3);
Check(p3.Any(st => st.Title.StartsWith("Training Day") && st.Detail.Contains("rank 49")), "late: 18 stars reaches 285 at rank 49");
Check(p3.Any(st => st.Title == "Chocobo Challenge" && st.Detail.Contains("Next is Race 11")), "late: challenge race 11 next");

var reached = Rules.Plan(d, late, new Bird { Name = "Ten", Pedigree = 9, Rank = 50, Stars = [4, 4, 4, 4, 4] });
Check(reached.Any(st => st.AchievementId == ChocoData.TrainingDay && st.Detail.Contains("already at rating 300")), "late: rating reached reads as reached");

Console.WriteLine(fails == 0 ? "\nAll checks passed." : $"\n{fails} check(s) failed.");
return fails == 0 ? 0 : 1;

sealed class LuminaSheets(GameData gd) : ISheets
{
    public ExcelSheet<T> Sheet<T>() where T : struct, IExcelRow<T> => gd.GetExcelSheet<T>()!;
    public ExcelSheet<RawRow> Raw(string name) => gd.Excel.GetSheet<RawRow>(name: name);
}
