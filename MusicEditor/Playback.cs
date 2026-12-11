namespace Lightspeed.MusicEditor;

/// <summary>A note as it is played: which part plays it, where it starts
/// and how long it sounds, in quarter notes from the start of the route,
/// its pitch as MIDI counts keys, and how hard it is struck, 0 to 1.</summary>
public readonly record struct PlayedNote(int Part, double Start, double Length, float Pitch, float Velocity);

/// <summary>The score as it is played from its first bar to its last,
/// repeats taken: every note of every part with its time in quarter
/// notes, the bars in the order they come, and the tempo.</summary>
public sealed class Performance
{
    /// <summary>One bar as it is played: which bar, the beat it starts
    /// on, and how many beats it lasts.</summary>
    public readonly record struct Played(int Bar, double Start, double Length);

    public List<Played> Bars { get; } = new();
    public List<PlayedNote> Notes { get; } = new();
    public List<(double Beat, double Bpm)> Tempo { get; } = new();

    /// <summary>How many beats the whole lasts.</summary>
    public double Length => Bars.Count == 0 ? 0 : Bars[^1].Start + Bars[^1].Length;

    /// <summary>The bars of a score one after another, each once, with
    /// no repeat taken: beats as the score counts them from its start,
    /// for bringing notes that are in it to a grid.</summary>
    /// <param name="again">The bars come round a second time, so that
    /// what follows the last is the first: a section's.</param>
    public static Performance Straight(Score score, bool again = false)
    {
        var straight = new Performance();
        var clock = 0.0;
        for (var pass = 0; pass < (again ? 2 : 1); pass++)
            for (var bar = 0; bar < score.Bars.Count; bar++)
            {
                var length = score.BarLength(bar).ToDouble() * 4;
                straight.Bars.Add(new Played(bar, clock, length));
                clock += length;
            }
        return straight;
    }

    /// <summary>The beat a place is played at, the first time its bar
    /// comes up; null for a bar that is never played.</summary>
    public double? BeatOf(Pos pos)
    {
        var index = Bars.FindIndex(b => b.Bar == pos.Bar);
        return index < 0 ? null : Bars[index].Start + pos.Offset.ToDouble() * 4;
    }

    /// <summary>The bar a beat falls in, as an index into <see cref="Bars"/>.</summary>
    public int IndexAt(double beat) => Math.Max(0, Bars.FindLastIndex(b => b.Start <= beat));

    /// <summary>The place a beat falls on: its bar and how far into it.
    /// The offset is rounded to a 128th of a whole note.</summary>
    public Pos PosAt(double beat)
    {
        if (Bars.Count == 0)
            return new Pos(0, Fraction.Zero);
        var bar = Bars[IndexAt(beat)];
        var into = Math.Clamp(beat - bar.Start, 0, Math.Max(0, bar.Length));
        return new Pos(bar.Bar, new Fraction((long)Math.Round(into * 32), 128));
    }

    /// <summary>How many bars past the end a recording's clicks carry on for.</summary>
    public const int CarriedBars = 500;

    /// <summary>A beat of the metronome, where a bar is clicked beat by beat.</summary>
    public const int Beat = 1;

    /// <summary>The first beat of a bar, which is clicked higher.</summary>
    public const int Bar = 2;

    /// <summary>A division of a beat, which is clicked quieter.</summary>
    public const int Division = 0;

    /// <summary>One bar's clicks, each how far into the bar it is, in
    /// quarter notes, and which kind it is. A bar is clicked on its
    /// counted beats; with <paramref name="divisions"/>, a bar in
    /// compound time, whose beat is three of its units, is clicked on
    /// every unit, the ones between the beats quieter.</summary>
    private static IEnumerable<(double At, int Kind)> BarClicks(TimeSig time, double length, bool divisions)
    {
        var beat = time.Beat.ToDouble() * 4;
        var every = divisions && time.IsCompound ? 3 : 1;
        var step = beat / every;
        for (var i = 0; i * step < length - 1e-9; i++)
            yield return (i * step, i == 0 ? Bar : i % every == 0 ? Beat : Division);
    }

