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

    /// <summary>The metronome's clicks: one on every counted beat of
    /// every bar, the first of each marked, and a bar of them before
    /// <paramref name="from"/> for the count-in. Also how long that
    /// count-in is, in beats. With <paramref name="carryOn"/> the clicks
    /// go on past the last bar, in its time signature, for a recording
    /// that runs into bars not yet written.</summary>
    public (List<(double Beat, bool Accent)> Clicks, double CountIn) Clicks(Score score, double from, bool countIn,
        bool carryOn = false)
    {
        var clicks = new List<(double, bool)>();
        var before = 0.0;
        if (countIn && Bars.Count > 0)
        {
            // One bar of the time signature playing starts in, ending on
            // the beat it starts from.
            var time = score.TimeAt(Bars[IndexAt(from)].Bar);
            var beat = time.Beat.ToDouble() * 4;
            var count = Math.Max(1, (int)Math.Round(time.Length.ToDouble() * 4 / beat));
            before = count * beat;
            for (var i = 0; i < count; i++)
                clicks.Add((from - before + i * beat, i == 0));
        }
        foreach (var bar in Bars)
        {
            var beat = score.TimeAt(bar.Bar).Beat.ToDouble() * 4;
            for (var at = 0.0; at < bar.Length - 1e-9; at += beat)
                if (bar.Start + at >= from - 1e-9)
                    clicks.Add((bar.Start + at, at == 0));
        }
        if (carryOn)
        {
            var time = score.TimeAt(score.Bars.Count);
            var (beat, length) = (time.Beat.ToDouble() * 4, time.Length.ToDouble() * 4);
            for (var bar = 0; bar < CarriedBars; bar++)
                for (var at = 0.0; at < length - 1e-9; at += beat)
                    clicks.Add((Length + bar * length + at, at == 0));
        }
        return (clicks, before);
    }
}

/// <summary>The score as sound: the performance pass, and the player that
/// keeps the engine's notes those of the score and says where it is.</summary>
public sealed class Playback
{
    /// <summary>How hard a note is struck when nothing says: mezzo forte.</summary>
    public const float Velocity = 80 / 127f;

    /// <summary>The MIDI channel a part has in a file, for another
    /// program that plays it by MIDI: its place in the score, stepping
    /// over channel 10, which is drums.</summary>
    public static int ChannelFor(int part)
    {
        var channel = part % 15;
        return channel >= 9 ? channel + 1 : channel;
    }

