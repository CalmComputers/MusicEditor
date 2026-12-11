using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Srui;
using Srui.Audio;

namespace Lightspeed.MusicEditor;

/// <summary>A note as the engine plays it: where it starts and how long
/// it lasts, in quarter notes from the start of what is played, its
/// pitch in semitones as MIDI counts keys (it may fall between them),
/// and how hard it is struck, 0 to 1.</summary>
public readonly record struct EngineNote(double Start, double Length, float Pitch, float Velocity);

/// <summary>A key of the MIDI keyboard going down, or coming up
/// (velocity 0): the beat that was being heard when it did.</summary>
public readonly record struct KeyEvent(double Beat, int Key, float Velocity, bool Playing);

/// <summary>What makes the sound: strips, buses and sends, the notes of
/// each track, and the transport. CalmDAW in the program; the tests
/// have one that writes down what it was asked. A strip is a number the
/// engine gives; 0 is the master.</summary>
public interface IEngine : IDisposable
{
    int AddStrip(bool bus);
    void RemoveStrip(int strip);
    void SetGain(int strip, float gain);
    void SetPan(int strip, float pan);
    void SetMute(int strip, bool mute);

    /// <summary>Whether a strip's effect is passed over.</summary>
    void SetBypass(int strip, bool bypass);

    /// <summary>Where a strip's output goes: a strip, or -1 for nowhere
    /// but its sends. Null, or why not.</summary>
    string? SetOutput(int strip, int to);

    /// <summary>A send to an input of another strip, 0 its main input
    /// and 1 to 3 its sidechains; a gain of 0 takes it away.</summary>
    string? SetSend(int strip, int to, int port, float gain);

    /// <summary>The strip played by hand, heard at once; -1 for none.</summary>
    void SetLive(int strip);
    void SetQuickMonitoring(bool on);

    /// <summary>A CLAP plugin as a strip's instrument or effect, with
    /// the state it was saved with. Null, or why it could not be.</summary>
    string? LoadPlugin(int strip, bool effect, string path, string id, byte[]? state);
    void ClearPlugin(int strip, bool effect);

    /// <summary>Makes a plugin for a strip as <see cref="LoadPlugin"/>
    /// does, and does not start it: it is on no strip and has built
    /// nothing until <see cref="StartPlugins"/>. For several loaded at
    /// once, as when a file is opened (Rory, 11 December 2026). Null, or
    /// why it could not be made.</summary>
    string? PreparePlugin(int strip, bool effect, string path, string id, byte[]? state);

    /// <summary>Starts every plugin prepared, as many at once as the
    /// machine has processors, and puts each on its strip; returns when
    /// all are done. A plugin builds its patch as it starts, which is
    /// most of the time a project takes to open. What went wrong, each
    /// reason once; none where nothing did.</summary>
    IReadOnlyList<string> StartPlugins();
    byte[]? PluginState(int strip, bool effect);

    /// <summary>Loads a state into the plugin that is on a strip, which
    /// goes on sounding: another plugin's of its kind, where two tracks
    /// have the same instrument. False where it could not be.</summary>
    bool SetPluginState(int strip, bool effect, byte[] state);
    void SetStripName(int strip, string name);

    /// <summary>An automation lane of a strip, in place of the one it
    /// had for that target; no points takes it away. The target is 0
    /// the fader, as a gain; 1 the pan; 2 the parameter
    /// <paramref name="param"/> of its instrument; 3 one of its
    /// effect's. A point's shape is how the lane gets from it to the
    /// next: 0 holding, 1 straight, 2 slowly at first, 3 slowly at the end.</summary>
    void SetLane(int strip, int target, uint param, IReadOnlyList<(double Beat, double Value, int Shape)> points);

    /// <summary>The parameter of that name among those a strip's plugin
    /// shows, with the least and most it goes to; null where it shows none.</summary>
    (uint Id, double Min, double Max)? FindParam(int strip, bool effect, string name);

    /// <summary>A parameter's value as its plugin words it, "1000 Hz".</summary>
    string? ParamText(int strip, bool effect, uint id, double value);

    /// <summary>The value a parameter has for words typed.</summary>
    double? ParseParam(int strip, bool effect, uint id, string text);
    double? ParamValue(int strip, bool effect, uint id);

    void SetNotes(int strip, IReadOnlyList<EngineNote> notes);

    /// <summary>Reads a sound file, to put on tracks: the number it is
    /// then known by and how many seconds it lasts, or null, with why.</summary>
    (int Sound, double Seconds)? LoadSound(string path, out string? problem);

    /// <summary>A sound from frames read already, channels in turn, as
    /// by a decoder of files the engine does not read. Its number, or null.</summary>
    int? NewSound(float[] samples, int channels, double rate);

