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
/// shape, then a root that is in the key: so C E G A over C is C 6 and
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
    };

    private static readonly string[] Ordinals = { "", "first", "second", "third", "fourth", "fifth", "sixth" };

    /// <summary>The chord's name, or null where the notes make none that
    /// is known, or are fewer than three different ones.</summary>
    /// <param name="notes">The notes, in any order.</param>
    /// <param name="fifths">The key they are written in.</param>
    public static string? Name(IReadOnlyList<Pitch> notes, ChordNaming style, int fifths)
    {
        var brief = style is ChordNaming.JazzShort or ChordNaming.ClassicalShort;
        style = style switch
        {
            ChordNaming.JazzShort => ChordNaming.Jazz,
            ChordNaming.ClassicalShort => ChordNaming.Classical,
            _ => style,
        };
        if (style is not (ChordNaming.Jazz or ChordNaming.Classical) || notes.Count < 3)
            return null;
        return Full(notes, style, fifths) is { } full ? brief ? Brief(full) : full : null;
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

    private static string? Full(IReadOnlyList<Pitch> notes, ChordNaming style, int fifths)
    {
        var low = notes.OrderBy(n => n.Midi).ToList();
        var whole = Whole(low, style, fifths);
        // A slash chord: the chord above a bass that is no note of it. It is
        // that where the notes make nothing else, and where what else they make
        // has its fifth left out and the chord above the bass is whole: G B D
        // over A is G major over A before it is an A 9 sus 4 with no E.
        var bass = low[0];
        var above = low.Skip(1).Where(n => Class(n) != Class(bass)).ToList();
        var upper = Whole(above, style, fifths);
        if (upper is var (name, score) && (whole is null || score + 3 < whole.Value.Score))
            return $"{name} over {Words.PitchName(bass, octave: false)}";
        return whole?.Name;
    }

    private static int Class(Pitch pitch) => ((pitch.Midi % 12) + 12) % 12;

    private static (string Name, double Score)? Whole(List<Pitch> low, ChordNaming style, int fifths)
    {
        var classes = low.Select(Class).Distinct().ToList();
        if (classes.Count < 3)
            return null;
        var bass = Class(low[0]);
        var tonic = ((7 * fifths % 12) + 12) % 12;
        var inKey = new[] { 0, 2, 4, 5, 7, 9, 11 }.Select(step => (tonic + step) % 12).ToHashSet();
        (Pitch Root, Shape Shape, double Score)? best = null;
        foreach (var root in low.GroupBy(Class).Select(g => g.First()))
        {
            var above = classes.Select(c => (c - Class(root) + 12) % 12).ToHashSet();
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
                if (Array.IndexOf(shape.Tones, (bass - Class(root) + 12) % 12) >= proper)
                    continue;
                var score = (fifthless ? 4 : 0) + (Class(root) == bass ? 0 : 2) + shape.Rank
                    + (inKey.Contains(Class(root)) ? 0 : 0.25);
                if (best is null || score < best.Value.Score)
                    best = (root, shape, score);
            }
        }
        if (best is not var (named, found, points))
            return null;
        var name = $"{Words.PitchName(named, octave: false)} {(style == ChordNaming.Jazz ? found.Jazz : found.Classical)}";
        // Which of its notes is lowest: 1 for the third of a triad or a seventh, and so on up.
        var inversion = Array.IndexOf(found.Tones, (bass - Class(named) + 12) % 12);
        if (inversion <= 0)
            return (name, points);
        return (style == ChordNaming.Jazz ? $"{name}, inversion {inversion}"
            : $"{name}, {Ordinals[Math.Min(inversion, Ordinals.Length - 1)]} inversion", points);
    }
}