    /// <summary>The metronome's clicks: one on every counted beat of
    /// every bar, the first of each marked, and a bar of them before
    /// <paramref name="from"/> for the count-in. Also how long that
    /// count-in is, in beats. With <paramref name="carryOn"/> the clicks
    /// go on past the last bar, in its time signature, for a recording
    /// that runs into bars not yet written; with
    /// <paramref name="divisions"/>, compound time is clicked on its
    /// divisions too.</summary>
    public (List<(double Beat, int Kind)> Clicks, double CountIn) Clicks(Score score, double from, bool countIn,
        bool carryOn = false, bool divisions = false)
    {
        var clicks = new List<(double, int)>();
        var before = 0.0;
        if (countIn && Bars.Count > 0)
        {
            // One bar of the time signature playing starts in, ending on
            // the beat it starts from.
            var time = score.TimeAt(Bars[IndexAt(from)].Bar);
            before = time.Length.ToDouble() * 4;
            foreach (var (at, kind) in BarClicks(time, before, divisions))
                clicks.Add((from - before + at, kind));
        }
        foreach (var bar in Bars)
            foreach (var (at, kind) in BarClicks(score.TimeAt(bar.Bar), bar.Length, divisions))
                if (bar.Start + at >= from - 1e-9)
                    clicks.Add((bar.Start + at, kind));
        if (carryOn)
        {
            var time = score.TimeAt(score.Bars.Count);
            var length = time.Length.ToDouble() * 4;
            for (var bar = 0; bar < CarriedBars; bar++)
                foreach (var (at, kind) in BarClicks(time, length, divisions))
                    clicks.Add((Length + bar * length + at, kind));
        }
        return (clicks, before);
    }
}

/// <summary>When the metronome clicks.</summary>
public enum MetronomeMode
{
    Off,
    Recording,
    Always,
}

/// <summary>The score as sound: the performance pass, and the player that
/// keeps the engine's notes those of the score and says where it is.</summary>
public sealed class Playback
{
    /// <summary>How hard a note is struck when nothing says: mezzo forte.</summary>
    public const float Velocity = 80 / 127f;

    /// <summary>How far into the note after it a slurred note is held, in beats.</summary>
    public const double Slurred = 0.03;

    /// <summary>How far short of the note after it a note is let go that
    /// Quantize parts from it, in beats: 5 milliseconds at 120 beats a
    /// minute, which no instrument takes for held into it.</summary>
    public const double Parted = 0.01;

    /// <summary>The MIDI channel a part has in a file, for another
    /// program that plays it by MIDI: its place in the score, stepping
    /// over channel 10, which is drums.</summary>
    public static int ChannelFor(int part)
    {
        var channel = part % 15;
        return channel >= 9 ? channel + 1 : channel;
    }

    /// <summary>How long a note that says when it is let go sounds from
    /// its strike, in beats; null for one that does not say. Its end is
    /// where the note after it in its voice is struck, where one starts
    /// as this ends, and otherwise as long as it is written after its
    /// own strike; it is let go <see cref="Note.Release"/> after that.</summary>
    /// <param name="bar">The bar of its last tied piece.</param>
    /// <param name="last">Its last tied piece.</param>
    /// <param name="length">How long it is written, all its pieces, in beats.</param>
    /// <param name="late">How much later than written it is struck.</param>
    public static double? Sounding(Score score, Track track, int bar, Element last, Note note, double length, double late) =>
        note.Release is { } release ? length + release + Into(score, track, bar, last, late) : null;

    /// <summary><see cref="Note.Release"/> for a note that sounds for so
    /// long from its strike: what <see cref="Sounding"/> gives that back from.</summary>
    public static double ReleaseOf(Score score, Track track, int bar, Element last, double length, double late, double sounding) =>
        sounding - length - Into(score, track, bar, last, late);

