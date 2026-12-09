namespace Lightspeed.MusicEditor;

/// <summary>What is said of the notes at a place: their names, the
/// chord they make as a jazz player names it or as a classical one
/// does, or nothing, the length alone, the sound being heard (Rory, 10
/// December 2026).</summary>
public enum ChordNaming
{
    Notes,
    Jazz,
    Classical,
    Off,

    /// <summary>As <see cref="Jazz"/> in fewer syllables: "C maj 7 inv 2".</summary>
    JazzShort,

    /// <summary>As <see cref="Classical"/> in fewer: "G dom 7th inv 3".</summary>
    ClassicalShort,
}

/// <summary>Names the chord a set of notes makes, from the notes
/// themselves: "C major 7, inversion 2", "A minor seventh, first
/// inversion", "C major over D".
///
/// Every note is tried as the root. What the others are above it, as
/// semitones within the octave, is looked up among the shapes; a shape
/// of four notes or more may be without its fifth, as players leave it
/// out. Of the roots that give a chord, the best is the one that
/// leaves no fifth out, then the one in the bass, then the plainer
/// shape; then the key has its say, for its tonic and for a dominant
/// chord on its dominant, a piece in A minor being likelier to mean
/// an E 7 of some kind than anything on G sharp; and how the notes are
/// spelled has its say, a third written as a fourth counting against
/// the root that would make it one. So C E G A over C is C 6 and
/// over A is A minor 7, a diminished seventh or an augmented triad is
/// named for its bass, and C F G is C sus 4 where F G C is F sus 2.
/// Where the notes make no chord but those above the bass do, it is
/// that chord over the bass: a slash chord.
///
/// The root is named as its note is spelled. The two conventions
/// differ in the words ("7" and "dominant seventh", "minor 7 flat 5"
/// and "half diminished seventh"), in how an inversion is said, and in
/// that a classical player has no sixth chords: C E G A is A minor
/// seventh in first inversion however it lies.</summary>
public static class Chords
{
    /// <param name="Tones">Semitones above the root, in the order the
    /// chord is stacked, which is the order its inversions count in.</param>
    /// <param name="Classical">Null where a classical player has no such chord.</param>
    /// <param name="Rank">How far from plain: the plainer shape is
    /// preferred where two fit.</param>
    private sealed record Shape(int[] Tones, string Jazz, string? Classical, double Rank);

