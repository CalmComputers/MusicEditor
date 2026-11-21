using System.Runtime.InteropServices;

namespace Lightspeed.MusicEditor;

/// <summary>Where MIDI messages go. Playback is behind this so the synth
/// can change - Windows' built-in one now, a soundfont later - and so the
/// tests can listen.</summary>
public interface IMidiOut : IDisposable
{
    void Send(int status, int data1, int data2);
}

/// <summary>Windows' default MIDI output, which is the Microsoft GS
/// Wavetable Synth on a machine with nothing else set up: on every
/// machine, about a tenth of a second late. Opened on the first message;
/// if it will not open, messages go nowhere.</summary>
public sealed class WindowsMidiOut : IMidiOut
{
    private const uint MidiMapper = 0xFFFFFFFF;
    private IntPtr _handle;
    private bool _tried;

    [DllImport("winmm.dll")]
    private static extern int midiOutOpen(out IntPtr handle, uint device, IntPtr callback, IntPtr instance, uint flags);

    [DllImport("winmm.dll")]
    private static extern int midiOutShortMsg(IntPtr handle, uint message);

    [DllImport("winmm.dll")]
    private static extern int midiOutReset(IntPtr handle);

    [DllImport("winmm.dll")]
    private static extern int midiOutClose(IntPtr handle);

    public void Send(int status, int data1, int data2)
    {
        if (!_tried)
        {
            _tried = true;
            try
            {
                if (midiOutOpen(out _handle, MidiMapper, IntPtr.Zero, IntPtr.Zero, 0) != 0)
                    _handle = IntPtr.Zero;
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
                _handle = IntPtr.Zero;
            }
        }
        if (_handle != IntPtr.Zero)
            midiOutShortMsg(_handle, (uint)(status | (data1 << 8) | (data2 << 16)));
    }

    public void Dispose()
    {
        if (_handle == IntPtr.Zero)
            return;
        midiOutReset(_handle);
        midiOutClose(_handle);
        _handle = IntPtr.Zero;
    }
}

/// <summary>One MIDI message at a time in milliseconds from where
/// playback starts.</summary>
public readonly record struct MidiEvent(double Time, int Status, int Data1, int Data2);

/// <summary>The score as sound: the performance pass, and the player that
/// sends it out in time.</summary>
public sealed class Playback
{
    private readonly IMidiOut _out;
    private readonly Func<double> _now;
    private List<MidiEvent> _events = new();
    private int _next;
    private double _startedAt;
    private readonly HashSet<(int Channel, int Note)> _sounding = new();
    private readonly List<(double At, int Channel, int Note)> _auditionOffs = new();

    public Playback(IMidiOut midiOut, Func<double> now)
    {
        _out = midiOut;
        _now = now;
    }

    public bool Playing { get; private set; }

    /// <summary>The MIDI channel a part plays on: its place in the score,
    /// stepping over channel 10, which is drums.</summary>
    public static int ChannelFor(int part)
    {
        var channel = part % 15;
        return channel >= 9 ? channel + 1 : channel;
    }

    /// <summary>The score as timed messages, from a place onward. Tied
    /// notes are one note; a note that started before the place is left
    /// out.</summary>
    public static List<MidiEvent> Perform(Score score, Pos from) => Perform(score, from, out _);

    /// <summary>One measure as it is played: which measure, when it starts
    /// from where playback began, and how long a whole note lasts in it.</summary>
    public readonly record struct Played(int Bar, double Start, double PerWhole);

    /// <summary>As <see cref="Perform(Score, Pos)"/>, also giving the
    /// measures in the order they are played, repeats taken, which is
    /// what says where the playhead is.</summary>
    public static List<MidiEvent> Perform(Score score, Pos from, out List<Played> played)
    {
        played = new List<Played>();
        var events = new List<MidiEvent>();
        if (from.Bar >= score.Bars.Count)
            return events;
        // The route from the first time the starting measure comes up.
        var route = Route(score);
        var first = route.IndexOf(from.Bar);
        if (first < 0)
            return events;
        var clock = -from.Offset.ToDouble() * (4 * 60000.0 / score.TempoAt(from.Bar));
        for (var k = first; k < route.Count; k++)
        {
            var perWhole = 4 * 60000.0 / score.TempoAt(route[k]);
            played.Add(new Played(route[k], clock, perWhole));
            clock += score.BarLength(route[k]).ToDouble() * perWhole;
        }

        var parts = score.Tracks.Select(t => t.Part).Distinct().ToList();
        foreach (var track in score.Tracks)
        {
            var channel = ChannelFor(parts.IndexOf(track.Part));
            events.Add(new MidiEvent(0, 0xC0 | channel, track.Program, 0));
            for (var k = 0; k < played.Count; k++)
            {
                var (b, start, perWhole) = played[k];
                foreach (var element in track.Measures[b])
                {
                    if (element.IsRest || (k == 0 && element.Offset < from.Offset))
                        continue;
                    var previous = score.Preceding(track, b, element);
                    foreach (var note in element.Notes)
                    {
                        // The second piece of a tie is already sounding.
                        if (previous is { } before && before.Element.Notes.Any(n => n.Tied && n.Pitch == note.Pitch))
                            continue;
                        // A tied note lasts as long as its pieces do.
                        var length = element.Duration.ToDouble() * perWhole;
                        var (endBar, end, tied) = (b, element, note.Tied);
                        while (tied && score.Following(track, endBar, end) is { } next
                            && next.Element.Notes.FirstOrDefault(n => n.Pitch == note.Pitch) is { } carried)
                        {
                            (endBar, end) = next;
                            tied = carried.Tied;
                            length += end.Duration.ToDouble() * (4 * 60000.0 / score.TempoAt(endBar));
                        }
                        var on = start + element.Offset.ToDouble() * perWhole;
                        // The marks: staccato is half the note, tenuto all of
                        // it, and the accents are louder.
                        var marks = element.Marks;
                        var sounding = (marks & Marks.Staccato) != 0 ? length * 0.5
                            : (marks & Marks.Tenuto) != 0 ? length - 1
                            : length - Math.Min(20, length * 0.1);
                        var off = on + sounding;
                        var velocity = (marks & Marks.Marcato) != 0 ? 118 : (marks & Marks.Accent) != 0 ? 104 : 80;
                        var midi = Math.Clamp(note.Pitch.Midi, 0, 127);
                        events.Add(new MidiEvent(on, 0x90 | channel, midi, velocity));
                        events.Add(new MidiEvent(off, 0x80 | channel, midi, 0));
                    }
                }
            }
        }
        // Stable by time, with note-offs ahead of note-ons at the same instant.
        return events.OrderBy(e => e.Time).ThenBy(e => (e.Status & 0xF0) == 0x90 ? 1 : 0).ToList();
    }