    /// <summary>How long after one note of a slide the next is struck,
    /// in milliseconds: as near together as makes no difference, with
    /// the first still certainly begun, so that how the slide goes is
    /// the instrument's glide alone.</summary>
    public const double SlideGap = 2;

    /// <summary>How long a note of a slide is held after the next is
    /// down, in milliseconds: both are held at once, which is what makes
    /// an instrument glide, and the first is gone before the last is let
    /// go, so that nothing goes back to it.</summary>
    public const double SlideHeld = 10;

    /// <summary>How much further a note's end is from its strike than it
    /// is written: by how much later the note after it is struck than
    /// it was itself, and nothing where no note starts as it ends.</summary>
    private static double Into(Score score, Track track, int bar, Element last, double late) =>
        score.Following(track, bar, last) is { } after && !after.Element.IsRest
            ? after.Element.Notes.Min(n => n.Late) - late : 0;

    /// <summary>The score as it is played. Tied notes are one note.</summary>
    /// <param name="loops">How many times over the whole of it is played:
    /// a section heard on its own goes round.</param>
    public static Performance Perform(Score score, int loops = 1)
    {
        var performance = new Performance();
        var once = Route(score);
        var route = Enumerable.Repeat(once, Math.Max(1, loops)).SelectMany(r => r).ToList();
        var clock = 0.0;
        double? tempo = null;
        foreach (var bar in route)
        {
            var length = score.BarLength(bar).ToDouble() * 4;
            performance.Bars.Add(new Performance.Played(bar, clock, length));
            var here = score.TempoAt(bar);
            if (here != tempo)
                performance.Tempo.Add((clock, here));
            tempo = here;
            clock += length;
        }

        foreach (var track in score.Tracks)
        {
            foreach (var (b, start, _) in performance.Bars)
            {
                var bpm = score.TempoAt(b);
                foreach (var element in track.Measures[b])
                {
                    if (element.IsRest)
                        continue;
                    performance.Notes.AddRange(Played(score, track, b, element, start, bpm, tiedToo: false));
                }
            }
        }
        performance.Notes.Sort((a, b) => a.Start.CompareTo(b.Start));
        return performance;
    }

    /// <summary>The notes of one element as they are played: when each
    /// is struck, for how long it sounds, and how hard, by its length,
    /// its marks, how it was played in, and what follows it. What plays
    /// the piece and what sounds a note as it is landed on both ask
    /// here, so that the one is heard as the other plays it.</summary>
    /// <param name="start">The beat its bar starts on.</param>
    /// <param name="tiedToo">A piece tied into from before is given too,
    /// which playing the piece leaves to the note it is tied from.</param>
    public static List<PlayedNote> Played(Score score, Track track, int b, Element element, double start, double bpm,
        bool tiedToo)
    {
        var played = new List<PlayedNote>();
        var previous = score.Preceding(track, b, element);
        // A slide's notes are struck one after another, SlideGap apart, each let
        // go just after the next is down. One played in, its notes struck when
        // they were, is as it was played.
        var slid = element.Slid is { } order && order.All(n => Math.Abs(n.Late - order[0].Late) < 1e-9) ? order : null;
        foreach (var note in element.Slid ?? element.Notes)
        {
            // The second piece of a tie is already sounding.
            if (!tiedToo && previous is { } before && before.Element.Notes.Any(n => n.Tied && n.Pitch == note.Pitch))
                continue;
            var place = slid?.IndexOf(note) ?? 0;
            // A tied note lasts as long as its pieces do.
            var (endBar, end, whole) = score.Whole(track, b, element, note);
            var length = whole.ToDouble() * 4;
            var marks = element.Marks;
            var millisecond = bpm / 60000;
            var written = start + element.Offset.ToDouble() * 4;
            var struck = Math.Max(0, written + note.Late) + place * SlideGap * millisecond;
            var late = struck - written;
            // A note played in sounds until its key came up. Else
            // the marks: staccato is half the note, tenuto all of
            // it, and otherwise it stops a little short, by 20 ms
            // or a tenth of itself; the accents are louder.
            var sounding = Sounding(score, track, endBar, end, note, length, late)
                ?? ((marks & Marks.Staccato) != 0 ? length * 0.5
                : (marks & Marks.Tenuto) != 0 ? length - millisecond
                : length - Math.Min(20 * millisecond, length * 0.1));
            if (score.Following(track, endBar, end) is { } after && !after.Element.IsRest)
            {
                // From its strike to where the note after is struck.
                var reach = length + after.Element.Notes.Min(n => n.Late) - late;
                // A slur holds it until that note is down, wherever
                // the two are struck: an instrument slurs or glides
                // only where both are held at once. Played further
                // into it than that, it is as it was played.
                if ((marks & Marks.Slur) != 0)
                    sounding = note.Release is null ? reach + Slurred : Math.Max(sounding, reach + Slurred);
                // The same pitch struck again is let go first.
                if (after.Element.Has(note.Pitch))
                    sounding = Math.Min(sounding, reach - millisecond);
            }
            if (slid is not null)
                sounding = place < slid.Count - 1 ? (SlideGap + SlideHeld) * millisecond : sounding - place * SlideGap * millisecond;
            sounding = Math.Max(millisecond, sounding);
            var velocity = note.Velocity > 0 ? note.Velocity / 127f
                : (marks & Marks.Marcato) != 0 ? 118 / 127f
                : (marks & Marks.Accent) != 0 ? 104 / 127f : Velocity;
            played.Add(new PlayedNote(track.Part,
                struck, sounding,
                Math.Clamp(note.Pitch.Midi + track.Chromatic, 0, 127), velocity));
        }
        return played;
    }

