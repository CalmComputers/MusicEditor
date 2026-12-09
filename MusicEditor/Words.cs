namespace Lightspeed.MusicEditor;

/// <summary>Which names note values go by.</summary>
public enum Names
{
    /// <summary>Whole, half, quarter, eighth.</summary>
    American,

    /// <summary>Semibreve, minim, crotchet, quaver.</summary>
    British,
}

/// <summary>Choosing a name for a pitch: the key's own spelling first.</summary>
public static class Spelling
{
    private static readonly int[] SharpOrder = { 3, 0, 4, 1, 5, 2, 6 };
    private static readonly int[] FlatOrder = { 6, 2, 5, 1, 4, 0, 3 };

    /// <summary>What a key signature does to a letter: 1 where it sharpens
    /// it, -1 where it flattens it.</summary>
    public static int KeyAlter(int fifths, int step)
    {
        if (fifths > 0)
            return Array.IndexOf(SharpOrder, step) < fifths ? 1 : 0;
        if (fifths < 0)
            return Array.IndexOf(FlatOrder, step) < -fifths ? -1 : 0;
        return 0;
    }

    /// <summary>The pitch a semitone up or down, named as the key names
    /// it when it is in the key; otherwise a natural when there is one,
    /// else a sharp going up and a flat going down.</summary>
    public static Pitch Semitone(Pitch pitch, int direction, int fifths)
    {
        var target = pitch.Midi + direction;
        var pc = ((target % 12) + 12) % 12;
        int? inKey = null, natural = null, sharp = null, flat = null;
        for (var step = 0; step < 7; step++)
        {
            var alter = ((pc - Pitch.Semitones[step] + 18) % 12) - 6;
            if (alter == KeyAlter(fifths, step))
                inKey ??= step;
            if (alter == 0)
                natural = step;
            if (alter == 1)
                sharp = step;
            if (alter == -1)
                flat = step;
        }
        var chosen = inKey ?? natural ?? (direction > 0 ? sharp : flat) ?? sharp ?? flat ?? 0;
        var chosenAlter = ((pc - Pitch.Semitones[chosen] + 18) % 12) - 6;
        return At(chosen, chosenAlter, target);
    }

    /// <summary>The name of a key of a keyboard, by its MIDI number: as
    /// the key signature names it, else a natural, else a sharp.</summary>
    public static Pitch FromKey(int midi, int fifths) => Semitone(new Pitch(0, midi - 1, -1), 1, fifths);

    /// <summary>The pitch one staff position up or down, as the key has it.</summary>
    public static Pitch Diatonic(Pitch pitch, int direction, int fifths)
    {
        var position = pitch.Diatonic + direction;
        var step = ((position % 7) + 7) % 7;
        return new Pitch(step, KeyAlter(fifths, step), (position - step) / 7);
    }

    /// <summary>The other name for the same sound: C sharp for D flat. A
    /// pitch with one sensible name keeps it.</summary>
    public static Pitch Respell(Pitch pitch)
    {
        var midi = pitch.Midi;
        var pc = ((midi % 12) + 12) % 12;
        for (var limit = 1; limit <= 2; limit++)
            for (var i = 1; i < 7; i++)
            {
                var step = (pitch.Step + i) % 7;
                var alter = ((pc - Pitch.Semitones[step] + 18) % 12) - 6;
                if (Math.Abs(alter) <= limit)
                    return At(step, alter, midi);
            }
        return pitch;
    }

    /// <summary>A letter as the key has it, in the octave nearest a
    /// reference pitch: typing after a G, a C is the C a fourth above.</summary>
    public static Pitch FromLetter(int step, int fifths, Pitch reference)
    {
        var best = new Pitch(step, KeyAlter(fifths, step), reference.Octave);
        for (var octave = reference.Octave - 1; octave <= reference.Octave + 1; octave++)
        {
            var candidate = best with { Octave = octave };
            if (Math.Abs(candidate.Diatonic - reference.Diatonic) < Math.Abs(best.Diatonic - reference.Diatonic))
                best = candidate;
        }
        return best;
    }

