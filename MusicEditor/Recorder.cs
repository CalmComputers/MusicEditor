namespace Lightspeed.MusicEditor;

/// <summary>What was played on a keyboard, made into notation: each
/// note's start and length brought to the grid, a note that runs a
/// little into the next cut where the next begins and slurred into it, notes struck
/// together given one length, and whatever still overlaps put in
/// another voice. The score's rules stand: no voice ever holds notes
/// of different lengths at once.</summary>
public static class Recorder
{
    /// <summary>A key held: the beats it went down and came up on.</summary>
    public readonly record struct Held(double On, double Off, int Key, float Velocity);

    /// <summary>A note ready to be written: where it starts in the
    /// score, how long it is, and which key, how hard.</summary>
    public readonly record struct Written(Pos Start, Fraction Length, int Key, int Velocity, Pitch? Spelled = null,
        Marks Marks = Marks.None, double Late = 0, double? Release = null);

    /// <summary>A note on its way to the grid: where it starts from the
    /// start of the piece and how long it is, in whole notes; its key
    /// and how hard; and, for a note that was written already, the name
    /// it had and its marks. For a note played in, how much later than
    /// the grid it was struck and how long its key was down go with it,
    /// in quarter notes: it is written on the grid and played as it was.</summary>
    public readonly record struct Loose(Fraction Start, Fraction Length, int Key, int Velocity, Pitch? Spelled = null,
        Marks Marks = Marks.None, double Late = 0, double? Played = null);

    /// <summary>What a take came to.</summary>
    public readonly record struct Outcome(int Notes, int Voices, int Dropped);

    /// <summary>Pairs each key going down with its coming up. A key
    /// still down at the end is let go there.</summary>
    public static List<Held> Pair(IEnumerable<KeyEvent> keys, double end)
    {
        var held = new List<Held>();
        var down = new Dictionary<int, (double Beat, float Velocity)>();
        foreach (var key in keys)
        {
            if (key.Velocity > 0)
            {
                // Struck again without a release between: the first ends here.
                if (down.Remove(key.Key, out var before))
                    held.Add(new Held(before.Beat, key.Beat, key.Key, before.Velocity));
                down[key.Key] = (key.Beat, key.Velocity);
            }
            else if (down.Remove(key.Key, out var began))
                held.Add(new Held(began.Beat, key.Beat, key.Key, began.Velocity));
        }
        foreach (var (key, began) in down)
            held.Add(new Held(began.Beat, Math.Max(end, began.Beat), key, began.Velocity));
        held.Sort((a, b) => a.On.CompareTo(b.On));
        return held;
    }

    /// <summary>Brings a take to the grid. Starts are rounded within
    /// their bar, so the grid lines up with every barline whatever the
    /// time signatures; a start that rounds to the barline is the next
    /// bar's first place. Lengths are rounded to grid units, one at
    /// least. Beats past the end of the piece fall in bars that carry
    /// on in the last time signature. Where the instrument plays one
    /// note at a time (<paramref name="mono"/>), so does the take: a
    /// note ends where the next begins, however long its key was down,
    /// and is slurred into it where it was down as that was struck.</summary>
    public static List<Written> Quantise(IReadOnlyList<Held> take, Score score, Performance performance, Fraction grid,
        bool mono = false)
    {
        var notes = new List<Loose>();
        var keys = new List<Held>();
        long Units(double wholes) => (long)Math.Round(wholes / grid.ToDouble());
        foreach (var held in take)
        {
            int bar;
            double into;
            if (held.On < performance.Length || performance.Bars.Count == 0)
            {
                var played = performance.Bars.Count == 0 ? default : performance.Bars[performance.IndexAt(held.On)];
                bar = played.Bar;
                into = Math.Max(0, held.On - played.Start) / 4;
            }
            else
            {
                // Past the end: bars of the last time signature.
                var last = score.Bars.Count;
                var length = score.BarLength(last).ToDouble();
                var past = (held.On - performance.Length) / 4;
                bar = last + (int)Math.Floor(past / length);
                into = past - Math.Floor(past / length) * length;
            }
            var length_ = score.BarLength(bar);
            var offset = grid * Units(into);
            var start = offset >= length_
                ? score.Absolute(new Pos(bar + 1, Fraction.Zero))
                : score.Absolute(new Pos(bar, offset));
            var units = Math.Max(1, Units((held.Off - held.On) / 4));
            // How far from the grid it was struck, to be played so: the
            // place it is written at, less the place it was played at.
            var late = (into - Fraction.Min(offset, length_).ToDouble()) * 4;
            notes.Add(new Loose(start, grid * units, held.Key, Math.Clamp((int)Math.Round(held.Velocity * 127), 1, 127),
                Late: late, Played: Math.Max(0, held.Off - held.On)));
            keys.Add(held);
        }
        // Legato playing is a slur: a key still down as the next note is
        // struck, and let go within a grid unit of it. Held longer than
        // that it is two parts sounding together, and no slur.
        for (var i = 0; i < notes.Count; i++)
        {
            var next = Enumerable.Range(0, notes.Count).Where(j => notes[j].Start > notes[i].Start)
                .OrderBy(j => notes[j].Start).ThenBy(j => keys[j].On).Select(j => (int?)j).FirstOrDefault();
            if (next is { } after && keys[i].Off >= keys[after].On
                && (mono || keys[i].Off - keys[after].On <= grid.ToDouble() * 4))
                notes[i] = notes[i] with { Marks = notes[i].Marks | Marks.Slur };
        }
        if (mono)
            Cut(notes);
        return Tidy(notes, score, grid);
    }