    /// <summary>The measures in the order they are played: repeat signs
    /// send the music back, and a numbered ending is played only on its
    /// own time through. The signs are read from the barlines a file
    /// carried (they are passengers, not part of the model). Segno, coda,
    /// and da capo are not followed.</summary>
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
                if (barline.Element("repeat")?.Attribute("direction")?.Value is { } direction)
                {
                    if (direction == "forward")
                        forward[b] = true;
                    else
                        backward[b] = Math.Max(backward[b],
                            int.TryParse(barline.Element("repeat")?.Attribute("times")?.Value, out var times) ? times : 2);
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

    private List<Played> _played = new();

    /// <summary>Where the playhead is: the bar being played, the beat
    /// counted from 1, and how far through that beat as a percentage.
    /// Null when nothing is playing.</summary>
    public (int Bar, int Beat, int Percent)? Playhead(Score score)
    {
        if (!Playing || _played.Count == 0)
            return null;
        var elapsed = _now() - _startedAt;
        var index = _played.FindLastIndex(p => p.Start <= elapsed);
        if (index < 0)
            index = 0;
        var (bar, start, perWhole) = _played[index];
        var beat = score.TimeAt(bar).Beat;
        var beats = Math.Max(0, elapsed - start) / (beat.ToDouble() * perWhole);
        var whole = (int)Math.Floor(beats);
        return (bar, whole + 1, Math.Min(99, (int)Math.Floor((beats - whole) * 100)));
    }

    public void Play(Score score, Pos from)
    {
        Stop();
        _events = Perform(score, from, out _played);
        _next = 0;
        _startedAt = _now();
        Playing = _events.Any(e => (e.Status & 0xF0) == 0x90);
        if (Playing)
            Tick();
    }

    public void Stop()
    {
        foreach (var (channel, note) in _sounding)
            _out.Send(0x80 | channel, note, 0);
        _sounding.Clear();
        _auditionOffs.Clear();
        Playing = false;
    }

    /// <summary>Sounds pitches briefly, now: what a note sounds like as it
    /// is typed or landed on.</summary>
    public void Audition(IEnumerable<Pitch> pitches, int channel, int program, double milliseconds = 350)
    {
        if (Playing)
            return;
        foreach (var (_, c, n) in _auditionOffs)
            if (_sounding.Remove((c, n)))
                _out.Send(0x80 | c, n, 0);
        _auditionOffs.Clear();
        _out.Send(0xC0 | channel, program, 0);
        foreach (var pitch in pitches)
        {
            var midi = Math.Clamp(pitch.Midi, 0, 127);
            _out.Send(0x90 | channel, midi, 80);
            _sounding.Add((channel, midi));
            _auditionOffs.Add((_now() + milliseconds, channel, midi));
        }
    }

    /// <summary>Sends what is due. Called from the program's ticker.</summary>
    public void Tick()
    {
        var now = _now();
        for (var i = _auditionOffs.Count - 1; i >= 0; i--)
        {
            var (at, channel, note) = _auditionOffs[i];
            if (at > now)
                continue;
            if (_sounding.Remove((channel, note)))
                _out.Send(0x80 | channel, note, 0);
            _auditionOffs.RemoveAt(i);
        }
        if (!Playing)
            return;
        var elapsed = now - _startedAt;
        while (_next < _events.Count && _events[_next].Time <= elapsed)
        {
            var e = _events[_next++];
            _out.Send(e.Status, e.Data1, e.Data2);
            var key = (e.Status & 0x0F, e.Data1);
            if ((e.Status & 0xF0) == 0x90)
                _sounding.Add(key);
            else if ((e.Status & 0xF0) == 0x80)
                _sounding.Remove(key);
        }
        if (_next >= _events.Count)
            Playing = false;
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
