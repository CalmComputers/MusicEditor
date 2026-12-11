using Lightspeed.MusicEditor;
using Srui;

namespace MusicEditor.Tests;

/// <summary>An engine that makes no sound and writes down what it was
/// asked. It plays in the app's time: a note of a track is "sent" when
/// the clock reaches its beat, as the real engine would sound it, so a
/// test waits and then asks what was heard.</summary>
public sealed class RecordingEngine : IEngine
{
    private Func<double> _now = () => 0;
    private readonly Dictionary<int, IReadOnlyList<EngineNote>> _notes = new();
    private List<(double Beat, double Bpm)> _tempo = new() { (0, 120) };
    private List<(double Start, int Strip, float Pitch)> _queue = new();
    private int _next;
    private int _nextStrip = 1;
    private double _startedAt;
    private double _origin;
    private double _stoppedAt;

    /// <summary>Every note turned on, by hand or by playing: the strip
    /// and the pitch.</summary>
    public List<(int Strip, float Pitch)> Sent { get; } = new();

    /// <summary>Everything else it was asked, a line for each.</summary>
    public List<string> Asked { get; } = new();

    public Dictionary<int, bool> Strips { get; } = new();
    public Dictionary<(int Strip, bool Effect), (string Id, byte[] State)> Plugins { get; } = new();
    public List<(double Beat, int Kind)> Clicks { get; private set; } = new();
    public int Live { get; private set; } = -1;

    /// <summary>Whether there is a MIDI keyboard to open.</summary>
    public bool Keyboard { get; set; }

    /// <summary>Keys the keyboard has played, for the program to take.</summary>
    public List<KeyEvent> Keys { get; } = new();

    public IEngine For(SruiApp app)
    {
        _now = () => app.PreciseNow.TotalMilliseconds;
        return this;
    }

    /// <summary>The MIDI notes turned on since the last call, in order.</summary>
    public List<int> TakeNotesOn()
    {
        var notes = Sent.Select(s => (int)Math.Round(s.Pitch)).ToList();
        Sent.Clear();
        return notes;
    }

    public IReadOnlyList<EngineNote> NotesOf(int strip) => _notes.TryGetValue(strip, out var notes) ? notes : Array.Empty<EngineNote>();

    private double SecondsAt(double beat)
    {
        var seconds = 0.0;
        for (var i = 0; i < _tempo.Count; i++)
        {
            var end = i + 1 < _tempo.Count ? _tempo[i + 1].Beat : double.PositiveInfinity;
            if (beat <= end || i == _tempo.Count - 1)
                return seconds + (beat - _tempo[i].Beat) * 60 / _tempo[i].Bpm;
            seconds += (end - _tempo[i].Beat) * 60 / _tempo[i].Bpm;
        }
        return seconds;
    }

    private double BeatAt(double seconds)
    {
        var at = 0.0;
        for (var i = 0; i < _tempo.Count; i++)
        {
            var end = i + 1 < _tempo.Count ? _tempo[i + 1].Beat : double.PositiveInfinity;
            var length = (end - _tempo[i].Beat) * 60 / _tempo[i].Bpm;
            if (seconds <= at + length || i == _tempo.Count - 1)
                return _tempo[i].Beat + (seconds - at) * _tempo[i].Bpm / 60;
            at += length;
        }
        return 0;
    }

    public bool Playing { get; private set; }

    public double Beat => Playing ? BeatAt(SecondsAt(_origin) + (_now() - _startedAt) / 1000) : _stoppedAt;

    private void Emit()
    {
        if (!Playing)
            return;
        var beat = Beat;
        while (_next < _queue.Count && _queue[_next].Start <= beat + 1e-6)
        {
            Sent.Add((_queue[_next].Strip, _queue[_next].Pitch));
            _next++;
        }
    }

    public int AddStrip(bool bus)
    {
        Strips[_nextStrip] = bus;
        return _nextStrip++;
    }

    public void RemoveStrip(int strip)
    {
        Strips.Remove(strip);
        _notes.Remove(strip);
        Plugins.Remove((strip, false));
        Plugins.Remove((strip, true));
    }

    public void SetGain(int strip, float gain) => Asked.Add($"gain {strip} {gain:0.###}");
    public void SetPan(int strip, float pan) => Asked.Add($"pan {strip} {pan:0.##}");
    public void SetMute(int strip, bool mute) => Asked.Add($"mute {strip} {mute}");
    public void SetBypass(int strip, bool bypass) => Asked.Add($"bypass {strip} {bypass}");

    public string? SetOutput(int strip, int to)
    {
        Asked.Add($"output {strip} {to}");
        return null;
    }

    public string? SetSend(int strip, int to, int port, float gain)
    {
        if (gain > 0)
            Asked.Add($"send {strip} {to} {port} {gain:0.###}");
        return null;
    }