    private static Pitch At(int step, int alter, int midi) =>
        new(step, alter, (midi - Pitch.Semitones[step] - alter) / 12 - 1);
}

/// <summary>Everything the program says about music, in one place.</summary>
public static class Words
{
    // "eigh" is said as the letter by every synthesizer; a bare "a" is
    // often said as the article. Spoken only, never matched against.
    private static readonly string[] Letters = { "C", "D", "E", "F", "G", "eigh", "B" };

    private static readonly string[] American =
        { "double whole", "whole", "half", "quarter", "eighth", "16th", "32nd", "64th", "128th" };

    private static readonly string[] British =
        { "breve", "semibreve", "minim", "crotchet", "quaver", "semiquaver", "demisemiquaver", "hemidemisemiquaver", "128th" };

    private static readonly string[] MajorKeys =
        { "C flat", "G flat", "D flat", "eigh flat", "E flat", "B flat", "F", "C", "G", "D", "eigh", "E", "B", "F sharp", "C sharp" };

    private static readonly string[] MinorKeys =
        { "eigh flat", "E flat", "B flat", "F", "C", "G", "D", "eigh", "E", "B", "F sharp", "C sharp", "G sharp", "D sharp", "eigh sharp" };

    public static string Letter(int step) => Letters[step];

    public static string PitchName(Pitch pitch, bool octave = true)
    {
        var name = Letters[pitch.Step] + pitch.Alter switch
        {
            1 => " sharp",
            -1 => " flat",
            2 => " double sharp",
            -2 => " double flat",
            _ => "",
        };
        return octave ? $"{name} {pitch.Octave}" : name;
    }

    /// <summary>A note value by name: "dotted quarter". A length no one
    /// value writes is said as a fraction of a whole note; a tuplet's
    /// note, as its value and the tuplet: "eighth triplet".</summary>
    public static string Duration(Fraction written, Names names)
    {
        if (!Durations.TryWritten(written, out var value, out var dots))
        {
            if (Durations.TryTuplet(written, out var inside, out var actual, out var normal))
                return Duration(inside, names) + Tuplet(actual, normal);
            return $"{written.Num} over {written.Den}";
        }
        var name = (names == Names.British ? British : American)[1 - value];
        return dots switch
        {
            1 => "dotted " + name,
            2 => "double dotted " + name,
            _ => name,
        };
    }

    /// <summary>An element as it is read under the cursor: "C 4, E 4,
    /// quarter", "half rest", and "tied" when it is tied to what follows.</summary>
    /// <param name="unpitched">The element is a drum's: its notes are
    /// not named, and more than one are counted.</param>
    /// <param name="chord">What its notes are said as in place of their
    /// names: a chord's name.</param>
    public static string Element(Element element, Names names, bool unpitched = false, string? chord = null)
    {
        var duration = Duration(element.Written, names);
        if (element.IsTuplet)
            duration += Tuplet(element.TupletActual, element.TupletNormal);
        if (element.IsRest)
            return duration + " rest" + MarkNames(element.Marks);
        var text = unpitched ? element.Notes.Count == 1 ? duration : $"{element.Notes.Count} notes, {duration}"
            // A slide is said in the order it is played: "E 2 slides to C 3".
            : element.Slid is { } slid ? string.Join(" slides to ", slid.Select(n => PitchName(n.Pitch))) + " " + duration
            : chord is not null ? chord + " " + duration
            : string.Join(", ", element.Notes.Select(n => PitchName(n.Pitch))) + " " + duration;
        if (element.Notes.All(n => n.Tied))
            text += " tied";
        return text + MarkNames(element.Marks);
    }

    /// <summary>Marks as they follow a note: ", staccato, accent".</summary>
    public static string MarkNames(Marks marks)
    {
        var text = "";
        foreach (var mark in new[] { Marks.Staccato, Marks.Tenuto, Marks.Accent, Marks.Marcato, Marks.Fermata, Marks.Slur })
            if ((marks & mark) != 0)
                text += ", " + mark.ToString().ToLowerInvariant();
        return text;
    }