    /// <summary>How long a note sounds at most when it is heard as it is
    /// landed on or typed, in milliseconds: a note shorter than this is
    /// heard for as long as it lasts.</summary>
    public const double Preview = 350;

    /// <summary>One note to be heard now: its key, how long from now it
    /// is struck, for how long it sounds, in milliseconds, and how hard.</summary>
    public readonly record struct Heard(int Midi, double After, double Milliseconds, float Velocity);

    /// <summary>An element as it is heard when it is landed on (Rory, 10
    /// December 2026): as it is played, its velocity, its accents and
    /// staccato and the rest, and for as long as it lasts where that is
    /// shorter than <see cref="Preview"/>. A slide is its notes one
    /// after another.</summary>
    /// <param name="only">The notes of it to hear; all of them with none.</param>
    public static List<Heard> Hearing(Score score, Track track, int bar, Element element, IReadOnlyCollection<Note>? only = null)
    {
        var bpm = score.TempoAt(bar);
        var notes = element.Slid ?? element.Notes;
        var played = Played(score, track, bar, element, 0, bpm, tiedToo: true);
        var heard = new List<Heard>();
        for (var i = 0; i < played.Count && i < notes.Count; i++)
        {
            if (only is not null && !only.Contains(notes[i]))
                continue;
            var slides = element.Slid is not null && only is null;
            heard.Add(new Heard((int)played[i].Pitch, slides ? i * AuditionGap : 0,
                slides && i < notes.Count - 1 ? AuditionGap + SlideHeld : Math.Min(Preview, played[i].Length * 60000 / bpm),
                played[i].Velocity));
        }
        return heard;
    }

    /// <summary>Sounds notes now, on a strip, each as it says.</summary>
    public void Audition(IReadOnlyList<Heard> notes, int strip)
    {
        if (Playing)
            return;
        ReleaseAuditions();
        var now = _now();
        foreach (var note in notes)
        {
            var midi = Math.Clamp(note.Midi, 0, 127);
            var id = 0x1000_0000 | (_auditioned++ & 0xFFFF);
            if (note.After <= 0)
                _engine.NoteOn(strip, id, midi, note.Velocity);
            else
                _auditionOns.Add((now + note.After, strip, id, midi, note.Velocity));
            _auditionOffs.Add((now + note.After + note.Milliseconds, strip, id, midi));
        }
    }

