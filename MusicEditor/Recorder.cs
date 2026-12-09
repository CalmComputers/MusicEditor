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
    /// score, how long it is, and which key, how hard; and how much
    /// later than that it is struck and for how long it then sounds, in
    /// quarter notes, where it was played.</summary>
    public readonly record struct Written(Pos Start, Fraction Length, int Key, int Velocity, Pitch? Spelled = null,
        Marks Marks = Marks.None, double Late = 0, double? Played = null, bool Free = false);

    /// <summary>A note on its way to the grid: where it starts from the
    /// start of the piece and how long it is, in whole notes; its key
    /// and how hard; and, for a note that was written already, the name
    /// it had and its marks. For a note played in, how much later than
    /// the grid it was struck and how long its key was down go with it,
    /// in quarter notes: it is written on the grid and played as it was.</summary>
    public readonly record struct Loose(Fraction Start, Fraction Length, int Key, int Velocity, Pitch? Spelled = null,
        Marks Marks = Marks.None, double Late = 0, double? Played = null, bool Free = false);

    /// <summary>What a note that is in the score already brings with it
    /// when it is brought to the grid again as a key held: the name it
    /// has, its marks, and how hard it is struck as the score has it,
    /// which is 0 for a note that says nothing.</summary>
    public readonly record struct Carried(Pitch Spelled, Marks Marks, int Velocity);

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

    /// <summary>A take as it was played, kept as text so that it can be
    /// gone through again: the keys held, the grid, whether one note at
    /// a time, how many times round the score was played, and the score
    /// it was played into, as MusicXML.</summary>
    public static string Capture(IReadOnlyList<Held> take, Score score, Fraction grid, bool mono, int loops = 1) =>
        System.Text.Json.JsonSerializer.Serialize(new Kept
        {
            Grid = new[] { grid.Num, grid.Den },
            Mono = mono,
            Loops = loops,
            Keys = take.Select(h => new[] { h.On, h.Off, h.Key, h.Velocity }).ToList(),
            Score = MusicXml.Write(score),
        }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });

    /// <summary>A take read back from <see cref="Capture"/>, ready for
    /// <see cref="Quantise"/>.</summary>
    public static (List<Held> Take, Score Score, Performance Performance, Fraction Grid, bool Mono) Captured(string text)
    {
        var kept = System.Text.Json.JsonSerializer.Deserialize<Kept>(text) ?? throw new FormatException("Not a take");
        var score = MusicXml.Read(kept.Score);
        return (kept.Keys.Select(k => new Held(k[0], k[1], (int)k[2], (float)k[3])).ToList(), score,
            Playback.Perform(score, Math.Max(1, kept.Loops)), new Fraction(kept.Grid[0], kept.Grid[1]), kept.Mono);
    }

    private sealed class Kept
    {
        public long[] Grid { get; set; } = { 1, 4 };
        public bool Mono { get; set; }
        public int Loops { get; set; } = 1;
        public List<double[]> Keys { get; set; } = new();
        public string Score { get; set; } = "";
    }

    /// <summary>How far into the next note a key can stay down and be
    /// legato playing still, in seconds, where a grid unit is shorter
    /// than this; held further, it is a part of its own.</summary>
    public const double Legato = 0.15;

    /// <summary>Brings a take to the grid. Where a key went down and
    /// where it came up are each rounded within their bar, so the grid
    /// lines up with every barline whatever the time signatures; a
    /// place that rounds to the barline is the next bar's first. A note
    /// is a grid unit long at least. Beats past the end of the piece
    /// fall in bars that carry on in the last time signature.
    /// A note is written up to the next one struck where it was played
    /// up to it: where its key was still down as that was struck, and
    /// came up within a grid unit of it (or <see cref="Legato"/>, where
    /// that is longer) and before that note's did, which is legato
    /// playing and is slurred; or where its key came up before it by no
    /// more than a grid unit, nor a quarter of the way from the one
    /// strike to the other. Each note sounds as it was played whatever
    /// it is written as. Where the instrument plays one note at a time
    /// (<paramref name="mono"/>), so does the take: a note ends where
    /// the next begins, however long its key was down, and is slurred
    /// into it where it was down as that was struck.</summary>
    /// <param name="kept">For notes of the score brought to the grid
    /// again, what each key held brings with it, one for one.</param>
    public static List<Written> Quantise(IReadOnlyList<Held> take, Score score, Performance performance, Fraction grid,
        bool mono = false, IReadOnlyList<Carried>? kept = null)
    {
        var notes = new List<Loose>();
        var keys = new List<Held>();
        var unit = grid.ToDouble() * 4;
        // A beat on the grid, or on a finer one: where from the start of the
        // piece, in whole notes; how far after that the beat was; and its bar.
        (Fraction At, double Late, int Bar) Place(double beat, Fraction? finer = null)
        {
            var on = finer ?? grid;
            long Units(double wholes) => (long)Math.Round(wholes / on.ToDouble(), MidpointRounding.AwayFromZero);
            int bar;
            double into;
            int? after = null;
            if (beat < performance.Length || performance.Bars.Count == 0)
            {
                var index = performance.Bars.Count == 0 ? 0 : performance.IndexAt(beat);
                var played = performance.Bars.Count == 0 ? default : performance.Bars[index];
                bar = played.Bar;
                into = Math.Max(0, beat - played.Start) / 4;
                // The bar played next, which is not always the next bar: a section
                // going round is at its first bar again, and a repeat at its start.
                if (index + 1 < performance.Bars.Count)
                    after = performance.Bars[index + 1].Bar;
            }
            else
            {
                // Past the end: bars of the last time signature.
                var last = score.Bars.Count;
                var length = score.BarLength(last).ToDouble();
                var past = (beat - performance.Length) / 4;
                bar = last + (int)Math.Floor(past / length);
                into = past - Math.Floor(past / length) * length;
            }
            var whole = score.BarLength(bar);
            var offset = on * Units(into);
            // A key struck just before a barline is the next bar's first note; before
            // the end of a section that is going round, the section's first, and no
            // new bar on the end of it (Rory, 10 December 2026: "something I'm doing
            // ... is making the section longer").
            var at = offset >= whole
                ? score.Absolute(new Pos(after ?? bar + 1, Fraction.Zero))
                : score.Absolute(new Pos(bar, offset));
            return (at, (into - Fraction.Min(offset, whole).ToDouble()) * 4, bar);
        }
        var bars = new List<int>();
        for (var index = 0; index < take.Count; index++)
        {
            var held = take[index];
            // Struck so far from the grid, to be played so; and written
            // from the one place on the grid to the other.
            var (start, late, bar) = Place(held.On);
            var end = Fraction.Max(Place(Math.Max(held.On, held.Off)).At, start + grid);
            // A take is free of the grid until it is quantized: written
            // again whenever the grid changes.
            notes.Add(kept is null
                ? new Loose(start, end - start, held.Key, Math.Clamp((int)Math.Round(held.Velocity * 127), 1, 127),
                    Late: late, Played: Math.Max(0, held.Off - held.On), Free: true)
                : new Loose(start, end - start, held.Key, kept[index].Velocity, kept[index].Spelled, kept[index].Marks,
                    late, Math.Max(0, held.Off - held.On), Free: true));
            keys.Add(held);
            bars.Add(bar);
        }
        // The same key struck again before the grid has moved on would be written on
        // the note it was struck after, and be lost in it: one note where two were
        // played, for good (Rory, 10 December 2026). Those notes, and only those, are
        // written on a finer grid, the coarsest that has a place for each.
        foreach (var same in Enumerable.Range(0, notes.Count).GroupBy(i => (notes[i].Start, notes[i].Key))
                     .Where(g => g.Count() > 1).Select(g => g.ToList()).ToList())
            foreach (var finer in Finer(grid))
            {
                var placed = same.Select(i => (Index: i, Place: Place(keys[i].On, finer))).ToList();
                if (placed.Select(p => p.Place.At).Distinct().Count() < placed.Count)
                    continue;
                foreach (var (i, (start, late, bar)) in placed)
                {
                    var end = Fraction.Max(Place(Math.Max(keys[i].On, keys[i].Off), finer).At, start + finer);
                    notes[i] = notes[i] with { Start = start, Length = end - start, Late = late };
                    bars[i] = bar;
                }
                break;
            }
        for (var i = 0; i < notes.Count; i++)
        {
            // The next note struck, as it is written.
            var next = Enumerable.Range(0, notes.Count).Where(j => notes[j].Start > notes[i].Start)
                .OrderBy(j => notes[j].Start).ThenBy(j => keys[j].On).Select(j => (int?)j).FirstOrDefault();
            if (next is not { } after)
                continue;
            var over = keys[i].Off - keys[after].On;
            bool into;
            if (over >= 0)
            {
                // Legato playing is a slur. Held longer than that it is
                // two parts sounding together, and no slur.
                var legato = Math.Max(unit, Legato * score.TempoAt(bars[i]) / 60);
                into = mono || (over <= legato && keys[i].Off < keys[after].Off);
                if (into)
                    notes[i] = notes[i] with { Marks = notes[i].Marks | Marks.Slur };
            }
            else
                into = -over <= Math.Min(unit, (keys[after].On - keys[i].On) / 4);
            if (into)
                notes[i] = notes[i] with { Length = notes[after].Start - notes[i].Start };
        }
        Unstack(notes);
        if (mono)
        {
            MarkSlides(notes, keys.Select(k => k.On).ToList());
            Cut(notes);
        }
        return Tidy(notes, score, grid);
    }

    /// <summary>The grids finer than one, each half the one before, down
    /// to a sixty-fourth note: what notes of one pitch that fall on the
    /// same place are written on, so that each has a place.</summary>
    public static IEnumerable<Fraction> Finer(Fraction grid)
    {
        for (var finer = grid * new Fraction(1, 2); finer >= new Fraction(1, 64); finer *= new Fraction(1, 2))
            yield return finer;
    }

    /// <summary>A key is up before it is struck again: a note that would
    /// run into the next of the same pitch ends where that one begins.</summary>
    public static void Unstack(List<Loose> notes)
    {
        for (var i = 0; i < notes.Count; i++)
        {
            var (start, key) = (notes[i].Start, notes[i].Key);
            var next = notes.Where(n => n.Key == key && n.Start > start).Select(n => (Fraction?)n.Start).Min();
            if (next is { } again && start + notes[i].Length > again)
                notes[i] = notes[i] with { Length = again - start };
        }
    }

    /// <summary>On an instrument of one note at a time, notes that fall on
    /// the same place cannot be a chord: struck one after another, they
    /// are a slide, up or down as the last struck is above or below the
    /// first (<see cref="Marks.SlideUp"/>). Notes that were struck at the
    /// same moment, as those of a slide made by hand are, keep what they
    /// are marked.</summary>
    /// <param name="struck">When each note was struck, one for one.</param>
    public static void MarkSlides(List<Loose> notes, IReadOnlyList<double> struck)
    {
        foreach (var together in Enumerable.Range(0, notes.Count).GroupBy(i => notes[i].Start))
        {
            var order = together.OrderBy(i => struck[i]).ToList();
            if (order.Count < 2 || struck[order[^1]] - struck[order[0]] < 1e-6 || notes[order[0]].Key == notes[order[^1]].Key)
                continue;
            var slide = notes[order[^1]].Key > notes[order[0]].Key ? Marks.SlideUp : Marks.SlideDown;
            foreach (var i in order)
                notes[i] = notes[i] with { Marks = (notes[i].Marks & ~Marks.Slides) | slide };
        }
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
    /// the start within its bar, the length to grid units, one at least.
    /// The start is where the note is struck, which for one played in
    /// is <paramref name="late"/> quarter notes after where it is
    /// written: a take written on one grid and brought to a finer one
    /// goes to where it was played, not to where the first grid put it.
    /// A note struck before its bar is the bar before's.</summary>
    public static (Fraction Start, Fraction Length) Snap(Score score, Pos pos, Fraction length, Fraction grid, double late = 0)
    {
        long Units(double wholes) => (long)Math.Round(wholes / grid.ToDouble(), MidpointRounding.AwayFromZero);
        var (bar, into) = (pos.Bar, pos.Offset.ToDouble() + late / 4);
        while (into < 0 && bar > 0)
        {
            bar--;
            into += score.BarLength(bar).ToDouble();
        }
        var offset = grid * Units(Math.Max(0, into));
        var start = offset >= score.BarLength(bar)
            ? score.Absolute(new Pos(bar + 1, Fraction.Zero))
            : score.Absolute(new Pos(bar, offset));
        return (start, grid * Math.Max(1, Units(length.ToDouble())));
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
        return notes.Select(n => new Written(score.Locate(n.Start), n.Length, n.Key, n.Velocity, n.Spelled, n.Marks, n.Late,
            n.Played, n.Free)).ToList();
    }

    /// <summary>Writes a take into a track, beside what is there. A note
    /// the track will not take, having notes of another length where it
    /// falls, goes to the next voice of the same staff that will, and
    /// to a new voice where none will, as many as it takes. One that even
    /// a new voice will not take is dropped. When they are all in, each
    /// that was played is given when it is let go, against what it is
    /// then written beside (<see cref="Note.Release"/>).</summary>
    /// <param name="only">For a drum that plays one sound at a time:
    /// where every note is written, whatever key played it, and a note
    /// struck where one already starts is that one.</param>
    public static Outcome Write(Score score, Track target, IReadOnlyList<Written> notes, Pitch? only = null)
    {
        int placed = 0, voices = 0, dropped = 0;
        var played = new List<(Track Track, int Bar, Element Element, Note Note, double Sounds)>();
        foreach (var note in notes)
        {
            var end = score.Locate(score.Absolute(note.Start) + note.Length);
            score.EnsureBars(Math.Max(note.Start.Bar, end.Offset == Fraction.Zero ? end.Bar - 1 : end.Bar) + 1);
            // A key played is what sounds: a transposing instrument's part is written from it.
            var pitch = only ?? note.Spelled
                ?? Spelling.FromKey(note.Key - target.Chromatic, score.KeyFor(target, note.Start.Bar).Fifths);
            if (only is not null && score.Tracks.Any(t => t.Part == target.Part && t.Staff == target.Staff
                    && score.Lookup(t, note.Start) is At.On { Element.IsRest: false }))
                continue;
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
                    Instrument = target.Instrument,
                    Chromatic = target.Chromatic,
                    Diatonic = target.Diatonic,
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
                {
                    (written.Velocity, written.Late, written.Release, written.Free) = (note.Velocity, note.Late, null, note.Free);
                    if (note.Played is { } sounds)
                        played.Add((into, note.Start.Bar, element, written, sounds));
                }
            }
        }
        // When each is let go is against the strike of the note after it,
        // which is only now there.
        foreach (var (track, bar, element, note, sounds) in played)
        {
            var (endBar, end, length) = score.Whole(track, bar, element, note);
            note.Release = Playback.ReleaseOf(score, track, endBar, end, length.ToDouble() * 4, note.Late, sounds);
        }
        return new Outcome(placed, voices, dropped);
    }
}
