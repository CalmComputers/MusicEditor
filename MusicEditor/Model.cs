namespace Lightspeed.MusicEditor;

/// <summary>A spelled pitch: a letter (0 is C, 6 is B), an alteration in
/// semitones (1 is a sharp, -1 a flat), and an octave (middle C is in
/// octave 4). C sharp and D flat are different pitches that sound the
/// same; print needs to know which was meant.</summary>
public readonly record struct Pitch(int Step, int Alter, int Octave)
{
    internal static readonly int[] Semitones = { 0, 2, 4, 5, 7, 9, 11 };

    /// <summary>The MIDI note number: 60 is middle C.</summary>
    public int Midi => (Octave + 1) * 12 + Semitones[Step] + Alter;

    /// <summary>The staff position: letters counted from C0, so one more
    /// is one line or space higher.</summary>
    public int Diatonic => Octave * 7 + Step;

    /// <summary>The pitch an interval away: so many letter names and so
    /// many semitones, up or down, as a transposing instrument's part is
    /// from how it sounds. A major second up is 1 and 2: D from C, and
    /// G sharp from F sharp. Where that would take more than a double
    /// sharp or flat, the nearest name that needs none.</summary>
    public Pitch Transposed(int diatonic, int chromatic)
    {
        var place = Diatonic + diatonic;
        var (step, octave) = (((place % 7) + 7) % 7, (int)Math.Floor(place / 7.0));
        var alter = Midi + chromatic - ((octave + 1) * 12 + Semitones[step]);
        if (alter is >= -2 and <= 2)
            return new Pitch(step, alter, octave);
        var midi = Midi + chromatic;
        var pc = ((midi % 12) + 12) % 12;
        var plain = Array.IndexOf(Semitones, pc);
        return plain >= 0 ? new Pitch(plain, 0, midi / 12 - 1) : new Pitch(Array.IndexOf(Semitones, pc - 1), 1, midi / 12 - 1);
    }
}

/// <summary>One note of a chord. <see cref="Tied"/> ties it to the note of
/// the same pitch in the element that follows; where a tie ends is worked
/// out from where one starts.</summary>
public sealed class Note
{
    public Pitch Pitch;
    public bool Tied;

    /// <summary>How hard the note is struck, 1 to 127 as MIDI counts
    /// it, where it was played in from a keyboard; 0 where nothing
    /// says, and the marks decide.</summary>
    public int Velocity;

    /// <summary>How much later than written the note is played, in
    /// quarter notes; earlier when it is less than nothing. It is not
    /// part of the notation: Humanize sets it and Quantize clears it.</summary>
    public double Late;

    /// <summary>Where the note is let go, in quarter notes after where
    /// its end is, before it when it is less than nothing: where it was
    /// played in from a keyboard, it sounds until its key came up. Its
    /// end is where the note after it in its voice is struck, lateness
    /// and all, where one starts as this ends; and otherwise as long as
    /// it is written after its own strike. So a note played into the
    /// next, or short of it, stays so wherever either is then struck,
    /// and a note with nothing after it sounds for as long as it did
    /// (<see cref="Playback.Sounding"/>). Null where nothing says, and
    /// the note is as long as its marks make it. Like <see cref="Late"/>
    /// it is how the note is played and not how it is written; Quantize
    /// clears it where it is asked to bring lengths to the grid.</summary>
    public double? Release;

    /// <summary>The note is of a take that has not been quantized: it is
    /// written where the grid of the time put it, and is written again,
    /// from where it was struck and for how long it was held, whenever
    /// the grid changes (<see cref="TimelineView"/>'s Regrid). How it
    /// sounds never changes by that. Quantize, which makes where it is
    /// written where it is played, clears it. On the first piece of a
    /// note of tied pieces, as <see cref="Late"/> is.</summary>
    public bool Free;

    public Note Clone() =>
        new() { Pitch = Pitch, Tied = Tied, Velocity = Velocity, Late = Late, Release = Release, Free = Free };
}

/// <summary>What a note is marked with, apart from its pitch and length:
/// how it is to be played.</summary>
[Flags]
public enum Marks
{
    None = 0,
    Staccato = 1,
    Tenuto = 2,
    Accent = 4,
    Marcato = 8,
    Fermata = 16,
    /// <summary>Slurred into the note after it in its voice: held until
    /// that one is down, wherever each of the two is struck.</summary>
    Slur = 32,

    /// <summary>A slide (Rory, 10 December 2026): the notes of a chord
    /// are struck one straight after another, from the lowest up, each
    /// held until the next is down, so that an instrument that glides
    /// slides from the first to the last, which is the one that lasts.
    /// A bass line's slide into a note is this, and not a short note
    /// slurred into a long one.</summary>
    SlideUp = 64,

