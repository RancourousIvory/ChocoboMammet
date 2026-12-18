using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using RancourousIvory.Theme;

namespace ChocoboMammet;

/// <summary>Plan, achievements, your chocobo, breeding, the Chocobo Challenge, abilities and raw checks.</summary>
public sealed class MainWindow : ThemedWindow
{
    private static readonly Vector4 Green = MammetTheme.Good;
    private static readonly Vector4 Amber = MammetTheme.Warn;
    private static readonly Vector4 Grey = MammetTheme.Muted;
    private static readonly Vector4 Yellow = MammetTheme.Accent;

    private readonly Plugin plugin;

    public MainWindow(Plugin plugin) : base("Chocobo Mammet###ChocoboMammetMain")
    {
        this.plugin = plugin;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(500, 320), MaximumSize = new Vector2(2000, 2000) };
        Size = new Vector2(680, 720);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    private ChocoData D => plugin.Data;
    private Snapshot S => plugin.State.Snapshot;

    public override void Draw()
    {
        if (!plugin.State.Valid)
        {
            ImGui.TextColored(Grey, "Log in to a character.");
            return;
        }
        if (Plugin.WrongLanguage)
            ImGui.TextColored(Amber, "Chocobo Mammet only works on an English game client for now.");
        if (!D.Usable)
        {
            ImGui.TextColored(Amber, "Game data didn't match what this plugin expects (after a patch?):");
            foreach (var p in D.Problems)
                ImGui.BulletText(p);
            return;
        }
        DrawHeader();
        if (!ImGui.BeginTabBar("tabs"))
            return;
        Tab("Plan", DrawPlan);
        Tab("Achievements", DrawAchievements);
        Tab("My chocobo", DrawChocobo);
        Tab("Breeding", DrawBreeding);
        Tab("Challenge", DrawChallenge);
        Tab("Abilities", DrawAbilities);
        if (plugin.Config.ShowChecks)
            Tab("Checks", DrawChecks);
        ImGui.EndTabBar();
    }

    private static void Tab(string name, Action draw)
    {
        if (!ImGui.BeginTabItem(name))
            return;
        ImGui.BeginChild("##" + name);
        try
        {
            draw();
        }
        finally
        {
            ImGui.EndChild();
            ImGui.EndTabItem();
        }
    }

    private void DrawHeader()
    {
        var known = D.Achievements.Where(a => S.AchievementDone(a.Id) == true).ToList();
        var anyKnown = D.Achievements.Any(a => S.AchievementDone(a.Id) != null);
        ImGui.TextColored(Yellow, anyKnown ? $"{known.Count}/12 achievements, {known.Sum(a => a.Points)}/75 points" : "Achievements not read yet");
        ImGui.SameLine();
        ImGui.TextColored(Grey, $"  Races {S.Races?.ToString("N0") ?? "?"}  ·  Wins {S.Wins?.ToString("N0") ?? "?"}  ·  {S.Mgp:N0} MGP");
        var wait = plugin.RefreshWait;
        ImGui.BeginDisabled(wait > 0);
        if (ImGui.Button(wait > 0 ? $"Refresh counts ({wait})###refresh" : "Refresh counts###refresh"))
            plugin.Refresh();
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Asks the server for your race and win counts, and for your achievement list if the game\nhasn't loaded it yet. These are the requests the Achievements window makes.");
        ImGui.SameLine();
        var c = plugin.Config;
        var changed = ImGui.Checkbox("Refresh automatically", ref c.AskServer);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Does the same as the button by itself: after each race, and when this window opens if the counts are over\n10 minutes old. Off, the plugin never asks the server for anything unless you press the button.");
        ImGui.SameLine();
        changed |= ImGui.Checkbox("Counts in server info bar", ref c.ShowServerInfoBar);
        if (changed)
        {
            Save();
            plugin.UpdateServerInfoBar();
        }
        if (!anyKnown)
            ImGui.TextColored(Amber, "Press Refresh counts or open the game's Achievements window once so the plugin can see which racing achievements you have.");
    }