    private static readonly Shape[] Shapes =
    {
        new(new[] { 0, 4, 7 }, "major", "major", 0),
        new(new[] { 0, 3, 7 }, "minor", "minor", 0),
        new(new[] { 0, 3, 6 }, "diminished", "diminished", 0),
        new(new[] { 0, 4, 8 }, "augmented", "augmented", 0.5),
        new(new[] { 0, 4, 7, 11 }, "major 7", "major seventh", 0),
        new(new[] { 0, 4, 7, 10 }, "7", "dominant seventh", 0),
        new(new[] { 0, 3, 7, 10 }, "minor 7", "minor seventh", 0),
        new(new[] { 0, 3, 6, 10 }, "minor 7 flat 5", "half diminished seventh", 0),
        new(new[] { 0, 3, 6, 9 }, "diminished 7", "diminished seventh", 0),
        new(new[] { 0, 3, 7, 11 }, "minor major 7", "minor major seventh", 0.5),
        new(new[] { 0, 4, 8, 10 }, "7 sharp 5", "augmented seventh", 1),
        new(new[] { 0, 4, 8, 11 }, "major 7 sharp 5", "augmented major seventh", 1),
        new(new[] { 0, 4, 6, 10 }, "7 flat 5", "dominant seventh, flat fifth", 1.5),
        new(new[] { 0, 4, 7, 9 }, "6", null, 1),
        new(new[] { 0, 3, 7, 9 }, "minor 6", null, 1),
        new(new[] { 0, 2, 7 }, "sus 2", "suspended second", 1),
        new(new[] { 0, 5, 7 }, "sus 4", "suspended fourth", 1),
        new(new[] { 0, 5, 7, 10 }, "7 sus 4", "dominant seventh, suspended fourth", 1),
        new(new[] { 0, 4, 7, 2 }, "add 9", "major, added ninth", 1.5),
        new(new[] { 0, 3, 7, 2 }, "minor add 9", "minor, added ninth", 1.5),
        new(new[] { 0, 4, 7, 10, 2 }, "9", "dominant ninth", 1),
        new(new[] { 0, 4, 7, 11, 2 }, "major 9", "major ninth", 1),
        new(new[] { 0, 3, 7, 10, 2 }, "minor 9", "minor ninth", 1),
        new(new[] { 0, 4, 7, 9, 2 }, "6 9", null, 1.5),
        new(new[] { 0, 4, 7, 10, 1 }, "7 flat 9", "dominant seventh, flat ninth", 1.5),
        new(new[] { 0, 4, 7, 10, 3 }, "7 sharp 9", "dominant seventh, sharp ninth", 1.5),
        new(new[] { 0, 4, 7, 10, 6 }, "7 sharp 11", "dominant seventh, sharp eleventh", 1.5),
        new(new[] { 0, 4, 7, 11, 6 }, "major 7 sharp 11", "major seventh, sharp eleventh", 1.5),
        new(new[] { 0, 5, 7, 10, 2 }, "9 sus 4", "dominant ninth, suspended fourth", 1.5),
        new(new[] { 0, 3, 7, 10, 5 }, "minor 11", "minor eleventh", 1.5),
        new(new[] { 0, 3, 7, 10, 2, 5 }, "minor 11", "minor eleventh", 1.5),
        new(new[] { 0, 4, 7, 10, 9 }, "13", "dominant thirteenth", 1.5),
        new(new[] { 0, 4, 7, 10, 2, 9 }, "13", "dominant thirteenth", 1.5),
        new(new[] { 0, 4, 7, 11, 9 }, "major 13", "major thirteenth", 1.5),
        new(new[] { 0, 4, 7, 11, 2, 9 }, "major 13", "major thirteenth", 1.5),
        new(new[] { 0, 3, 7, 11, 2 }, "minor major 9", "minor major ninth", 1.5),
        new(new[] { 0, 3, 7, 9, 2 }, "minor 6 9", null, 1.5),
        new(new[] { 0, 3, 6, 10, 2 }, "minor 9 flat 5", "half diminished ninth", 1.5),
        new(new[] { 0, 3, 7, 10, 2, 9 }, "minor 13", "minor thirteenth", 1.5),
        new(new[] { 0, 4, 7, 10, 2, 5 }, "11", "dominant eleventh", 1.5),
        new(new[] { 0, 5, 7, 10, 2, 9 }, "13 sus 4", "dominant thirteenth, suspended fourth", 1.5),
        new(new[] { 0, 4, 7, 11, 2, 6 }, "major 9 sharp 11", "major ninth, sharp eleventh", 2),
        new(new[] { 0, 4, 7, 10, 2, 6 }, "9 sharp 11", "dominant ninth, sharp eleventh", 2),
        // The altered dominants: a fifth or a ninth, or both, moved a semitone.
        new(new[] { 0, 4, 8, 10, 2 }, "9 sharp 5", "dominant ninth, sharp fifth", 2),
        new(new[] { 0, 4, 8, 10, 1 }, "7 sharp 5 flat 9", "dominant seventh, sharp fifth, flat ninth", 2),
        new(new[] { 0, 4, 8, 10, 3 }, "7 sharp 5 sharp 9", "dominant seventh, sharp fifth, sharp ninth", 2),
        new(new[] { 0, 4, 6, 10, 1 }, "7 flat 5 flat 9", "dominant seventh, flat fifth, flat ninth", 2),
        new(new[] { 0, 4, 6, 10, 3 }, "7 flat 5 sharp 9", "dominant seventh, flat fifth, sharp ninth", 2),
        new(new[] { 0, 4, 7, 10, 1, 6 }, "7 flat 9 sharp 11", "dominant seventh, flat ninth, sharp eleventh", 2),
        new(new[] { 0, 4, 7, 10, 3, 6 }, "7 sharp 9 sharp 11", "dominant seventh, sharp ninth, sharp eleventh", 2),
        new(new[] { 0, 4, 7, 10, 1, 8 }, "7 flat 9 flat 13", "dominant seventh, flat ninth, flat thirteenth", 2),
        new(new[] { 0, 4, 7, 10, 3, 8 }, "7 sharp 9 flat 13", "dominant seventh, sharp ninth, flat thirteenth", 2),
        new(new[] { 0, 4, 7, 10, 1, 9 }, "13 flat 9", "dominant thirteenth, flat ninth", 2),
        new(new[] { 0, 4, 7, 10, 8 }, "7 flat 13", "dominant seventh, flat thirteenth", 2),
    };

    private static readonly string[] Ordinals = { "", "first", "second", "third", "fourth", "fifth", "sixth" };

    /// <summary>One way of hearing a set of notes as a chord.</summary>
    /// <param name="Id">What a project keeps a choice of it by.</param>
    /// <param name="Score">How unlikely: the least is the best guess.</param>
    public sealed record Reading(string Id, string Name, double Score, Pitch Root, int[] Tones, Pitch? Over);

    /// <summary>What a project keeps a choice of reading under: the notes
    /// as keys within the octave, the bass first, however they are
    /// spelled or spread.</summary>
    public static string Signature(IReadOnlyList<Pitch> notes) =>
        $"{Class(notes.OrderBy(n => n.Midi).First())}:{string.Join(",", notes.Select(Class).Distinct().OrderBy(c => c))}";