    /// <summary>As <see cref="SlideUp"/>, from the highest down.</summary>
    SlideDown = 128,

    Slides = SlideUp | SlideDown,
}

/// <summary>A chord or a rest: where it starts in its measure and how long
/// it lasts, both exact. No notes is a rest; one note is a chord of one.
/// A tuplet member keeps its ratio (3 in the time of 2), so its written
/// value is its duration times actual over normal.</summary>
public sealed class Element
{
    public Fraction Offset;
    public Fraction Duration;
    public List<Note> Notes = new();
    public int TupletActual = 1;
    public int TupletNormal = 1;

    /// <summary>The marks on the whole chord. On a note made of tied
    /// pieces they are on the first piece, where the note begins.</summary>
    public Marks Marks;

    public bool IsRest => Notes.Count == 0;
    public Fraction End => Offset + Duration;
    public bool IsTuplet => TupletActual != TupletNormal;

    /// <summary>The note value as written: for a triplet eighth, an eighth.</summary>
    public Fraction Written => Duration * new Fraction(TupletActual, TupletNormal);

    public bool Has(Pitch pitch) => Notes.Any(n => n.Pitch == pitch);

    /// <summary>The notes of a slide in the order they are struck; null
    /// for what is no slide, a chord struck together or one note.</summary>
    public List<Note>? Slid =>
        Notes.Count < 2 || (Marks & Marks.Slides) == 0 ? null
        : (Marks & Marks.SlideUp) != 0 ? Notes.OrderBy(n => n.Pitch.Midi).ToList()
        : Notes.OrderByDescending(n => n.Pitch.Midi).ToList();

    public bool SamePitches(Element other) =>
        Notes.Count == other.Notes.Count && Notes.All(n => other.Has(n.Pitch));

    public void Sort() => Notes.Sort((a, b) => a.Pitch.Midi != b.Pitch.Midi
        ? a.Pitch.Midi.CompareTo(b.Pitch.Midi)
        : a.Pitch.Diatonic.CompareTo(b.Pitch.Diatonic));

    public Element Clone() => new()
    {
        Offset = Offset,
        Duration = Duration,
        Notes = Notes.Select(n => n.Clone()).ToList(),
        TupletActual = TupletActual,
        TupletNormal = TupletNormal,
        Marks = Marks,
    };
}

public readonly record struct TimeSig(int Beats, int Unit)
{
    public Fraction Length => new(Beats, Unit);

    /// <summary>One counted beat: the unit, or in compound time (6/8,
    /// 9/8, 12/8) three of them.</summary>
    public Fraction Beat => IsCompound ? new Fraction(3, Unit) : new Fraction(1, Unit);

    public bool IsCompound => Beats > 3 && Beats % 3 == 0 && Unit >= 8;
}

/// <summary>A key signature: sharps counted up (flats down) the circle of
/// fifths from C, and whether it is the minor key of that signature.</summary>
public readonly record struct KeySig(int Fifths, bool Minor, bool Paired = false);

/// <summary>What changes at the start of a measure, for every track: null
/// means it carries on from before. <see cref="Length"/> is a measure's
/// own length when that is not its time signature's: a pickup bar.
/// A repeat is two signs: <see cref="RepeatStart"/> on its first measure
/// and <see cref="RepeatEnd"/>, how many times it is played, on its last
/// (0 is no sign). They are for every track, as the barlines are.</summary>
public sealed class Bar
{
    public TimeSig? Time;
    public KeySig? Key;
    public double? Tempo;
    public Fraction? Length;
    public bool RepeatStart;
    public int RepeatEnd;

    public bool HasEvents => Time is not null || Key is not null || Tempo is not null || RepeatStart || RepeatEnd > 0;

    public Bar Clone() => new()
    {
        Time = Time,
        Key = Key,
        Tempo = Tempo,
        Length = Length,
        RepeatStart = RepeatStart,
        RepeatEnd = RepeatEnd,
    };
}

public enum Clef
{
    Treble,
    Bass,
    Alto,
    Tenor,

    /// <summary>For what has no pitch: drums.</summary>
    Percussion,
}

/// <summary>One lane: one voice of one staff of one instrument. Tracks
/// that share a <see cref="Part"/> are the same instrument and are written
/// out as one MusicXML part. A track holds its elements measure by
/// measure, in step with the score's bars.</summary>
public sealed class Track
{
    public string Name = "";

    /// <summary>What the track is known by in the piece and in each of
    /// its sections, which have the same tracks; 0 until it is given.</summary>
    public int Id;

    /// <summary>The instrument's name, shared by the tracks of one part.</summary>
    public string PartName = "";
    public int Part;
    public int Staff = 1;
    public int Voice = 1;
    public Clef Clef = Clef.Treble;

    /// <summary>The General MIDI instrument, 0 to 127: what the file
    /// says for a program that has no CalmSynth.</summary>
    public int Program;