    private void DrawPlan()
    {
        var c = plugin.Config;
        if (ImGui.Checkbox("Hide finished", ref c.HideDone))
            Save();
        foreach (var kind in new[] { StepKind.Now, StepKind.Later, StepKind.Done })
        {
            var steps = plugin.Steps.Where(s => s.Kind == kind).ToList();
            if (steps.Count == 0 || kind == StepKind.Done && c.HideDone)
                continue;
            var label = kind switch { StepKind.Now => "Do now", StepKind.Later => "Coming up", _ => "Done" };
            if (!ImGui.CollapsingHeader($"{label} ({steps.Count})###{kind}", kind == StepKind.Done ? ImGuiTreeNodeFlags.None : ImGuiTreeNodeFlags.DefaultOpen))
                continue;
            foreach (var s in steps)
            {
                ImGui.TextColored(kind switch { StepKind.Now => Amber, StepKind.Done => Green, _ => Yellow }, kind == StepKind.Done ? "[done]" : "•");
                ImGui.SameLine();
                ImGui.TextWrapped(s.Title);
                if (s.Detail.Length > 0)
                {
                    ImGui.Indent();
                    ImGui.PushStyleColor(ImGuiCol.Text, Grey);
                    ImGui.TextWrapped(s.Detail);
                    ImGui.PopStyleColor();
                    ImGui.Unindent();
                }
                ImGui.Spacing();
            }
        }
    }