    /// <summary>The measures in the order they are played: repeat signs
    /// send the music back, and a numbered ending is played only on its
    /// own time through. The repeat signs are the bars' own; the endings
    /// are read from the barlines a file carried (they are passengers,
    /// not part of the model). Segno, coda, and da capo are not followed.</summary>
    public static List<int> Route(Score score)
    {
        var count = score.Bars.Count;
        var forward = new bool[count];
        var backward = new int[count];
        var endings = new HashSet<int>?[count];
        HashSet<int>? open = null;
        for (var b = 0; b < count; b++)
        {
            var closes = false;
            forward[b] = score.Bars[b].RepeatStart;
            backward[b] = score.Bars[b].RepeatEnd;
            foreach (var xml in score.Passengers.Where(p => p.Key.Bar == b).SelectMany(p => p.Value).Select(v => v.Xml))
            {
                if (!xml.StartsWith("<barline", StringComparison.Ordinal))
                    continue;
                System.Xml.Linq.XElement barline;
                try
                {
                    barline = System.Xml.Linq.XElement.Parse(xml);
                }
                catch (System.Xml.XmlException)
                {
                    continue;
                }
                if (barline.Element("ending") is { } ending)
                {
                    if (ending.Attribute("type")?.Value == "start")
                        open = (ending.Attribute("number")?.Value ?? "1")
                            .Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                            .Select(n => int.TryParse(n, out var number) ? number : 1).ToHashSet();
                    else
                        closes = true;
                }
            }
            endings[b] = open;
            if (closes)
                open = null;
        }

        var route = new List<int>();
        var (i, sectionStart, pass) = (0, 0, 1);
        while (i < count && route.Count < count * 32)
        {
            if (forward[i] && i != sectionStart)
            {
                sectionStart = i;
                pass = 1;
            }
            if (endings[i] is { } numbers && !numbers.Contains(pass))
            {
                i++;
                continue;
            }
            route.Add(i);
            if (backward[i] > 0)
            {
                // An ending numbered up to 2 is played twice over: there
                // is a third time through after it.
                var times = endings[i] is { } own ? Math.Max(backward[i], own.Max() + 1) : backward[i];
                if (pass < times)
                {
                    pass++;
                    i = sectionStart;
                    continue;
                }
                sectionStart = i + 1;
                pass = 1;
            }
            else if (endings[i] is not null && (i + 1 >= count || !ReferenceEquals(endings[i + 1], endings[i])))
            {
                // The last ending: what follows is a new stretch.
                sectionStart = i + 1;
                pass = 1;
            }
            i++;
        }
        return route;
    }

    private readonly IEngine _engine;
    private readonly Func<double> _now;
    private readonly List<(double At, int Strip, uint Id, float Pitch)> _auditionOffs = new();
    private Performance _performance = new();
    private uint _auditioned;
    private List<(double Beat, double Bpm)>? _sentTempo;
    private List<(double Start, double Length)>? _sentBars;
    private bool _recording;

    public Playback(IEngine engine, Func<double> now)
    {
        _engine = engine;
        _now = now;
    }

    public bool Playing => _engine.Playing;

    /// <summary>The performance the engine has.</summary>
    public Performance Performance => _performance;

    /// <summary>When the metronome clicks: never, while recording only
    /// (with a bar counted in first), or whenever the piece plays.</summary>
    public MetronomeMode Metronome { get; set; } = MetronomeMode.Recording;

    /// <summary>Whether compound time is clicked on its divisions.</summary>
    public bool ClickDivisions { get; set; }