    /// <summary>The chord's name, or null where the notes make none that
    /// is known, or are fewer than three different ones: the reading
    /// the project has chosen for such notes, or the likeliest.</summary>
    /// <param name="notes">The notes, in any order.</param>
    /// <param name="key">The key they are written in.</param>
    /// <param name="chosen">The project's choices, by <see cref="Signature"/>.</param>
    public static string? Name(IReadOnlyList<Pitch> notes, ChordNaming style, KeySig key,
        IReadOnlyDictionary<string, string>? chosen = null)
    {
        if (style is ChordNaming.Notes or ChordNaming.Off)
            return null;
        var readings = Readings(notes, style, key);
        if (readings.Count == 0)
            return null;
        return chosen is not null && chosen.TryGetValue(Signature(notes), out var id)
            && readings.FirstOrDefault(r => r.Id == id) is { } kept ? kept.Name : readings[0].Name;
    }

    /// <summary>Every way the notes can be heard as a chord, the
    /// likeliest first: each root that makes one, by either of its
    /// names where it has two, and each chord the notes above the bass
    /// make over it.</summary>
    public static List<Reading> Readings(IReadOnlyList<Pitch> notes, ChordNaming style, KeySig key)
    {
        var brief = style is ChordNaming.JazzShort or ChordNaming.ClassicalShort;
        style = style is ChordNaming.Classical or ChordNaming.ClassicalShort ? ChordNaming.Classical : ChordNaming.Jazz;
        if (notes.Count < 3)
            return new List<Reading>();
        var low = notes.OrderBy(n => n.Midi).ToList();
        var bass = low[0];
        var all = Whole(low, style, key);
        // A slash chord: the chord above a bass that is no note of it, which
        // counts for less than the notes being one chord: G B D over A is G
        // major over A before it is an A 9 sus 4 with no E, and after an A 9
        // sus 4 with one.
        var above = low.Skip(1).Where(n => Class(n) != Class(bass)).ToList();
        all.AddRange(Whole(above, style, key).Select(r => r with
        {
            Id = r.Id + "/",
            Name = $"{r.Name} over {Words.PitchName(bass, octave: false)}",
            Score = r.Score + 3,
            Over = bass,
        }));
        return all.OrderBy(r => r.Score).GroupBy(r => r.Name).Select(g => g.First())
            .Select(r => brief ? r with { Name = Brief(r.Name) } : r).ToList();
    }

    /// <summary>The notes spelled as a reading has them: each named for
    /// what it is in the chord, a third two letters above the root and a
    /// seventh six, so that G sharp, C, D sharp read as A flat major is
    /// A flat, C, E flat. A slash chord's bass keeps its name. A note
    /// that would need more than a double sharp or flat is left.</summary>
    public static List<Pitch> Spelled(IReadOnlyList<Pitch> notes, Reading reading) =>
        notes.Select(note =>
        {
            if (reading.Over is { } over && Class(note) == Class(over))
                return note;
            var letters = Letters((Class(note) - Class(reading.Root) + 12) % 12, reading.Tones)[0];
            var step = (reading.Root.Step + letters) % 7;
            var octave = (int)Math.Round((note.Midi - Pitch.Semitones[step]) / 12.0) - 1;
            var alter = note.Midi - ((octave + 1) * 12 + Pitch.Semitones[step]);
            return alter is >= -2 and <= 2 ? new Pitch(step, alter, octave) : note;
        }).ToList();

    private static int Class(Pitch pitch) => ((pitch.Midi % 12) + 12) % 12;

    /// <summary>How many letters above the root a note of a chord is
    /// written, by how many semitones above it is: the first is how it
    /// is spelled, and any is taken for rightly spelled. A sharp ninth
    /// is as often written as a minor third, and a flat thirteenth as a
    /// sharp fifth.</summary>
    private static int[] Letters(int above, int[] tones) => above switch
    {
        0 => new[] { 0 },
        1 or 2 => new[] { 1 },
        3 => tones.Contains(4) ? new[] { 1, 2 } : new[] { 2 },
        4 => new[] { 2 },
        5 => new[] { 3 },
        6 => tones.Contains(7) ? new[] { 3, 4 } : new[] { 4, 3 },
        7 => new[] { 4 },
        8 => tones.Contains(7) ? new[] { 5, 4 } : new[] { 4, 5 },
        9 => tones.Contains(6) && !tones.Contains(10) && !tones.Contains(11) ? new[] { 6, 5 } : new[] { 5 },
        _ => new[] { 6 },
    };