    /// <summary>A sound on a track, starting on a beat and read through
    /// its statements, in place of the one the track had by the number
    /// <paramref name="clip"/>. A statement is when it is, in seconds
    /// from the sound's start as it is heard; what it is, as
    /// <see cref="AudioStatement"/> numbers them; its value, a volume's
    /// being a gain; its shape, as a lane point's; and for a play its
    /// stretch, in seconds as its own place is, with no number for no
    /// end, and 1 for backwards and 2 for the file as it is. The track has the
    /// sound it had until the new one is ready.</summary>
    void SetClip(int strip, int clip, int sound, double beat, IReadOnlyList<(double At, int Kind, double Value, int Shape, double From, double To, int Flags)> statements);
    void RemoveClip(int strip, int clip);

    /// <summary>A sound read through statements, as <see cref="SetClip"/>
    /// has them, into frames, left and right in turn, at the sound's own
    /// rate: for audio that is played by something other than a track,
    /// as a sampler's sample is. Null where it cannot be.</summary>
    (float[] Samples, double Rate)? Compile(int sound, IReadOnlyList<(double At, int Kind, double Value, int Shape, double From, double To, int Flags)> statements);

    /// <summary>What is heard so many seconds into a sound read through
    /// statements, for saying it: nothing is made or played. Null where
    /// there is no engine to ask.</summary>
    AudioProbe? Probe(int sound, IReadOnlyList<(double At, int Kind, double Value, int Shape, double From, double To, int Flags)> statements, double at);

    /// <summary>The whole of a sound read through statements, as the
    /// stretches of the file it is made of in the order they are heard.</summary>
    IReadOnlyList<AudioStretch>? Outline(int sound, IReadOnlyList<(double At, int Kind, double Value, int Shape, double From, double To, int Flags)> statements);

    /// <summary>Plays frames, left and right in turn, on their own and
    /// at once, past the mixer: an audio item heard alone. Whatever was
    /// being heard this way stops first.</summary>
    void Audition(float[] samples, double rate);

    /// <summary>Stops what <see cref="Audition"/> is playing; whether anything was.</summary>
    bool StopAudition();

    /// <summary>Waits until every sound asked for is on its track.</summary>
    void SettleClips();

    /// <summary>How many seconds a track's sound lasts as it is heard;
    /// null where the track has none by that number, or not yet.</summary>
    double? ClipSeconds(int strip, int clip);

    /// <summary>Writes a track's sound as it is heard to a WAV file.
    /// Null, or why it could not.</summary>
    string? WriteClip(int strip, int clip, string path);
    void SetTempo(IReadOnlyList<(double Beat, double Bpm)> points);
    void SetBars(IReadOnlyList<(double Start, double Length)> bars);
    /// <summary>The metronome's clicks, each its beat and its kind: 0 a
    /// division of a beat, 1 a beat, 2 the first beat of a bar.</summary>
    void SetClicks(IReadOnlyList<(double Beat, int Kind)> clicks);
    void SetClickGain(float gain);

    /// <summary>Plays from a beat, after a count-in. With no count-in,
    /// a note the beat is part way through is struck there.</summary>
    void Play(double beat, double countIn);

    /// <summary>While playing, goes on from another beat, at once: a
    /// note sounding that the beat is part way through sounds on, any
    /// other sounding is let go, and one the beat is part way through
    /// that was not sounding is struck.</summary>
    void Jump(double beat);

    /// <summary>Says where the song is while it is stopped: the lanes
    /// hold their values there.</summary>
    void Locate(double beat);

    /// <summary>Stops: the notes of the song that are sounding are let
    /// go, and die away as their instruments have it.</summary>
    void Stop();
    bool Playing { get; }

    /// <summary>The beat being heard.</summary>
    double Beat { get; }

    void NoteOn(int strip, uint id, float pitch, float velocity);
    void NoteOff(int strip, uint id, float pitch);

    /// <summary>What the engine needs done on the app's thread, every
    /// few milliseconds. True when a plugin's own state changed, as
    /// when its patch was edited.</summary>
    bool Tick();

    /// <summary>Renders to a WAV file. Called from a worker; returns
    /// when the file is written. Null, or why it was not.</summary>
    string? Bounce(string path, double from, double to, double tail);

    IReadOnlyList<string> MidiInputs();

    /// <summary>Opens a MIDI input by name, the first where the name is
    /// empty. Null, or why not.</summary>
    string? OpenMidi(string name);
    void CloseMidi();
    IReadOnlyList<KeyEvent> TakeKeys();
}

/// <summary>What is heard at one time of an audio item (CalmDAW's
/// <c>Probe</c>): where in the file it is read from, in seconds, no
/// number for silence; the rate its statements give; how fast and which
/// way the place in the file is moving, less than nothing backwards; the
/// gain; which time through a play of how many, 0 of 0 outside one; and
/// how long the whole lasts as heard.</summary>
public readonly record struct AudioProbe(double File, double Rate, double Moving, double Gain, int Pass, int Times, double Length);