    /// <summary>Gives the engine the score as it now is: each part's
    /// notes to its strip, the tempo, and the bars. Called after every
    /// change, playing or not, so what is heard is what is written.</summary>
    public void Sync(Score score, Func<int, int?> stripOf, int loops = 1)
    {
        _performance = Perform(score, loops);
        var strips = new HashSet<int>();
        foreach (var part in score.Tracks.Select(t => t.Part).Distinct())
        {
            if (stripOf(part) is not { } strip)
                continue;
            strips.Add(strip);
            var notes = _performance.Notes.Where(n => n.Part == part)
                .Select(n => new EngineNote(n.Start, n.Length, n.Pitch, n.Velocity)).ToList();
            // Only a strip whose notes have changed is given them again (Rory, 10 December 2026:
            // "we shouldn't resend notes"). Until that day the engine let go every note a strip
            // was sounding whenever it was given notes while playing, so that going to another
            // track, which gave every strip its notes again, cut them all off; it now keeps what
            // is still among them (CalmDAW's `set_notes`), and this is no more than not asking.
            if (_sentNotes.TryGetValue(strip, out var sent) && sent.SequenceEqual(notes))
                continue;
            _sentNotes[strip] = notes;
            _engine.SetNotes(strip, notes);
        }
        foreach (var gone in _sentNotes.Keys.Where(strip => !strips.Contains(strip)).ToList())
            _sentNotes.Remove(gone);
        // The tempo and the bars only when they have changed: setting them
        // holds the engine's rendering up for a moment, which notes do not.
        var bars = _performance.Bars.Select(b => (b.Start, b.Length)).ToList();
        if (_sentTempo is null || !_sentTempo.SequenceEqual(_performance.Tempo))
            _engine.SetTempo(_sentTempo = _performance.Tempo.ToList());
        if (_sentBars is null || !_sentBars.SequenceEqual(bars))
            _engine.SetBars(_sentBars = bars);
    }

    /// <summary>The notes each strip was last given.</summary>
    private readonly Dictionary<int, List<EngineNote>> _sentNotes = new();

    private double _located = double.NaN;

    /// <summary>Stopped, tells the engine where the cursor is, so that
    /// the automation lanes hold their values there and a note sounded
    /// by hand is heard as it will be at that place. A place past the
    /// end is as far past it as it is written. Called as the cursor
    /// moves; the engine is told only when the place has changed.</summary>
    public void Follow(Score score, Pos pos)
    {
        if (Playing)
        {
            // Stopping leaves the song where it stopped: the cursor's place is told again.
            _located = double.NaN;
            return;
        }
        var beat = _performance.BeatOf(pos)
            ?? _performance.Length + (score.Absolute(pos) - score.Absolute(new Pos(score.Bars.Count, Fraction.Zero))).ToDouble() * 4;
        if (beat != _located)
            _engine.Locate(_located = beat);
    }

    /// <summary>Where the playhead is: the bar being played, the beat
    /// counted from 1, and how far through that beat as a percentage.
    /// Null when nothing is playing.</summary>
    public (int Bar, int Beat, int Percent)? Playhead(Score score)
    {
        if (!Playing || _performance.Bars.Count == 0)
            return null;
        var now = _engine.Beat;
        var (bar, start, _) = _performance.Bars[_performance.IndexAt(now)];
        var beats = Math.Max(0, now - start) / (score.TimeAt(bar).Beat.ToDouble() * 4);
        var whole = (int)Math.Floor(beats);
        return (bar, whole + 1, Math.Min(99, (int)Math.Floor((beats - whole) * 100)));
    }

    /// <summary>Plays from a place, the first time its bar comes up.
    /// It clicks as <see cref="Metronome"/> says, and where it clicks
    /// for a recording it counts a bar in first. False where there is
    /// nothing to play.</summary>
    public bool Play(Score score, Pos from, bool recording = false)
    {
        if (_performance.BeatOf(from) is not { } beat)
            return false;
        // A note the place is part way through is something to play: it is struck there.
        if (!recording && !_performance.Notes.Any(n => n.Start + n.Length > beat + 1e-9) && AudioEnd <= beat + 1e-9)
            return false;
        ReleaseAuditions();
        _recording = recording;
        _from = beat;
        _engine.Play(beat, Click(score));
        return true;
    }