    /// <summary>What the part appears as, an <see cref="Appearance"/>'s
    /// id; nothing for a file that does not say.</summary>
    public string Instrument = "";

    /// <summary>How many semitones higher the part sounds than it is
    /// written, and the same in letter names: a transposing instrument's
    /// (<see cref="Appearance"/>). The notes of the track are as they
    /// are written.</summary>
    public int Chromatic, Diatonic;

    /// <summary>A track of drums: one in the percussion clef. Its notes
    /// have no pitch to speak of, and their names are not said (Rory, 10
    /// December 2026).</summary>
    public bool Unpitched => Clef == Clef.Percussion;

    /// <summary>Where every note of a drum that plays one sound at a time
    /// is written: the middle line.</summary>
    public static readonly Pitch DrumLine = new(6, 0, 4);

    /// <summary>How many fifths further round the key a part so
    /// transposed is written in than the piece sounds in: two for a
    /// clarinet in B flat, which reads D major where the piece is in C.</summary>
    public int KeyShift => 12 * Diatonic - 7 * Chromatic;

    /// <summary>Makes this a track of the same part as another: its
    /// names, staff apart, and what it appears as.</summary>
    public void Share(Track other) =>
        (PartName, Part, Program, Instrument, Chromatic, Diatonic) =
            (other.PartName, other.Part, other.Program, other.Instrument, other.Chromatic, other.Diatonic);

    public List<List<Element>> Measures = new();

    public Track Clone() => new()
    {
        Id = Id,
        Name = Name,
        PartName = PartName,
        Part = Part,
        Staff = Staff,
        Voice = Voice,
        Clef = Clef,
        Program = Program,
        Instrument = Instrument,
        Chromatic = Chromatic,
        Diatonic = Diatonic,
        Measures = Measures.Select(m => m.Select(e => e.Clone()).ToList()).ToList(),
    };
}

/// <summary>A place in a track: a measure, counted from 0, and an exact
/// offset from its start. A time, not an element.</summary>
public readonly record struct Pos(int Bar, Fraction Offset);

/// <summary>What is at a place.</summary>
public abstract record At
{
    /// <summary>An element starts exactly here.</summary>
    public sealed record On(Element Element) : At;

    /// <summary>The place is part way through an element.</summary>
    public sealed record Inside(Element Element) : At;

    /// <summary>Empty space, from Start to End within the measure.</summary>
    public sealed record Gap(Fraction Start, Fraction End) : At;

    /// <summary>Past the last measure.</summary>
    public sealed record PastEnd : At;

    /// <summary>A section is here: the place is one of its bars.</summary>
    public sealed record InSection(Instance Instance) : At;
}

/// <summary>The whole piece: the bars every track shares, and the tracks.
/// Passengers are pieces of a MusicXML file this program does not model,
/// kept by part and measure so they are written back out.</summary>
public sealed partial class Score
{
    public string Title = "";
    public List<Bar> Bars = new();
    public List<Track> Tracks = new();
    public Dictionary<(int Part, int Bar), List<(Fraction Offset, string Xml)>> Passengers = new();

    /// <summary>How the project reads chords that can be read more than
    /// one way: a <see cref="Chords.Reading"/>'s id by the notes'
    /// <see cref="Chords.Signature"/>, chosen with Respell. The piece's,
    /// not a section's.</summary>
    public Dictionary<string, string> ChordNames = new();

    /// <summary>The names refusals use for note values; the program sets
    /// it from its settings.</summary>
    public Names Names = Names.American;

    /// <summary>A new piece: one track, one empty measure of 4/4.</summary>
    public static Score New()
    {
        var score = new Score();
        score.Bars.Add(new Bar { Time = new TimeSig(4, 4), Key = new KeySig(0, false, Paired: true), Tempo = 120 });
        score.Tracks.Add(new Track { Name = "Track 1", PartName = "Track 1", Instrument = "keyboard", Measures = { new List<Element>() } });
        return score;
    }

    public Score Clone()
    {
        var copy = new Score
        {
            Title = Title,
            Bars = Bars.Select(b => b.Clone()).ToList(),
            Tracks = Tracks.Select(t => t.Clone()).ToList(),
            Passengers = Passengers.ToDictionary(p => p.Key, p => p.Value.ToList()),
            ChordNames = new Dictionary<string, string>(ChordNames),
            Names = Names,
            Root = Root,
        };
        CloneSectionsInto(copy);
        return copy;
    }

    public TimeSig TimeAt(int bar)
    {
        for (var i = Math.Min(bar, Bars.Count - 1); i >= 0; i--)
            if (Bars[i].Time is { } time)
                return time;
        return new TimeSig(4, 4);
    }