    public void SetLive(int strip) => Live = strip;
    public void SetQuickMonitoring(bool on) => Asked.Add($"quick {on}");

    public string? LoadPlugin(int strip, bool effect, string path, string id, byte[]? state)
    {
        Plugins[(strip, effect)] = (id, state ?? new byte[] { 1, 2, 3 });
        return null;
    }

    public void ClearPlugin(int strip, bool effect) => Plugins.Remove((strip, effect));

    public string? PreparePlugin(int strip, bool effect, string path, string id, byte[]? state) =>
        LoadPlugin(strip, effect, path, id, state);

    public IReadOnlyList<string> StartPlugins() => Array.Empty<string>();
    public byte[]? PluginState(int strip, bool effect) => Plugins.TryGetValue((strip, effect), out var plugin) ? plugin.State : null;

    public bool SetPluginState(int strip, bool effect, byte[] state)
    {
        if (!Plugins.TryGetValue((strip, effect), out var plugin))
            return false;
        Plugins[(strip, effect)] = (plugin.Id, state);
        Asked.Add($"state {strip}");
        return true;
    }

    /// <summary>A plugin's patch was changed, as in its tree: its state
    /// is another, and the next tick says a state has changed.</summary>
    public void EditPlugin(int strip, byte[] state)
    {
        Plugins[(strip, false)] = (Plugins[(strip, false)].Id, state);
        _edited = true;
    }

    private bool _edited;

    public void SetStripName(int strip, string name) { }

    /// <summary>The lanes as last set, by strip, target and parameter.</summary>
    public Dictionary<(int Strip, int Target, uint Param), List<(double Beat, double Value, int Shape)>> Lanes { get; } = new();

    /// <summary>The parameters a plugin shows, by name, for the tests to
    /// say: each runs from 0 to 1 and is worded as a percentage.</summary>
    public Dictionary<string, uint> Params { get; } = new();

    public void SetLane(int strip, int target, uint param, IReadOnlyList<(double Beat, double Value, int Shape)> points)
    {
        if (points.Count == 0)
            Lanes.Remove((strip, target, param));
        else
            Lanes[(strip, target, param)] = points.ToList();
    }

    public (uint Id, double Min, double Max)? FindParam(int strip, bool effect, string name) =>
        Params.TryGetValue(name, out var id) ? (id, 0, 1) : null;

    public string? ParamText(int strip, bool effect, uint id, double value) => $"{Math.Round(value * 100)}%";

    public double? ParseParam(int strip, bool effect, uint id, string text) =>
        double.TryParse(text.TrimEnd('%'), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var percent) ? percent / 100 : null;

    public double? ParamValue(int strip, bool effect, uint id) => 0.5;

    /// <summary>Each strip given its notes, in the order they were given.</summary>
    public List<int> NotesGiven { get; } = new();

    public void SetNotes(int strip, IReadOnlyList<EngineNote> notes)
    {
        _notes[strip] = notes;
        NotesGiven.Add(strip);
    }
    /// <summary>The sounds read, each the file it was read from: one
    /// lasts as many seconds as its file has bytes. And the sounds on
    /// the tracks, each as it was last asked for.</summary>
    public List<string> Sounds { get; } = new();
    public Dictionary<(int Strip, int Clip), (int Sound, double Beat, List<(double At, int Kind, double Value, int Shape, double From, double To, int Flags)> Statements)> Clips { get; } = new();

    public (int Sound, double Seconds)? LoadSound(string path, out string? problem)
    {
        problem = File.Exists(path) ? null : "the file is not there";
        if (problem is not null)
            return null;
        Sounds.Add(path);
        return (Sounds.Count, new FileInfo(path).Length);
    }

    public void SetClip(int strip, int clip, int sound, double beat, IReadOnlyList<(double At, int Kind, double Value, int Shape, double From, double To, int Flags)> statements) =>
        Clips[(strip, clip)] = (sound, beat, statements.ToList());

    public int? NewSound(float[] samples, int channels, double rate)
    {
        Sounds.Add($"decoded {samples.Length / channels} frames");
        return Sounds.Count;
    }

    public (float[] Samples, double Rate)? Compile(int sound, IReadOnlyList<(double At, int Kind, double Value, int Shape, double From, double To, int Flags)> statements)
    {
        _compiledWith = statements.Count;
        // Eight seconds at a rate a test can count in.
        return (new float[2 * 8 * 100], 100);
    }

    /// <summary>A probe is of a sound read straight through, whatever
    /// its statements: the file is where it is heard, and lasts 8 seconds.</summary>
    public AudioProbe? Probe(int sound, IReadOnlyList<(double At, int Kind, double Value, int Shape, double From, double To, int Flags)> statements, double at) =>
        new AudioProbe(at < 8 ? at : double.NaN, 1, 1, 1, 0, 0, 8);

