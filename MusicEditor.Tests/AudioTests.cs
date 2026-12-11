using Lightspeed.MusicEditor;
using Srui;
using Xunit;

namespace MusicEditor.Tests;

/// <summary>Audio on a track, and the statements it is edited by: what is
/// heard of them key by key, what the engine is asked for, and once the
/// whole way through CalmDAW's library to a file.</summary>
public sealed class AudioTests : IDisposable
{
    private readonly RecordingEngine _engine = new();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "musiceditor-audio-" + Guid.NewGuid().ToString("N"));

    /// <summary>The file Insert Audio is given, in place of its dialog.</summary>
    private string? _pick;

    public AudioTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private ShellTestUi Start()
    {
        var ui = new ShellTestUi(MusicEditorProgram.Create(_engine.For, asks: false, audio: () => _pick));
        var plugin = Path.Combine(_folder, "CalmSynth.clap");
        File.WriteAllText(plugin, "");
        ui.Shell.Settings.Get("musiceditor", MusicEditorJsonContext.Default.MusicEditorSettings).PluginPath = plugin;
        ui.Spawn(MusicEditorProgram.ProgramName, null);
        return ui;
    }

    private static void Keys(ShellTestUi ui, params string[] combos)
    {
        foreach (var combo in combos)
            ui.Press(combo);
    }

    /// <summary>A sound file for the tests' engine, to which a file lasts
    /// as many seconds as it has bytes.</summary>
    private string Sound(string name, int seconds)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, new byte[seconds]);
        return path;
    }

    [Fact]
    public void AudioGoesOnTheTrackFromWhereTheCursorIsAndIsInTheAudioList()
    {
        _pick = Sound("kick.wav", 3);
        using var ui = Start();
        var strip = _engine.Strips.Keys.Single();
        Keys(ui, "1", "c", "c", "ctrl+home", "pagedown");
        ui.Spoken();
        ui.Press("ctrl+shift+a");
        ui.Expect("kick, 3 s");
        ui.Wait(10);
        // The second bar starts four beats in, and nothing is done to the sound.
        var clip = _engine.Clips.Single();
        Assert.Equal((strip, 4.0, 0), (clip.Key.Strip, clip.Value.Beat, clip.Value.Statements.Count));
        // The list is there once there is audio, and Alt+A goes to it.
        ui.Press("alt+a");
        ui.Expect("Audio list kick, Track 1, bar 2 alt a");
        // Undo takes the audio off the track, and the list goes with it.
        ui.Press("ctrl+z");
        ui.Wait(10);
        Assert.Empty(_engine.Clips);
    }

    [Fact]
    public void StatementsSayWhatIsDoneToAudioAndWhere()
    {
        _pick = Sound("loop.wav", 8);
        using var ui = Start();
        var strip = _engine.Strips.Keys.Single();
        Keys(ui, "1", "c", "c", "ctrl+home", "ctrl+shift+a", "alt+a");
        ui.Spoken();
        // Enter in the list is the audio editor, on where the audio starts, and no more than that.
        ui.Press("enter");
        ui.Expect("loop audio bar 1 beat 1, no statements");
        // Rory's: the sound slows to a stop over the last beat of the bar, and at the
        // next bar is where it would have been. Up and Down are the grid's.
        Keys(ui, "4", "down", "down", "down");
        ui.Expect("bar 1 beat 4, no statements");
        // Enter where there is no statement asks which to put in; with none checked, the one the list is on.
        ui.Press("enter");
        ui.Expect("Statements multi select list Volume 1 of 6");
        ui.Press("down");
        ui.Expect("Rate 2 of 6");
        ui.Press("enter");
        ui.Expect("Rate edit selected 1");
        ui.Press("enter");
        ui.Expect("loop audio bar 1 beat 4, rate 1, linear");
        ui.Press("down");
        ui.Expect("bar 2 beat 1, no statement");
        // Several are checked with Space, and each that has anything to ask is asked in its turn.
        Keys(ui, "enter", "down", "space");
        ui.Expect("checked");
        Keys(ui, "end", "space", "enter");
        ui.Expect("Rate, 1 of 2 edit selected 1");
        ui.Type("0");
        ui.Press("enter");
        ui.Expect("loop audio bar 2 beat 1, resync, 2 of 2");
        ui.Wait(10);
        // At 120, a beat is half a second: the last beat of the bar is a second and a half in.
        Assert.Equal(new[] { (1.5, AudioStatement.Rate, 1.0), (2.0, AudioStatement.Rate, 0.0), (2.0, AudioStatement.Resync, 1.0) },
            _engine.Clips[(strip, 1)].Statements.Select(s => (s.At, s.Kind, s.Value)));
        // Left and Right go from statement to statement, those at one place in their order,
        // which Control and Shift with Up and Down change.
        ui.Press("left");
        ui.Expect("bar 2 beat 1, rate 0, linear, 1 of 2");
        ui.Press("ctrl+shift+down");
        ui.Expect("2 of 2");
        ui.Wait(10);
        Assert.Equal(new[] { AudioStatement.Rate, AudioStatement.Resync, AudioStatement.Rate }, _engine.Clips[(strip, 1)].Statements.Select(s => s.Kind));
        ui.Press("ctrl+shift+up");
        ui.Expect("1 of 2");
        ui.Press("ctrl+shift+up");
        ui.Expect("1 of 2");
        ui.Press("left");
        ui.Expect("bar 1 beat 4, rate 1, linear");
        ui.Press("left");
        ui.Expect("First statement");
        // Control with Up and Down nudge a value, Shift with them turn the curve.
        ui.Press("ctrl+down");
        ui.Expect("rate 0.95, linear");
        ui.Press("shift+down");
        ui.Expect("slow start");
        // A statement with nothing to ask has nothing to change.
        Keys(ui, "end", "enter");
        ui.Expect("Nothing to change");
        // A selection is copied, and pasted where the cursor is.
        Keys(ui, "ctrl+a");
        ui.Expect("3 statements selected");
        ui.Press("ctrl+c");
        ui.Expect("Copied 3 statements");
        ui.Press("delete");
        ui.Expect("3 statements deleted");
        ui.Wait(10);
        Assert.Empty(_engine.Clips[(strip, 1)].Statements);
        Keys(ui, "home", "ctrl+z");
        ui.Wait(10);
        Assert.Equal(3, _engine.Clips[(strip, 1)].Statements.Count);
        // Escape closes the editor, back to the list it was opened from.
        ui.Spoken();
        ui.Press("escape");
        ui.Expect("Audio list loop, Track 1, bar 1 alt a");
    }

    [Fact]
    public void APlayPlaysAStretchFromSomewhereElseAndTheListOfKindsIsPutInOrder()
    {
        _pick = Sound("pad.wav", 8);
        using var ui = Start();
        var strip = _engine.Strips.Keys.Single();
        Keys(ui, "1", "c", "ctrl+home", "ctrl+shift+a", "alt+a", "enter", "enter", "enter");
        ui.Spoken();
        ui.Type("minus 6");
        ui.Press("tab");
        ui.Expect("Curve to the next list linear");
        Keys(ui, "up", "enter");
        ui.Expect("pad audio bar 1 beat 1, volume minus 6 dB, hold");
        // Rory's stutter: a sixteenth in, the sixteenth before is played three times more.
        Keys(ui, "6", "down");
        ui.Expect("bar 1 beat 1 25%, no statement");
        Keys(ui, "enter", "down", "down", "down");
        ui.Expect("Play 4 of 6");
        ui.Press("enter");
        ui.Expect("Play, from edit selected 1.1");
        ui.Press("tab");
        ui.Expect("To edit selected 1 1.25");
        ui.Press("tab");
        ui.Expect("Times edit selected 1");
        ui.Type("3");
        ui.Press("enter");
        ui.Expect("pad audio bar 1 beat 1 25%, play bar 1 beat 1 to bar 1 beat 1 25%, 3 times");
        ui.Wait(10);
        // An eighth of a second at 120: where it is, what it plays, and how many times.
        var play = _engine.Clips[(strip, 1)].Statements[1];
        Assert.Equal((0.125, AudioStatement.Play, 3.0, 0.0, 0.125, 0), (play.At, play.Kind, play.Value, play.From, play.To, play.Flags));
        // A stretch that takes in where it is itself heard is refused.
        Keys(ui, "enter", "tab");
        ui.Type("2");
        ui.Press("enter");
        ui.Expect("That would play itself");
        // Which leaves it being asked; Escape leaves the statement as it was.
        ui.Press("escape");
        ui.Expect("pad audio bar 1 beat 1 25%, play bar 1 beat 1 to bar 1 beat 1 25%, 3 times");
        // Shift with Up and Down move a kind in the list, saying where it now is.
        Keys(ui, "shift+enter", "shift+down");
        ui.Expect("Volume 2 of 6");
        ui.Press("shift+up");
        ui.Expect("Volume 1 of 6");
        ui.Press("escape");
        // What the statements make is kept as a file of its own, and the first is left alone.
        Keys(ui, "tab");
        ui.Expect("Keep as a new file button");
        ui.Press("enter");
        ui.Expect("Kept as pad edit 1.wav");
        ui.Wait(10);
        Assert.True(File.Exists(Path.Combine(_folder, "pad edit 1.wav")));
        Assert.Equal(8, new FileInfo(Path.Combine(_folder, "pad.wav")).Length);
        Assert.Empty(_engine.Clips[(strip, 1)].Statements);
        Assert.EndsWith("pad edit 1.wav", _engine.Sounds.Last());
    }

    [Fact]
    public void AudioIsKeptWithTheMixInTheFile()
    {
        var score = Score.New();
        var mixer = new Mixer(_engine, () => "");
        mixer.Reconcile(score);
        mixer.Setting(StripRef.Part(score.Tracks[0].Part)).Audio.Add(new AudioSetting
        {
            Id = 1, Name = "kick", File = Sound("kick.wav", 2), Bar = 0, Num = 1, Den = 4,
            Statements = { new AudioStatement { Kind = AudioStatement.Rate, Value = 0.5, Seconds = 1.5, Shape = 0 } },
        });
        var read = Mixer.Read(mixer.Save(score));
        var audio = Assert.Single(read.Parts[0].Audio);
        Assert.Equal(("kick", new Fraction(1, 4), 0.5, 0), (audio.Name, audio.Offset, audio.Statements[0].Value, audio.Statements[0].Shape));
        // The sound itself is in the file: on a machine that has not the file where it
        // was, the audio is the one the project carried.
        var files = mixer.Save(score);
        Assert.Equal(new byte[2], files["audio1.wav"]);
        File.Delete(Path.Combine(_folder, "kick.wav"));
        var carried = Assert.Single(Mixer.Read(files).Parts[0].Audio);
        Assert.StartsWith(Mixer.CarriedFolder, carried.File);
        Assert.Equal("kick.wav", Path.GetFileName(carried.File));
        Assert.Equal(new byte[2], File.ReadAllBytes(carried.File));
    }

    [Fact]
    public void AStretchThatWouldPlayItselfIsKnownByWhateverWayRound()
    {
        AudioStatement Play(double at, double from, double to, bool original = false) => new()
        {
            Kind = AudioStatement.Play, Value = 1, Seconds = at, From = from, To = to, Original = original,
        };
        // What came before, and what is to come, are no trouble.
        Assert.False(AudioStatement.PlaysItself(new[] { Play(2, 0, 2), Play(4, 0, 4) }));
        Assert.False(AudioStatement.PlaysItself(new[] { Play(0, 4, 6) }));
        // Its own place, and two that play each other, are; the file as it is never is.
        Assert.True(AudioStatement.PlaysItself(new[] { Play(1, 0, 2) }));
        Assert.True(AudioStatement.PlaysItself(new[] { Play(0, 4, 5), Play(4, 0, 1) }));
        Assert.False(AudioStatement.PlaysItself(new[] { Play(1, 0, 2, original: true) }));
    }

    [Fact]
    public void StatementsFollowTheTempoOrStaySoManySecondsIn()
    {
        _pick = Sound("loop.wav", 8);
        using var ui = Start();
        var strip = _engine.Strips.Keys.Single();
        Keys(ui, "1", "c", "c", "ctrl+home", "ctrl+shift+a", "alt+a", "enter", "down", "enter", "enter", "enter");
        ui.Spoken();
        // A statement at the second bar: at 120, two seconds in.
        ui.Wait(10);
        Assert.Equal(2.0, _engine.Clips[(strip, 1)].Statements.Single().At, 6);
        // T turns the item to seconds: it is where it was, and is read and typed in seconds.
        ui.Press("t");
        ui.Expect("Seconds: statements stay where they are whatever the tempo");
        Keys(ui, "up", "down");
        ui.Expect("2 s, volume 0 dB, linear");
        ui.Wait(10);
        Assert.Equal(2.0, _engine.Clips[(strip, 1)].Statements.Single().At, 6);
        ui.Press("t");
        ui.Expect("Bars: statements follow the tempo");
        Keys(ui, "up", "down");
        ui.Expect("bar 2 beat 1, volume 0 dB, linear");
    }

    [Fact]
    public void AClockPlacesStatementsByTheTempoOfEachBar()
    {
        // Two bars at 120 and then 60: a statement that follows the tempo is at the bar
        // it was put at, and one that does not is as many seconds in.
        var score = Score.New();
        score.EnsureBars(3);
        score.Bars[1].Tempo = 60;
        var clock = new AudioClock(score);
        var bar = new Fraction(1, 1);
        Assert.Equal(2.0, clock.SecondsAt(bar), 9);
        Assert.Equal(6.0, clock.SecondsAt(bar + bar), 9);
        Assert.Equal(bar + bar, clock.At(6.0));
        Assert.Equal(bar + new Fraction(1, 4), clock.Place(synced: true, Fraction.Zero, 2.5));
        Assert.Equal(bar + new Fraction(1, 4), clock.Place(synced: false, Fraction.Zero, 3.0));
        Assert.Equal(3.0, clock.Seconds(synced: false, Fraction.Zero, bar + new Fraction(1, 4)), 9);
        Assert.Equal(2.5, clock.Seconds(synced: true, Fraction.Zero, bar + new Fraction(1, 4)), 9);
    }

    /// <summary>A second of sound at a level, one channel of 16 bits.</summary>
    private string Wav(string name, double level, int rate = 48000)
    {
        var path = Path.Combine(_folder, name);
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write("RIFF"u8);
        writer.Write(36 + rate * 2);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(rate);
        writer.Write(rate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(rate * 2);
        for (var i = 0; i < rate; i++)
            writer.Write((short)(level * 32767));
        return path;
    }

    /// <summary>The whole way through CalmDAW itself, with no device: a
    /// sound file is read, read again through its statements, and heard
    /// in what is rendered. Passes having done nothing on a machine
    /// where the library has not been built.</summary>
    [Fact]
    public void TheNativeEngineReadsAudioThroughItsStatements()
    {
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "calmdaw.dll")))
            return;
        var score = Score.New();
        using var engine = new CalmDawEngine(48000.0);
        var mixer = new Mixer(engine, () => "");
        mixer.Reconcile(score);
        var playback = new Playback(engine, () => 0);
        playback.Sync(score, mixer.StripOfPart);
        var part = score.Tracks[0].Part;
        // A second of sound from the second beat, off from the third: half a second of it.
        var audio = new AudioSetting
        {
            Id = 1, Name = "tone", File = Wav("tone.wav", 0.5), Bar = 0, Num = 1, Den = 4,
            // Half a second after it starts, which with the tempo at 120 is half a second of its statements'.
            Statements = { new AudioStatement { Kind = AudioStatement.Volume, Value = -90, Seconds = 0.5, Shape = 0 } },
        };
        mixer.Setting(StripRef.Part(part)).Audio.Add(audio);
        mixer.SyncAudio(playback.Performance, score);
        engine.SettleClips();
        Assert.Equal(1.0, mixer.Seconds(audio)!.Value, 3);
        Assert.Equal(1.0, mixer.Heard(part, audio)!.Value, 2);
        // It ends a second after the second beat, which at 120 is the fourth.
        Assert.Equal(3.0, mixer.AudioEnd(), 2);

        var path = Path.Combine(_folder, "out.wav");
        Assert.Null(engine.Bounce(path, 0, playback.Performance.Length, 0));
        var bytes = File.ReadAllBytes(path);
        var samples = new float[(bytes.Length - 44) / 4];
        Buffer.BlockCopy(bytes, 44, samples, 0, samples.Length * 4);
        float Loudest(int fromFrame, int toFrame) => samples.Skip(fromFrame * 2).Take((toFrame - fromFrame) * 2).Max(Math.Abs);
        Assert.True(Loudest(0, 23_900) < 1e-4f, "silent before the audio");
        Assert.InRange(Loudest(24_100, 47_900), 0.49f, 0.51f);
        Assert.True(Loudest(48_500, 96_000) < 1e-4f, "silent from the volume statement");

        // What the statements make can be written as a file of its own.
        var kept = Path.Combine(_folder, "kept.wav");
        Assert.Null(engine.WriteClip(mixer.StripOfPart(part)!.Value, 1, kept));
        Assert.Equal(44 + 48_000 * 8, new FileInfo(kept).Length);
        // For a sampler's sample the frames themselves are wanted, at the sound's own rate:
        // here its second half is silent, and the half before it is played again after it.
        var tone = mixer.SoundOf(audio.File)!.Value;
        var made = engine.Compile(tone, new[]
        {
            (0.5, AudioStatement.Volume, 0.0, 0, 0.0, 0.0, 0),
            (1.0, AudioStatement.Volume, 1.0, 0, 0.0, 0.0, 0),
            (1.0, AudioStatement.Play, 1.0, 1, 0.0, 0.5, 0),
        })!.Value;
        Assert.Equal((48_000.0, 2 * 72_000), (made.Rate, made.Samples.Length));
        Assert.Equal(0.5f, made.Samples[2 * 12_000], 3);
        Assert.Equal(0f, made.Samples[2 * 36_000], 3);
        Assert.Equal(0.5f, made.Samples[2 * 60_000 + 1], 3);
        // A file the engine does not read is read by the program's decoder, and its frames handed over.
        mixer.Decode = _ => (new float[2 * 24_000], 2, 48_000.0);
        File.WriteAllText(Path.Combine(_folder, "song.ogg"), "ogg, were it one");
        Assert.Equal(0.5, mixer.Seconds(new AudioSetting { File = Path.Combine(_folder, "song.ogg") })!.Value, 3);
        mixer.Decode = null;
        // A file that is no sound says so, once.
        File.WriteAllText(Path.Combine(_folder, "notes.wav"), "not a sound");
        Assert.Null(mixer.Seconds(new AudioSetting { File = Path.Combine(_folder, "notes.wav") }));
        Assert.Contains(mixer.Problems, p => p.StartsWith("Couldn't read notes.wav"));
    }
}