    public KeySig KeyAt(int bar)
    {
        for (var i = Math.Min(bar, Bars.Count - 1); i >= 0; i--)
            if (Bars[i].Key is { } key)
                return key;
        return new KeySig(0, false, Paired: true);
    }

    /// <summary>The key a track is written in at a bar: the piece's,
    /// or for a transposing instrument the key that sounds as it. Past
    /// seven sharps or flats it is the same key by its other name.</summary>
    public KeySig KeyFor(Track track, int bar)
    {
        var key = KeyAt(bar);
        if (track.KeyShift == 0)
            return key;
        var fifths = key.Fifths + track.KeyShift;
        while (fifths > 7)
            fifths -= 12;
        while (fifths < -7)
            fifths += 12;
        return key with { Fifths = fifths };
    }

    public double TempoAt(int bar)
    {
        for (var i = Math.Min(bar, Bars.Count - 1); i >= 0; i--)
            if (Bars[i].Tempo is { } tempo)
                return tempo;
        // A section with no tempo of its own is at the piece's.
        return Root?.TempoAt(0) ?? 120;
    }

    /// <summary>A measure's length. One past the end has the length the
    /// last time signature gives it.</summary>
    public Fraction BarLength(int bar) =>
        bar < Bars.Count && Bars[bar].Length is { } own ? own : TimeAt(bar).Length;

    public void EnsureBars(int count)
    {
        while (Bars.Count < count)
            Bars.Add(new Bar());
        foreach (var track in Tracks)
            while (track.Measures.Count < Bars.Count)
                track.Measures.Add(new List<Element>());
    }

    /// <summary>Drops empty measures from the end: the piece ends where
    /// the last measure with anything in it does. One measure always stays.</summary>
    public void TrimEnd()
    {
        while (Bars.Count > 1 && !Bars[^1].HasEvents && Tracks.All(t => t.Measures[Bars.Count - 1].Count == 0)
            && !Instances.Any(i => i.Holds(Bars.Count - 1)))
        {
            Bars.RemoveAt(Bars.Count - 1);
            foreach (var track in Tracks)
                track.Measures.RemoveAt(track.Measures.Count - 1);
        }
    }

    /// <summary>The time from the start of the piece to a place.</summary>
    public Fraction Absolute(Pos pos)
    {
        var total = pos.Offset;
        for (var i = 0; i < pos.Bar; i++)
            total += BarLength(i);
        return total;
    }

    /// <summary>The place a time from the start of the piece falls at,
    /// in measures past the end when it is beyond them.</summary>
    public Pos Locate(Fraction absolute)
    {
        var bar = 0;
        while (absolute >= BarLength(bar))
        {
            absolute -= BarLength(bar);
            bar++;
        }
        return new Pos(bar, absolute);
    }

    public At Lookup(Track track, Pos pos)
    {
        if (pos.Bar >= Bars.Count)
            return new At.PastEnd();
        if (InstanceAt(track, pos.Bar) is { } instance)
            return new At.InSection(instance);
        var start = Fraction.Zero;
        var end = BarLength(pos.Bar);
        foreach (var element in track.Measures[pos.Bar])
        {
            if (element.Offset == pos.Offset)
                return new At.On(element);
            if (element.Offset < pos.Offset && pos.Offset < element.End)
                return new At.Inside(element);
            if (element.End <= pos.Offset)
                start = Fraction.Max(start, element.End);
            else if (element.Offset > pos.Offset)
            {
                end = element.Offset;
                break;
            }
        }
        return new At.Gap(start, end);
    }

    /// <summary>The places the cursor stops at in a measure: where each
    /// element starts, and where each stretch of empty space starts.</summary>
    public List<Fraction> Stops(Track track, int bar)
    {
        var stops = new List<Fraction>();
        if (bar >= Bars.Count)
        {
            stops.Add(Fraction.Zero);
            return stops;
        }
        // A section is one stop, where it starts.
        if (InstanceAt(track, bar) is { } instance)
        {
            if (instance.Bar == bar)
                stops.Add(Fraction.Zero);
            return stops;
        }
        var at = Fraction.Zero;
        foreach (var element in track.Measures[bar])
        {
            if (element.Offset > at)
                stops.Add(at);
            stops.Add(element.Offset);
            at = element.End;
        }
        if (at < BarLength(bar))
            stops.Add(at);
        return stops;
    }

    // -- Tied chains --

    /// <summary>The element that starts exactly where this one ends, in
    /// this measure or at the start of the next.</summary>
    public (int Bar, Element Element)? Following(Track track, int bar, Element element)
    {
        if (element.End < BarLength(bar))
        {
            var next = track.Measures[bar].FirstOrDefault(e => e.Offset == element.End);
            return next is null ? null : (bar, next);
        }
        if (bar + 1 >= Bars.Count)
            return null;
        var first = track.Measures[bar + 1].FirstOrDefault(e => e.Offset.IsZero);
        return first is null ? null : (bar + 1, first);
    }

