using System;
using System.Collections.Generic;
using System.Linq;

namespace ChocoboMammet;

public enum StepKind { Now, Later, Done }

/// <summary>One line of the plan: what to do next toward the twelve achievements.</summary>
public sealed record Step(StepKind Kind, string Title, string Detail, uint AchievementId = 0);

/// <summary>Chocobo racing rules as pure functions, so the harness can check them outside the game.</summary>
public static class Rules
{
    public const int MaxRank = 50, RetireRank = 40, MaxPedigree = 9, CoveringMinutes = 30;

    /// <summary>Rating = floor((10 × pedigree + 2 × total stars − 5) ÷ 25 × (10 + rank)). Feeds and abilities don't count.</summary>
    public static int Rating(int pedigree, int stars, int rank) =>
        (10 * pedigree + 2 * stars - 5) * (10 + rank) / 25;

    /// <summary>
    /// The race or win count after a progress reply. The chain's top tier carries the true count. A lower tier only
    /// ever raises it, because a tier that's already complete may report its own target (1/1) or nothing.
    /// </summary>
    public static int? MergeCount(int? known, int current, bool topTier) =>
        current <= 0 ? known ?? (topTier ? 0 : null)
        : topTier ? current
        : Math.Max(known ?? 0, current);

    /// <summary>A bird the game handed over is only believable if every value is in range.</summary>
    public static bool Plausible(Bird b) =>
        b.Pedigree is >= 1 and <= MaxPedigree && b.Rank is >= 1 and <= MaxRank && b.Stars.Length == 5 && b.Stars.All(s => s is >= 1 and <= 4);

    /// <summary>A stat's cap: 40 × (pedigree + stars) − 20. Starter (P1, 2★) = 100, P9 4★ = 500.</summary>
    public static int StatCap(int pedigree, int stars) => 40 * (pedigree + stars) - 20;

    /// <summary>The lowest rank at which this bird reaches the rating, or null if rank 50 isn't enough.</summary>
    public static int? RankFor(int target, int pedigree, int stars)
    {
        for (var r = 1; r <= MaxRank; r++)
            if (Rating(pedigree, stars, r) >= target)
                return r;
        return null;
    }

    /// <summary>The fewest total stars a bird of this pedigree needs to reach the rating by rank 50, or null if 20 isn't enough.</summary>
    public static int? StarsFor(int target, int pedigree)
    {
        for (var s = 5; s <= 20; s++)
            if (Rating(pedigree, s, MaxRank) >= target)
                return s;
        return null;
    }

    /// <summary>A child's pedigree: the lower parent's plus one, capped at 9.</summary>
    public static int ChildPedigree(int a, int b) => Math.Min(MaxPedigree, Math.Min(a, b) + 1);

    /// <summary>Birds still to raise to rank 40 to get a pedigree 9 fledgling, retiring each with a same-grade covering permission.</summary>
    public static int BirdsToPedigree9(int currentPedigree) => Math.Max(0, MaxPedigree - currentPedigree);

    public static Sex Opposite(Sex s) => s == Sex.Male ? Sex.Female : Sex.Male;

