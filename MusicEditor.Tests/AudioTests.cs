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
        // The second bar starts four beats in, and nothing is done to the sound: it is its file.
        var clip = _engine.Clips.Single();
        Assert.Equal((strip, 4.0, AudioStatement.File), (clip.Key.Strip, clip.Value.Beat, clip.Value.Statements.Single().Kind));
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
        // Enter in the list is the audio editor, on where the audio starts: every item says its file there.
        ui.Press("enter");
        ui.Expect("loop audio bar 1 beat 1, file from 0 s");
        // Rory's: the sound slows to a stop over the last beat of the bar, and at the
        // next bar is where it would have been. Up and Down are the grid's.
        Keys(ui, "4", "down", "down", "down");
        ui.Expect("bar 1 beat 4, no statement");
        // Enter asks what the statements here are to be; with nothing here and none checked, the one the list is on.
        ui.Press("enter");
        ui.Expect("Statements multi select list Volume 1 of 7");
        ui.Press("down");
        ui.Expect("Rate 2 of 7");
        ui.Press("enter");
        ui.Expect("loop audio bar 1 beat 4, rate 1, linear");
        ui.Press("down");
        ui.Expect("bar 2 beat 1, no statement");
        // Several are checked with Space, and the boxes of each that is checked are a Tab on.
        Keys(ui, "enter", "down", "space");
        ui.Expect("checked");
        Keys(ui, "end", "up");
        ui.Expect("Resync 6 of 7");
        Keys(ui, "space", "tab");
        ui.Expect("Rate edit selected 1");
        ui.Type("0");
        ui.Press("tab");
        ui.Expect("Rate curve to the next list linear");
        ui.Press("tab");
        ui.Expect("Resync crossfade check box checked");
        // A place is one stop, read as all that is done there, in the order it is done.
        ui.Press("enter");
        ui.Expect("loop audio bar 2 beat 1, rate 0, linear, resync");
        ui.Wait(10);
        // At 120, a beat is half a second: the last beat of the bar is a second and a half in.
        Assert.Equal(new[] { (0.0, AudioStatement.File, 0.0), (1.5, AudioStatement.Rate, 1.0), (2.0, AudioStatement.Rate, 0.0), (2.0, AudioStatement.Resync, 1.0) },
            _engine.Clips[(strip, 1)].Statements.Select(s => (s.At, s.Kind, s.Value)));
        // I says what is heard here, which the tests' engine has as the file read straight through.
        ui.Press("i");
        ui.Expect("file 2 s");
        ui.Press("shift+i");
        ui.Expect("bar 1 beat 1, file 0 s to 8 s. Ends bar 5 beat 1");
        // Left and Right go from place to place.
        ui.Press("left");
        ui.Expect("bar 1 beat 4, rate 1, linear");
        ui.Press("left");
        ui.Expect("bar 1 beat 1, file from 0 s");
        ui.Press("left");
        ui.Expect("First statement");
        // Control with Up and Down nudge a value, Shift with them turn the curve.
        Keys(ui, "right", "ctrl+down");
        ui.Expect("rate 0.95, linear");
        ui.Press("shift+down");
        ui.Expect("slow start");
        // Selecting reads each place it takes in, with "selected" after it.
        ui.Press("shift+right");
        ui.Expect("bar 2 beat 1, rate 0, linear, resync selected");
        // Back towards where it began, the place left is let go.
        ui.Press("shift+left");
        ui.Expect("bar 2 beat 1, rate 0, linear, resync unselected");
        ui.Press("shift+right");
        ui.Expect("bar 2 beat 1, rate 0, linear, resync selected");
        // Enter on statements is on the first one's own box, the list a Shift+Tab back.
        ui.Press("enter");
        ui.Expect("Rate edit selected 0");
        ui.Press("shift+tab");
        ui.Expect("Statements multi select list Rate checked 1 of 7");
        ui.Press("escape");
        // A selection is copied, and deleted; the file is still said.
        Keys(ui, "ctrl+a");
        ui.Expect("4 statements selected");
        ui.Press("ctrl+c");
        ui.Expect("Copied 4 statements");
        ui.Press("delete");
        ui.Expect("4 statements deleted");
        ui.Wait(10);
        Assert.Equal(new[] { AudioStatement.File }, _engine.Clips[(strip, 1)].Statements.Select(s => s.Kind));
        Keys(ui, "home", "delete");
        ui.Expect("The file statement stays");
        Keys(ui, "home", "ctrl+z");
        ui.Wait(10);
        Assert.Equal(4, _engine.Clips[(strip, 1)].Statements.Count);
        // Shift+Space plays the audio alone as its statements make it, and Space stops it.
        ui.Press("shift+space");
        Assert.Equal(new[] { 4 }, _engine.Auditions);
        Assert.True(_engine.Auditioning);
        ui.Press("space");
        Assert.False(_engine.Auditioning);
        // Control+Space is the file as it is.
        ui.Press("ctrl+space");
        Assert.Equal(new[] { 4, 0 }, _engine.Auditions);
        // Escape closes the editor, back to the list it was opened from, and what was heard stops.
        ui.Spoken();
        ui.Press("escape");
        ui.Expect("Audio list loop, Track 1, bar 1 alt a");
        Assert.False(_engine.Auditioning);
    }

    [Fact]
    public void APlayPlaysAStretchFromSomewhereElseAndTheListOfKindsIsPutInOrder()
    {
        _pick = Sound("pad.wav", 8);
        using var ui = Start();
        var strip = _engine.Strips.Keys.Single();
        Keys(ui, "1", "c", "ctrl+home", "ctrl+shift+a", "alt+a", "enter");
        ui.Spoken();
        // Shift with Enter goes to the list of kinds: those that are here come first, checked.
        ui.Press("shift+enter");
        ui.Expect("Statements multi select list File checked 1 of 7");
        Keys(ui, "down", "space", "tab", "tab", "tab", "tab");
        ui.Expect("Volume edit selected 0 dB");
        ui.Type("minus 6");
        ui.Press("tab");
        ui.Expect("Volume curve to the next list linear");
        Keys(ui, "up", "enter");
        ui.Expect("pad audio bar 1 beat 1, file from 0 s, volume minus 6 dB, hold");
        // Rory's stutter: a sixteenth in, the sixteenth before is played three times more.
        Keys(ui, "6", "down");
        ui.Expect("bar 1 beat 1 25%, no statement");
        Keys(ui, "enter", "down", "down", "down");
        ui.Expect("Play 4 of 7");
        Keys(ui, "space", "tab");
        ui.Expect("Plays slider 1");
        ui.Press("tab");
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
        var play = _engine.Clips[(strip, 1)].Statements[2];
        Assert.Equal((0.125, AudioStatement.Play, 3.0, 0.0, 0.125, 0), (play.At, play.Kind, play.Value, play.From, play.To, play.Flags));
        // A stretch that takes in where it is itself heard is refused.
        Keys(ui, "enter", "tab");
        ui.Type("2");
        ui.Press("enter");
        ui.Expect("That would play itself");
        // Which leaves it being asked; Escape leaves the statement as it was.
        ui.Press("escape");
        ui.Expect("pad audio bar 1 beat 1 25%, play bar 1 beat 1 to bar 1 beat 1 25%, 3 times");
        // A place can have several plays: the slider says how many, and each has its boxes.
        Keys(ui, "enter", "shift+tab");
        ui.Expect("Plays slider 1");
        ui.Press("right");
        ui.Expect("2");
        Keys(ui, "tab", "tab", "tab", "tab", "tab", "tab", "tab");
        ui.Expect("Play 2, from edit selected 1.1");
        ui.Press("enter");
        ui.Expect("pad audio bar 1 beat 1 25%, play bar 1 beat 1 to bar 1 beat 1 25%, 3 times, play bar 1 beat 1 to bar 1 beat 1 25%");
        // A resync, a play and the file can cut, with nothing giving way.
        ui.Press("down");
        Keys(ui, "enter", "end", "up", "space", "tab");
        ui.Expect("Resync crossfade check box checked");
        Keys(ui, "space", "enter");
        ui.Expect("pad audio bar 1 beat 1 50%, resync, no crossfade");
        ui.Wait(10);
        Assert.Equal((AudioStatement.Resync, 4), (_engine.Clips[(strip, 1)].Statements[^1].Kind, _engine.Clips[(strip, 1)].Statements[^1].Flags));
        // Shift with Up and Down move a kind in the list, saying where it now is.
        Keys(ui, "shift+enter", "shift+down");
        ui.Expect("Resync checked 2 of 7");
        ui.Press("shift+up");
        ui.Expect("Resync checked 1 of 7");
        ui.Press("escape");
        // What the statements make is kept as a file of its own, and the first is left alone.
        Keys(ui, "tab");
        ui.Expect("Keep as a new file button");
        ui.Press("enter");
        ui.Expect("Kept as pad edit 1.wav");
        ui.Wait(10);
        Assert.True(File.Exists(Path.Combine(_folder, "pad edit 1.wav")));
        Assert.Equal(8, new FileInfo(Path.Combine(_folder, "pad.wav")).Length);
        Assert.Equal(new[] { AudioStatement.File }, _engine.Clips[(strip, 1)].Statements.Select(s => s.Kind));
        Assert.EndsWith("pad edit 1.wav", _engine.Sounds.Last());
    }

    [Fact]
    public void TheFileStatementTrimsAndCutsAndWhatFollowsItGoesWithTheSound()
    {
        _pick = Sound("take.wav", 8);
        using var ui = Start();
        var strip = _engine.Strips.Keys.Single();
        Keys(ui, "1", "c", "c", "ctrl+home", "ctrl+shift+a", "alt+a", "enter", "4", "down", "down");
        ui.Spoken();
        // A volume on the third beat, which is a second in.
        Keys(ui, "enter", "enter");
        ui.Expect("take audio bar 1 beat 3, volume 0 dB, linear");
        // The file from half a second in: its start is gone, and the volume is on the
        // sound it was on, which is now heard half a second sooner.
        Keys(ui, "home", "enter");
        ui.Expect("File, from second edit selected 0");
        ui.Type("0.5");
        ui.Press("enter");
        ui.Expect("take audio bar 1 beat 1, file from 0.5 s");
        ui.Wait(10);
        Assert.Equal(new[] { (0.0, AudioStatement.File, 0.5), (0.5, AudioStatement.Volume, 0.0) },
            _engine.Clips[(strip, 1)].Statements.Select(s => (s.At, s.Kind, s.From)));
        // Moved later, it leaves silence before it, and what follows goes with it.
        ui.Press("p");
        ui.Expect("bar 1 beat 2");
        ui.Wait(10);
        Assert.Equal(new[] { 0.5, 1.0 }, _engine.Clips[(strip, 1)].Statements.Select(s => s.At));
        // Said again further on, with an end, it is a cut: what is read there is where it starts until it is typed.
        Keys(ui, "down", "down", "down", "enter", "end", "space", "tab");
        ui.Expect("File, from second edit selected 2");
        ui.Type("4");
        ui.Press("tab");
        ui.Expect("To second, or empty for its end edit blank");
        ui.Type("6");
        ui.Press("enter");
        ui.Expect("take audio bar 2 beat 1, file from 4 s to 6 s");
        ui.Wait(10);
        var cut = _engine.Clips[(strip, 1)].Statements[^1];
        Assert.Equal((2.0, AudioStatement.File, 4.0, 6.0), (cut.At, cut.Kind, cut.From, cut.To));
    }

    [Fact]
    public void InSecondsTheGridIsOneOfSeconds()
    {
        _pick = Sound("hit.wav", 8);
        using var ui = Start();
        Keys(ui, "1", "c", "ctrl+home", "ctrl+shift+a", "alt+a", "enter", "t");
        ui.Spoken();
        ui.Press("down");
        ui.Expect("0.1 s, no statement");
        ui.Press("=");
        ui.Expect("250 milliseconds");
        ui.Press("down");
        ui.Expect("0.35 s, no statement");
        Keys(ui, "-", "-");
        ui.Expect("50 milliseconds");
        ui.Press("up");
        ui.Expect("0.3 s, no statement");
    }

    [Fact]
    public void JumpAndWhereAmIAreInTheAudioEditorAndAPlaceHasSeveralEnds()
    {
        _pick = Sound("hit.wav", 8);
        using var ui = Start();
        Keys(ui, "1", "c", "c", "c", "ctrl+home", "ctrl+shift+a", "alt+a", "enter");
        ui.Spoken();
        ui.Press("ctrl+j");
        ui.Expect("edit selected 1.1");
        ui.Type("2");
        ui.Press("enter");
        ui.Expect("hit audio bar 2 beat 1, no statement");
        ui.Press("ctrl+shift+j");
        ui.Expect("bar 2 beat 1 0%. C major, eigh minor, 4 4 time, tempo 120");
        // An end ends one reverse, or stops a play: a slider says how many are here.
        Keys(ui, "enter", "down", "down", "down", "down");
        ui.Expect("End 5 of 7");
        Keys(ui, "space", "tab");
        ui.Expect("Ends slider 1");
        Keys(ui, "right", "right", "enter");
        ui.Expect("hit audio bar 2 beat 1, 3 ends");
        // Opened on them again, the slider says three.
        ui.Press("enter");
        ui.Expect("Ends slider 3");
        ui.Press("escape");
        ui.Spoken();
        // In seconds, Jump is to seconds into the audio.
        Keys(ui, "t", "ctrl+j");
        ui.Expect("Seconds into the audio edit selected 2");
        ui.Type("1.5");
        ui.Press("enter");
        ui.Expect("hit audio 1.5 s, no statement");
        ui.Press("ctrl+shift+j");
        ui.Expect("1.5 s, bar 1 beat 4");
        // The audio runs on past the last bar, and so does the cursor: no bar is made for it.
        ui.Press("ctrl+j");
        ui.Type("6");
        ui.Press("enter");
        ui.Expect("hit audio 6 s, no statement");
        ui.Press("down");
        ui.Expect("6.1 s, no statement");
        Keys(ui, "t", "ctrl+j");
        ui.Type("9");
        ui.Press("enter");
        ui.Expect("hit audio bar 9 beat 1, no statement");
        ui.Press("escape");
        ui.Spoken();
        ui.Press("alt+l");
        ui.Expect("timeline double barline alt l");
        // Three bars still: the double barline is where bar 4 would be.
        ui.Press("ctrl+shift+j");
        ui.Expect("bar 4 beat 1 0%. C major, eigh minor, 4 4 time, tempo 120");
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
        Keys(ui, "1", "c", "c", "ctrl+home", "ctrl+shift+a", "alt+a", "enter", "down", "enter", "enter");
        ui.Spoken();
        // A statement at the second bar: at 120, two seconds in.
        ui.Wait(10);
        Assert.Equal(2.0, _engine.Clips[(strip, 1)].Statements[^1].At, 6);
        // T turns the item to seconds: it is where it was, and is read and typed in seconds.
        ui.Press("t");
        ui.Expect("Seconds: statements stay where they are whatever the tempo");
        Keys(ui, "up", "down");
        ui.Expect("2 s, volume 0 dB, linear");
        ui.Wait(10);
        Assert.Equal(2.0, _engine.Clips[(strip, 1)].Statements[^1].At, 6);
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
        // What is heard can be asked for and not made: the file from a quarter of a second in,
        // then the first tenth of it again, twice, with nothing giving way.
        var trimmed = new[]
        {
            (0.0, AudioStatement.File, 0.0, 0, 0.25, double.NaN, 0),
            (0.5, AudioStatement.Volume, 0.5, 0, 0.0, 0.0, 0),
            (0.5, AudioStatement.Play, 2.0, 1, 0.0, 0.1, 4),
        };
        var probe = engine.Probe(tone, trimmed, 0.65)!.Value;
        Assert.Equal((0.3, 2, 2, 0.5), (Math.Round(probe.File, 2), probe.Pass, probe.Times, probe.Gain));
        Assert.Equal(0.95, probe.Length, 2);
        Assert.Equal(new[] { (0.0, 0.25, 0.75), (0.5, 0.25, 0.35), (0.6, 0.25, 0.35), (0.7, 0.75, 1.0) },
            engine.Outline(tone, trimmed)!.Select(s => (Math.Round(s.At, 2), Math.Round(s.From, 2), Math.Round(s.To, 2))));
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