    public (int Bar, Element Element)? Preceding(Track track, int bar, Element element)
    {
        if (!element.Offset.IsZero)
        {
            var previous = track.Measures[bar].FirstOrDefault(e => e.End == element.Offset);
            return previous is null ? null : (bar, previous);
        }
        if (bar == 0)
            return null;
        var length = BarLength(bar - 1);
        var last = track.Measures[bar - 1].FirstOrDefault(e => e.End == length);
        return last is null ? null : (bar - 1, last);
    }

    /// <summary>The run of tied pieces an element belongs to: one long
    /// note as it is written. Pieces join when every note of one is tied
    /// to the same pitches in the next.</summary>
    public List<(int Bar, Element Element)> Chain(Track track, int bar, Element element)
    {
        var chain = new List<(int, Element)> { (bar, element) };
        if (element.IsRest)
            return chain;
        var (b, e) = (bar, element);
        while (Preceding(track, b, e) is { } previous && !previous.Element.IsRest
            && previous.Element.Notes.All(n => n.Tied) && previous.Element.SamePitches(e))
        {
            chain.Insert(0, previous);
            (b, e) = previous;
        }
        (b, e) = (bar, element);
        while (e.Notes.All(n => n.Tied) && Following(track, b, e) is { } next
            && !next.Element.IsRest && next.Element.SamePitches(e))
        {
            chain.Add(next);
            (b, e) = next;
        }
        return chain;
    }

    /// <summary>One note of an element with the pieces it is tied on
    /// into: its last piece, and how long it is in all.</summary>
    public (int Bar, Element Element, Fraction Length) Whole(Track track, int bar, Element element, Note note)
    {
        var length = element.Duration;
        var (endBar, end, tied) = (bar, element, note.Tied);
        while (tied && Following(track, endBar, end) is { } next
            && next.Element.Notes.FirstOrDefault(n => n.Pitch == note.Pitch) is { } carried)
        {
            (endBar, end) = next;
            tied = carried.Tied;
            length += end.Duration;
        }
        return (endBar, end, length);
    }

    // -- Edits --

    /// <summary>Puts a chord or a rest (no pitches) at a place, for a
    /// duration. It takes empty space and rests, never notes: a rest it
    /// covers part of is left shorter. Across a barline, or for a length
    /// no one note can write, it is made of tied pieces. Returns null, or
    /// why it would not go; then nothing has changed.</summary>
    public string? Place(Track track, Pos pos, Fraction duration, IReadOnlyList<Pitch> pitches, bool tiedOut = false,
        List<(int Bar, Element Element)>? made = null)
    {
        // Where it falls, measure by measure.
        var segments = new List<(int Bar, Fraction Start, Fraction Length)>();
        var (bar, offset, left) = (pos.Bar, pos.Offset, duration);
        while (left > Fraction.Zero)
        {
            if (bar < Bars.Count && InstanceAt(track, bar) is { } instance)
                return $"No room: the section {Find(instance.Section)?.Name} is in the way";
            var room = BarLength(bar) - offset;
            var length = Fraction.Min(left, room);
            segments.Add((bar, offset, length));
            left -= length;
            bar++;
            offset = Fraction.Zero;
        }
        foreach (var (b, start, length) in segments)
        {
            if (b >= Bars.Count)
                break;
            foreach (var element in track.Measures[b])
                if (!element.IsRest && element.Offset < start + length && element.End > start)
                    return $"No room: {Words.Element(element, Names, track.Unpitched)} is in the way";
        }
        EnsureBars(segments[^1].Bar + 1);
        for (var i = 0; i < segments.Count; i++)
        {
            var (b, start, length) = segments[i];
            var measure = track.Measures[b];
            var time = TimeAt(b);
            // Rests under it give up the space; what is left of one stays a rest.
            foreach (var rest in measure.Where(e => e.IsRest && e.Offset < start + length && e.End > start).ToList())
            {
                measure.Remove(rest);
                if (rest.Offset < start)
                    AddPieces(measure, rest.Offset, start - rest.Offset, time, Array.Empty<Pitch>(), false, false, null, b);
                if (rest.End > start + length)
                    AddPieces(measure, start + length, rest.End - (start + length), time, Array.Empty<Pitch>(), false, false, null, b);
            }
            var last = i == segments.Count - 1;
            AddPieces(measure, start, length, time, pitches, tiedWithin: true, tiedAtEnd: !last || tiedOut, made, b);
            measure.Sort((x, y) => x.Offset.CompareTo(y.Offset));
        }
        return null;
    }