    /// <summary>The score as it is played. Tied notes are one note.</summary>
    public static Performance Perform(Score score)
    {
        var performance = new Performance();
        var route = Route(score);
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
                    var previous = score.Preceding(track, b, element);
                    foreach (var note in element.Notes)
                    {
                        // The second piece of a tie is already sounding.
                        if (previous is { } before && before.Element.Notes.Any(n => n.Tied && n.Pitch == note.Pitch))
                            continue;
                        // A tied note lasts as long as its pieces do.
                        var length = element.Duration.ToDouble() * 4;
                        var (endBar, end, tied) = (b, element, note.Tied);
                        while (tied && score.Following(track, endBar, end) is { } next
                            && next.Element.Notes.FirstOrDefault(n => n.Pitch == note.Pitch) is { } carried)
                        {
                            (endBar, end) = next;
                            tied = carried.Tied;
                            length += end.Duration.ToDouble() * 4;
                        }
                        // The marks: staccato is half the note, tenuto all of
                        // it, and otherwise it stops a little short, by 20 ms
                        // or a tenth of itself; the accents are louder.
                        var marks = element.Marks;
                        var millisecond = bpm / 60000;
                        var sounding = (marks & Marks.Staccato) != 0 ? length * 0.5
                            : (marks & Marks.Tenuto) != 0 ? length - millisecond
                            : length - Math.Min(20 * millisecond, length * 0.1);
                        var velocity = note.Velocity > 0 ? note.Velocity / 127f
                            : (marks & Marks.Marcato) != 0 ? 118 / 127f
                            : (marks & Marks.Accent) != 0 ? 104 / 127f : Velocity;
                        performance.Notes.Add(new PlayedNote(track.Part,
                            Math.Max(0, start + element.Offset.ToDouble() * 4 + note.Late), sounding,
                            Math.Clamp(note.Pitch.Midi, 0, 127), velocity));
                    }
                }
            }
        }
        performance.Notes.Sort((a, b) => a.Start.CompareTo(b.Start));
        return performance;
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

    /// <summary>Whether the metronome clicks while playing.</summary>
    public bool Metronome { get; set; }

    /// <summary>Gives the engine the score as it now is: each part's
    /// notes to its strip, the tempo, and the bars. Called after every
    /// change, playing or not, so what is heard is what is written.</summary>
    public void Sync(Score score, Func<int, int?> stripOf)
    {
        _performance = Perform(score);
        foreach (var part in score.Tracks.Select(t => t.Part).Distinct())
        {
            if (stripOf(part) is not { } strip)
                continue;
            _engine.SetNotes(strip, _performance.Notes.Where(n => n.Part == part)
                .Select(n => new EngineNote(n.Start, n.Length, n.Pitch, n.Velocity)).ToList());
        }
        // The tempo and the bars only when they have changed: setting them
        // holds the engine's rendering up for a moment, which notes do not.
        var bars = _performance.Bars.Select(b => (b.Start, b.Length)).ToList();
        if (_sentTempo is null || !_sentTempo.SequenceEqual(_performance.Tempo))
            _engine.SetTempo(_sentTempo = _performance.Tempo.ToList());
        if (_sentBars is null || !_sentBars.SequenceEqual(bars))
            _engine.SetBars(_sentBars = bars);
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
    /// Recording, or with the metronome on, it clicks, and recording it
    /// counts a bar in first. False where there is nothing to play.</summary>
    public bool Play(Score score, Pos from, bool recording = false)
    {
        if (_performance.BeatOf(from) is not { } beat)
            return false;
        if (!recording && !_performance.Notes.Any(n => n.Start >= beat - 1e-9))
            return false;
        ReleaseAuditions();
        var (clicks, countIn) = recording || Metronome
            ? _performance.Clicks(score, beat, countIn: recording, carryOn: recording)
            : (new List<(double, bool)>(), 0.0);
        _engine.SetClicks(clicks);
        _recording = recording;
        _engine.Play(beat, countIn);
        return true;
    }

    public void Stop()
    {
        ReleaseAuditions();
        _recording = false;
        _engine.Stop();
    }

    private void ReleaseAuditions()
    {
        foreach (var (_, strip, id, pitch) in _auditionOffs)
            _engine.NoteOff(strip, id, pitch);
        _auditionOffs.Clear();
    }

    /// <summary>Sounds pitches briefly, now, on a strip: what a note
    /// sounds like as it is typed or landed on.</summary>
    public void Audition(IEnumerable<Pitch> pitches, int strip, double milliseconds = 350)
    {
        if (Playing)
            return;
        ReleaseAuditions();
        foreach (var pitch in pitches)
        {
            var midi = Math.Clamp(pitch.Midi, 0, 127);
            var id = 0x1000_0000 | (_auditioned++ & 0xFFFF);
            _engine.NoteOn(strip, id, midi, Velocity);
            _auditionOffs.Add((_now() + milliseconds, strip, id, midi));
        }
    }

    /// <summary>Lets go what was auditioned once its time is up, and
    /// stops at the end of the piece. Called from the program's ticker.</summary>
    public void Tick()
    {
        var now = _now();
        for (var i = _auditionOffs.Count - 1; i >= 0; i--)
        {
            var (at, strip, id, pitch) = _auditionOffs[i];
            if (at > now)
                continue;
            _engine.NoteOff(strip, id, pitch);
            _auditionOffs.RemoveAt(i);
        }
        // Recording runs on past the end, into bars not yet written.
        if (Playing && !_recording && _engine.Beat >= _performance.Length)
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