    private double _from;

    /// <summary>The beat the last audio on a track ends on, which may be
    /// past the last bar: there is something to play until then, and
    /// playing goes on to there. Nothing where there is no audio.</summary>
    public double AudioEnd { get; set; }

    /// <summary>While the piece plays, goes on from another place, at
    /// once (Rory, 11 December 2026): the first time its bar comes up.
    /// What was sounding and is part way through there sounds on, what
    /// is not is let go, and what is part way through there and was not
    /// sounding is struck (CalmDAW's <c>jump</c>). The metronome clicks
    /// on from there. A recording is not moved, nor is anything for a
    /// place past the last bar. False where nothing was done.</summary>
    public bool Jump(Score score, Pos to)
    {
        if (!Playing || _recording || _performance.BeatOf(to) is not { } beat)
            return false;
        _from = beat;
        _engine.Jump(beat);
        Click(score);
        return true;
    }

    /// <summary>Gives the engine the metronome's clicks for what is
    /// playing, as <see cref="Metronome"/> and <see cref="ClickDivisions"/>
    /// now say, and says how long the count in is. The engine takes them
    /// up from where it is.</summary>
    private double Click(Score score)
    {
        var clicking = Metronome == MetronomeMode.Always || (_recording && Metronome == MetronomeMode.Recording);
        var (clicks, countIn) = clicking
            ? _performance.Clicks(score, _from, countIn: _recording, carryOn: _recording, divisions: ClickDivisions)
            : (new List<(double, int)>(), 0.0);
        _engine.SetClicks(clicks);
        return countIn;
    }

    /// <summary>The metronome was changed: while the piece plays or is
    /// recorded, it clicks as it is now set from here on. A count in
    /// under way is not made longer or shorter.</summary>
    public void MetronomeChanged(Score score)
    {
        if (Playing)
            Click(score);
    }

    public void Stop()
    {
        ReleaseAuditions();
        _recording = false;
        _engine.Stop();
    }

    private void ReleaseAuditions()
    {
        // What has not been struck yet is not let go either.
        foreach (var (_, strip, id, pitch) in _auditionOffs.Where(off => _auditionOns.All(on => on.Id != off.Id)))
            _engine.NoteOff(strip, id, pitch);
        _auditionOffs.Clear();
        _auditionOns.Clear();
    }

    /// <summary>Sounds pitches briefly, now, on a strip: what a note
    /// sounds like as it is typed or landed on.</summary>
    /// <param name="chromatic">How many semitones higher the track
    /// sounds than it is written.</param>
    /// <param name="slide">The pitches are a slide's, in the order they
    /// are struck: each a tick of the program after the one before, which
    /// is then let go, and the last sounding on.</param>
    public void Audition(IEnumerable<Pitch> pitches, int strip, double milliseconds = 350, int chromatic = 0,
        bool slide = false)
    {
        var all = pitches.ToList();
        Audition(all.Select((pitch, place) => new Heard(pitch.Midi + chromatic, slide ? place * AuditionGap : 0,
            slide && place < all.Count - 1 ? AuditionGap + SlideHeld : milliseconds, Velocity)).ToList(), strip);
    }

    /// <summary>How long after one note of a slide heard as it is landed
    /// on the next is struck, in milliseconds: the notes are played by
    /// hand, from the program's ticker, which is not as fine as the
    /// engine's own playing.</summary>
    private const double AuditionGap = 12;

    private readonly List<(double At, int Strip, uint Id, float Pitch, float Velocity)> _auditionOns = new();