    /// <summary>As <see cref="Place"/>, but onto a chord that starts at the
    /// same place and lasts the same time, the pitches join the chord:
    /// how a note is moved or pasted onto another.</summary>
    public string? PlaceOrJoin(Track track, Pos pos, Fraction duration, IReadOnlyList<Pitch> pitches, bool tiedOut = false)
    {
        if (pitches.Count > 0 && Lookup(track, pos) is At.On { Element: { IsRest: false } element })
        {
            var chain = Chain(track, pos.Bar, element);
            if (chain[0].Element == element && Length(chain) == duration)
            {
                for (var i = 0; i < chain.Count; i++)
                {
                    var piece = chain[i].Element;
                    foreach (var pitch in pitches)
                        if (!piece.Has(pitch))
                            piece.Notes.Add(new Note { Pitch = pitch, Tied = i < chain.Count - 1 || tiedOut });
                    piece.Sort();
                }
                return null;
            }
        }
        return Place(track, pos, duration, pitches, tiedOut);
    }

    /// <summary>Unties every note whose pitch is not in what follows it:
    /// after a change that may have left a tie with nothing to hold.</summary>
    public void FixTies(Track track)
    {
        for (var bar = 0; bar < Bars.Count; bar++)
            foreach (var element in track.Measures[bar])
            {
                if (!element.Notes.Any(n => n.Tied))
                    continue;
                var next = Following(track, bar, element);
                foreach (var note in element.Notes)
                    if (note.Tied && (next is null || !next.Value.Element.Has(note.Pitch)))
                        note.Tied = false;
            }
    }

    private static void AddPieces(List<Element> measure, Fraction start, Fraction length, TimeSig time,
        IReadOnlyList<Pitch> pitches, bool tiedWithin, bool tiedAtEnd, List<(int, Element)>? made, int bar)
    {
        var pieces = Durations.IsOneNote(length) && pitches.Count > 0
            ? new List<Fraction> { length }
            : Durations.SplitByMetre(start, length, time);
        var at = start;
        for (var i = 0; i < pieces.Count; i++)
        {
            var tied = i < pieces.Count - 1 ? tiedWithin : tiedAtEnd;
            var element = new Element
            {
                Offset = at,
                Duration = pieces[i],
                Notes = pitches.Select(p => new Note { Pitch = p, Tied = tied }).ToList(),
            };
            if (Durations.TryTuplet(pieces[i], out _, out var actual, out var normal))
            {
                element.TupletActual = actual;
                element.TupletNormal = normal;
            }
            element.Sort();
            measure.Add(element);
            made?.Add((bar, element));
            at += pieces[i];
        }
    }

    /// <summary>Moves or resizes a tied chain as the one note it is: the
    /// pieces come out, and the note goes back in at its new place and
    /// length, split and tied afresh. Returns null, or why not; then
    /// nothing has changed.</summary>
    public string? Retime(Track track, List<(int Bar, Element Element)> chain, Pos start, Fraction duration,
        List<(int Bar, Element Element)>? made = null)
    {
        if (duration <= Fraction.Zero)
            return "Can't be shorter";
        var before = track.Measures.Select(m => m.Select(e => e.Clone()).ToList()).ToList();
        var bars = Bars.Count;
        var pitches = chain[0].Element.Notes.Select(n => n.Pitch).ToList();
        var tiedOut = chain[^1].Element.Notes.Count > 0 && chain[^1].Element.Notes.All(n => n.Tied);
        var marks = chain[0].Element.Marks;
        var played = chain[0].Element.Notes.Select(n => (n.Pitch, n.Velocity, n.Late, n.Release)).ToList();
        foreach (var (b, e) in chain)
            track.Measures[b].Remove(e);
        var refusal = pitches.Count > 0 && made is null
            ? PlaceOrJoin(track, start, duration, pitches, tiedOut)
            : Place(track, start, duration, pitches, tiedOut, made);
        if (refusal is null)
        {
            // The note is made afresh: its marks go with it, and how hard
            // each of its pitches is struck and how late it is played.
            if (Lookup(track, start) is At.On { Element: var remade })
            {
                remade.Marks |= marks;
                foreach (var (pitch, velocity, late, release) in played)
                    if (remade.Notes.FirstOrDefault(n => n.Pitch == pitch) is { } note)
                        (note.Velocity, note.Late, note.Release) = (velocity, late, release);
            }
            return null;
        }
        track.Measures = before;
        while (Bars.Count > bars)
            Bars.RemoveAt(Bars.Count - 1);
        foreach (var other in Tracks)
            while (other.Measures.Count > Bars.Count)
                other.Measures.RemoveAt(other.Measures.Count - 1);
        return refusal;
    }

    /// <summary>The length of a chain, start to end.</summary>
    public static Fraction Length(List<(int Bar, Element Element)> chain)
    {
        var total = Fraction.Zero;
        foreach (var (_, e) in chain)
            total += e.Duration;
        return total;
    }