    public IReadOnlyList<AudioStretch>? Outline(int sound, IReadOnlyList<(double At, int Kind, double Value, int Shape, double From, double To, int Flags)> statements) =>
        new[] { new AudioStretch(0, 8, 0, 8) };

    /// <summary>What was auditioned, each as how many statements it was
    /// read through; and whether one is being heard.</summary>
    public List<int> Auditions { get; } = new();
    public bool Auditioning { get; private set; }
    private int _compiledWith;

    public void Audition(float[] samples, double rate)
    {
        Auditions.Add(_compiledWith);
        Auditioning = true;
    }

    public bool StopAudition()
    {
        var was = Auditioning;
        Auditioning = false;
        return was;
    }

    public void RemoveClip(int strip, int clip) => Clips.Remove((strip, clip));
    public void SettleClips() { }
    public double? ClipSeconds(int strip, int clip) => Clips.ContainsKey((strip, clip)) ? 1 : null;

    public string? WriteClip(int strip, int clip, string path)
    {
        File.WriteAllText(path, "written");
        return null;
    }

    public void SetTempo(IReadOnlyList<(double Beat, double Bpm)> points) => _tempo = points.Count == 0 ? new() { (0, 120) } : points.ToList();
    public void SetBars(IReadOnlyList<(double Start, double Length)> bars) { }
    public void SetClicks(IReadOnlyList<(double Beat, int Kind)> clicks) => Clicks = clicks.ToList();
    public void SetClickGain(float gain) => Asked.Add($"click {gain:0.###}");

    public void Play(double beat, double countIn)
    {
        _queue = _notes.SelectMany(n => n.Value.Select(note => (note.Start, n.Key, note.Pitch)))
            .Where(n => n.Start >= beat - 1e-6).OrderBy(n => n.Start).ToList();
        _next = 0;
        _origin = beat - countIn;
        _startedAt = _now();
        Playing = true;
        Asked.Add($"play {beat:0.###} {countIn:0.###}");
        // What the beat is part way through is struck there, as the real engine strikes it.
        if (countIn <= 0)
            foreach (var (strip, note) in Through(beat))
                Sent.Add((strip, note.Pitch));
        Emit();
    }

    private List<(int Strip, EngineNote Note)> Through(double beat) =>
        _notes.SelectMany(n => n.Value.Select(note => (n.Key, note)))
            .Where(n => n.note.Start < beat - 1e-6 && n.note.Start + n.note.Length > beat + 1e-6)
            .OrderBy(n => n.note.Start).ToList();

    /// <summary>Goes on from another beat: what that beat is part way
    /// through and the beat left was not is struck.</summary>
    public void Jump(double beat)
    {
        if (!Playing)
            return;
        Emit();
        var sounding = Through(Beat);
        Asked.Add($"jump {beat:0.###}");
        foreach (var (strip, note) in Through(beat).Where(n => !sounding.Contains(n)))
            Sent.Add((strip, note.Pitch));
        _queue = _notes.SelectMany(n => n.Value.Select(note => (note.Start, n.Key, note.Pitch)))
            .Where(n => n.Start >= beat - 1e-6).OrderBy(n => n.Start).ToList();
        _next = 0;
        _origin = beat;
        _startedAt = _now();
        Emit();
    }

    public void Stop()
    {
        _stoppedAt = Beat;
        Playing = false;
    }

    /// <summary>Where the song was last said to be, stopped.</summary>
    public double Located { get; private set; } = double.NaN;

    public void Locate(double beat) => Located = beat;

    /// <summary>Each key played by hand, with how hard, and each let go, in order.</summary>
    public List<string> Hand { get; } = new();

    public void NoteOn(int strip, uint id, float pitch, float velocity)
    {
        Sent.Add((strip, pitch));
        Hand.Add($"on {pitch} {velocity:0.00}");
    }

    public void NoteOff(int strip, uint id, float pitch) => Hand.Add($"off {pitch}");

    public bool Tick()
    {
        Emit();
        (var edited, _edited) = (_edited, false);
        return edited;
    }

    public string? Bounce(string path, double from, double to, double tail)
    {
        Asked.Add($"bounce {Path.GetFileName(path)} {from:0.###} {to:0.###}");
        return null;
    }

    public IReadOnlyList<string> MidiInputs() => Keyboard ? new[] { "Keys" } : Array.Empty<string>();
    public string? OpenMidi(string name) => Keyboard ? null : "there is no MIDI input";
    public void CloseMidi() { }

    public IReadOnlyList<KeyEvent> TakeKeys()
    {
        var keys = Keys.ToList();
        Keys.Clear();
        return keys;
    }

    public void Dispose()
    {
    }
}