    /// <summary>One note at a time: each note that runs into a later one
    /// ends where that begins.</summary>
    public static void Cut(List<Loose> notes)
    {
        for (var i = 0; i < notes.Count; i++)
        {
            var (start, end) = (notes[i].Start, notes[i].Start + notes[i].Length);
            var later = notes.Where(n => n.Start > start && n.Start < end).Select(n => (Fraction?)n.Start).Min();
            if (later is { } next)
                notes[i] = notes[i] with { Length = next - start };
        }
    }

    /// <summary>A written note's start and length brought to the grid:
    /// the start within its bar, the length to grid units, one at least.</summary>
    public static (Fraction Start, Fraction Length) Snap(Score score, Pos pos, Fraction length, Fraction grid)
    {
        long Units(Fraction f) => (long)Math.Round(f.ToDouble() / grid.ToDouble(), MidpointRounding.AwayFromZero);
        var offset = grid * Units(pos.Offset);
        var start = offset >= score.BarLength(pos.Bar)
            ? score.Absolute(new Pos(pos.Bar + 1, Fraction.Zero))
            : score.Absolute(new Pos(pos.Bar, offset));
        return (start, grid * Math.Max(1, Units(length)));
    }

    /// <summary>Notes already on the grid, made fit to write: a note that
    /// runs up to a grid unit into a later one is cut where that begins,
    /// and notes that start together and end within a grid unit of each
    /// other are as long as the shortest.</summary>
    public static List<Written> Tidy(List<Loose> notes, Score score, Fraction grid)
    {
        notes.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : a.Key.CompareTo(b.Key));

        // Legato: a note that ends within a grid unit after a later one
        // begins is cut where that one begins.
        for (var i = 0; i < notes.Count; i++)
        {
            var end = notes[i].Start + notes[i].Length;
            foreach (var later in notes.Skip(i + 1))
            {
                if (later.Start <= notes[i].Start)
                    continue;
                if (later.Start >= end)
                    break;
                if (end - later.Start <= grid)
                {
                    notes[i] = notes[i] with { Length = later.Start - notes[i].Start };
                    break;
                }
            }
        }
        // Chords: notes that start together and end within a grid unit
        // of each other are as long as the shortest.
        for (var i = 0; i < notes.Count;)
        {
            var j = i;
            while (j < notes.Count && notes[j].Start == notes[i].Start)
                j++;
            var shortest = notes.Skip(i).Take(j - i).Min(n => n.Length);
            for (var k = i; k < j; k++)
                if (notes[k].Length - shortest <= grid)
                    notes[k] = notes[k] with { Length = shortest };
            i = j;
        }
        // How long each was held, against how long it is now written.
        return notes.Select(n => new Written(score.Locate(n.Start), n.Length, n.Key, n.Velocity, n.Spelled, n.Marks, n.Late,
            n.Played is { } played ? played - n.Length.ToDouble() * 4 : null)).ToList();
    }

    /// <summary>Writes a take into a track, beside what is there. A note
    /// the track will not take, having notes of another length where it
    /// falls, goes to the next voice of the same staff that will, and
    /// to a new voice where none will, as many as it takes. One that even
    /// a new voice will not take is dropped.</summary>
    public static Outcome Write(Score score, Track target, IReadOnlyList<Written> notes)
    {
        int placed = 0, voices = 0, dropped = 0;
        foreach (var note in notes)
        {
            var end = score.Locate(score.Absolute(note.Start) + note.Length);
            score.EnsureBars(Math.Max(note.Start.Bar, end.Offset == Fraction.Zero ? end.Bar - 1 : end.Bar) + 1);
            var pitch = note.Spelled ?? Spelling.FromKey(note.Key, score.KeyAt(note.Start.Bar).Fifths);
            var lanes = score.Tracks.Where(t => t.Part == target.Part && t.Staff == target.Staff)
                .OrderBy(t => t == target ? 0 : 1).ThenBy(t => t.Voice).ToList();
            var into = lanes.FirstOrDefault(t => score.PlaceOrJoin(t, note.Start, note.Length, new[] { pitch }) is null);
            if (into is null)
            {
                var siblings = score.Tracks.Where(t => t.Part == target.Part).ToList();
                var partName = target.PartName.Length > 0 ? target.PartName : target.Name;
                into = new Track
                {
                    Name = $"{partName}, voice {lanes.Count + 1}",
                    PartName = partName,
                    Part = target.Part,
                    Staff = target.Staff,
                    Voice = siblings.Max(t => t.Voice) + 1,
                    Clef = target.Clef,
                    Program = target.Program,
                };
                while (into.Measures.Count < score.Bars.Count)
                    into.Measures.Add(new List<Element>());
                score.Tracks.Insert(score.Tracks.IndexOf(siblings[^1]) + 1, into);
                voices++;
                if (score.PlaceOrJoin(into, note.Start, note.Length, new[] { pitch }) is not null)
                    into = null;
            }
            if (into is null)
            {
                dropped++;
                continue;
            }
            placed++;
            if (score.Lookup(into, note.Start) is At.On { Element: var element })
            {
                element.Marks |= note.Marks;
                if (element.Notes.FirstOrDefault(n => n.Pitch == pitch) is { } written)
                    (written.Velocity, written.Late, written.Release) = (note.Velocity, note.Late, note.Release);
            }
        }
        return new Outcome(placed, voices, dropped);
    }
}