    // -- Repeats --

    /// <summary>The repeat a measure is in, first measure to last: from
    /// the start sign before it, or with none from the end of the repeat
    /// before or the beginning of the piece, to the end sign after it.</summary>
    public (int Start, int End)? RepeatAt(int bar)
    {
        var end = -1;
        for (var i = Math.Max(bar, 0); i < Bars.Count && end < 0; i++)
        {
            if (i > bar && Bars[i].RepeatStart)
                return null;
            if (Bars[i].RepeatEnd > 0)
                end = i;
        }
        if (end < 0)
            return null;
        var start = 0;
        for (var i = end; i >= 0; i--)
        {
            if (Bars[i].RepeatStart)
            {
                start = i;
                break;
            }
            if (i < end && Bars[i].RepeatEnd > 0)
            {
                start = i + 1;
                break;
            }
        }
        return start <= bar ? (start, end) : null;
    }

    /// <summary>Takes a repeat's signs off; the music stays as it is.</summary>
    public void RemoveRepeat(int start, int end)
    {
        Bars[start].RepeatStart = false;
        Bars[end].RepeatEnd = 0;
    }

    /// <summary>Makes measures start to end a repeat, played twice. A
    /// repeat does not hold another, so any it would overlap gives way:
    /// this is also how a repeat's range is changed.</summary>
    public void AddRepeat(int start, int end)
    {
        for (var bar = start; bar <= end; bar++)
            if (RepeatAt(bar) is { } old)
                RemoveRepeat(old.Start, old.End);
        Bars[start].RepeatStart = true;
        Bars[end].RepeatEnd = 2;
    }

    private bool HasEnding(int bar) => Passengers.Any(p => p.Key.Bar == bar && p.Value.Any(v =>
        v.Xml.StartsWith("<barline", StringComparison.Ordinal) && v.Xml.Contains("<ending", StringComparison.Ordinal)));

    /// <summary>Writes a repeat out: its measures are copied after it, in
    /// every track, once for each further time it is played, and its
    /// signs come off. Everything after moves later. Returns null, or why
    /// not; then nothing has changed.</summary>
    public string? ExpandRepeat(int start, int end, out int added)
    {
        added = 0;
        for (var bar = start; bar <= Math.Min(end + 1, Bars.Count - 1); bar++)
            if (HasEnding(bar))
                return "A repeat with numbered endings can't be expanded yet";
        var times = Math.Max(Bars[end].RepeatEnd, 2);
        var length = end - start + 1;
        added = length * (times - 1);
        RemoveRepeat(start, end);
        // Going back, the time, key, and tempo were the first measure's
        // again: the copy says so where they changed on the way.
        var (time, key, tempo) = (TimeAt(start), KeyAt(start), TempoAt(start));
        var (endTime, endKey, endTempo) = (TimeAt(end), KeyAt(end), TempoAt(end));
        var shift = added;
        Passengers = Passengers.ToDictionary(
            p => p.Key.Bar > end ? (p.Key.Part, p.Key.Bar + shift) : p.Key, p => p.Value);
        var riding = Passengers.Where(p => p.Key.Bar >= start && p.Key.Bar <= end).ToList();
        for (var copy = 0; copy < added; copy++)
        {
            var from = start + copy % length;
            var at = end + 1 + copy;
            var bar = Bars[from].Clone();
            if (from == start)
            {
                bar.Time = time != endTime ? time : null;
                bar.Key = key != endKey ? key : null;
                bar.Tempo = tempo != endTempo ? tempo : null;
            }
            Bars.Insert(at, bar);
            foreach (var track in Tracks)
                track.Measures.Insert(at, track.Measures[from].Select(e => e.Clone()).ToList());
            foreach (var passenger in riding.Where(p => p.Key.Bar == from))
                Passengers[(passenger.Key.Part, at)] = passenger.Value.ToList();
        }
        // A note tied out of the repeat's last measure is tied to what
        // follows it now, if that is the same note.
        foreach (var track in Tracks)
            FixTies(track);
        return null;
    }

    /// <summary>What a time signature at this measure would cut off: true
    /// when a measure it governs holds something past the new length.</summary>
    public bool TimeWouldCut(int bar, TimeSig time)
    {
        for (var i = bar; i < Bars.Count; i++)
        {
            if (i > bar && Bars[i].Time is not null)
                break;
            if (Bars[i].Length is not null)
                continue;
            if (Tracks.Any(t => t.Measures[i].Any(e => e.End > time.Length)))
                return true;
        }
        return false;
    }
}

/// <summary>Note values: which lengths one note can write, and how a
/// length that none can is split.</summary>
public static class Durations
{
    /// <summary>Whether one note can write this length: a value from a
    /// breve to a 128th, with up to two dots.</summary>
    public static bool IsWritable(Fraction length) => TryWritten(length, out _, out _);