    private void DrawAchievements()
    {
        if (!ImGui.BeginTable("ach", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp))
            return;
        ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 50);
        ImGui.TableSetupColumn("Achievement");
        ImGui.TableSetupColumn("Progress", ImGuiTableColumnFlags.WidthFixed, 110);
        ImGui.TableSetupColumn("Reward");
        ImGui.TableHeadersRow();
        foreach (var a in D.Achievements)
        {
            var done = S.AchievementDone(a.Id);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextColored(done == true ? Green : done == false ? Amber : Grey, done == true ? "done" : done == false ? "to do" : "?");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{a.Name} ({a.Points})");
            ImGui.PushStyleColor(ImGuiCol.Text, Grey);
            ImGui.TextWrapped(a.Description);
            ImGui.PopStyleColor();
            ImGui.TableNextColumn();
            var count = a.Chain == Chain.Races ? S.Races : a.Chain == Chain.Wins ? S.Wins : null;
            if (done == true) ImGui.TextUnformatted("");
            else if (count is { } n)
            {
                ImGui.ProgressBar(Math.Clamp(n / (float)a.Target, 0, 1), new Vector2(100, 0), $"{n:N0}/{a.Target:N0}");
            }
            ImGui.TableNextColumn();
            ImGui.TextWrapped(a.Reward);
        }
        ImGui.EndTable();
        if (S.CountsSeenUtc is { } t)
            ImGui.TextColored(Grey, $"Counts read {t.ToLocalTime():ddd HH:mm}. Last progress received: {plugin.LastProgress}.");
        ImGui.TextColored(Grey, "How I Learned to Stop Worrying and Love the Saucer (title High Roller) also needs Winningest Jockey, plus six other Gold Saucer achievements.");
    }

    private void DrawChocobo()
    {
        var mem = plugin.Character;
        if (mem.Bird == null)
        {
            ImGui.TextWrapped("Open the Chocobo page of the Gold Saucer window in game, and the plugin reads your racing chocobo from there. Or enter it by hand.");
            if (ImGui.Button("Enter it by hand"))
            {
                mem.Bird = new Bird();
                Save();
            }
            return;
        }
        var b = mem.Bird;
        ImGui.TextColored(Grey, mem.BirdSeenUtc is { } seen
            ? $"Last read from the game {seen.ToLocalTime():ddd d MMM HH:mm}. Open the Gold Saucer window's Chocobo page to update it."
            : "Entered by hand. Open the Gold Saucer window's Chocobo page to read it from the game.");
        var changed = false;
        ImGui.SetNextItemWidth(220);
        changed |= ImGui.InputText("Name", ref b.Name, 40);
        var sex = (int)b.Sex;
        ImGui.SetNextItemWidth(220);
        if (ImGui.Combo("Sex", ref sex, "Male\0Female\0"))
        {
            b.Sex = (Sex)sex;
            changed = true;
        }
        ImGui.SetNextItemWidth(220);
        changed |= ImGui.SliderInt("Pedigree", ref b.Pedigree, 1, 9);
        ImGui.SetNextItemWidth(220);
        changed |= ImGui.SliderInt("Rank", ref b.Rank, 1, 50);
        for (var i = 0; i < 5; i++)
        {
            ImGui.SetNextItemWidth(220);
            changed |= ImGui.SliderInt($"{D.StatNames[i]} stars", ref b.Stars[i], 1, 4);
        }
        changed |= AbilityCombo("Learned ability", ref b.LearnedAbility);
        changed |= AbilityCombo("Hereditary ability", ref b.HereditaryAbility);
        if (changed)
            Save();

        ImGui.Separator();
        var rating = Rules.Rating(b.Pedigree, b.StarTotal, b.Rank);
        var peak = Rules.Rating(b.Pedigree, b.StarTotal, Rules.MaxRank);
        ImGui.TextColored(Yellow, $"Rating {rating}  ·  class {D.ClassFor(rating).Name}  ·  peaks at {peak} at rank 50");
        ImGui.TextUnformatted("Stat caps: " + string.Join(", ", Enumerable.Range(0, 5).Select(i => $"{D.StatNames[i]} {Rules.StatCap(b.Pedigree, b.Stars[i])}")));
        Readiness("Training Day (285)", ChocoData.TrainingDayRating, b);
        Readiness("Challenge race 15 (271)", D.Challenge[^1].Rating, b);
        ImGui.Spacing();
        var feeds = Rules.MaxRank - b.Rank;
        ImGui.TextWrapped($"Feeds: one per rank-up, so {feeds} more by rank 50. Grade 3 for all of them: {feeds * D.Grade3FeedPrice:N0} MGP (you have {S.Mgp:N0}). " +
                          "Stats don't pass to children and don't change the rating, so feed your final racer, not birds you'll retire at 40.");
        if (b.Rank >= Rules.RetireRank && b.Pedigree < Rules.MaxPedigree)
            ImGui.TextColored(Amber, "Rank 40: ready to retire and cover (see Plan).");
        if (ImGui.Button("New chocobo (replace)") && ImGui.GetIO().KeyCtrl)
        {
            mem.Bird = new Bird { Pedigree = Math.Min(9, b.Pedigree + 1) };
            mem.BirdSeenUtc = null;
            Save();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Hold Ctrl and click to clear this entry and start a new one, after registering\na fledgling (pedigree one higher than this one).");
    }

    private void Readiness(string what, int target, Bird b)
    {
        var rank = Rules.RankFor(target, b.Pedigree, b.StarTotal);
        if (Rules.Rating(b.Pedigree, b.StarTotal, b.Rank) >= target)
            ImGui.TextColored(Green, $"{what}: reached");
        else if (rank != null)
            ImGui.TextColored(Yellow, $"{what}: at rank {rank}");
        else
        {
            var stars = Rules.StarsFor(target, b.Pedigree);
            ImGui.TextColored(Amber, stars != null ? $"{what}: needs {stars}+ stars at pedigree {b.Pedigree} (has {b.StarTotal})"
                : $"{what}: needs pedigree 9 with {Rules.StarsFor(target, 9)}+ stars");
        }
    }

    private bool AbilityCombo(string label, ref uint id)
    {
        var current = id;
        var name = D.Abilities.FirstOrDefault(a => a.Id == current)?.Name ?? "none";
        var changed = false;
        ImGui.SetNextItemWidth(220);
        if (ImGui.BeginCombo(label, name))
        {
            if (ImGui.Selectable("none", id == 0)) { id = 0; changed = true; }
            foreach (var a in D.Abilities)
                if (ImGui.Selectable(a.Name, a.Id == id)) { id = a.Id; changed = true; }
            ImGui.EndCombo();
        }
        return changed;
    }

    private void DrawBreeding()
    {
        var held = D.Registrations.Values.Where(r => S.ItemCount(r.ItemId) > 0).OrderBy(r => r.Kind).ThenBy(r => r.Grade).ToList();
        ImGui.TextColored(Yellow, "In your bags");
        if (held.Count == 0)
            ImGui.TextColored(Grey, "No registrations, permissions or proofs of covering (bags and opened saddlebag).");
        foreach (var r in held)
            ImGui.BulletText(S.ItemCount(r.ItemId) > 1 ? $"{r.Name} ×{S.ItemCount(r.ItemId)}" : r.Name);
        ImGui.Spacing();
        ImGui.TextWrapped("Fastest path: retire each bird at rank 40 and cover it with a covering permission of the same grade and the other sex. " +
                          "The child is one grade higher, so the starter plus 7 more birds gets a pedigree 9 fledgling. Two retired birds of your own work too, and let you pick for stars.");
        if (ImGui.BeginTable("ladder", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH))
        {
            ImGui.TableSetupColumn("Grade");
            ImGui.TableSetupColumn("Permission (MGP)");
            ImGui.TableSetupColumn("Covering fee (gil)");
            ImGui.TableSetupColumn("Child");
            ImGui.TableHeadersRow();
            for (var g = 1; g <= 9; g++)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn(); ImGui.TextUnformatted($"G{g}");
                ImGui.TableNextColumn(); ImGui.TextUnformatted($"{D.PermissionPrice[g]:N0}");
                ImGui.TableNextColumn(); ImGui.TextUnformatted($"{D.CoveringFee[g]:N0}");
                ImGui.TableNextColumn(); ImGui.TextUnformatted($"pedigree {Rules.ChildPedigree(g, g)}");
            }
            ImGui.EndTable();
        }
        ImGui.Spacing();
        ImGui.TextColored(Yellow, "What a child inherits");
        ImGui.BulletText("Pedigree: the lower parent's + 1, up to 9.");
        ImGui.BulletText("Stars: per stat, from the parents' genes at random. Both parents 4 stars in a stat is the only guarantee of 4 there.");
        ImGui.BulletText("Hereditary ability: 50% from each parent (chosen when you retire).");
        ImGui.BulletText("Colour 50/50 from the parents; sex and weather preference are random.");
        ImGui.BulletText($"Katering, Bentbranch Meadows (X:20, Y:22). {Rules.CoveringMinutes} minutes per covering; a retired registration lasts 10 coverings.");
        ImGui.BulletText("A Proof of Covering is unique per container: bags, saddlebag and each retainer can each hold one, so several coverings can run at once.");
    }

    private void DrawChallenge()
    {
        var mem = plugin.Character;
        var b = mem.Bird;
        var rating = b == null ? (int?)null : Rules.Rating(b.Pedigree, b.StarTotal, b.Rank);
        ImGui.TextWrapped($"Solo races from the Race Chocobo Registrar. Beat every special opponent to clear; MGP on the first clear only. All 15 give Ride to the Challenge I and the Race Barding.{(rating != null ? $" Your rating: {rating}." : "")}");
        if (!ImGui.BeginTable("challenge", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp))
            return;
        ImGui.TableSetupColumn("Cleared", ImGuiTableColumnFlags.WidthFixed, 60);
        ImGui.TableSetupColumn("Race");
        ImGui.TableSetupColumn("Rating", ImGuiTableColumnFlags.WidthFixed, 60);
        ImGui.TableSetupColumn("Unlocks manuals");
        ImGui.TableHeadersRow();
        foreach (var c in D.Challenge)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            var auto = S.AchievementDone(ChocoData.RideToTheChallenge) == true || c.UnlockLink != 0 && S.UnlockLink(c.UnlockLink) == true;
            var tick = auto || mem.ChallengeCleared.Contains(c.Number);
            if (auto)
                ImGui.TextColored(Green, "yes");
            else if (ImGui.Checkbox($"##c{c.Number}", ref tick))
            {
                if (tick) mem.ChallengeCleared.Add(c.Number); else mem.ChallengeCleared.Remove(c.Number);
                Save();
            }
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(c.Name);
            ImGui.TableNextColumn();
            ImGui.TextColored(rating >= c.Rating ? Green : Grey, c.Rating.ToString());
            ImGui.TableNextColumn();
            ImGui.TextWrapped(D.ManualsFromRace.TryGetValue(c.Number, out var manuals) ? manuals : "");
        }
        ImGui.EndTable();
        ImGui.TextColored(Grey, "Races 4, 6, 8, 10 and 12 are ticked automatically from the manuals they unlock; tick the rest yourself.");
    }

    private void DrawAbilities()
    {
        ImGui.TextWrapped("One learned ability (random at rank 10, or a manual after Lethe Water, 10 MGP) and one hereditary. Actives fire once per race; passives are always on.");
        if (!ImGui.BeginTable("abil", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.ScrollY))
            return;
        ImGui.TableSetupColumn("Ability", ImGuiTableColumnFlags.WidthFixed, 160);
        ImGui.TableSetupColumn("Type", ImGuiTableColumnFlags.WidthFixed, 60);
        ImGui.TableSetupColumn("Effect");
        ImGui.TableSetupColumn("Manual", ImGuiTableColumnFlags.WidthFixed, 150);
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableHeadersRow();
        foreach (var a in D.Abilities)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ImGui.TextUnformatted(a.Name);
            ImGui.TableNextColumn(); ImGui.TextUnformatted(a.Active ? "active" : "passive");
            ImGui.TableNextColumn(); ImGui.TextWrapped(a.Description);
            ImGui.TableNextColumn();
            if (D.ManualFor.TryGetValue(a.Id, out var m))
                ImGui.TextUnformatted($"{m.Manual.Cost:N0} MGP" + (m.Race != 0 ? $", after race {m.Race}" : ""));
            else
                ImGui.TextColored(Grey, "no manual");
        }
        ImGui.EndTable();
    }

    private void DrawChecks()
    {
        ImGui.TextWrapped("Raw readings, to check the plugin reads the game right. Nothing here is sent anywhere.");
        ImGui.BulletText($"Achievement list loaded this session: {Plugin.UnlockState.IsAchievementListLoaded}; remembered: {plugin.Character.AchievementsKnown}");
        ImGui.BulletText($"Races {S.Races?.ToString() ?? "?"}, wins {S.Wins?.ToString() ?? "?"}; last progress: {plugin.LastProgress}");
        ImGui.BulletText($"Quests: " + string.Join(", ", new[] { ChocoData.GoldSaucerQuest, ChocoData.JockeyQuest, ChocoData.RideQuest, ChocoData.BreedingQuest }.Select(q => $"{D.QuestName(q)} {(S.QuestDone(q) ? "done" : "not done")}")));
        ImGui.BulletText($"MGP {S.Mgp:N0}");
        ImGui.TextColored(Yellow, "Challenge unlock links (manual / clear?)");
        foreach (var c in D.Challenge)
            ImGui.BulletText($"{c.Number}: clear link {c.ClearLink} = {Fmt(S.UnlockLink(c.ClearLink))}" + (c.UnlockLink != 0 ? $", manual link {c.UnlockLink} = {Fmt(S.UnlockLink(c.UnlockLink))}" : ""));
        ImGui.TextColored(Yellow, "Racing chocobo");
        ImGui.BulletText(plugin.State.BirdStatus);
        if (plugin.State.GameBird is { } g)
            ImGui.BulletText($"{g.Name}, {g.Sex}, pedigree {g.Pedigree}, rank {g.Rank}, stars {string.Join("/", g.Stars)}, learned {AbilityName(g.LearnedAbility)}, hereditary {AbilityName(g.HereditaryAbility)}, our rating {Rules.Rating(g.Pedigree, g.StarTotal, g.Rank)}");
    }

    private string AbilityName(uint id) => D.Abilities.FirstOrDefault(a => a.Id == id)?.Name ?? "none";

    private static string Fmt(bool? b) => b == null ? "?" : b.Value ? "set" : "not set";

    /// <summary>Save soon, and rebuild the plan.</summary>
    private void Save()
    {
        Plugin.MarkDirty();
        plugin.Request();
    }
}