    private static string Tuplet(int actual, int normal) =>
        actual == 3 && normal == 2 ? " triplet" : $", {actual} in {normal}";

    /// <summary>A length in beats: "2 beats", "half a beat", "1 and a
    /// half beats".</summary>
    public static string Beats(Fraction length, TimeSig time)
    {
        var beats = length / time.Beat;
        var whole = beats.Floor;
        var part = beats - new Fraction(whole);
        if (part.IsZero)
            return whole == 1 ? "1 beat" : $"{whole} beats";
        if (whole == 0)
            return part == new Fraction(1, 2) ? "half a beat" : $"{Part(part)} of a beat";
        return $"{whole} and {Part(part)} beats";
    }

    private static string Part(Fraction part)
    {
        var unit = part.Den switch
        {
            2 => "half",
            3 => "third",
            4 => "quarter",
            8 => "eighth",
            16 => "16th",
            _ => null,
        };
        if (unit is null)
            return $"{part.Num} over {part.Den}";
        if (part.Num == 1)
            return (unit == "eighth" ? "an " : "a ") + unit;
        return unit == "half" ? $"{part.Num} halves" : $"{part.Num} {unit}s";
    }

    /// <summary>Where a place is in its bar, as REAPER says it: the beat,
    /// and how far through the beat as a percentage. "beat 2", "beat 2
    /// 50%"; with <paramref name="percent"/>, "beat 2 0%" on the beat too.</summary>
    public static string Beat(Fraction offset, TimeSig time, bool percent = false)
    {
        var beats = offset / time.Beat;
        var whole = beats.Floor;
        var part = beats - new Fraction(whole);
        return Beat((int)whole + 1, (int)Math.Round(part.ToDouble() * 100), percent);
    }

    public static string Beat(int beat, int percent, bool always = false) =>
        percent == 0 && !always ? $"beat {beat}" : $"beat {beat} {percent}%";

    /// <summary>A place in full: "bar 3 beat 2 50%".</summary>
    public static string Position(int bar, Fraction offset, TimeSig time) =>
        $"bar {bar + 1} {Beat(offset, time, percent: true)}";

    public static string Key(KeySig key) =>
        key.Paired ? $"{MajorKeys[key.Fifths + 7]} major, {MinorKeys[key.Fifths + 7]} minor" :
        key.Minor ? MinorKeys[key.Fifths + 7] + " minor" : MajorKeys[key.Fifths + 7] + " major";

    public static string Time(TimeSig time) => $"{time.Beats} {time.Unit} time";

    public static string Tempo(double tempo) => $"tempo {tempo:0.##}";

    public static string ClefName(Clef clef) => clef switch
    {
        Clef.Bass => "bass clef",
        Clef.Alto => "alto clef",
        Clef.Tenor => "tenor clef",
        Clef.Percussion => "percussion clef",
        _ => "treble clef",
    };

    /// <summary>The repeat signs on a measure: "repeat start", "repeat
    /// end", and how many times when that is not twice.</summary>
    public static string Repeat(Bar bar)
    {
        var times = bar.RepeatEnd > 2 ? $", {bar.RepeatEnd} times" : "";
        if (bar.RepeatStart)
            return bar.RepeatEnd > 0 ? "repeat start and end" + times : "repeat start";
        return bar.RepeatEnd > 0 ? "repeat end" + times : "";
    }

    /// <summary>What changes at a measure, in the order print shows it.</summary>
    public static string Events(Bar bar)
    {
        var parts = new List<string>();
        if (bar.Key is { } key)
            parts.Add(Key(key));
        if (bar.Time is { } time)
            parts.Add(Time(time));
        if (bar.Tempo is { } tempo)
            parts.Add(Tempo(tempo));
        return string.Join(", ", parts);
    }
}