    /// <summary>The value and dots that write a length. Value is a power
    /// of two: 1 is a breve, 0 a whole note, -1 a half, down to -7.</summary>
    public const int Shortest = -7;

    /// <summary>A length that is one note of a tuplet: a third of a
    /// quarter is an eighth, three in the time of two. The odd part of
    /// the length says which tuplet: 3 in 2, 5 in 4, 7 in 4.</summary>
    public static bool TryTuplet(Fraction length, out Fraction written, out int actual, out int normal)
    {
        written = length;
        actual = normal = 1;
        var odd = length.Den;
        while (odd % 2 == 0)
            odd /= 2;
        if (odd != 3 && odd != 5 && odd != 7)
            return false;
        var candidate = length * new Fraction(odd, odd == 3 ? 2 : 4);
        if (!IsWritable(candidate))
            return false;
        written = candidate;
        actual = (int)odd;
        normal = odd == 3 ? 2 : 4;
        return true;
    }

    /// <summary>Whether one note writes this length, plainly or in a tuplet.</summary>
    public static bool IsOneNote(Fraction length) => IsWritable(length) || TryTuplet(length, out _, out _, out _);

    private static bool IsBinary(Fraction x)
    {
        var den = x.Den;
        while (den % 2 == 0)
            den /= 2;
        return den == 1;
    }

    /// <summary>The next piece of a split that is off the plain grid, or
    /// ends off it: a tuplet's note. Zero when plain values will do.</summary>
    private static Fraction TupletPiece(Fraction at, Fraction left, Fraction beat)
    {
        if (IsBinary(at))
            return !IsBinary(left) && TryTuplet(left, out _, out _, out _) ? left : Fraction.Zero;
        // Inside a tuplet: up to the end of the beat, in one note if one
        // will do, else the largest of the tuplet's notes that starts here.
        var limit = Fraction.Min(left, beat * ((at / beat).Floor + 1) - at);
        if (TryTuplet(limit, out _, out _, out _))
            return limit;
        var odd = at.Den;
        while (odd % 2 == 0)
            odd /= 2;
        if (odd == 3 || odd == 5 || odd == 7)
            for (var value = 1; value >= Shortest; value--)
            {
                var t = Value(value) * new Fraction(odd == 3 ? 2 : 4, odd);
                if (t <= limit && (at / t).IsWhole)
                    return t;
            }
        return limit;
    }

    public static bool TryWritten(Fraction length, out int value, out int dots)
    {
        for (dots = 0; dots <= 2; dots++)
        {
            // length = base * (2 - 1/2^dots) = base * (2^(dots+1) - 1) / 2^dots
            var plain = length * new Fraction(1L << dots, (1L << (dots + 1)) - 1);
            for (value = 1; value >= Shortest; value--)
                if (plain == Value(value))
                    return true;
        }
        value = 0;
        dots = 0;
        return false;
    }

    public static Fraction Value(int value) => value >= 0 ? new Fraction(1L << value) : new Fraction(1, 1L << -value);

    /// <summary>A length as the values that fill it, from a place in a
    /// measure, split where the metre splits: nothing crosses a beat it
    /// does not start on, and in compound time a whole beat is a dotted
    /// value. This is how rests are written, and how a note too odd for
    /// one value is tied.</summary>
    public static List<Fraction> SplitByMetre(Fraction start, Fraction length, TimeSig time)
    {
        var pieces = new List<Fraction>();
        var at = start;
        var end = start + length;
        var beat = time.Beat;
        var guard = 0;
        while (at < end && guard++ < 512)
        {
            var left = end - at;
            Fraction piece;
            var onBeat = (at / beat).IsWhole;
            if (TupletPiece(at, left, beat) is { IsZero: false } tuplet)
                piece = tuplet;
            else if (time.IsCompound && onBeat && left >= beat)
            {
                // Whole beats of compound time: one, or two together.
                var onPair = (at / (beat * 2)).IsWhole;
                piece = onPair && left >= beat * 2 && IsWritable(beat * 2) ? beat * 2 : beat;
            }
            else
            {
                // The largest plain value that starts on its own grid and
                // fits; inside a compound beat, not past the beat's end.
                var limit = left;
                if (time.IsCompound)
                    limit = Fraction.Min(limit, beat * ((at / beat).Floor + 1) - at);
                piece = Fraction.Zero;
                for (var value = 1; value >= Shortest; value--)
                {
                    var v = Value(value);
                    if (v <= limit && (at / v).IsWhole)
                    {
                        piece = v;
                        break;
                    }
                }
                if (piece.IsZero)
                    piece = limit;
            }
            pieces.Add(piece);
            at += piece;
        }
        return pieces;
    }
}