    /// <summary>Lets go what was auditioned once its time is up, and
    /// stops at the end of the piece. Called from the program's ticker.</summary>
    public void Tick()
    {
        var now = _now();
        for (var i = 0; i < _auditionOns.Count;)
        {
            var (at, strip, id, pitch, velocity) = _auditionOns[i];
            if (at > now)
            {
                i++;
                continue;
            }
            _engine.NoteOn(strip, id, pitch, velocity);
            _auditionOns.RemoveAt(i);
        }
        for (var i = _auditionOffs.Count - 1; i >= 0; i--)
        {
            var (at, strip, id, pitch) = _auditionOffs[i];
            if (at > now || _auditionOns.Any(on => on.Id == id))
                continue;
            _engine.NoteOff(strip, id, pitch);
            _auditionOffs.RemoveAt(i);
        }
        // Recording runs on past the end, into bars not yet written.
        if (Playing && !_recording && _engine.Beat >= Math.Max(_performance.Length, AudioEnd))
            _engine.Stop();
    }
}

/// <summary>The General MIDI instruments, in program order.</summary>
public static class Instruments
{
    public static readonly string[] Names =
    {
        "Acoustic Grand Piano", "Bright Acoustic Piano", "Electric Grand Piano", "Honky-tonk Piano",
        "Electric Piano 1", "Electric Piano 2", "Harpsichord", "Clavinet",
        "Celesta", "Glockenspiel", "Music Box", "Vibraphone", "Marimba", "Xylophone", "Tubular Bells", "Dulcimer",
        "Drawbar Organ", "Percussive Organ", "Rock Organ", "Church Organ", "Reed Organ", "Accordion", "Harmonica",
        "Tango Accordion",
        "Acoustic Guitar (nylon)", "Acoustic Guitar (steel)", "Electric Guitar (jazz)", "Electric Guitar (clean)",
        "Electric Guitar (muted)", "Overdriven Guitar", "Distortion Guitar", "Guitar Harmonics",
        "Acoustic Bass", "Electric Bass (finger)", "Electric Bass (pick)", "Fretless Bass", "Slap Bass 1", "Slap Bass 2",
        "Synth Bass 1", "Synth Bass 2",
        "Violin", "Viola", "Cello", "Contrabass", "Tremolo Strings", "Pizzicato Strings", "Orchestral Harp", "Timpani",
        "String Ensemble 1", "String Ensemble 2", "Synth Strings 1", "Synth Strings 2", "Choir Aahs", "Voice Oohs",
        "Synth Voice", "Orchestra Hit",
        "Trumpet", "Trombone", "Tuba", "Muted Trumpet", "French Horn", "Brass Section", "Synth Brass 1", "Synth Brass 2",
        "Soprano Sax", "Alto Sax", "Tenor Sax", "Baritone Sax", "Oboe", "English Horn", "Bassoon", "Clarinet",
        "Piccolo", "Flute", "Recorder", "Pan Flute", "Blown Bottle", "Shakuhachi", "Whistle", "Ocarina",
        "Lead 1 (square)", "Lead 2 (sawtooth)", "Lead 3 (calliope)", "Lead 4 (chiff)", "Lead 5 (charang)",
        "Lead 6 (voice)", "Lead 7 (fifths)", "Lead 8 (bass and lead)",
        "Pad 1 (new age)", "Pad 2 (warm)", "Pad 3 (polysynth)", "Pad 4 (choir)", "Pad 5 (bowed)", "Pad 6 (metallic)",
        "Pad 7 (halo)", "Pad 8 (sweep)",
        "FX 1 (rain)", "FX 2 (soundtrack)", "FX 3 (crystal)", "FX 4 (atmosphere)", "FX 5 (brightness)",
        "FX 6 (goblins)", "FX 7 (echoes)", "FX 8 (sci-fi)",
        "Sitar", "Banjo", "Shamisen", "Koto", "Kalimba", "Bagpipe", "Fiddle", "Shanai",
        "Tinkle Bell", "Agogo", "Steel Drums", "Woodblock", "Taiko Drum", "Melodic Tom", "Synth Drum", "Reverse Cymbal",
        "Guitar Fret Noise", "Breath Noise", "Seashore", "Bird Tweet", "Telephone Ring", "Helicopter", "Applause", "Gunshot",
    };
}