/// <summary>A stretch of what is heard that is one stretch of the file:
/// from <c>At</c> until <c>Until</c>, in seconds heard, the file
/// <c>From</c> to <c>To</c>, which is before it where it is backwards;
/// no number for silence.</summary>
public readonly record struct AudioStretch(double At, double Until, double From, double To);

/// <summary>CalmDAW, the native engine, heard through the shell's sound
/// device: SRUI is handed the engine's own read function, so nothing of
/// this program runs on the audio thread.</summary>
public sealed unsafe class CalmDawEngine : IEngine
{
    private const string Lib = "calmdaw";
    private static IntPtr _library;
    private static readonly object Loading = new();

    private readonly SoundManager? _audio;
    private IntPtr _daw;
    private Sound? _sound;

    [StructLayout(LayoutKind.Sequential)]
    private struct CNote
    {
        public double Start, Length;
        public float Pitch, Velocity;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CPair
    {
        public double First, Second;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CClick
    {
        public double Beat;
        public int Kind;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CPoint
    {
        public double Beat, Value;
        public int Shape;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CStatement
    {
        public double At, Value, From, To;
        public int Kind, Shape, Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CProbe
    {
        public double File, Rate, Moving, Gain, Length;
        public int Pass, Times;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CStretch
    {
        public double At, Until, From, To;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CKey
    {
        public double Beat;
        public int Key;
        public float Velocity;
        public int Playing;
    }

    [DllImport(Lib)] private static extern IntPtr calmdaw_new(double sampleRate);
    [DllImport(Lib)] private static extern void calmdaw_free(IntPtr daw);
    [DllImport(Lib)] private static extern IntPtr calmdaw_last_error(IntPtr daw);
    [DllImport(Lib)] private static extern int calmdaw_strip_add(IntPtr daw, int kind);
    [DllImport(Lib)] private static extern int calmdaw_strip_remove(IntPtr daw, int strip);
    [DllImport(Lib)] private static extern int calmdaw_strip_output(IntPtr daw, int strip, int to);
    [DllImport(Lib)] private static extern int calmdaw_strip_send(IntPtr daw, int strip, int to, int port, float gain);
    [DllImport(Lib)] private static extern int calmdaw_strip_gain(IntPtr daw, int strip, float gain);
    [DllImport(Lib)] private static extern int calmdaw_strip_pan(IntPtr daw, int strip, float pan);
    [DllImport(Lib)] private static extern int calmdaw_strip_mute(IntPtr daw, int strip, int mute);
    [DllImport(Lib)] private static extern int calmdaw_strip_bypass(IntPtr daw, int strip, int bypass);
    [DllImport(Lib)] private static extern int calmdaw_set_live(IntPtr daw, int strip);
    [DllImport(Lib)] private static extern void calmdaw_set_quick_monitoring(IntPtr daw, int on);
    [DllImport(Lib)] private static extern int calmdaw_plugin_load(IntPtr daw, int strip, int slot, byte* path, byte* id, byte* state, nuint length);
    [DllImport(Lib)] private static extern int calmdaw_plugin_prepare(IntPtr daw, int strip, int slot, byte* path, byte* id, byte* state, nuint length);
    [DllImport(Lib)] private static extern int calmdaw_plugins_start(IntPtr daw);
    [DllImport(Lib)] private static extern int calmdaw_plugin_clear(IntPtr daw, int strip, int slot);
    [DllImport(Lib)] private static extern int calmdaw_plugin_state(IntPtr daw, int strip, int slot, byte** bytes, nuint* length);
    [DllImport(Lib)] private static extern int calmdaw_plugin_set_state(IntPtr daw, int strip, int slot, byte* state, nuint length);
    [DllImport(Lib)] private static extern void calmdaw_bytes_free(byte* bytes, nuint length);
    [DllImport(Lib)] private static extern void calmdaw_strip_name(IntPtr daw, int strip, byte* name);
    [DllImport(Lib)] private static extern int calmdaw_tick(IntPtr daw);
    [DllImport(Lib)] private static extern int calmdaw_strip_lane(IntPtr daw, int strip, int target, uint param, CPoint* points, nuint count);
    [DllImport(Lib)] private static extern int calmdaw_param_named(IntPtr daw, int strip, int slot, byte* name, uint* id, double* min, double* max);
    [DllImport(Lib)] private static extern int calmdaw_param_text(IntPtr daw, int strip, int slot, uint id, double value, byte* text, nuint room);
    [DllImport(Lib)] private static extern int calmdaw_param_parse(IntPtr daw, int strip, int slot, uint id, byte* text, double* value);
    [DllImport(Lib)] private static extern int calmdaw_param_value(IntPtr daw, int strip, int slot, uint id, double* value);
    [DllImport(Lib)] private static extern int calmdaw_set_notes(IntPtr daw, int strip, CNote* notes, nuint count);
    [DllImport(Lib)] private static extern int calmdaw_sound_load(IntPtr daw, byte* path, double* seconds);
    [DllImport(Lib)] private static extern int calmdaw_sound_new(IntPtr daw, double rate, int channels, float* samples, nuint frames);
    [DllImport(Lib)] private static extern int calmdaw_sound_compile(IntPtr daw, int sound, CStatement* statements, nuint count, nuint* frames, double* rate);
    [DllImport(Lib)] private static extern int calmdaw_sound_probe(IntPtr daw, int sound, CStatement* statements, nuint count, double at, CProbe* found);
    [DllImport(Lib)] private static extern long calmdaw_sound_outline(IntPtr daw, int sound, CStatement* statements, nuint count, CStretch* stretches, nuint room);
    [DllImport(Lib)] private static extern long calmdaw_sound_frames(IntPtr daw, int sound, float* samples, nuint room);
    [DllImport(Lib)] private static extern void calmdaw_sound_free(IntPtr daw, int sound);
    [DllImport(Lib)] private static extern int calmdaw_clip_set(IntPtr daw, int strip, uint clip, int sound, double beat, CStatement* statements, nuint count);
    [DllImport(Lib)] private static extern int calmdaw_clip_remove(IntPtr daw, int strip, uint clip);
    [DllImport(Lib)] private static extern void calmdaw_clips_settle(IntPtr daw);
    [DllImport(Lib)] private static extern double calmdaw_clip_seconds(IntPtr daw, int strip, uint clip);
    [DllImport(Lib)] private static extern int calmdaw_clip_write(IntPtr daw, int strip, uint clip, byte* path);
    [DllImport(Lib)] private static extern void calmdaw_set_tempo(IntPtr daw, CPair* points, nuint count);
    [DllImport(Lib)] private static extern void calmdaw_set_bars(IntPtr daw, CPair* bars, nuint count);
    [DllImport(Lib)] private static extern void calmdaw_set_clicks(IntPtr daw, CClick* clicks, nuint count);
    [DllImport(Lib)] private static extern void calmdaw_click_gain(IntPtr daw, float gain);
    [DllImport(Lib)] private static extern void calmdaw_play(IntPtr daw, double beat, double countIn);
    [DllImport(Lib)] private static extern void calmdaw_jump(IntPtr daw, double beat);
    [DllImport(Lib)] private static extern void calmdaw_locate(IntPtr daw, double beat);
    [DllImport(Lib)] private static extern void calmdaw_stop(IntPtr daw);
    [DllImport(Lib)] private static extern int calmdaw_playing(IntPtr daw);
    [DllImport(Lib)] private static extern double calmdaw_beat(IntPtr daw);
    [DllImport(Lib)] private static extern int calmdaw_note_on(IntPtr daw, int strip, uint id, float pitch, float velocity);
    [DllImport(Lib)] private static extern int calmdaw_note_off(IntPtr daw, int strip, uint id, float pitch);
    [DllImport(Lib)] private static extern void calmdaw_set_output_latency(IntPtr daw, uint frames);
    [DllImport(Lib)] private static extern int calmdaw_bounce(IntPtr daw, byte* path, double from, double to, double tail);
    [DllImport(Lib)] private static extern int calmdaw_midi_inputs(IntPtr daw, byte* names, nuint room);
    [DllImport(Lib)] private static extern int calmdaw_midi_open(IntPtr daw, byte* name);
    [DllImport(Lib)] private static extern void calmdaw_midi_close(IntPtr daw);
    [DllImport(Lib)] private static extern int calmdaw_midi_keys(IntPtr daw, CKey* keys, nuint room);

    /// <summary>The library sits beside this assembly, and is loaded
    /// from there once and kept for the life of the process: the sound
    /// device calls into it, so it is never unloaded.</summary>
    private static void EnsureLoaded()
    {
        lock (Loading)
        {
            if (_library != IntPtr.Zero)
                return;
            var assembly = typeof(CalmDawEngine).Assembly;
            var folder = Path.GetDirectoryName(assembly.Location) ?? AppContext.BaseDirectory;
            _library = NativeLibrary.Load(Path.Combine(folder, "calmdaw.dll"));
            NativeLibrary.SetDllImportResolver(assembly, (name, _, _) => name == Lib ? _library : IntPtr.Zero);
        }
    }

    /// <summary>The engine, heard through the app's sound device. Throws
    /// where the library or the device cannot be had; the caller then
    /// goes without sound.</summary>
    public CalmDawEngine(SruiApp app)
    {
        EnsureLoaded();
        _audio = app.Audio;
        _daw = calmdaw_new(_audio.SampleRate);
        if (_daw == IntPtr.Zero)
            throw new InvalidOperationException("The sound engine did not start.");
        Hear();
    }

    /// <summary>The engine with no device: nothing is heard, and
    /// <see cref="Bounce"/> writes what would be. For tests, which have
    /// no sound card to ask.</summary>
    internal CalmDawEngine(double sampleRate)
    {
        EnsureLoaded();
        _daw = calmdaw_new(sampleRate);
        if (_daw == IntPtr.Zero)
            throw new InvalidOperationException("The sound engine did not start.");
    }

    /// <summary>Gives the device the engine's sound. A sound fed this way
    /// is dropped when the device is rebuilt, as on a change of buffer
    /// size, and is given again from <see cref="Tick"/>.</summary>
    private void Hear()
    {
        if (_audio is null)
            return;
        _sound?.Dispose();
        _sound = _audio.CreateSound();
        var source = new NativeAudioSource(2, _audio.SampleRate,
            NativeLibrary.GetExport(_library, "calmdaw_read"), NativeLibrary.GetExport(_library, "calmdaw_seek"), _daw);
        _sound.LoadPull(source);
        _sound.Play();
        // What the device holds ahead of the speakers: about two of its periods.
        calmdaw_set_output_latency(_daw, _audio.DevicePeriodFrames * 2);
    }

    private string Error() => Marshal.PtrToStringUTF8(calmdaw_last_error(_daw)) ?? "";

    private string? Done(int status) => status == 0 ? null : Error();

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text + "\0");

    public int AddStrip(bool bus) => calmdaw_strip_add(_daw, bus ? 2 : 1);

    public void RemoveStrip(int strip) => calmdaw_strip_remove(_daw, strip);

    public void SetGain(int strip, float gain) => calmdaw_strip_gain(_daw, strip, gain);

    public void SetPan(int strip, float pan) => calmdaw_strip_pan(_daw, strip, pan);

    public void SetMute(int strip, bool mute) => calmdaw_strip_mute(_daw, strip, mute ? 1 : 0);

    public void SetBypass(int strip, bool bypass) => calmdaw_strip_bypass(_daw, strip, bypass ? 1 : 0);

    public string? SetOutput(int strip, int to) => Done(calmdaw_strip_output(_daw, strip, to));

    public string? SetSend(int strip, int to, int port, float gain) => Done(calmdaw_strip_send(_daw, strip, to, port, gain));

    public void SetLive(int strip) => calmdaw_set_live(_daw, strip);

    public void SetQuickMonitoring(bool on) => calmdaw_set_quick_monitoring(_daw, on ? 1 : 0);

    public string? LoadPlugin(int strip, bool effect, string path, string id, byte[]? state)
    {
        fixed (byte* p = Utf8(path), i = Utf8(id), s = state)
            return Done(calmdaw_plugin_load(_daw, strip, effect ? 1 : 0, p, i, s, (nuint)(state?.Length ?? 0)));
    }

    public void ClearPlugin(int strip, bool effect) => calmdaw_plugin_clear(_daw, strip, effect ? 1 : 0);

    public string? PreparePlugin(int strip, bool effect, string path, string id, byte[]? state)
    {
        fixed (byte* p = Utf8(path), i = Utf8(id), s = state)
            return Done(calmdaw_plugin_prepare(_daw, strip, effect ? 1 : 0, p, i, s, (nuint)(state?.Length ?? 0)));
    }

    public IReadOnlyList<string> StartPlugins() =>
        calmdaw_plugins_start(_daw) == 0 ? Array.Empty<string>() : Error().Split('\n', StringSplitOptions.RemoveEmptyEntries);

    public byte[]? PluginState(int strip, bool effect)
    {
        byte* bytes;
        nuint length;
        if (calmdaw_plugin_state(_daw, strip, effect ? 1 : 0, &bytes, &length) != 0)
            return null;
        var state = new ReadOnlySpan<byte>(bytes, (int)length).ToArray();
        calmdaw_bytes_free(bytes, length);
        return state;
    }

    public bool SetPluginState(int strip, bool effect, byte[] state)
    {
        fixed (byte* s = state)
            return calmdaw_plugin_set_state(_daw, strip, effect ? 1 : 0, s, (nuint)state.Length) == 0;
    }

    public void SetStripName(int strip, string name)
    {
        fixed (byte* n = Utf8(name))
            calmdaw_strip_name(_daw, strip, n);
    }

    public void SetLane(int strip, int target, uint param, IReadOnlyList<(double Beat, double Value, int Shape)> points)
    {
        var raw = points.Select(p => new CPoint { Beat = p.Beat, Value = p.Value, Shape = p.Shape }).ToArray();
        fixed (CPoint* p = raw)
            calmdaw_strip_lane(_daw, strip, target, param, p, (nuint)raw.Length);
    }

    public (uint Id, double Min, double Max)? FindParam(int strip, bool effect, string name)
    {
        uint id;
        double min, max;
        fixed (byte* n = Utf8(name))
            return calmdaw_param_named(_daw, strip, effect ? 1 : 0, n, &id, &min, &max) == 0 ? (id, min, max) : null;
    }

    public string? ParamText(int strip, bool effect, uint id, double value)
    {
        var text = stackalloc byte[256];
        return calmdaw_param_text(_daw, strip, effect ? 1 : 0, id, value, text, 256) == 0
            ? Marshal.PtrToStringUTF8((IntPtr)text) : null;
    }

    public double? ParseParam(int strip, bool effect, uint id, string text)
    {
        double value;
        fixed (byte* t = Utf8(text))
            return calmdaw_param_parse(_daw, strip, effect ? 1 : 0, id, t, &value) == 0 ? value : null;
    }

    public double? ParamValue(int strip, bool effect, uint id)
    {
        double value;
        return calmdaw_param_value(_daw, strip, effect ? 1 : 0, id, &value) == 0 ? value : null;
    }

    public void SetNotes(int strip, IReadOnlyList<EngineNote> notes)
    {
        var raw = new CNote[notes.Count];
        for (var i = 0; i < raw.Length; i++)
            raw[i] = new CNote { Start = notes[i].Start, Length = notes[i].Length, Pitch = notes[i].Pitch, Velocity = notes[i].Velocity };
        fixed (CNote* n = raw)
            calmdaw_set_notes(_daw, strip, n, (nuint)raw.Length);
    }

    public (int Sound, double Seconds)? LoadSound(string path, out string? problem)
    {
        double seconds;
        int sound;
        fixed (byte* p = Utf8(path))
            sound = calmdaw_sound_load(_daw, p, &seconds);
        problem = sound < 0 ? Error() : null;
        return sound < 0 ? null : (sound, seconds);
    }

    public void SetClip(int strip, int clip, int sound, double beat, IReadOnlyList<(double At, int Kind, double Value, int Shape, double From, double To, int Flags)> statements)
    {
        var raw = statements.Select(s => new CStatement { At = s.At, Kind = s.Kind, Value = s.Value, Shape = s.Shape, From = s.From, To = s.To, Flags = s.Flags }).ToArray();
        fixed (CStatement* s = raw)
            calmdaw_clip_set(_daw, strip, (uint)clip, sound, beat, s, (nuint)raw.Length);
    }

    public int? NewSound(float[] samples, int channels, double rate)
    {
        if (channels < 1)
            return null;
        fixed (float* s = samples)
            return calmdaw_sound_new(_daw, rate, channels, s, (nuint)(samples.Length / channels)) is >= 0 and var sound ? sound : null;
    }

    public (float[] Samples, double Rate)? Compile(int sound, IReadOnlyList<(double At, int Kind, double Value, int Shape, double From, double To, int Flags)> statements)
    {
        var raw = statements.Select(s => new CStatement { At = s.At, Kind = s.Kind, Value = s.Value, Shape = s.Shape, From = s.From, To = s.To, Flags = s.Flags }).ToArray();
        nuint frames;
        double rate;
        int made;
        fixed (CStatement* s = raw)
            made = calmdaw_sound_compile(_daw, sound, s, (nuint)raw.Length, &frames, &rate);
        if (made < 0)
            return null;
        var samples = new float[(int)frames * 2];
        fixed (float* to = samples)
            calmdaw_sound_frames(_daw, made, to, frames);
        calmdaw_sound_free(_daw, made);
        return (samples, rate);
    }

    private static CStatement[] Raw(IReadOnlyList<(double At, int Kind, double Value, int Shape, double From, double To, int Flags)> statements) =>
        statements.Select(s => new CStatement { At = s.At, Kind = s.Kind, Value = s.Value, Shape = s.Shape, From = s.From, To = s.To, Flags = s.Flags }).ToArray();

    public AudioProbe? Probe(int sound, IReadOnlyList<(double At, int Kind, double Value, int Shape, double From, double To, int Flags)> statements, double at)
    {
        var raw = Raw(statements);
        CProbe found;
        fixed (CStatement* s = raw)
            if (calmdaw_sound_probe(_daw, sound, s, (nuint)raw.Length, at, &found) < 0)
                return null;
        return new AudioProbe(found.File, found.Rate, found.Moving, found.Gain, found.Pass, found.Times, found.Length);
    }

    public IReadOnlyList<AudioStretch>? Outline(int sound, IReadOnlyList<(double At, int Kind, double Value, int Shape, double From, double To, int Flags)> statements)
    {
        var raw = Raw(statements);
        var found = new CStretch[256];
        long count;
        fixed (CStatement* s = raw)
        fixed (CStretch* to = found)
            count = calmdaw_sound_outline(_daw, sound, s, (nuint)raw.Length, to, (nuint)found.Length);
        return count < 0 ? null : found.Take((int)Math.Min(count, found.Length)).Select(f => new AudioStretch(f.At, f.Until, f.From, f.To)).ToList();
    }

    /// <summary>What is being auditioned, and the file it is played from:
    /// the device plays a file, so nothing of this program runs on its thread.</summary>
    private Sound? _audition;
    private string? _auditionFile;

    public void Audition(float[] samples, double rate)
    {
        StopAudition();
        if (_audio is null || samples.Length < 2)
            return;
        var path = Path.Combine(Path.GetTempPath(), $"musiceditor-audition-{Guid.NewGuid():N}.wav");
        using (var writer = new BinaryWriter(File.Create(path)))
        {
            var bytes = samples.Length * sizeof(float);
            writer.Write("RIFF"u8);
            writer.Write(36 + bytes);
            writer.Write("WAVEfmt "u8);
            writer.Write(16);
            // 32-bit floats, two channels.
            writer.Write((short)3);
            writer.Write((short)2);
            writer.Write((int)Math.Round(rate));
            writer.Write((int)Math.Round(rate) * 8);
            writer.Write((short)8);
            writer.Write((short)32);
            writer.Write("data"u8);
            writer.Write(bytes);
            writer.Write(MemoryMarshal.AsBytes(samples.AsSpan()));
        }
        try
        {
            _audition = _audio.CreateSound();
            _audition.Load(path);
            _audition.Play();
            _auditionFile = path;
        }
        catch (AudioException)
        {
            _audition?.Dispose();
            _audition = null;
            File.Delete(path);
        }
    }

    public bool StopAudition()
    {
        var was = _audition is { IsLoaded: true, IsPlaying: true };
        _audition?.Dispose();
        _audition = null;
        if (_auditionFile is { } file)
        {
            try
            {
                File.Delete(file);
            }
            catch (IOException)
            {
                // Still held by the device: it is in the temporary folder, and goes with it.
            }
            _auditionFile = null;
        }
        return was;
    }

    public void RemoveClip(int strip, int clip) => calmdaw_clip_remove(_daw, strip, (uint)clip);

    public void SettleClips() => calmdaw_clips_settle(_daw);

    public double? ClipSeconds(int strip, int clip) =>
        calmdaw_clip_seconds(_daw, strip, (uint)clip) is >= 0 and var seconds ? seconds : null;

    public string? WriteClip(int strip, int clip, string path)
    {
        fixed (byte* p = Utf8(path))
            return Done(calmdaw_clip_write(_daw, strip, (uint)clip, p));
    }

    public void SetTempo(IReadOnlyList<(double Beat, double Bpm)> points)
    {
        var raw = points.Select(p => new CPair { First = p.Beat, Second = p.Bpm }).ToArray();
        fixed (CPair* p = raw)
            calmdaw_set_tempo(_daw, p, (nuint)raw.Length);
    }

    public void SetBars(IReadOnlyList<(double Start, double Length)> bars)
    {
        var raw = bars.Select(b => new CPair { First = b.Start, Second = b.Length }).ToArray();
        fixed (CPair* p = raw)
            calmdaw_set_bars(_daw, p, (nuint)raw.Length);
    }

    public void SetClicks(IReadOnlyList<(double Beat, int Kind)> clicks)
    {
        var raw = clicks.Select(c => new CClick { Beat = c.Beat, Kind = c.Kind }).ToArray();
        fixed (CClick* p = raw)
            calmdaw_set_clicks(_daw, p, (nuint)raw.Length);
    }

    public void SetClickGain(float gain) => calmdaw_click_gain(_daw, gain);

    public void Play(double beat, double countIn) => calmdaw_play(_daw, beat, countIn);

    public void Jump(double beat) => calmdaw_jump(_daw, beat);

    public void Locate(double beat) => calmdaw_locate(_daw, beat);

    public void Stop() => calmdaw_stop(_daw);

    public bool Playing => calmdaw_playing(_daw) != 0;

    public double Beat => calmdaw_beat(_daw);

    public void NoteOn(int strip, uint id, float pitch, float velocity) => calmdaw_note_on(_daw, strip, id, pitch, velocity);

    public void NoteOff(int strip, uint id, float pitch) => calmdaw_note_off(_daw, strip, id, pitch);

    public bool Tick()
    {
        if (_sound is { IsLoaded: false })
            Hear();
        return calmdaw_tick(_daw) != 0;
    }

    public string? Bounce(string path, double from, double to, double tail)
    {
        fixed (byte* p = Utf8(path))
            return calmdaw_bounce(_daw, p, from, to, tail) == 0 ? null : "the file could not be written";
    }

    public IReadOnlyList<string> MidiInputs()
    {
        var names = new byte[8192];
        fixed (byte* n = names)
        {
            if (calmdaw_midi_inputs(_daw, n, (nuint)names.Length) == 0)
                return Array.Empty<string>();
            return (Marshal.PtrToStringUTF8((IntPtr)n) ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        }
    }

    public string? OpenMidi(string name)
    {
        fixed (byte* n = Utf8(name))
            return Done(calmdaw_midi_open(_daw, n));
    }

    public void CloseMidi() => calmdaw_midi_close(_daw);

    public IReadOnlyList<KeyEvent> TakeKeys()
    {
        var raw = stackalloc CKey[256];
        var count = calmdaw_midi_keys(_daw, raw, 256);
        if (count == 0)
            return Array.Empty<KeyEvent>();
        var keys = new KeyEvent[count];
        for (var i = 0; i < count; i++)
            keys[i] = new KeyEvent(raw[i].Beat, raw[i].Key, raw[i].Velocity, raw[i].Playing != 0);
        return keys;
    }

    /// <summary>The sound goes first, so the device has stopped asking
    /// before the engine it asks is gone.</summary>
    public void Dispose()
    {
        StopAudition();
        _sound?.Dispose();
        _sound = null;
        if (_daw != IntPtr.Zero)
            calmdaw_free(_daw);
        _daw = IntPtr.Zero;
    }
}

/// <summary>An engine that makes no sound, for a machine where CalmDAW
/// cannot be loaded: the editor still edits.</summary>
public sealed class SilentEngine : IEngine
{
    private int _next = 1;

    /// <summary>Why there is no sound, until it has been said.</summary>
    public string? Why { get; set; }

    public int AddStrip(bool bus) => _next++;
    public void RemoveStrip(int strip) { }
    public void SetGain(int strip, float gain) { }
    public void SetPan(int strip, float pan) { }
    public void SetMute(int strip, bool mute) { }
    public void SetBypass(int strip, bool bypass) { }
    public string? SetOutput(int strip, int to) => null;
    public string? SetSend(int strip, int to, int port, float gain) => null;
    public void SetLive(int strip) { }
    public void SetQuickMonitoring(bool on) { }
    public string? LoadPlugin(int strip, bool effect, string path, string id, byte[]? state) => "No sound engine";
    public void ClearPlugin(int strip, bool effect) { }
    public string? PreparePlugin(int strip, bool effect, string path, string id, byte[]? state) => "No sound engine";
    public IReadOnlyList<string> StartPlugins() => Array.Empty<string>();
    public byte[]? PluginState(int strip, bool effect) => null;
    public bool SetPluginState(int strip, bool effect, byte[] state) => false;
    public void SetStripName(int strip, string name) { }
    public void SetLane(int strip, int target, uint param, IReadOnlyList<(double Beat, double Value, int Shape)> points) { }
    public (uint Id, double Min, double Max)? FindParam(int strip, bool effect, string name) => null;
    public string? ParamText(int strip, bool effect, uint id, double value) => null;
    public double? ParseParam(int strip, bool effect, uint id, string text) => null;
    public double? ParamValue(int strip, bool effect, uint id) => null;
    public void SetNotes(int strip, IReadOnlyList<EngineNote> notes) { }
    public (int Sound, double Seconds)? LoadSound(string path, out string? problem)
    {
        problem = "No sound engine";
        return null;
    }

    public void SetClip(int strip, int clip, int sound, double beat, IReadOnlyList<(double At, int Kind, double Value, int Shape, double From, double To, int Flags)> statements) { }
    public int? NewSound(float[] samples, int channels, double rate) => null;
    public (float[] Samples, double Rate)? Compile(int sound, IReadOnlyList<(double At, int Kind, double Value, int Shape, double From, double To, int Flags)> statements) => null;
    public AudioProbe? Probe(int sound, IReadOnlyList<(double At, int Kind, double Value, int Shape, double From, double To, int Flags)> statements, double at) => null;
    public IReadOnlyList<AudioStretch>? Outline(int sound, IReadOnlyList<(double At, int Kind, double Value, int Shape, double From, double To, int Flags)> statements) => null;
    public void Audition(float[] samples, double rate) { }
    public bool StopAudition() => false;
    public void RemoveClip(int strip, int clip) { }
    public void SettleClips() { }
    public double? ClipSeconds(int strip, int clip) => null;
    public string? WriteClip(int strip, int clip, string path) => "No sound engine";
    public void SetTempo(IReadOnlyList<(double Beat, double Bpm)> points) { }
    public void SetBars(IReadOnlyList<(double Start, double Length)> bars) { }
    public void SetClicks(IReadOnlyList<(double Beat, int Kind)> clicks) { }
    public void SetClickGain(float gain) { }
    public void Play(double beat, double countIn) { }
    public void Jump(double beat) { }
    public void Locate(double beat) { }
    public void Stop() { }
    public bool Playing => false;
    public double Beat => 0;
    public void NoteOn(int strip, uint id, float pitch, float velocity) { }
    public void NoteOff(int strip, uint id, float pitch) { }
    public bool Tick() => false;
    public string? Bounce(string path, double from, double to, double tail) => "No sound engine";
    public IReadOnlyList<string> MidiInputs() => Array.Empty<string>();
    public string? OpenMidi(string name) => "No sound engine";
    public void CloseMidi() { }
    public IReadOnlyList<KeyEvent> TakeKeys() => Array.Empty<KeyEvent>();
    public void Dispose() { }
}