    private static List<Reading> Whole(List<Pitch> low, ChordNaming style, KeySig key)
    {
        var found = new List<Reading>();
        var classes = low.Select(Class).Distinct().ToList();
        if (classes.Count < 3)
            return found;
        var bass = Class(low[0]);
        // The key's tonic, or both of the pair a signature alone says; its scale, with
        // the leading note a minor key raises; and the dominant of each tonic.
        var major = ((7 * key.Fifths % 12) + 12) % 12;
        var tonics = key.Paired ? new[] { major, (major + 9) % 12 } : new[] { key.Minor ? (major + 9) % 12 : major };
        var inKey = new[] { 0, 2, 4, 5, 7, 9, 11 }.Select(step => (major + step) % 12).ToHashSet();
        if (key.Minor || key.Paired)
            inKey.Add((major + 8) % 12);
        foreach (var spelled in low.GroupBy(Class).Select(g => g.First()))
        {
            var rootClass = Class(spelled);
            var above = classes.Select(c => (c - rootClass + 12) % 12).ToHashSet();
            // A black key has two names: the one it is written by, and the other.
            var roots = new List<(Pitch Pitch, double Cost)> { (spelled, 0) };
            if (spelled.Alter != 0 && Other(spelled) is { } other)
                roots.Add((other, 0.5));
            foreach (var shape in Shapes)
            {
                if (style == ChordNaming.Classical && shape.Classical is null)
                    continue;
                var whole = above.SetEquals(shape.Tones);
                var fifthless = !whole && shape.Tones.Length >= 4 && shape.Tones.Contains(7)
                    && above.SetEquals(shape.Tones.Where(t => t != 7));
                if (!whole && !fifthless)
                    continue;
                // An inversion has a note of the chord proper in the bass: its third,
                // fifth, or seventh. A ninth or more there is a bass of its own.
                var proper = shape.Jazz.Contains("add") ? 3 : Math.Min(4, shape.Tones.Length);
                var inversion = Array.IndexOf(shape.Tones, (bass - rootClass + 12) % 12);
                if (inversion >= proper)
                    continue;
                var dominant = shape.Tones.Contains(4) && shape.Tones.Contains(10);
                var score = (fifthless ? 4 : 0) + (rootClass == bass ? 0 : 2) + shape.Rank
                    + (tonics.Contains(rootClass) ? -0.75
                        : dominant && tonics.Any(t => (t + 7) % 12 == rootClass) ? -0.75
                        : inKey.Contains(rootClass) ? 0 : 0.25);
                foreach (var (root, cost) in roots)
                {
                    // Each note written as something other than what it is in this chord counts against it.
                    var misspelled = low.Count(n => !Letters((Class(n) - rootClass + 12) % 12, shape.Tones)
                        .Contains((n.Step - root.Step + 7) % 7));
                    var name = $"{Words.PitchName(root, octave: false)} {(style == ChordNaming.Jazz ? shape.Jazz : shape.Classical)}";
                    if (inversion > 0)
                        name = style == ChordNaming.Jazz ? $"{name}, inversion {inversion}"
                            : $"{name}, {Ordinals[Math.Min(inversion, Ordinals.Length - 1)]} inversion";
                    found.Add(new Reading($"{root.Step}{root.Alter:+0;-0;0}|{shape.Jazz}", name, score + cost + 0.4 * misspelled,
                        root, shape.Tones, null));
                }
            }
        }
        return found;
    }

    /// <summary>A black key's other name: C sharp for D flat.</summary>
    private static Pitch? Other(Pitch pitch)
    {
        var step = (pitch.Step + (pitch.Alter > 0 ? 1 : 6)) % 7;
        var octave = (int)Math.Round((pitch.Midi - Pitch.Semitones[step]) / 12.0) - 1;
        var alter = pitch.Midi - ((octave + 1) * 12 + Pitch.Semitones[step]);
        return alter is 1 or -1 ? new Pitch(step, alter, octave) : null;
    }

    /// <summary>A chord's name in fewer syllables, as it is written more
    /// than as it is said (Rory, 10 December 2026: "c maj 7 inv2"): maj,
    /// min, dim, aug, dom, sus, add, a number for a seventh or a ninth,
    /// and "inv 2" for an inversion either way. A note's own name is as
    /// it was.</summary>
    private static string Brief(string name)
    {
        for (var i = 1; i < Ordinals.Length; i++)
            name = name.Replace($", {Ordinals[i]} inversion", $" inv {i}");
        name = name.Replace(", inversion ", " inv ");
        foreach (var (word, brief) in new[]
                 {
                     ("major", "maj"), ("minor", "min"), ("half diminished", "half dim"), ("diminished", "dim"),
                     ("augmented", "aug"), ("dominant", "dom"), ("suspended", "sus"), ("added", "add"),
                     ("thirteenth", "13th"), ("eleventh", "11th"), ("ninth", "9th"), ("seventh", "7th"),
                     ("fifth", "5th"), ("fourth", "4th"), ("second", "2nd"),
                 })
            name = name.Replace(word, brief);
        return name.Replace(",", "");
    }
}
