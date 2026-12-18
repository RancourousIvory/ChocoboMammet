using System;
using System.Collections.Generic;

namespace ChocoboMammet;

/// <summary>What the plan needs to know about the character, as plain values: GameState fills it in game, the harness makes them up.</summary>
public sealed class Snapshot
{
    public Func<uint, bool> QuestDone { get; init; } = _ => false;

    /// <summary>True/false once the achievement list is known (this session or remembered), null if never seen.</summary>
    public Func<uint, bool?> AchievementDone { get; init; } = _ => null;

    /// <summary>Sanctioned races run and won, from the achievement progress counters; null if not known yet.</summary>
    public int? Races { get; init; }
    public int? Wins { get; init; }
    public DateTime? CountsSeenUtc { get; init; }

    /// <summary>Held count of an item in the bags, saddlebag (if opened) and the currency page.</summary>
    public Func<uint, int> ItemCount { get; init; } = _ => 0;

    public int Mgp { get; init; }

    /// <summary>Whether an unlock link is set (Chocobo Challenge clears that unlock manuals), null if not readable.</summary>
    public Func<uint, bool?> UnlockLink { get; init; } = _ => null;

    /// <summary>Chocobo Challenge races the player ticked by hand.</summary>
    public Func<int, bool> ChallengeTicked { get; init; } = _ => false;
}

/// <summary>The racing chocobo, read from the game once it has loaded it, or entered by hand.</summary>
[Serializable]
public sealed class Bird
{
    public string Name = "";
    public Sex Sex = Sex.Male;
    public int Pedigree = 1;
    public int Rank = 1;

    /// <summary>Stars per stat in RacingChocoboParam order: Maximum Speed, Acceleration, Endurance, Stamina, Cunning.</summary>
    public int[] Stars = [2, 2, 2, 2, 2];

    public uint LearnedAbility;
    public uint HereditaryAbility;
    public int StarTotal => Stars[0] + Stars[1] + Stars[2] + Stars[3] + Stars[4];

    public bool SameAs(Bird? o) => o != null && Name == o.Name && Sex == o.Sex && Pedigree == o.Pedigree && Rank == o.Rank
        && LearnedAbility == o.LearnedAbility && HereditaryAbility == o.HereditaryAbility && Stars.AsSpan().SequenceEqual(o.Stars);

    public Bird Copy() => new()
    {
        Name = Name, Sex = Sex, Pedigree = Pedigree, Rank = Rank, Stars = [.. Stars],
        LearnedAbility = LearnedAbility, HereditaryAbility = HereditaryAbility,
    };
}

/// <summary>Per-character state the plugin remembers between sessions.</summary>
[Serializable]
public sealed class CharacterData
{
    public Bird? Bird;

    /// <summary>When the bird was last read from the game, null if it was only ever entered by hand.</summary>
    public DateTime? BirdSeenUtc;

    public HashSet<uint> AchievementsDone = new();
    public bool AchievementsKnown;
    public int? Races;
    public int? Wins;
    public DateTime? CountsSeenUtc;

    /// <summary>Chocobo Challenge races ticked by hand (1..15).</summary>
    public HashSet<int> ChallengeCleared = new();
}