    /// <summary>The plan: every achievement not yet done, the thing to do now first.</summary>
    public static List<Step> Plan(ChocoData d, Snapshot s, Bird? bird)
    {
        var steps = new List<Step>();
        bool Done(uint id) => s.AchievementDone(id) == true;

        // Unlock.
        if (!s.QuestDone(ChocoData.JockeyQuest))
        {
            var gs = s.QuestDone(ChocoData.GoldSaucerQuest) ? "" : $" First finish \"{d.QuestName(ChocoData.GoldSaucerQuest)}\" for Gold Saucer access.";
            steps.Add(new Step(StepKind.Now, $"Unlock chocobo racing: \"{d.QuestName(ChocoData.JockeyQuest)}\"",
                $"Level 15. Talk to the Race Chocobo Registrar in the Gold Saucer (X:6, Y:4).{gs}"));
        }
        else if (!s.QuestDone(ChocoData.RideQuest))
            steps.Add(new Step(StepKind.Now, $"Get your first chocobo: \"{d.QuestName(ChocoData.RideQuest)}\"", "Katering gives you a fledgling registration; register it with the Race Chocobo Trainer in Chocobo Square."));
        else if (!s.QuestDone(ChocoData.BreedingQuest))
            steps.Add(new Step(StepKind.Later, $"Unlock breeding: \"{d.QuestName(ChocoData.BreedingQuest)}\"", "From the Chocobokeep in Chocobo Square. Needed before your first covering; pick a Grade 2 special feed as the reward."));

        // Items in the bags that mean a step is waiting.
        foreach (var reg in d.Registrations.Values.Where(r => s.ItemCount(r.ItemId) > 0).OrderBy(r => r.Kind))
        {
            switch (reg.Kind)
            {
                case RegKind.Proof:
                    steps.Add(new Step(StepKind.Now, "Collect your fledgling from Katering", $"You hold a Proof of Covering. Katering (Bentbranch Meadows, Central Shroud X:20, Y:22) swaps it for the fledgling's registration {CoveringMinutes} minutes after the covering.", ChocoData.GoForthAndMultiply));
                    break;
                case RegKind.Fledgling:
                    steps.Add(new Step(StepKind.Now, $"Register your {reg.Name.Replace("Fledgling Chocobo Registration ", "")} fledgling",
                        $"You hold a {reg.Name}. Register it with the Race Chocobo Trainer in Chocobo Square when your current bird is retired (one bird races at a time).{(reg.Grade == MaxPedigree ? " A pedigree 9 fledgling earns Pedigree Champ when you get it." : "")}"));
                    break;
            }
        }
        var retired = d.Registrations.Values.Where(r => r.Kind == RegKind.Retired && s.ItemCount(r.ItemId) > 0).ToList();
        var permits = d.Registrations.Values.Where(r => r.Kind == RegKind.Permission && s.ItemCount(r.ItemId) > 0).ToList();
        var bestM = retired.Where(o => o.Sex == Sex.Male).OrderByDescending(o => o.Grade).FirstOrDefault();
        var bestF = retired.Where(o => o.Sex == Sex.Female).OrderByDescending(o => o.Grade).FirstOrDefault();
        if (bestM != null && bestF != null)
            steps.Add(Cover(d, $"your retired G{bestM.Grade} male with your retired G{bestF.Grade} female", bestM.Grade, bestF.Grade));
        else if ((bestM ?? bestF) is { } one)
        {
            var permit = permits.Where(o => o.Sex != one.Sex).OrderByDescending(o => o.Grade).FirstOrDefault();
            var partner = permit != null ? $"your {permit.Name}" : $"a Covering Permission G{one.Grade}-{(one.Sex == Sex.Male ? "F" : "M")} ({d.PermissionPrice[one.Grade]:N0} MGP, Tack & Feed Trader)";
            steps.Add(Cover(d, $"your retired G{one.Grade} {(one.Sex == Sex.Male ? "male" : "female")} with {partner}", one.Grade, permit?.Grade ?? one.Grade));
        }

        // The racing chocobo.
        if (bird == null)
        {
            if (s.QuestDone(ChocoData.RideQuest))
                steps.Add(new Step(StepKind.Now, "Show the plugin your racing chocobo", "Open the Chocobo page of the Gold Saucer window so the game loads it, or enter it on the My chocobo tab. With its pedigree, stars and rank the plan can say when to retire it and what its rating is."));
        }
        else
        {
            var rating = Rating(bird.Pedigree, bird.StarTotal, bird.Rank);
            var name = bird.Name.Length > 0 ? bird.Name : "your chocobo";
            if (!Done(ChocoData.PedigreeChamp) && bird.Pedigree < MaxPedigree)
            {
                var left = BirdsToPedigree9(bird.Pedigree);
                if (bird.Rank < RetireRank)
                    steps.Add(new Step(StepKind.Now, $"Race {name} to rank {RetireRank} ({RetireRank - bird.Rank} to go)",
                        $"Then retire it for a breeding registration. Pedigree {bird.Pedigree} now; {left} more {(left == 1 ? "bird" : "birds")} to raise to rank {RetireRank} for pedigree 9. Ranks 41–50 do nothing for breeding.", ChocoData.PedigreeChamp));
                else
                {
                    var g = bird.Pedigree;
                    var permit = d.Permission(g, Opposite(bird.Sex));
                    steps.Add(new Step(StepKind.Now, $"Retire {name} and cover it",
                        $"Race Chocobo Trainer → retire (choose which ability to pass down). Then buy {permit?.Name ?? "a covering permission"} ({d.PermissionPrice[g]:N0} MGP) and pay Katering {d.CoveringFee[g]:N0} gil. The fledgling is pedigree {g + 1}.", ChocoData.PedigreeChamp));
                }
            }
            if (!Done(ChocoData.TrainingDay))
            {
                var need = StarsFor(ChocoData.TrainingDayRating, bird.Pedigree);
                var rank = RankFor(ChocoData.TrainingDayRating, bird.Pedigree, bird.StarTotal);
                var detail = rating >= ChocoData.TrainingDayRating
                    ? $"{name} is already at rating {rating}, so you should have this one. Open the Achievements window to refresh the list."
                    : rank != null
                    ? $"{name} reaches 285 at rank {rank} (rating {rating} now at rank {bird.Rank})."
                    : bird.Pedigree < MaxPedigree
                        ? $"Needs a pedigree 9 bird with at least {StarsFor(ChocoData.TrainingDayRating, MaxPedigree)} stars; {name} peaks at {Rating(bird.Pedigree, bird.StarTotal, MaxRank)}."
                        : $"{name} has {bird.StarTotal} stars and needs {need}: it peaks at {Rating(bird.Pedigree, bird.StarTotal, MaxRank)}. Retire it at {RetireRank} and cover with a G9 permission to roll better stars (pedigree stays 9).";
                steps.Add(new Step(rank != null && bird.Rank < rank ? StepKind.Now : StepKind.Later, "Training Day: rating 285", detail, ChocoData.TrainingDay));
            }
            if (!Done(ChocoData.RideToTheChallenge))
            {
                var next = d.Challenge.FirstOrDefault(c => !ChallengeDone(d, s, c));
                if (next != null)
                {
                    var open = d.Challenge.Where(c => !ChallengeDone(d, s, c) && rating >= c.Rating).ToList();
                    var detail = open.Count > 0
                        ? $"Rating {rating} opens: {string.Join(", ", open.Select(c => c.Number))}. Course 15 needs {d.Challenge[^1].Rating}."
                        : $"Next is {next.Name}, rating {next.Rating} (you're at {rating}).";
                    steps.Add(new Step(open.Count > 0 ? StepKind.Now : StepKind.Later, "Chocobo Challenge", detail, ChocoData.RideToTheChallenge));
                }
            }
        }

        // Counts.
        foreach (var (chain, count, label) in new[] { (Chain.Races, s.Races, "races"), (Chain.Wins, s.Wins, "wins") })
        {
            var nextAch = d.Achievements.Where(a => a.Chain == chain && !Done(a.Id)).OrderBy(a => a.Target).FirstOrDefault();
            if (nextAch == null)
                continue;
            var have = count is { } c ? $"{c:N0} / {nextAch.Target:N0}" : $"? / {nextAch.Target:N0}";
            var tail = count is { } c2 ? $"{Math.Max(0, nextAch.Target - c2):N0} {(nextAch.Target - c2 == 1 ? label[..^1] : label)} to go" + (chain == Chain.Races ? $", about {HoursFor(nextAch.Target - c2)} at 3 minutes a race." : ".")
                : "Open the Achievements window or press Refresh counts to read the count.";
            steps.Add(new Step(StepKind.Later, $"{nextAch.Name}: {have} {label}", tail, nextAch.Id));
        }

        // Anything not covered above stays visible. Later race and win tiers wait for the tier before them.
        var covered = steps.Select(x => x.AchievementId).ToHashSet();
        foreach (var a in d.Achievements.Where(a => a.Chain == Chain.None && !Done(a.Id) && !covered.Contains(a.Id)))
            steps.Add(new Step(StepKind.Later, a.Name, a.Description, a.Id));
        foreach (var a in d.Achievements.Where(a => Done(a.Id)))
            steps.Add(new Step(StepKind.Done, a.Name, a.Reward, a.Id));
        return steps;
    }

    /// <summary>Done if the achievement is, the player ticked it, or (races 4, 6, 8, 10, 12) its manual unlock is set.</summary>
    public static bool ChallengeDone(ChocoData d, Snapshot s, ChallengeRace c) =>
        s.AchievementDone(ChocoData.RideToTheChallenge) == true || s.ChallengeTicked(c.Number) || c.UnlockLink != 0 && s.UnlockLink(c.UnlockLink) == true;

    private static Step Cover(ChocoData d, string what, int a, int b) =>
        new(StepKind.Now, "Cover " + what,
            $"Child: pedigree {ChildPedigree(a, b)}. Fee {d.CoveringFee[Math.Max(a, b)]:N0} gil to Katering, Bentbranch Meadows (X:20, Y:22). A retired registration lasts up to 10 coverings; cover again for better stars or the other sex.",
            ChocoData.GoForthAndMultiply);

    public static string HoursFor(int races) => races <= 0 ? "0 hours" : $"{Math.Max(1, (int)Math.Round(races * 3 / 60.0))} hours";
}
