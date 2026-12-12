using Lightspeed.MusicEditor;
using Srui;
using Xunit;

namespace MusicEditor.Tests;

/// <summary>The mixer, the keyboard, and the mix kept in a file, as they
/// are heard, with an engine that writes down what it was asked.</summary>
public sealed class DawTests : IDisposable
{
    private readonly RecordingEngine _engine = new();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "musiceditor-tests-" + Guid.NewGuid().ToString("N"));

    public DawTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private ShellTestUi Start(string? argument = null)
    {
        var ui = new ShellTestUi(MusicEditorProgram.Create(_engine.For, asks: false));
        // CalmSynth's plugin is a file that must be there; here, any file.
        var plugin = Path.Combine(_folder, "CalmSynth.clap");
        File.WriteAllText(plugin, "");
        ui.Shell.Settings.Get("musiceditor", MusicEditorJsonContext.Default.MusicEditorSettings).PluginPath = plugin;
        ui.Spawn(MusicEditorProgram.ProgramName, argument);
        return ui;
    }

    private static void Keys(ShellTestUi ui, params string[] combos)
    {
        foreach (var combo in combos)
            ui.Press(combo);
    }

    private static void Command(ShellTestUi ui, string name)
    {
        ui.Press("ctrl+shift+p");
        ui.Type(name);
        ui.Press("enter");
    }

    [Fact]
    public void ATrackHasAStripWhoseNotesFollowTheScore()
    {
        using var ui = Start();
        Assert.Equal(new[] { false }, _engine.Strips.Values);
        var strip = _engine.Strips.Keys.Single();
        Assert.Equal(strip, _engine.Live);
        Keys(ui, "c", "d");
        ui.Wait(10);
        // In quarter notes, as the engine has them.
        Assert.Equal(new[] { (0.0, 60f), (1.0, 62f) }, _engine.NotesOf(strip).Select(n => (n.Start, n.Pitch)));
        // A second instrument is a second strip, and the one played by hand.
        Keys(ui, "ctrl+t", "enter");
        ui.Wait(10);
        Assert.Equal(2, _engine.Strips.Count);
        Assert.NotEqual(strip, _engine.Live);
        // A voice is the same instrument: no strip of its own.
        Keys(ui, "ctrl+shift+t", "enter");
        ui.Wait(10);
        Assert.Equal(2, _engine.Strips.Count);
        // Undo takes the part away, and its strip with it.
        Keys(ui, "ctrl+z", "ctrl+z");
        ui.Wait(10);
        Assert.Single(_engine.Strips);
    }

    [Fact]
    public void TheFaderPanAndMuteAreSaidAndSet()
    {
        using var ui = Start();
        var strip = _engine.Strips.Keys.Single();
        ui.Press("alt+-");
        ui.Expect("minus 1 dB");
        ui.Press("alt+-");
        ui.Expect("minus 2 dB");
        Assert.Contains($"gain {strip} 0.794", _engine.Asked);
        ui.Press("alt+,");
        ui.Expect("10% left");
        ui.Press("f5");
        ui.Expect("Muted");
        Assert.Contains($"mute {strip} True", _engine.Asked);
        ui.Press("alt+shift+i");
        ui.Expect("Track 1: minus 2 dB, 10% left, muted, Keyboard");
        ui.Press("f5");
        ui.Expect("Unmuted");
        // The mix is something to save.
        Assert.StartsWith("*", ui.Host.Apps.Last().Name);
    }

    [Fact]
    public void SoloSilencesTheOtherTracks()
    {
        using var ui = Start();
        Keys(ui, "ctrl+t", "enter");
        ui.Wait(10);
        var strips = _engine.Strips.Keys.OrderBy(k => k).ToList();
        _engine.Asked.Clear();
        ui.Press("f6");
        ui.Expect("Soloed");
        Assert.Contains($"mute {strips[0]} True", _engine.Asked);
        Assert.Contains($"mute {strips[1]} False", _engine.Asked);
    }

    [Fact]
    public void EveryTrackIsACalmSynthAndItsInstrumentIsItsName()
    {
        using var ui = Start();
        var strip = _engine.Strips.Keys.Single();
        // A new track has the instrument every track starts with: a CalmSynth, with the patch built in.
        Assert.Equal((Mixer.InstrumentId, Mixer.DefaultState), _engine.Plugins[(strip, false)]);
        // Which instrument it is is its name, in the score and in print.
        // What it appears as is its name in print; a file that says only a General MIDI
        // instrument is named by that.
        Assert.Contains("<instrument-name>Keyboard</instrument-name>", MusicXml.Write(Score.New()));
        Assert.Contains("<instrument-name>Violin</instrument-name>", MusicXml.Write(Score.New() is var score
            && (score.Tracks[0].Instrument = "").Length == 0 && (score.Tracks[0].Program = 40) == 40 ? score : score));
        ui.Press("f7");
        ui.Expect("Track 1 has no effect");
        ui.Press("ctrl+shift+e");
        ui.Expect("Effect on Track 1");
        Assert.Equal(Mixer.EffectId, _engine.Plugins[(strip, true)].Id);
        ui.Press("f7");
        ui.Expect("Bypassed");
        Assert.Contains($"bypass {strip} True", _engine.Asked);
        ui.Press("alt+shift+i");
        ui.Expect("Track 1: 0 dB, centre, Keyboard, effect bypassed");
        ui.Press("f7");
        ui.Expect("Effect on");
        Assert.Equal($"bypass {strip} False", _engine.Asked.Last(a => a.StartsWith("bypass")));
    }

    [Fact]
    public void AnInstrumentIsKeptOnlyOnceItsPatchIsChanged()
    {
        var path = Path.Combine(_folder, "plain.musicxml");
        File.WriteAllText(path, MusicXml.Write(Score.New()));
        using var ui = Start(path);
        var strip = _engine.Strips.Keys.Single();
        // Untouched, the instrument is no reason for a compressed file.
        ui.Press("c");
        ui.Press("ctrl+s");
        ui.Expect("Saved plain.musicxml");
        // Its patch changed, it is.
        var changed = Mixer.DefaultState.ToArray();
        changed[^3] ^= 1;
        _engine.Plugins[(strip, false)] = (Mixer.InstrumentId, changed);
        ui.Press("d");
        ui.Press("ctrl+s");
        ui.Expect("Saved plain.musicxml without its mix: a plain MusicXML file holds only the score. Save As an m x l file to keep both.");
        // And a step of undo from before then still means that instrument.
        ui.Press("ctrl+z");
        ui.Wait(10);
        Assert.Equal(changed, _engine.Plugins[(strip, false)].State);
    }

    /// <summary>Alt+T, Alt+S and Alt+L go to the track list, the section
    /// list and the timeline, each of which says its key as it is read
    /// (Rory, 10 December 2026).</summary>
    [Fact]
    public void AltLettersGoToTheListsAndTheTimeline()
    {
        using var ui = Start();
        ui.Press("alt+t");
        ui.Expect("Tracks list Track 1 alt t");
        // The section list is there once there is a section.
        ui.Press("alt+s");
        ui.ExpectNoSpeech();
        ui.Press("alt+l");
        ui.Expect("timeline bar 1, empty, 4 beats alt l");
        ui.Press("ctrl+shift+n");
        ui.Press("enter");
        ui.Press("alt+s");
        ui.Expect("Sections list Section 1 alt s");
        ui.Press("alt+t");
        ui.Expect("Tracks list Track 1 alt t");
        // On a bus, where there is no timeline.
        ui.Press("ctrl+b");
        ui.Press("enter");
        Keys(ui, "alt+t", "down");
        ui.Press("alt+l");
        ui.ExpectNoSpeech();
    }

    [Fact]
    public void ABusIsInTheTrackListAndTakesSends()
    {
        using var ui = Start();
        var track = _engine.Strips.Keys.Single();
        // A bus is named as it is made.
        ui.Press("ctrl+b");
        ui.Expect("edit selected Bus 1");
        ui.Press("enter");
        ui.Expect("timeline bar 1, empty, 4 beats alt l");
        var bus = _engine.Strips.Single(s => s.Value).Key;
        Command(ui, "Send");
        ui.Expect("Send to list Bus 1");
        Keys(ui, "tab", "down");
        ui.Expect("Sidechain 1");
        ui.Press("tab");
        ui.Type("-6");
        ui.Press("enter");
        ui.Expect("timeline bar 1, empty, 4 beats alt l");
        Assert.Contains($"send {track} {bus} 1 0.501", _engine.Asked);
        // The bus is in the list, after the tracks and before the master.
        ui.Press("tab");
        ui.Expect("Tracks list Track 1 alt t");
        ui.Press("down");
        ui.Expect("Bus 1, bus");
        // There, the mixer's commands are the bus's.
        ui.Press("alt+-");
        ui.Expect("minus 1 dB");
        Assert.Contains($"gain {bus} 0.891", _engine.Asked);
        ui.Press("down");
        ui.Expect("Master");
        ui.Press("alt+shift+i");
        ui.Expect("Master: 0 dB, centre");
    }

    [Fact]
    public void TheMixIsKeptInACompressedFileAndComesBack()
    {
        var path = Path.Combine(_folder, "song.mxl");
        // A mix put together by hand, as the program would have made it.
        var score = Score.New();
        score.Place(score.Tracks[0], new Pos(0, Fraction.Zero), new Fraction(1, 4), new[] { new Pitch(0, 0, 4) });
        var mix = new Mix();
        mix.Parts[0] = new StripSetting
        {
            Db = -3,
            Pan = 0.5,
            Instrument = new PluginSetting { Id = Mixer.InstrumentId, StateFile = "part1-instrument.clapstate" },
            Sends = { new SendSetting { Bus = 1, Port = 0, Db = -12 } },
        };
        mix.Buses.Add(new BusSetting { Id = 1, Name = "Room", Effect = new PluginSetting { Id = Mixer.EffectId, StateFile = "bus1-effect.clapstate" } });
        var files = new Dictionary<string, byte[]>
        {
            [Mixer.MixFile] = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(mix, MixJsonContext.Default.Mix),
            ["part1-instrument.clapstate"] = new byte[] { 9, 8, 7 },
            ["bus1-effect.clapstate"] = new byte[] { 6, 5 },
        };
        MusicXml.WriteCompressed(path, MusicXml.Write(score), files);

        // Another program reads the score and passes the rest over.
        Assert.Equal("0:C 4 quarter", string.Join(" ", MusicXml.ReadFile(path).Tracks[0].Measures[0]
            .Select(e => $"{e.Offset}:{Words.Element(e, Names.American)}")));

        using var ui = Start(path);
        var track = _engine.Strips.Single(s => !s.Value).Key;
        var bus = _engine.Strips.Single(s => s.Value).Key;
        // Each plugin came back with its state.
        Assert.Equal(new byte[] { 9, 8, 7 }, _engine.Plugins[(track, false)].State);
        Assert.Equal(new byte[] { 6, 5 }, _engine.Plugins[(bus, true)].State);
        Assert.Contains($"gain {track} 0.708", _engine.Asked);
        Assert.Contains($"send {track} {bus} 0 0.251", _engine.Asked);
        ui.Press("alt+shift+i");
        ui.Expect("Track 1: minus 3 dB, 50% right, Keyboard, sends to Room at minus 12 dB");
        // Saved, it is the same again, the states read from the plugins.
        ui.Press("alt+=");
        ui.Press("ctrl+s");
        ui.Expect("Saved song.mxl");
        // MUSICEDITOR_MXL keeps the file, for trying in another program.
        if (Environment.GetEnvironmentVariable("MUSICEDITOR_MXL") is { Length: > 0 } keep)
            File.Copy(path, keep, overwrite: true);
        MusicXml.ReadFile(path, out var extras);
        var saved = Mixer.Read(extras);
        Assert.Equal(-2, saved.Parts[0].Db);
        Assert.Equal(new byte[] { 9, 8, 7 }, saved.Parts[0].Instrument!.State);
        Assert.Equal("Room", saved.Buses.Single().Name);
        Assert.Equal(new byte[] { 6, 5 }, saved.Buses.Single().Effect!.State);
    }

    [Fact]
    public void APlainFileKeepsTheScoreAndSaysTheMixIsNotInIt()
    {
        var path = Path.Combine(_folder, "plain.musicxml");
        File.WriteAllText(path, MusicXml.Write(Score.New()));
        using var ui = Start(path);
        ui.Press("alt+-");
        ui.Press("ctrl+s");
        ui.Expect("Saved plain.musicxml without its mix: a plain MusicXML file holds only the score. Save As an m x l file to keep both.");
    }

    [Fact]
    public void TheMetronomeClicksEveryBeatAndCountsABarInWhenRecording()
    {
        var score = Score.New();
        score.Bars[0].Time = new TimeSig(6, 8);
        score.EnsureBars(2);
        var performance = Playback.Perform(score);
        const int division = Performance.Division, beat = Performance.Beat, bar = Performance.Bar;
        // Six eight is two beats a bar, each a dotted quarter.
        var (clicks, countIn) = performance.Clicks(score, 0, countIn: true);
        Assert.Equal(3, countIn);
        Assert.Equal(new[] { (-3.0, bar), (-1.5, beat), (0.0, bar), (1.5, beat), (3.0, bar), (4.5, beat) }, clicks);
        var (plain, none) = performance.Clicks(score, 3, countIn: false);
        Assert.Equal(0, none);
        Assert.Equal(new[] { (3.0, bar), (4.5, beat) }, plain);
        // With its divisions, every eighth, the ones between the beats quieter.
        var (tapped, _) = performance.Clicks(score, 3, countIn: false, divisions: true);
        Assert.Equal(new[] { (3.0, bar), (3.5, division), (4.0, division), (4.5, beat), (5.0, division), (5.5, division) }, tapped);
        // Simple time has no divisions to tap: four four is as it was.
        var simple = Score.New();
        Assert.Equal(new[] { (0.0, bar), (1.0, beat), (2.0, beat), (3.0, beat) },
            Playback.Perform(simple).Clicks(simple, 0, countIn: false, divisions: true).Clicks);
    }

    [Fact]
    public void TheMetronomeChangedWhileThePiecePlaysIsHeardAtOnce()
    {
        using var ui = Start();
        Keys(ui, "c", "ctrl+home");
        ui.Press("space");
        Assert.Empty(_engine.Clicks);
        // Turned on as it plays, it clicks from here on; off again, it stops.
        ui.Press("ctrl+shift+m");
        ui.Expect("Metronome on");
        Assert.Equal(new[] { (0.0, 2), (1.0, 1), (2.0, 1), (3.0, 1) }, _engine.Clicks);
        ui.Press("ctrl+shift+m");
        ui.Expect("Metronome off");
        Assert.Empty(_engine.Clicks);
    }

    [Fact]
    public void ADialogLeftWithItsWorkDoneSaysOnlyWhereItGoesBackTo()
    {
        using var ui = Start();
        Keys(ui, "c", "d", "ctrl+b", "enter", "left");
        // Project settings with nothing changed says nothing of them.
        ui.Press("alt+enter");
        ui.Spoken();
        ui.Press("enter");
        ui.Expect("timeline D 4 quarter alt l");
        // Changed, the same: what was typed is known.
        ui.Press("alt+enter");
        ui.Type("90");
        ui.Spoken();
        ui.Press("enter");
        ui.Expect("timeline D 4 quarter alt l");
        // A send and an output too.
        Command(ui, "Send");
        Keys(ui, "tab", "tab");
        ui.Type("-6");
        ui.Spoken();
        ui.Press("enter");
        ui.Expect("timeline D 4 quarter alt l");
        Command(ui, "Output");
        ui.Press("down");
        ui.Spoken();
        ui.Press("enter");
        ui.Expect("timeline D 4 quarter alt l");
        // The keyboard leaves the user on the timeline, wherever it was opened from.
        Keys(ui, "tab", "alt+b");
        ui.Press("escape");
        ui.Expect("timeline D 4 quarter alt l");
    }

    [Fact]
    public void WGoesToTheStartFromAnywhere()
    {
        using var ui = Start();
        Keys(ui, "c", "d", "tab");
        ui.Press("w");
        ui.Expect("C 4 quarter");
        ui.Press("tab");
        ui.Expect("timeline C 4 quarter alt l");
        Keys(ui, "ctrl+end", "alt+p");
        ui.Press("w");
        ui.Expect("C 4 quarter");
        ui.Press("escape");
        ui.Spoken();
        // On the Keyboard dialog's keyboard it is a key of the piano, and the cursor stays.
        Keys(ui, "ctrl+end", "alt+b");
        ui.Spoken();
        ui.Press("w");
        ui.ExpectNoSpeech();
        ui.Press("escape");
        ui.Expect("timeline empty, 2 beats alt l");
        // In a box of text it is a letter.
        ui.Press("f2");
        ui.Spoken();
        ui.Type("w");
        ui.Press("enter");
        ui.Expect("timeline empty, 2 beats alt l");
        ui.Press("tab");
        ui.Expect("Tracks list w alt t");
    }

    private static string Heard(RecordingEngine engine, int strip) =>
        string.Join(",", engine.NotesOf(strip).Select(n => $"{n.Start}:{n.Pitch}"));

    [Fact]
    public void ASectionIsWrittenOnceAndHeardWhereverItIsPut()
    {
        using var ui = Start();
        var strip = _engine.Strips.Keys.Single();
        Keys(ui, "c", "d", "e", "f");
        // A new section is a timeline of its own, and the user is in it.
        // It is named as it is made.
        ui.Press("ctrl+shift+n");
        ui.Expect("Name edit selected Section 1");
        ui.Press("enter");
        ui.Expect("timeline bar 1, empty, 4 beats alt l");
        Keys(ui, "2", "g", "a");
        ui.Wait(10);
        // On its own it is all that is heard, and it goes round.
        Assert.StartsWith("0:67,2:69,4:67,6:69,", Heard(_engine, strip));
        // Escape, with the section nowhere in the piece, is the piece's start.
        ui.Press("escape");
        ui.Expect("bar 1, C 4 quarter");
        ui.Press("ctrl+end");
        ui.Press("shift+enter");
        ui.Expect("Section list Section 1");
        ui.Press("enter");
        ui.Expect("timeline bar 2, section Section 1, 1 bar alt l");
        ui.Wait(10);
        Assert.Equal("0:60,1:62,2:64,3:65,4:67,6:69", Heard(_engine, strip));
        // It is one stop, from either side, and nothing is typed over it.
        ui.Press("left");
        ui.Expect("bar 1, F 4 quarter");
        ui.Press("right");
        ui.Expect("bar 2, section Section 1, 1 bar");
        ui.Press("c");
        ui.Expect("No room: the section Section 1 is in the way. Delete it first, or add a voice for it.");
        ui.Press("right");
        ui.Expect("double barline");
        ui.Press("c");
        Keys(ui, "left");
        ui.Press("left");
        ui.Expect("bar 2, section Section 1, 1 bar");
        // Enter goes into it; what is written there is written wherever it is.
        ui.Press("enter");
        ui.Expect("Section 1", "bar 1, G 4 half");
        Keys(ui, "ctrl+end", "b", "b");
        ui.Press("escape");
        ui.Expect("bar 2, section Section 1, 2 bars");
        ui.Wait(10);
        Assert.Equal("0:60,1:62,2:64,3:65,4:67,6:69,8:71,10:71,12:60", Heard(_engine, strip));
        ui.Press("right");
        ui.Expect("bar 4, C 4 half");
        // The sections list: the song, then each section; F2 names one.
        Keys(ui, "tab");
        ui.Press("tab");
        ui.Expect("Sections list Song alt s");
        ui.Press("down");
        ui.Expect("Section 1");
        ui.Press("f2");
        ui.Type("Chorus");
        ui.Spoken();
        ui.Press("enter");
        ui.Expect("Sections list Chorus alt s");
        ui.Press("up");
        ui.Expect("Song");
        Keys(ui, "shift+tab", "shift+tab", "ctrl+home");
        // In every track, at the start: the piece moves later.
        ui.Press("ctrl+shift+enter");
        ui.Spoken();
        ui.Press("enter");
        ui.Expect("timeline section Chorus, 2 bars alt l");
        ui.Wait(10);
        Assert.Equal("0:67,2:69,4:71,6:71,8:60,9:62,10:64,11:65,12:67,14:69,16:71,18:71,20:60", Heard(_engine, strip));
        // Expand writes it out as its notes.
        ui.Press("ctrl+shift+r");
        ui.Expect("Expanded, 2 bars");
        ui.Press("right");
        ui.Expect("eigh 4 half");
        // Delete takes one out with its bars, and is undone.
        Keys(ui, "ctrl+end", "left");
        ui.Press("left");
        ui.Expect("bar 4, section Chorus, 2 bars");
        ui.Press("delete");
        ui.Expect("bar 4, C 4 half");
        ui.Wait(10);
        Assert.Equal("0:67,2:69,4:71,6:71,8:60,9:62,10:64,11:65,12:60", Heard(_engine, strip));
        ui.Press("ctrl+z");
        ui.Expect("Undid delete section", "bar 4, section Chorus, 2 bars");
    }

    [Fact]
    public void SectionsHoldSectionsButNotThemselvesAndGoToTheFile()
    {
        var piece = Score.New();
        piece.Mirror(piece);
        var track = piece.Tracks[0];
        piece.Place(track, new Pos(0, Fraction.Zero), new Fraction(1, 4), new[] { new Pitch(0, 0, 4) });
        var riff = piece.AddSection("Riff", new TimeSig(4, 4), new KeySig(0, false, Paired: true));
        riff.Body.Place(riff.Body.Tracks[0], new Pos(0, Fraction.Zero), new Fraction(1, 2), new[] { new Pitch(4, 0, 4) });
        var verse = piece.AddSection("Verse", new TimeSig(4, 4), new KeySig(0, false, Paired: true));
        // The riff twice over in the verse, and the verse in the piece's one track.
        Assert.Null(verse.Body.InsertInstance(null, 0, riff.Id, true));
        verse.Body.Instances[0].Times = 2;
        Assert.Null(piece.InsertInstance(track, 1, verse.Id, true));
        Assert.Equal("Can't put Verse here: it has Riff inside it", riff.Body.CannotInsert(null, 0, verse.Id));
        Assert.Equal("Can't put a section inside itself", verse.Body.CannotInsert(null, 0, verse.Id));
        // The verse is the riff's two bars and the bar it began with.
        string Notes(Score score) => string.Join(",", Playback.Perform(score.Flatten()).Notes.Select(n => $"{n.Start}:{n.Pitch}"));
        Assert.Equal(3, piece.Instances[0].Bars);
        Assert.Equal("0:60,4:67,8:67", Notes(piece));
        // A bar more in the riff is two more in the verse, and so in the piece.
        riff.Body.EnsureBars(2);
        riff.Body.Place(riff.Body.Tracks[0], new Pos(1, Fraction.Zero), new Fraction(1, 4), new[] { new Pitch(5, 0, 4) });
        piece.Reflow();
        Assert.Equal(5, piece.Instances[0].Bars);
        Assert.Equal("0:60,4:67,8:69,12:67,16:69", Notes(piece));
        // The file: the score with every section written out, and the sections beside it.
        var files = SectionFiles.Save(piece);
        var back = MusicXml.Read(MusicXml.Write(piece.Flatten()));
        SectionFiles.Load(back, files);
        Assert.Equal(new[] { "Riff", "Verse" }, back.Sections.Select(s => s.Name));
        Assert.Equal((verse.Id, 1, 5), (back.Instances[0].Section, back.Instances[0].Bar, back.Instances[0].Bars));
        Assert.NotEqual(0, back.Instances[0].Track);
        Assert.Equal(2, back.Find(verse.Id)!.Body.Instances[0].Times);
        Assert.All(Enumerable.Range(1, 5), bar => Assert.Empty(back.Tracks[0].Measures[bar]));
        Assert.Equal("0:60,4:67,8:69,12:67,16:69", Notes(back));
        Assert.Null(back.Find(riff.Id)!.Body.Bars[0].Tempo);
        // One track's section among changing time signatures is refused.
        var waltz = piece.AddSection("Waltz", new TimeSig(3, 4), new KeySig(0, false, Paired: true));
        Assert.Equal("Waltz is not in 4 4 time throughout, as this is. Put it in every track",
            piece.CannotInsert(track, 0, waltz.Id));
        Assert.Null(piece.InsertInstance(null, 0, waltz.Id, true));
        Assert.Equal(new TimeSig(3, 4), piece.TimeAt(0));
        Assert.Equal(new TimeSig(4, 4), piece.TimeAt(1));
        Assert.Equal(120, piece.TempoAt(0));
    }

    [Fact]
    public void ASectionsAutomationIsPlayedWhereItIsFollowed()
    {
        var mixer = new Mixer(_engine, () => "");
        var piece = Score.New();
        piece.Mirror(piece);
        piece.EnsureBars(2);
        var fade = piece.AddSection("Fade", new TimeSig(4, 4), new KeySig(0, false, Paired: true));
        Assert.Null(piece.InsertInstance(null, 1, fade.Id, true));
        mixer.Reconcile(piece);
        var strip = mixer.StripOfPart(0)!.Value;
        var lanes = mixer.Setting(StripRef.Part(0)).Lanes;
        // The piece's pan, and the section's own over its one bar.
        lanes.Add(new LaneSetting
        {
            Target = LaneSetting.Pan,
            Points = { new LanePoint { Bar = 0, Value = -1 }, new LanePoint { Bar = 1, Num = 1, Den = 2, Value = 0.5 } },
        });
        lanes.Add(new LaneSetting
        {
            Target = LaneSetting.Pan, Section = fade.Id,
            Points = { new LanePoint { Bar = 0, Value = 1 }, new LanePoint { Bar = 0, Num = 3, Den = 4, Value = 0 } },
        });
        var flat = piece.Flatten();
        mixer.SyncLanes(Playback.Perform(flat), flat, piece);
        Assert.Equal(new[] { (0.0, -1.0), (4.0, 1.0), (7.0, 0.0) }, _engine.Lanes[(strip, 1, 0u)].Select(p => (p.Beat, p.Value)));
        // Not followed, the piece's own carry on through it.
        piece.Instances[0].Automation = false;
        mixer.SyncLanes(Playback.Perform(flat), flat, piece);
        Assert.Equal(new[] { (0.0, -1.0), (6.0, 0.5) }, _engine.Lanes[(strip, 1, 0u)].Select(p => (p.Beat, p.Value)));
        // In the section itself, its lane is the timeline's.
        var body = fade.Body.Flatten();
        mixer.SyncLanes(Playback.Perform(body), body, fade.Body);
        Assert.Equal(new[] { (0.0, 1.0), (3.0, 0.0) }, _engine.Lanes[(strip, 1, 0u)].Select(p => (p.Beat, p.Value)));
    }

    [Fact]
    public void ATakeInASectionGoesRoundAndIsHeardOnTheNextPass()
    {
        _engine.Keyboard = true;
        using var ui = Start();
        var strip = _engine.Strips.Keys.Single();
        Keys(ui, "ctrl+shift+m", "ctrl+shift+m", "ctrl+shift+n", "enter");
        ui.Press("f9");
        // A C in the first pass, an E in the second, each on the first beat.
        _engine.Keys.Add(new KeyEvent(0.0, 60, 0.8f, true));
        _engine.Keys.Add(new KeyEvent(1.0, 60, 0, true));
        ui.Wait(2300);
        // The first pass is in the score, and so in what is played, before the take ends.
        Assert.StartsWith("0:60,4:60,", Heard(_engine, strip));
        _engine.Keys.Add(new KeyEvent(5.0, 64, 0.8f, true));
        _engine.Keys.Add(new KeyEvent(6.0, 64, 0, true));
        ui.Wait(400);
        ui.Press("f9");
        ui.Expect("Recorded 2 notes");
        ui.Press("right");
        ui.Expect("E 4 quarter");
        ui.Press("ctrl+z");
        ui.Wait(10);
        Assert.Equal("", Heard(_engine, strip));
    }

    /// <summary>Alt+I is the Instrument tree's own shortcut: with no
    /// tree to go to it does nothing.</summary>
    [Fact]
    public void AltIWithNoInstrumentTreeDoesNothing()
    {
        using var ui = Start();
        // Here there is no CalmSynth, so no tree; on a bus there is no instrument.
        ui.Press("alt+i");
        ui.ExpectNoSpeech();
        Keys(ui, "ctrl+b", "enter", "tab", "down");
        ui.Press("alt+i");
        ui.ExpectNoSpeech();
    }

    [Fact]
    public void TheMetronomeIsOffWhenRecordingOrOnAndHasItsOwnLevel()
    {
        _engine.Keyboard = true;
        using var ui = Start();
        // Three decibels under the engine's own to begin with.
        Assert.Contains("click 0.708", _engine.Asked);
        Keys(ui, "c", "ctrl+home");
        // Recording only, as it starts: playing does not click.
        ui.Press("space");
        Assert.Empty(_engine.Clicks);
        ui.Press("space");
        ui.Press("ctrl+shift+m");
        ui.Expect("Metronome on");
        ui.Press("space");
        Assert.Equal(new[] { (0.0, 2), (1.0, 1), (2.0, 1), (3.0, 1) }, _engine.Clicks);
        ui.Press("space");
        ui.Press("ctrl+shift+m");
        ui.Expect("Metronome off");
        // Off, a recording starts at once, with nothing counted in.
        _engine.Asked.Clear();
        ui.Press("f9");
        Assert.Empty(_engine.Clicks);
        Assert.Contains("play 0 0", _engine.Asked);
        ui.Press("f9");
        ui.Press("ctrl+shift+m");
        ui.Expect("Metronome when recording");
        ui.Press("alt+shift+m");
        ui.Expect("Volume slider -3 dB");
        ui.Press("down");
        ui.Expect("-4 dB");
        Assert.Contains("click 0.631", _engine.Asked);
        Keys(ui, "tab");
        ui.Expect("Tap division for compound or unusual time signature check box not checked");
        ui.Press("space");
        ui.Expect("checked");
        ui.Press("escape");
    }

    [Fact]
    public void ATakeIsBroughtToTheGridAndWhatOverlapsGoesToAnotherVoice()
    {
        var score = Score.New();
        var performance = Playback.Perform(score);
        var sixteenth = new Fraction(1, 16);
        // A melody played a little loosely over a held bass note: C runs
        // into D, as legato playing does.
        var keys = new[]
        {
            new KeyEvent(0.02, 48, 0.5f, true), // the bass, held two beats
            new KeyEvent(0.04, 60, 0.8f, true),
            new KeyEvent(1.03, 62, 0.6f, true),
            new KeyEvent(1.10, 60, 0, true), // let go just after D began
            new KeyEvent(1.97, 62, 0, true),
            new KeyEvent(2.01, 48, 0, true),
        };
        var held = Recorder.Pair(keys, 4);
        var written = Recorder.Quantise(held, score, performance, sixteenth);
        Assert.Equal(new[]
        {
            (new Pos(0, Fraction.Zero), new Fraction(1, 2), 48),
            (new Pos(0, Fraction.Zero), new Fraction(1, 4), 60),
            (new Pos(0, new Fraction(1, 4)), new Fraction(1, 4), 62),
        }, written.Select(w => (w.Start, w.Length, w.Key)));
        var outcome = Recorder.Write(score, score.Tracks[0], written);
        Assert.Equal(new Recorder.Outcome(3, 1, 0), outcome);
        string Lane(Track t) => string.Join(" ", t.Measures[0].Select(e => $"{e.Offset}:{Words.Element(e, Names.American)}"));
        Assert.Equal("0:C 3 half", Lane(score.Tracks[0]));
        // The C was still down as the D was struck: it is slurred into it.
        Assert.Equal("0:C 4 quarter, slur 1/4:D 4 quarter", Lane(score.Tracks[1]));
        Assert.Equal("Track 1, voice 2", score.Tracks[1].Name);
        // How hard each was struck is kept, and is how it plays.
        Assert.Equal(102, score.Tracks[1].Measures[0][0].Notes[0].Velocity);
        Assert.Equal(102 / 127f, Playback.Perform(score).Notes.First(n => n.Pitch == 60).Velocity, 4);
        // And goes to the file and comes back.
        var read = MusicXml.Read(MusicXml.Write(score));
        Assert.Equal(102, read.Tracks[1].Measures[0][0].Notes[0].Velocity);
    }

    [Fact]
    public void ATakeThatRunsPastTheEndMakesItsBars()
    {
        // One bar of three four; the take's notes fall in the second and third.
        var score = Score.New();
        score.Bars[0].Time = new TimeSig(3, 4);
        var held = new[] { new Recorder.Held(4.0, 5.0, 60, 0.7f), new Recorder.Held(8.02, 8.98, 62, 0.7f) };
        var written = Recorder.Quantise(held, score, Playback.Perform(score), new Fraction(1, 4));
        Assert.Equal(new[] { new Pos(1, new Fraction(1, 4)), new Pos(2, new Fraction(1, 2)) }, written.Select(w => w.Start));
        Assert.Equal(new Recorder.Outcome(2, 0, 0), Recorder.Write(score, score.Tracks[0], written));
        Assert.Equal(3, score.Bars.Count);
        Assert.Equal("D 4 quarter", Words.Element(score.Tracks[0].Measures[2][0], Names.American));
    }

    [Fact]
    public void NotesStruckTogetherAreAChord()
    {
        var score = Score.New();
        var held = new[]
        {
            new Recorder.Held(0.00, 1.02, 60, 0.7f),
            new Recorder.Held(0.03, 0.90, 64, 0.7f),
            new Recorder.Held(0.01, 1.20, 67, 0.7f),
        };
        var written = Recorder.Quantise(held, score, Playback.Perform(score), new Fraction(1, 8));
        var outcome = Recorder.Write(score, score.Tracks[0], written);
        Assert.Equal(new Recorder.Outcome(3, 0, 0), outcome);
        Assert.Equal("C 4, E 4, G 4 quarter", Words.Element(score.Tracks[0].Measures[0][0], Names.American));
    }

    [Fact]
    public void TSlursANoteIntoAnotherNoteAndItIsHeldIntoItHoweverTheyAreStruck()
    {
        using var ui = Start();
        var strip = _engine.Strips.Keys.Single();
        Keys(ui, "c", "d", "e", "ctrl+home");
        ui.Expect("C 4 quarter");
        // The same note does not come after, so T is a slur and not a tie.
        ui.Press("t");
        ui.Expect("slur");
        ui.Wait(10);
        // Held a little into the D, so the two are down at once; the D is as it was.
        var played = _engine.NotesOf(strip);
        Assert.Equal(1.0 + Playback.Slurred, played[0].Length, 6);
        Assert.InRange(played[1].Length, 0.9, 1.0);
        // Humanized, each is struck somewhere else, and the C still reaches into the D.
        Keys(ui, "h", "enter");
        ui.Wait(10);
        played = _engine.NotesOf(strip).OrderBy(n => n.Pitch).ToList();
        Assert.Equal(played[1].Start + Playback.Slurred, played[0].Start + played[0].Length, 6);
        // The last note has nothing to be slurred into.
        Keys(ui, "ctrl+home", "t");
        ui.Expect("slur off");
        Keys(ui, "right", "right");
        ui.Press("t");
        ui.Expect("No note after this one to tie or slur to");
    }

    [Fact]
    public void QuantizeSlursNotesThatWerePlayedOverlapping()
    {
        _engine.Keyboard = true;
        using var ui = Start();
        var strip = _engine.Strips.Keys.Single();
        ui.Press("f9");
        ui.Wait(2100);
        // A C held until just after the E is down, and the E let go before the G.
        _engine.Keys.Add(new KeyEvent(0.02, 60, 0.8f, true));
        _engine.Keys.Add(new KeyEvent(1.08, 60, 0, true));
        _engine.Keys.Add(new KeyEvent(1.03, 64, 0.8f, true));
        _engine.Keys.Add(new KeyEvent(1.7, 64, 0, true));
        _engine.Keys.Add(new KeyEvent(2.01, 67, 0.8f, true));
        _engine.Keys.Add(new KeyEvent(2.9, 67, 0, true));
        ui.Wait(1900);
        ui.Press("f9");
        ui.Expect("Recorded 3 notes");
        // Quantize starts on slurring where notes overlap.
        Keys(ui, "ctrl+a", "q", "tab");
        ui.Expect("Slurs list Where notes overlap");
        ui.Press("enter");
        ui.Wait(10);
        var played = _engine.NotesOf(strip);
        Assert.Equal(new[] { 0.0, 1.0, 2.0 }, played.Select(n => n.Start));
        // The C is as far into the E as it was played, and the E as short of the G.
        Assert.Equal(1.05, played[0].Length, 6);
        Assert.Equal(0.69, played[1].Length, 6);
        Keys(ui, "ctrl+home");
        ui.Expect("C 4 quarter, slur");
        ui.Press("right");
        ui.Expect("E 4 quarter");
    }

    [Fact]
    public void QuantizeWithNoSlursLetsEachNoteGoJustShortOfTheNext()
    {
        _engine.Keyboard = true;
        using var ui = Start();
        var strip = _engine.Strips.Keys.Single();
        ui.Press("f9");
        ui.Wait(2100);
        // A C held until just after the E is down, the E let go a hair before
        // the G, and the G well before the end.
        _engine.Keys.Add(new KeyEvent(0.02, 60, 0.8f, true));
        _engine.Keys.Add(new KeyEvent(1.08, 60, 0, true));
        _engine.Keys.Add(new KeyEvent(1.03, 64, 0.8f, true));
        _engine.Keys.Add(new KeyEvent(2.005, 64, 0, true));
        _engine.Keys.Add(new KeyEvent(2.01, 67, 0.8f, true));
        _engine.Keys.Add(new KeyEvent(2.5, 67, 0, true));
        ui.Wait(1900);
        ui.Press("f9");
        ui.Expect("Recorded 3 notes");
        Keys(ui, "ctrl+a", "q", "tab", "end");
        ui.Expect("None");
        ui.Press("enter");
        ui.Wait(10);
        var played = _engine.NotesOf(strip);
        Assert.Equal(new[] { 0.0, 1.0, 2.0 }, played.Select(n => n.Start));
        // Each of the first two ends a hundredth of a beat before the next is struck;
        // the last, with nothing after it, is as it was played.
        Assert.Equal(0.99, played[0].Length, 6);
        Assert.Equal(0.99, played[1].Length, 6);
        Assert.Equal(0.49, played[2].Length, 6);
        Keys(ui, "ctrl+home");
        ui.Expect("C 4 quarter");
        ui.Press("right");
        ui.Expect("E 4 quarter");
    }

    [Fact]
    public void ANoteIsWrittenUpToTheNextWhereItWasPlayedUpToIt()
    {
        // Quarters on a sixteenth grid, each let go a little before the next,
        // then one let go half way: they are quarters, and the short one an eighth.
        var score = Score.New();
        var held = new[]
        {
            new Recorder.Held(0.02, 0.82, 60, 0.7f),
            new Recorder.Held(0.99, 1.80, 62, 0.7f),
            new Recorder.Held(2.01, 2.50, 64, 0.7f),
            new Recorder.Held(3.00, 3.90, 65, 0.7f),
        };
        var written = Recorder.Quantise(held, score, Playback.Perform(score), new Fraction(1, 16));
        Assert.Equal(new Recorder.Outcome(4, 0, 0), Recorder.Write(score, score.Tracks[0], written));
        Assert.Equal("C 4 quarter|D 4 quarter|E 4 eighth|F 4 quarter",
            string.Join("|", score.Tracks[0].Measures[0].Select(e => Words.Element(e, Names.American))));
        // Each sounds as it was played.
        var notes = Playback.Perform(score).Notes;
        Assert.Equal(held.Select(h => (Math.Round(h.On, 6), Math.Round(h.Off - h.On, 6))),
            notes.Select(n => (Math.Round(n.Start, 6), Math.Round(n.Length, 6))));
    }

    [Fact]
    public void LegatoPlayingIsLegatoStillWhereverTheNotesAreThenStruck()
    {
        // A slow note, a quick run and a slow note, every key still down as the
        // next is struck, and none of them struck on the grid.
        var score = Score.New();
        var held = new[]
        {
            new Recorder.Held(0.03, 1.02, 60, 0.7f),
            new Recorder.Held(0.98, 1.31, 62, 0.7f),
            new Recorder.Held(1.27, 1.51, 64, 0.7f),
            new Recorder.Held(1.47, 1.80, 65, 0.7f),
            new Recorder.Held(1.76, 2.04, 67, 0.7f),
            new Recorder.Held(1.99, 3.00, 69, 0.7f),
        };
        var written = Recorder.Quantise(held, score, Playback.Perform(score), new Fraction(1, 16));
        Assert.Equal(new Recorder.Outcome(6, 0, 0), Recorder.Write(score, score.Tracks[0], written));
        var track = score.Tracks[0];
        Assert.Equal("C 4 quarter, slur|D 4 16th, slur|E 4 16th, slur|F 4 16th, slur|G 4 16th, slur|eigh 4 quarter",
            string.Join("|", track.Measures[0].Select(e => Words.Element(e, Names.American))));
        // How far each is into the next, as it was played.
        double[] Over(Score heard)
        {
            var notes = Playback.Perform(heard).Notes;
            return notes.Zip(notes.Skip(1), (a, b) => Math.Round(a.Start + a.Length - b.Start, 6)).ToArray();
        }
        var over = new[] { 0.04, 0.04, 0.04, 0.04, 0.05 };
        Assert.Equal(over, Over(score));
        // Struck on the grid, as Quantize has them, each is as far into the next as it was.
        foreach (var note in track.Measures[0].SelectMany(e => e.Notes))
            note.Late = 0;
        Assert.Equal(new[] { 0.0, 1.0, 1.25, 1.5, 1.75, 2.0 }, Playback.Perform(score).Notes.Select(n => n.Start));
        Assert.Equal(over, Over(score));
        // And struck anywhere else, as Humanize has them.
        var chance = new Random(1);
        foreach (var note in track.Measures[0].SelectMany(e => e.Notes))
            note.Late = chance.NextDouble() * 0.1 - 0.05;
        Assert.Equal(over, Over(score));
        // The file gives them back so.
        Assert.Equal(over, Over(MusicXml.Read(MusicXml.Write(score))));
    }

    [Fact]
    public void QuantizeKeepsAQuickRunLegatoAndOneLine()
    {
        _engine.Keyboard = true;
        using var ui = Start();
        var strip = _engine.Strips.Keys.Single();
        ui.Press("6");
        ui.Press("f9");
        ui.Wait(2100);
        // A slow note, a quick run and a slow note, each key down as the next is struck.
        var held = new[] { (0.03, 1.02, 60), (0.98, 1.31, 62), (1.27, 1.51, 64), (1.47, 1.80, 65), (1.76, 2.04, 67), (1.99, 3.00, 69) };
        foreach (var (on, off, key) in held)
        {
            _engine.Keys.Add(new KeyEvent(on, key, 0.8f, true));
            _engine.Keys.Add(new KeyEvent(off, key, 0, true));
        }
        ui.Wait(1900);
        ui.Press("f9");
        ui.Expect("Recorded 6 notes");
        double[] Over()
        {
            var notes = _engine.NotesOf(strip).OrderBy(n => n.Start).ToList();
            return notes.Zip(notes.Skip(1), (a, b) => Math.Round(a.Start + a.Length - b.Start, 6)).ToArray();
        }
        ui.Wait(10);
        var over = new[] { 0.04, 0.04, 0.04, 0.04, 0.05 };
        Assert.Equal(over, Over());
        // Quantized, they are struck on the grid, each as far into the next as it was.
        Keys(ui, "ctrl+a", "q");
        ui.Expect("Quantize list Position");
        ui.Press("enter");
        ui.Wait(10);
        Assert.Equal(new[] { 0.0, 1.0, 1.25, 1.5, 1.75, 2.0 }, _engine.NotesOf(strip).Select(n => n.Start).OrderBy(b => b));
        Assert.Equal(over, Over());
        Assert.Equal(6, _engine.NotesOf(strip).Count);
        // A slur taken off is a note let go as its marks have it, short of the next.
        Keys(ui, "ctrl+home");
        ui.Press("t");
        ui.Expect("slur off");
        ui.Wait(10);
        Assert.InRange(Over()[0], -0.1, -0.01);
    }

    [Fact]
    public void ATakeIsKeptAsItWasPlayedAndGoesThroughAgain()
    {
        var score = Score.New();
        score.Bars[0].Time = new TimeSig(3, 4);
        var held = new[] { new Recorder.Held(0.02, 1.04, 60, 0.7f), new Recorder.Held(1.01, 1.9, 62, 0.5f) };
        var kept = Recorder.Captured(Recorder.Capture(held, score, new Fraction(1, 8), mono: true));
        Assert.Equal(held, kept.Take);
        Assert.Equal((new Fraction(1, 8), true, new TimeSig(3, 4)), (kept.Grid, kept.Mono, kept.Score.Bars[0].Time));
        Assert.Equal(Recorder.Quantise(held, score, Playback.Perform(score), new Fraction(1, 8), true),
            Recorder.Quantise(kept.Take, kept.Score, kept.Performance, kept.Grid, kept.Mono));
    }

    [Fact]
    public void AMonoInstrumentsTakeIsOneLine()
    {
        // A C held on under a D, and an E after the D was let go.
        var held = new[]
        {
            new Recorder.Held(0.0, 3.4, 60, 0.7f),
            new Recorder.Held(1.0, 1.9, 62, 0.7f),
            new Recorder.Held(2.0, 3.0, 64, 0.7f),
        };
        string Lane(Track t) => string.Join(" ", t.Measures[0].Select(e => $"{e.Offset}:{Words.Element(e, Names.American)}"));
        // Many notes at a time, the C is a part of its own.
        var poly = Score.New();
        var written = Recorder.Quantise(held, poly, Playback.Perform(poly), new Fraction(1, 4));
        Assert.Equal(new Recorder.Outcome(3, 1, 0), Recorder.Write(poly, poly.Tracks[0], written));
        // One at a time, the C ends where the D begins and is slurred into it; nothing goes to another voice.
        var mono = Score.New();
        written = Recorder.Quantise(held, mono, Playback.Perform(mono), new Fraction(1, 4), mono: true);
        Assert.Equal(new Recorder.Outcome(3, 0, 0), Recorder.Write(mono, mono.Tracks[0], written));
        Assert.Equal("0:C 4 quarter, slur 1/4:D 4 quarter 1/2:E 4 quarter", Lane(mono.Tracks[0]));
        // Which it is, is the patch's to say.
        Assert.False(Mixer.MonoState(Mixer.DefaultState));
        var text = System.Text.Encoding.UTF8.GetString(Mixer.DefaultState, 8, Mixer.DefaultState.Length - 8)
            .Replace("16 voices", "mono with glide");
        var bytes = System.Text.Encoding.UTF8.GetBytes(text);
        Assert.True(Mixer.MonoState(BitConverter.GetBytes((ulong)bytes.Length).Concat(bytes).ToArray()));
        Assert.False(Mixer.MonoState(null));
    }

    [Fact]
    public void ATakeMakesAsManyVoicesAsItNeeds()
    {
        // Six notes struck together, each a beat longer than the last: the two
        // shortest are a chord, and the other four a voice each, five voices in all.
        var score = Score.New();
        score.EnsureBars(2);
        var held = Enumerable.Range(0, 6).Select(i => new Recorder.Held(0.0, 1.0 + i, 60 + i, 0.7f)).ToList();
        var written = Recorder.Quantise(held, score, Playback.Perform(score), new Fraction(1, 4));
        Assert.Equal(new Recorder.Outcome(6, 4, 0), Recorder.Write(score, score.Tracks[0], written));
        Assert.Equal(5, score.Tracks.Count);
    }

    [Fact]
    public void ASlurGoesToTheFileAsOneSlurAndComesBack()
    {
        var score = Score.New();
        var track = score.Tracks[0];
        for (var i = 0; i < 4; i++)
            score.Place(track, new Pos(0, new Fraction(i, 4)), new Fraction(1, 4), new[] { new Pitch(i, 0, 4) });
        // C into D into E: one slur over the three, and the F apart.
        track.Measures[0][0].Marks |= Marks.Slur;
        track.Measures[0][1].Marks |= Marks.Slur;
        var file = MusicXml.Write(score);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(file, "<slur type=\"start\""));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(file, "<slur type=\"stop\""));
        var read = MusicXml.Read(file);
        Assert.Equal(new[] { Marks.Slur, Marks.Slur, Marks.None, Marks.None }, read.Tracks[0].Measures[0].Select(e => e.Marks));
        var played = Playback.Perform(read).Notes;
        Assert.Equal(1.0 + Playback.Slurred, played[0].Length, 6);
        Assert.Equal(1.0 + Playback.Slurred, played[1].Length, 6);
        Assert.InRange(played[2].Length, 0.9, 1.0);
    }

    [Fact]
    public void ATakeSoundsForAsLongAsEachKeyWasHeld()
    {
        // Short, long enough to be tied over the barline, a chord let go
        // unevenly: each is written on the grid and sounds as played. And legato, which is a slur.
        var score = Score.New();
        var held = new[]
        {
            new Recorder.Held(0.03, 0.40, 60, 0.7f),
            new Recorder.Held(1.02, 2.33, 62, 0.7f),
            new Recorder.Held(3.01, 5.72, 65, 0.7f),
            new Recorder.Held(6.00, 6.90, 60, 0.7f),
            new Recorder.Held(6.02, 7.40, 64, 0.7f),
            new Recorder.Held(8.00, 8.60, 60, 0.7f),
            new Recorder.Held(8.50, 9.30, 62, 0.7f),
        };
        var written = Recorder.Quantise(held, score, Playback.Perform(score), new Fraction(1, 16));
        Assert.Equal(0, Recorder.Write(score, score.Tracks[0], written).Dropped);
        // As it is, and as a file gives it back.
        foreach (var heard in new[] { score, MusicXml.Read(MusicXml.Write(score)) })
        {
            var notes = Playback.Perform(heard).Notes;
            Assert.Equal(held.Length, notes.Count);
            foreach (var key in held)
            {
                var note = notes.Single(n => (int)n.Pitch == key.Key && Math.Abs(n.Start - key.On) < 0.001);
                // The last C was still down as the D was struck: slurred, and as far into the D as it was played.
                Assert.Equal(key.Off - key.On, note.Length, 3);
            }
        }
    }

    [Fact]
    public void RecordWritesDownWhatTheKeyboardPlayed()
    {
        _engine.Keyboard = true;
        using var ui = Start();
        ui.Press("f9");
        ui.ExpectNoSpeech();
        // A bar is counted in: four clicks before the beat it starts from.
        Assert.Equal(new[] { -4.0, -3.0, -2.0, -1.0 }, _engine.Clicks.Take(4).Select(c => c.Beat));
        // And they carry on past the one bar there is, for the take to run into.
        Assert.Contains((8.0, Performance.Bar), _engine.Clicks);
        Assert.Contains((9.0, Performance.Beat), _engine.Clicks);
        Assert.Contains("play 0 4", _engine.Asked);
        ui.Wait(2100);
        // Two quarter notes, the first beginning as the count-in ends.
        _engine.Keys.Add(new KeyEvent(0.0, 60, 0.8f, true));
        _engine.Keys.Add(new KeyEvent(0.95, 60, 0, true));
        _engine.Keys.Add(new KeyEvent(1.0, 64, 0.8f, true));
        _engine.Keys.Add(new KeyEvent(2.0, 64, 0, true));
        ui.Wait(1500);
        ui.Press("f9");
        ui.Expect("Recorded 2 notes");
        // The cursor is where the take began.
        ui.Press("right");
        ui.Expect("E 4 quarter");
        // The take is one change.
        ui.Press("ctrl+z");
        ui.Expect("Undid record", "bar 1, empty, 4 beats");
    }

    [Fact]
    public void TheMixerIsADialogOfSliders()
    {
        using var ui = Start();
        var strip = _engine.Strips.Keys.Single();
        ui.Press("alt+p");
        ui.Expect("Volume slider 0 dB");
        // Space plays from a slider, as from the timeline.
        Keys(ui, "escape", "c", "ctrl+home", "alt+p");
        _engine.Asked.Clear();
        ui.Press("space");
        Assert.Contains("play 0 0", _engine.Asked);
        ui.Press("space");
        Assert.False(_engine.Playing);
        ui.Press("down");
        ui.Expect("-1 dB");
        Assert.Contains($"gain {strip} 0.891", _engine.Asked);
        Keys(ui, "tab", "tab", "right");
        ui.Expect("5%");
        Assert.Contains($"pan {strip} 0.05", _engine.Asked);
        Keys(ui, "tab", "tab", "space");
        ui.Expect("checked");
        Assert.Contains($"mute {strip} True", _engine.Asked);
        // Where the strip goes is chosen here too, past Solo.
        Keys(ui, "escape", "ctrl+b", "enter", "alt+p", "tab", "tab", "tab", "tab", "tab", "tab");
        ui.Expect("Output list Master");
        _engine.Asked.Clear();
        ui.Press("down");
        ui.Expect("Bus 1");
        Assert.Contains(_engine.Asked, a => a.StartsWith($"output {strip} "));
        ui.Press("escape");
        ui.Expect("timeline C 4 quarter alt l");
        ui.Press("alt+shift+i");
        ui.Expect("Track 1: minus 1 dB, 5% right, muted, Keyboard, to Bus 1");
    }

    [Fact]
    public void TheComputersKeyboardPlaysAndIsRecorded()
    {
        using var ui = Start();
        var strip = _engine.Strips.Keys.Single();
        ui.Press("alt+b");
        ui.Expect("Keyboard with help");
        _engine.TakeNotesOn();
        // Z is C of the octave, and Q the C above; a key sounds while it is held.
        ui.Down(KeyCombo.Plain(Key.Char('z')));
        ui.Up(KeyCombo.Plain(Key.Char('z')));
        ui.Down(KeyCombo.Plain(Key.Char('q')));
        ui.Up(KeyCombo.Plain(Key.Char('q')));
        Assert.Equal(new[] { 60, 72 }, _engine.TakeNotesOn());
        // The rows carry on to their right-hand ends: Semicolon and Slash, then the brackets with Equals between.
        foreach (var c in ";/[=]")
        {
            ui.Down(KeyCombo.Plain(Key.Char(c)));
            ui.Up(KeyCombo.Plain(Key.Char(c)));
        }
        Assert.Equal(new[] { 75, 76, 89, 90, 91 }, _engine.TakeNotesOn());
        ui.Press("right");
        ui.Expect("C 5");
        ui.Press("left");
        ui.Expect("C 4");
        // The centre note, the note Z plays, is a slider a Tab on, which takes a note typed.
        ui.Press("tab");
        ui.Expect("Centre note slider C 4");
        ui.Press("up");
        ui.Expect("C sharp 4");
        ui.Press("e");
        ui.Expect("E 4");
        ui.Press("shift+f");
        ui.Expect("F sharp 4");
        ui.Press("pagedown");
        ui.Expect("F sharp 3");
        ui.Press("c");
        ui.Expect("C 4");
        ui.Press("d");
        ui.Expect("D 4");
        // There is no Close button: the next Tab is the keyboard again, and Escape is the way out.
        ui.Press("tab");
        ui.Expect("Keyboard with help");
        Keys(ui, "shift+tab", "shift+tab");
        ui.Spoken();
        ui.Down(KeyCombo.Plain(Key.Char('z')));
        ui.Up(KeyCombo.Plain(Key.Char('z')));
        Assert.Equal(new[] { 62 }, _engine.TakeNotesOn());
        Keys(ui, "tab", "c", "shift+tab");
        ui.Press("down");
        ui.Expect("Velocity 70%");
        // Control with a bracket is the instrument's next or previous patch, which is CalmSynth's to do.
        ui.Press("ctrl+]");
        ui.Expect("No instrument connected on this track yet");
        // With no MIDI keyboard it is what Record writes down.
        ui.Press("f9");
        ui.Wait(2500);
        ui.Down(KeyCombo.Plain(Key.Char('c')));
        ui.Wait(450);
        ui.Up(KeyCombo.Plain(Key.Char('c')));
        ui.Wait(100);
        ui.Press("f9");
        ui.Expect("Recorded 1 note");
        // The note, an E struck on the second beat, is in the score: the
        // cursor is where the take began, a beat of empty space before it.
        ui.Press("escape");
        ui.Expect("timeline bar 1, empty, 1 beat alt l");
        ui.Press("right");
        ui.Expect("E 4 quarter");
    }

    /// <summary>A take written on a coarse grid and quantized to a finer
    /// one goes to where it was played, not to where the coarse grid put
    /// it: a triplet played against a quarter grid, written as a chord
    /// and a note, comes apart into the triplet (Rory, 10 December 2026).</summary>
    [Fact]
    public void QuantizeGoesFromWhereNotesWerePlayed()
    {
        // C and D on the second beat, the D struck a third of a beat late; E on
        // the third, struck a third of a beat early.
        var score = Score.New();
        var track = score.Tracks[0];
        score.Place(track, new Pos(0, new Fraction(1, 4)), new Fraction(1, 4), new[] { new Pitch(0, 0, 4), new Pitch(1, 0, 4) });
        score.Place(track, new Pos(0, new Fraction(1, 2)), new Fraction(1, 4), new[] { new Pitch(2, 0, 4) });
        track.Measures[0].First(e => !e.IsRest && e.Notes.Count == 2).Notes.Single(n => n.Pitch.Step == 1).Late = 1.0 / 3 + 0.02;
        track.Measures[0].First(e => !e.IsRest && e.Notes.Count == 1).Notes[0].Late = -1.0 / 3 + 0.01;
        var path = Path.Combine(_folder, "played.musicxml");
        File.WriteAllText(path, MusicXml.Write(score));
        using var ui = Start(path);
        var strip = _engine.Strips.Keys.Single();
        Keys(ui, "8", "shift+=", "shift+=");
        ui.Expect("eighth triplet");
        Keys(ui, "ctrl+a", "q", "home", "enter");
        ui.Wait(10);
        var played = _engine.NotesOf(strip).OrderBy(n => n.Start).ToList();
        Assert.Equal(new[] { 60f, 62f, 64f }, played.Select(n => n.Pitch));
        Assert.Equal(new[] { 1.0, 4.0 / 3, 5.0 / 3 }, played.Select(n => n.Start), (a, b) => Math.Abs(a - b) < 1e-9);
        // A note struck before its barline goes to the bar before.
        var (start, _) = Recorder.Snap(score, new Pos(1, Fraction.Zero), new Fraction(1, 4), new Fraction(1, 12), late: -0.3);
        Assert.Equal(new Fraction(11, 12), start);
    }

    /// <summary>Rory's take of 10 December 2026: a triplet turn played
    /// against a quarter grid, which writes it as two chords, and then
    /// quantized to eighth triplets. The turn comes apart into three
    /// triplet eighths in the one voice: the last of them is not left as
    /// long as the chord it was in, over the note that follows it.</summary>
    [Fact]
    public void AChordQuantizeTakesApartIsWrittenAsItWasPlayed()
    {
        var take = new List<Recorder.Held>
        {
            new(0.029, 0.766, 75, 0.8f), new(1.044, 1.265, 75, 0.8f), new(1.363, 1.539, 74, 0.8f),
            new(1.698, 1.849, 75, 0.8f), new(2.011, 2.811, 70, 0.8f), new(2.984, 3.835, 67, 0.8f),
        };
        var score = Score.New();
        Recorder.Write(score, score.Tracks[0],
            Recorder.Quantise(take, score, Playback.Perform(score), new Fraction(1, 4)));
        // On the quarter grid the turn is two chords.
        Assert.Equal(new[] { 1, 2, 2, 1 }, score.Tracks[0].Measures[0].Where(e => !e.IsRest).Select(e => e.Notes.Count));
        // As a file from before a take followed the grid has it: its notes stay where they are written.
        foreach (var note in score.Tracks[0].Measures[0].SelectMany(e => e.Notes))
            note.Free = false;
        var path = Path.Combine(_folder, "turn.musicxml");
        File.WriteAllText(path, MusicXml.Write(score));
        using var ui = Start(path);
        var strip = _engine.Strips.Keys.Single();
        Keys(ui, "8", "shift+=", "shift+=", "ctrl+a", "q", "home");
        ui.Press("enter");
        // No voice was added, so nothing is said of the quantize itself.
        Assert.DoesNotContain(ui.Spoken(), said => said.Contains("voice"));
        ui.Press("ctrl+s");
        var after = MusicXml.Read(File.ReadAllText(path));
        Assert.Single(after.Tracks);
        Assert.Equal(new[] { "0 1/4 75", "1/4 1/12 75", "1/3 1/12 74", "5/12 1/12 75", "1/2 1/4 70", "3/4 1/4 67" },
            after.Tracks[0].Measures[0].Where(e => !e.IsRest)
                .Select(e => $"{e.Offset} {e.Duration} {string.Join("+", e.Notes.Select(n => n.Pitch.Midi))}"));
        // Each sounds for as long as its key was down.
        ui.Wait(10);
        Assert.Equal(new[] { 0.221, 0.175, 0.151 }, _engine.NotesOf(strip).OrderBy(n => n.Start).Skip(1).Take(3).Select(n => n.Length),
            (a, b) => Math.Abs(a - b) < 0.002);
    }

    private static string[] Written(Score score) =>
        score.Tracks.SelectMany(t => t.Measures.SelectMany((m, bar) => m.Where(e => !e.IsRest)
            .Select(e => $"v{t.Voice} bar {bar + 1} {e.Offset} {e.Duration} {string.Join("+", e.Notes.Select(n => n.Pitch.Midi))}"))).ToArray();

    /// <summary>A take that has not been quantized is written again
    /// whenever the grid changes, as it would have been had the grid
    /// been that one when it was played, in and out of chords; it sounds
    /// the same throughout, the changes are one step of undo, and
    /// Quantize ends it (Rory, 10 December 2026).</summary>
    [Fact]
    public void ATakeFollowsTheGridUntilItIsQuantized()
    {
        // A triplet turn and two quarters, as Rory played them.
        var take = new List<Recorder.Held>
        {
            new(0.029, 0.766, 75, 0.8f), new(1.044, 1.265, 75, 0.8f), new(1.363, 1.539, 74, 0.8f),
            new(1.698, 1.849, 75, 0.8f), new(2.011, 2.811, 70, 0.8f), new(2.984, 3.835, 67, 0.8f),
        };
        Score On(Fraction grid)
        {
            var made = Score.New();
            Recorder.Write(made, made.Tracks[0], Recorder.Quantise(take, made, Playback.Perform(made), grid));
            return made;
        }
        var quarters = On(new Fraction(1, 4));
        var path = Path.Combine(_folder, "free.musicxml");
        File.WriteAllText(path, MusicXml.Write(quarters));
        using var ui = Start(path);
        var strip = _engine.Strips.Keys.Single();
        ui.Wait(10);
        string Sound() => string.Join(" ", _engine.NotesOf(strip).OrderBy(n => n.Start).ThenBy(n => n.Pitch)
            .Select(n => $"{n.Start:0.###}/{n.Length:0.###}/{n.Pitch}"));
        Score Saved()
        {
            ui.Press("ctrl+s");
            return MusicXml.Read(File.ReadAllText(path));
        }
        var sound = Sound();
        // On the quarter grid the turn is two chords; that the notes are free is in the file.
        Assert.Equal(new[] { 1, 2, 2, 1 }, Saved().Tracks[0].Measures[0].Where(e => !e.IsRest).Select(e => e.Notes.Count));
        // The eighth triplet grid, by way of the eighth and the dotted eighth: only the grid is said.
        ui.Press("8");
        ui.Expect("eighth");
        ui.Press("shift+=");
        ui.Press("shift+=");
        ui.Expect("eighth triplet");
        // It is written as it would have been, played on that grid: the turn is three triplet eighths.
        Assert.Equal(Written(On(new Fraction(1, 12))), Written(Saved()));
        Assert.Contains("v1 bar 1 1/3 1/12 74", Written(Saved()));
        ui.Wait(10);
        Assert.Equal(sound, Sound());
        // And back, into the chords again.
        ui.Press("4");
        ui.Expect("quarter");
        Assert.Equal(Written(quarters), Written(Saved()).Where(w => w.StartsWith("v1")));
        ui.Wait(10);
        Assert.Equal(sound, Sound());
        // All of it is one step of undo.
        ui.Press("ctrl+z");
        Assert.Contains("Undid regrid", ui.Spoken());
        // Quantized, it is where it is played, and follows the grid no more.
        Keys(ui, "8", "shift+=", "shift+=", "ctrl+a", "q", "home");
        ui.Press("enter");
        var quantized = Written(Saved());
        Assert.All(Saved().Tracks.SelectMany(t => t.Measures).SelectMany(m => m).SelectMany(e => e.Notes), n => Assert.False(n.Free));
        ui.Press("4");
        Assert.Equal(quantized, Written(Saved()));
    }

    private const string KeyboardLine = "Keyboard, starts with a basic but tasteful polyphonic velocity-sensitive synthesizer sound, "
        + "useful for composing but not a good start for raw sound design";

    /// <summary>A new track is made in the instrument dialog: what it
    /// is made as, its name, and what it appears as, the name following
    /// the other two until it is typed over. A clarinet in B flat is
    /// written a tone above where it sounds, in its own key (Rory, 10
    /// December 2026).</summary>
    [Fact]
    public void ANewTrackIsMadeAsAnInstrumentAndATransposingOneSoundsWhereItShould()
    {
        var path = Path.Combine(_folder, "clarinet.musicxml");
        File.WriteAllText(path, MusicXml.Write(Score.New()));
        using var ui = Start(path);
        ui.Press("ctrl+t");
        ui.Expect("Instrument list " + KeyboardLine);
        ui.Press("down");
        ui.Expect("Synth, loads your own CalmSynth initialize preset and makes no further changes");
        ui.Press("down");
        ui.Expect("Monosynth, loads your own CalmSynth initialize preset and sets polyphony to mono with glide");
        // The name is the instrument's, and the appearance what that instrument usually is.
        ui.Press("tab");
        ui.Expect("Name edit selected Monosynth");
        ui.Press("tab");
        ui.Expect("Appearance list Synthesizer");
        Keys(ui, "c", "l");
        ui.Press("shift+tab");
        ui.Expect("Name edit selected Clarinet in B flat");
        ui.Press("enter");
        ui.Expect("timeline empty, 4 beats alt l");
        ui.Wait(10);
        // It starts as CalmSynth itself starts, with no state of ours.
        var strip = _engine.Strips.Keys.Max();
        // (This engine's stand-in for what a plugin given no state makes of itself.)
        Assert.Equal(new byte[] { 1, 2, 3 }, _engine.Plugins[(strip, false)].State);
        // The piece is in C, so the clarinet reads two sharps: its C is C sharp, as the key
        // names it, and sounds the B below.
        ui.Press("c");
        ui.Expect("C sharp 4");
        ui.Wait(10);
        Assert.Equal(new[] { 59f }, _engine.NotesOf(strip).Select(n => n.Pitch));
        ui.Press("alt+shift+i");
        ui.Expect("Clarinet in B flat: 0 dB, centre, Clarinet in B flat");
        ui.Press("ctrl+s");
        var saved = File.ReadAllText(path).Replace("\r", "").Replace("\n", "").Replace(" ", "");
        Assert.Contains("<instrument-sound>wind.reed.clarinet.bflat</instrument-sound>", saved);
        Assert.Contains("<part-abbreviation>Cl.</part-abbreviation>", saved);
        Assert.Contains("<key><fifths>2</fifths></key>", saved);
        Assert.Contains("<transpose><diatonic>-1</diatonic><chromatic>-2</chromatic></transpose>", saved);
        // And it comes back as it went.
        var read = MusicXml.Read(File.ReadAllText(path));
        Assert.Equal(0, read.KeyAt(0).Fifths);
        var clarinet = read.Tracks.Single(t => t.PartName == "Clarinet in B flat");
        Assert.Equal(("wind.reed.clarinet.bflat", -2, -1, 2), (clarinet.Instrument, clarinet.Chromatic, clarinet.Diatonic, read.KeyFor(clarinet, 0).Fifths));
        // A second of the same is numbered, and a name typed is kept whatever is chosen after.
        Keys(ui, "ctrl+t", "tab", "tab", "c", "l", "shift+tab");
        ui.Expect("Name edit selected Clarinet in B flat 2");
        ui.Type("Second");
        Keys(ui, "tab", "f");
        ui.Press("shift+tab");
        ui.Expect("Name edit selected Second");
        ui.Press("escape");
    }

    /// <summary>A drum is a sampler that plays its sample as it is; a
    /// piano is written on two staves.</summary>
    [Fact]
    public void ADrumStartsFromItsPatchAndAPianoHasTwoStaves()
    {
        using var ui = Start();
        Keys(ui, "ctrl+t", "d");
        ui.Press("tab");
        ui.Expect("Name edit selected Drum");
        ui.Press("tab");
        ui.Expect("Appearance list Drums");
        ui.Press("enter");
        ui.Wait(10);
        var drum = _engine.Plugins[(_engine.Strips.Keys.Max(), false)];
        Assert.Equal(Mixer.StateOf("drum.calmsynth"), drum.State);
        Assert.NotEqual(Mixer.StateOf("sample.calmsynth"), drum.State);
        Keys(ui, "ctrl+t", "tab", "tab", "p", "i", "a");
        ui.Expect("Piano");
        ui.Press("enter");
        ui.Press("tab");
        ui.Expect("Tracks list Piano, staff 1 alt t");
        ui.Press("down");
        ui.Expect("Piano, staff 2");
        // One instrument, of the keyboard every track started with.
        ui.Wait(10);
        Assert.Equal(3, _engine.Strips.Count);
        Assert.Equal(Mixer.DefaultState, _engine.Plugins[(_engine.Strips.Keys.Max(), false)].State);
    }

    /// <summary>A drum's notes are not named, and where it plays one
    /// sound at a time there is one note at a place, on the one line
    /// (Rory, 10 December 2026).</summary>
    [Fact]
    public void ADrumsNotesHaveNoNamesAndOneIsAtAPlace()
    {
        var path = Path.Combine(_folder, "drum.musicxml");
        File.WriteAllText(path, MusicXml.Write(Score.New()));
        using var ui = Start(path);
        Keys(ui, "ctrl+t", "d");
        ui.Press("enter");
        ui.Wait(10);
        // Typed, it is heard and not said; come back to, it is its length.
        ui.Press("c");
        ui.ExpectNoSpeech();
        ui.Press("g");
        ui.Press("left");
        ui.Expect("quarter");
        // A second note there, by a letter or with Shift held for a chord, is refused.
        ui.Press("e");
        ui.Expect("A note is already there");
        ui.Press("shift+e");
        ui.Expect("A note is already there");
        ui.Press("ctrl+s");
        var drum = MusicXml.Read(File.ReadAllText(path)).Tracks.Single(t => t.PartName == "Drum");
        Assert.True(drum.Unpitched);
        Assert.Equal(new[] { Track.DrumLine, Track.DrumLine },
            drum.Measures[0].Where(e => !e.IsRest).SelectMany(e => e.Notes).Select(n => n.Pitch));
        // Keys struck together in a take are one note, on the line.
        var score = Score.New();
        var written = Recorder.Quantise(new List<Recorder.Held> { new(0, 0.9, 36, 0.8f), new(0.02, 0.9, 38, 0.8f), new(1, 1.9, 42, 0.8f) },
            score, Playback.Perform(score), new Fraction(1, 4), mono: true);
        var outcome = Recorder.Write(score, score.Tracks[0], written, Track.DrumLine);
        Assert.Equal((2, 0), (outcome.Notes, outcome.Voices));
        Assert.Equal(new[] { Track.DrumLine, Track.DrumLine },
            score.Tracks[0].Measures[0].Where(e => !e.IsRest).SelectMany(e => e.Notes).Select(n => n.Pitch));
    }

    /// <summary>A chord is turned into a slide and back with I: its notes
    /// struck one straight after the other, the first let go once the
    /// next is down, said in the order they are played. On an instrument
    /// of one note at a time, notes played one after another onto the
    /// same place are a slide of themselves (Rory, 10 December 2026).</summary>
    [Fact]
    public void AChordIsMadeASlideAndAMonoTakesSlidesAreKept()
    {
        var path = Path.Combine(_folder, "slide.musicxml");
        File.WriteAllText(path, MusicXml.Write(Score.New()));
        using var ui = Start(path);
        var strip = _engine.Strips.Keys.Single();
        // One note is no chord: the note just typed is the one meant, as for any mark.
        ui.Press("c");
        ui.Press("i");
        ui.Expect("No chord here");
        Keys(ui, "ctrl+home", "delete", "shift+c", "shift+e", "ctrl+home");
        ui.Expect("C 4, E 4 quarter");
        ui.Press("i");
        ui.Expect("C 4 slides to E 4");
        ui.Wait(10);
        // Two milliseconds apart at 120, and the first held ten more: 0.004 and 0.024 of a beat.
        string Sound() => string.Join(" ", _engine.NotesOf(strip).OrderBy(n => n.Start)
            .Select(n => $"{n.Pitch}@{n.Start:0.###}/{n.Length:0.###}"));
        Assert.Equal("60@0/0.024 64@0.004/0.956", Sound());
        Keys(ui, "right", "left");
        ui.Expect("C 4 slides to E 4 quarter");
        ui.Press("ctrl+s");
        Assert.Contains("<other-play type=\"slide\">up</other-play>", File.ReadAllText(path));
        Assert.Equal(new[] { 60, 64 }, MusicXml.Read(File.ReadAllText(path)).Tracks[0].Measures[0][0].Slid!.Select(n => n.Pitch.Midi));
        ui.Press("i");
        ui.Expect("E 4 slides to C 4");
        ui.Wait(10);
        Assert.Equal("64@0/0.024 60@0.004/0.956", Sound());
        ui.Press("i");
        ui.Expect("chord");
        ui.Wait(10);
        Assert.Equal("60@0/0.96 64@0/0.96", Sound());

        // Played on a mono instrument: E then C a twentieth of a beat on, both on the first beat.
        var take = new List<Recorder.Held> { new(0, 0.3, 40, 0.8f), new(0.05, 0.9, 48, 0.8f), new(1, 1.9, 43, 0.8f) };
        var score = Score.New();
        Recorder.Write(score, score.Tracks[0], Recorder.Quantise(take, score, Playback.Perform(score), new Fraction(1, 4), mono: true));
        var slide = score.Tracks[0].Measures[0][0];
        Assert.Equal("E 2 slides to C 3 quarter", Words.Element(slide, Names.American));
        // Unquantized it is played as it was; struck together, as a quantized one is, by the slide's own gap.
        Assert.Equal(new[] { 0.0, 0.05 }, Playback.Perform(score).Notes.Take(2).Select(n => n.Start), (x, y) => Math.Abs(x - y) < 1e-9);
        foreach (var note in slide.Notes)
            note.Late = 0;
        Assert.Equal(new[] { (40f, 0.0), (48f, 0.004) }, Playback.Perform(score).Notes.Take(2).Select(n => (n.Pitch, Math.Round(n.Start, 6))));
        // On an instrument of many notes they are a chord.
        var poly = Score.New();
        Recorder.Write(poly, poly.Tracks[0], Recorder.Quantise(take, poly, Playback.Perform(poly), new Fraction(1, 4)));
        Assert.Null(poly.Tracks[0].Measures[0][0].Slid);
    }

    /// <summary>With the setting for it a chord is read by its name, or
    /// nothing is said but lengths; and what is said of while selecting
    /// is heard, where it is the one note or chord at a place (Rory, 10
    /// December 2026).</summary>
    [Fact]
    public void AChordIsReadByItsNameAndWhatIsSelectedIsHeard()
    {
        using var ui = Start();
        var settings = ui.Shell.Settings.Get("musiceditor", MusicEditorJsonContext.Default.MusicEditorSettings);
        Keys(ui, "shift+c", "shift+e", "shift+g", "f", "g", "ctrl+home");
        ui.Expect("C 4, E 4, G 4 quarter");
        // Selecting one thing sounds it, as landing on it does.
        _engine.TakeNotesOn();
        ui.Press("shift+right");
        ui.Expect("F 4 quarter selected");
        Assert.Equal(new[] { 65 }, _engine.TakeNotesOn().OrderBy(k => k));
        // A stretch of them is not played through.
        ui.Press("ctrl+a");
        ui.Spoken();
        Assert.Empty(_engine.TakeNotesOn());
        settings.ChordNames = (int)ChordNaming.Jazz;
        ui.Wait(10);
        Keys(ui, "ctrl+end", "ctrl+home");
        ui.Expect("C major quarter");
        ui.Press("right");
        ui.Expect("F 4 quarter");
        // Moved up a semitone, it is said as the setting says notes: the chord it is now.
        ui.Press("ctrl+home");
        ui.Press("n");
        ui.Expect("C sharp major");
        ui.Press("shift+n");
        ui.Expect("C major");
        settings.ChordNames = (int)ChordNaming.Classical;
        Keys(ui, "ctrl+home", "delete", "shift+e", "shift+g", "shift+c", "ctrl+home");
        ui.Wait(10);
        Keys(ui, "ctrl+end", "ctrl+home");
        ui.Expect("C major, first inversion quarter");
        // Only lengths: a note typed is heard and not said.
        settings.ChordNames = (int)ChordNaming.Off;
        ui.Wait(10);
        Keys(ui, "ctrl+end", "ctrl+home");
        ui.Expect("3 notes, quarter");
        // Moved, it is heard and nothing is said.
        ui.Press("n");
        ui.ExpectNoSpeech();
        ui.Press("ctrl+end");
        ui.Press("d");
        ui.ExpectNoSpeech();
        ui.Press("left");
        ui.Expect("quarter");
    }

    /// <summary>R on a chord lists the ways it can be read, the likeliest
    /// first; the one chosen is how the project reads such notes from
    /// then on, kept in its file (Rory, 10 December 2026).</summary>
    [Fact]
    public void RespellOnAChordChoosesHowItIsRead()
    {
        var path = Path.Combine(_folder, "read.musicxml");
        File.WriteAllText(path, MusicXml.Write(Score.New()));
        using var ui = Start(path);
        ui.Shell.Settings.Get("musiceditor", MusicEditorJsonContext.Default.MusicEditorSettings).ChordNames = (int)ChordNaming.Jazz;
        ui.Wait(10);
        Keys(ui, "shift+c", "shift+e", "shift+g", "shift+a", "ctrl+home");
        ui.Expect("C 6 quarter");
        ui.Press("r");
        ui.Expect("Chord list C 6");
        ui.Press("down");
        ui.Expect("eigh minor 7, inversion 1");
        ui.Press("enter");
        ui.Expect("timeline eigh minor 7, inversion 1 quarter alt l");
        // One step of undo, and it is read as it was; and redone.
        ui.Press("ctrl+z");
        Keys(ui, "ctrl+end", "ctrl+home");
        ui.Expect("C 6 quarter");
        ui.Press("ctrl+y");
        Keys(ui, "ctrl+end", "ctrl+home");
        ui.Expect("eigh minor 7, inversion 1 quarter");
        // The same notes elsewhere are read the same way.
        Keys(ui, "ctrl+end", "shift+c", "shift+e", "shift+g", "shift+a", "left");
        ui.Expect("eigh minor 7, inversion 1 quarter");
        ui.Press("ctrl+s");
        var read = MusicXml.Read(File.ReadAllText(path));
        Assert.Single(read.ChordNames);
        Assert.Equal("eigh minor 7, inversion 1", Chords.Name(read.Tracks[0].Measures[0][0].Notes.Select(n => n.Pitch).ToList(),
            ChordNaming.Jazz, read.KeyAt(0), read.ChordNames));
    }

    /// <summary>Control+K turns the cursor between showing silence and
    /// skipping it: rests and empty space are passed over, but for the
    /// place after the last thing, where the piece carries on (Rory, 10
    /// December 2026).</summary>
    [Fact]
    public void ControlKSkipsSilenceOrShowsIt()
    {
        using var ui = Start();
        // C, a rest, D, and a beat of empty space before E.
        Keys(ui, "c", "0", "d", "alt+right", "e", "ctrl+home");
        ui.Press("right");
        ui.Expect("quarter rest");
        ui.Press("ctrl+k");
        ui.Expect("Skip silence");
        ui.Press("ctrl+home");
        ui.Press("right");
        ui.Expect("D 4 quarter");
        ui.Press("right");
        ui.Expect("bar 2, E 4 quarter");
        // After the last note is where more is written: a stop still, and then the end.
        ui.Press("right");
        ui.Expect("empty, 3 beats");
        ui.Press("right");
        ui.Expect("double barline");
        Keys(ui, "left", "left");
        ui.Press("left");
        ui.Expect("bar 1, D 4 quarter");
        ui.Press("left");
        ui.Expect("C 4 quarter");
        // Selecting skips it too.
        ui.Press("shift+right");
        ui.Expect("1 note, 1 rest selected");
        Assert.True(ui.Shell.Settings.Get("musiceditor", MusicEditorJsonContext.Default.MusicEditorSettings).SkipSilence);
        ui.Press("ctrl+k");
        ui.Expect("Show silence");
        Keys(ui, "ctrl+home");
        ui.Press("right");
        ui.Expect("quarter rest");
    }

    /// <summary>A note is heard as it is played when it is landed on or
    /// typed: for its own length where that is short, as hard as it is
    /// struck, and with its marks (Rory, 10 December 2026).</summary>
    [Fact]
    public void ANoteIsHeardAsItIsPlayed()
    {
        using var ui = Start();
        // A sixteenth at 120 is 125 milliseconds, less the tenth it stops short by.
        ui.Press("6");
        _engine.Hand.Clear();
        ui.Press("c");
        Assert.Equal(new[] { "on 60 0.63" }, _engine.Hand);
        ui.Wait(100);
        Assert.Single(_engine.Hand);
        ui.Wait(20);
        Assert.Equal(new[] { "on 60 0.63", "off 60" }, _engine.Hand);
        // Accented it is louder, and staccato half as long.
        Keys(ui, "left", "x", "s");
        ui.Wait(400);
        _engine.Hand.Clear();
        Keys(ui, "right", "left");
        Assert.Equal(new[] { "on 60 0.82" }, _engine.Hand);
        ui.Wait(70);
        Assert.Equal(new[] { "on 60 0.82", "off 60" }, _engine.Hand);

        // A long note is cut at the length of a preview, and one played in is as hard as it was struck.
        var score = Score.New();
        var track = score.Tracks[0];
        score.Place(track, new Pos(0, Fraction.Zero), new Fraction(1, 2), new[] { new Pitch(0, 0, 4) });
        track.Measures[0][0].Notes[0].Velocity = 50;
        var heard = Playback.Hearing(score, track, 0, track.Measures[0][0]);
        Assert.Equal((60, 0.0, Playback.Preview, 50 / 127f), (heard[0].Midi, heard[0].After, heard[0].Milliseconds, heard[0].Velocity));
        // A slide is one note after the other, the first let go once the next is down.
        score.Place(track, new Pos(0, new Fraction(1, 2)), new Fraction(1, 4), new[] { new Pitch(0, 0, 3), new Pitch(4, 0, 3) });
        var slide = track.Measures[0].Last(e => !e.IsRest);
        slide.Marks |= Marks.SlideDown;
        Assert.Equal(new[] { (55, 0.0), (48, 12.0) }, Playback.Hearing(score, track, 0, slide).Select(h => (h.Midi, h.After)));
    }

    /// <summary>Insert Emptiness puts bars of empty space in at the cursor,
    /// in every track, and what is there goes later: whole bars at the
    /// start of a bar, and from part way through one, the rest of it
    /// (Rory, 10 December 2026).</summary>
    [Fact]
    public void InsertEmptinessMovesWhatIsThereLater()
    {
        using var ui = Start();
        var strip = _engine.Strips.Keys.Single();
        Keys(ui, "c", "d", "e", "f", "g");
        // From the third beat of the first bar: E and F go two bars on, to the same beats, and the G after them.
        Keys(ui, "ctrl+home", "right", "right");
        ui.Expect("E 4 quarter");
        Command(ui, "Insert Emptiness");
        ui.Expect("Bars of emptiness edit selected 1");
        ui.Type("x");
        ui.Press("enter");
        ui.Expect("Type how many bars, from 1 to 999");
        ui.Press("ctrl+a");
        ui.Type("2");
        ui.Press("enter");
        // The bar after it is empty too, and is said with it, being passed over.
        ui.Expect("timeline empty, 2 beats and 1 bar alt l");
        ui.Wait(10);
        Assert.Equal("0:60,1:62,10:64,11:65,12:67", Heard(_engine, strip));
        // At the start of a bar, the bars go in before it.
        ui.Press("ctrl+home");
        Command(ui, "Insert Emptiness");
        ui.Press("enter");
        ui.Wait(10);
        Assert.Equal("4:60,5:62,14:64,15:65,16:67", Heard(_engine, strip));
        // One step of undo each.
        ui.Press("ctrl+z");
        ui.Wait(10);
        Assert.Equal("0:60,1:62,10:64,11:65,12:67", Heard(_engine, strip));
        // From inside a note, that note goes too: the D, from half a beat into it.
        Keys(ui, "8", "ctrl+home", "alt+right", "alt+right", "alt+right");
        ui.Expect("inside D 4 quarter, half a beat in");
        Keys(ui, "ctrl+e", "enter");
        ui.Wait(10);
        Assert.Equal("0:60,5:62,14:64,15:65,16:67", Heard(_engine, strip));
        // In a section's own timeline it is the section that grows, wherever it is put.
        Keys(ui, "4", "ctrl+shift+n", "enter", "c", "d", "ctrl+home", "right");
        ui.Expect("D 4 quarter");
        Keys(ui, "ctrl+e", "enter");
        ui.Press("ctrl+end");
        ui.Expect("bar 2, empty, 2 beats");
        ui.Press("left");
        ui.Expect("D 4 quarter");
        // The model: time, key and tempo stay the piece's own at its start, and a later change goes with its bar.
        var score = Score.New();
        score.EnsureBars(2);
        score.Bars[1].Tempo = 90;
        Assert.Null(score.InsertEmpty(new Pos(0, Fraction.Zero), 3));
        Assert.Equal((5, new TimeSig(4, 4), 120.0, 120.0, 90.0), (score.Bars.Count, score.TimeAt(0), score.TempoAt(0), score.TempoAt(3), score.TempoAt(4)));
        Assert.All(score.Tracks, t => Assert.Equal(score.Bars.Count, t.Measures.Count));
    }

    /// <summary>Moved by the grid onto silence, the cursor says where it
    /// is; moved there by the arrows it says how much silence there is,
    /// as it did (Rory, 10 December 2026).</summary>
    [Fact]
    public void AGridMoveOntoSilenceSaysWhereItIs()
    {
        using var ui = Start();
        Keys(ui, "c", "0", "ctrl+home");
        ui.Press("alt+right");
        ui.Expect("bar 1 beat 2");
        ui.Press("alt+right");
        ui.Expect("bar 1 beat 3");
        Keys(ui, "8");
        ui.Press("alt+right");
        ui.Expect("bar 1 beat 3 50%");
        // Onto a note it is the note.
        Keys(ui, "4", "ctrl+home", "alt+right");
        ui.Press("alt+left");
        ui.Expect("C 4 quarter");
        // By the arrows, silence is what it always was.
        ui.Press("right");
        ui.Expect("quarter rest");
        ui.Press("right");
        ui.Expect("empty, 2 beats");
    }

    /// <summary>A section's length is its own: set in its properties with
    /// its name and whether it loops, said at its double barline, and
    /// not made longer by a note played just before it comes round
    /// (Rory, 10 December 2026).</summary>
    [Fact]
    public void ASectionHasALengthOfItsOwn()
    {
        using var ui = Start();
        ui.Press("ctrl+shift+n");
        ui.Expect("Name edit selected Section 1");
        ui.Press("tab");
        ui.Expect("Length in bars edit selected 1");
        ui.Type("2");
        ui.Press("tab");
        ui.Expect("Loops when played on its own check box checked");
        ui.Press("enter");
        ui.Expect("timeline bar 1, empty, 2 bars alt l");
        // Its end says how long it is, whatever is in this track.
        ui.Press("ctrl+end");
        ui.Press("right");
        ui.Expect("double barline, 2 bars");
        Keys(ui, "ctrl+home", "c");
        // F2 in the sections list is its properties: longer, and with its last bar cut short.
        Keys(ui, "alt+s", "down");
        ui.Press("f2");
        ui.Expect("Name edit selected Section 1");
        ui.Type("Riff");
        ui.Press("tab");
        ui.Expect("Length in bars edit selected 2");
        ui.Type("3.2");
        ui.Press("enter");
        Keys(ui, "alt+l", "ctrl+end", "right");
        ui.Expect("double barline, 3 bars and 2 beats");
        // Shorter than what is in it is refused, and the dialog stays.
        Keys(ui, "ctrl+home", "pagedown", "pagedown", "d");
        Command(ui, "Section Properties");
        ui.Expect("Name edit selected Riff");
        ui.Press("tab");
        ui.Expect("Length in bars edit selected 3.2");
        ui.Type("1");
        ui.Press("enter");
        ui.Expect("Can't shorten it: notes would be cut off. Delete what is past its end first.");
        ui.Type("x");
        ui.Press("enter");
        ui.Expect("Type a length in bars, or bars and beats, like 4 or 3.2");
        ui.Press("ctrl+a");
        ui.Type("3");
        ui.Press("enter");
        Keys(ui, "ctrl+end", "right");
        ui.Expect("double barline, 3 bars");
        // One step of undo.
        ui.Press("ctrl+z");
        Keys(ui, "ctrl+end", "right");
        ui.Expect("double barline, 3 bars and 2 beats");

        // A key struck just before a section comes round is its first note, and no new bar.
        var piece = Score.New();
        var section = piece.AddSection("Loop", new TimeSig(4, 4), new KeySig(0, false));
        var body = section.Body;
        var written = Recorder.Quantise(new List<Recorder.Held> { new(1, 1.9, 60, 0.8f), new(3.9, 4.4, 64, 0.8f) },
            body, Playback.Perform(body, 4), new Fraction(1, 4));
        Recorder.Write(body, body.Tracks[0], written);
        Assert.Single(body.Bars);
        var first = body.Tracks[0].Measures[0].First(e => !e.IsRest);
        Assert.Equal((Fraction.Zero, 64, -0.1), (first.Offset, first.Notes[0].Pitch.Midi, Math.Round(first.Notes[0].Late, 6)));
        // In a piece, which does not come round, it is the next bar's.
        var plain = Score.New();
        Recorder.Write(plain, plain.Tracks[0], Recorder.Quantise(new List<Recorder.Held> { new(3.9, 4.4, 64, 0.8f) },
            plain, Playback.Perform(plain), new Fraction(1, 4)));
        Assert.Equal(2, plain.Bars.Count);
        // The length and the loop go to the file and come back.
        body.SetLength(3, new Fraction(1, 2));
        section.Loops = false;
        var files = SectionFiles.Save(piece);
        var read = Score.New();
        SectionFiles.Load(read, files);
        Assert.Equal(("2.2", false), (read.Sections[0].Body.LengthText(), read.Sections[0].Loops));
    }

    /// <summary>The same key struck again before the grid has moved on is
    /// not lost in the note before it: those notes are written on a finer
    /// grid, each in its place, and the rest on the grid as ever (Rory,
    /// 10 December 2026).</summary>
    [Fact]
    public void ARepeatedNoteIsWrittenFinerAndNotLost()
    {
        // On a quarter grid: C twice within the first beat, with an E; then a G on the second.
        var take = new List<Recorder.Held>
        {
            new(0.02, 0.3, 60, 0.8f), new(0.03, 0.9, 64, 0.8f), new(0.4, 0.9, 60, 0.8f), new(1.01, 1.9, 67, 0.8f),
        };
        Score On(Fraction grid)
        {
            var made = Score.New();
            Recorder.Write(made, made.Tracks[0], Recorder.Quantise(take, made, Playback.Perform(made), grid));
            return made;
        }
        var score = On(new Fraction(1, 4));
        Assert.Equal(new[] { "v1 bar 1 0 1/8 60+64", "v1 bar 1 1/8 1/8 60", "v1 bar 1 1/4 1/4 67" }, Written(score));
        // Each is struck when it was.
        Assert.Equal(new[] { 0.02, 0.03, 0.4, 1.01 }, Playback.Perform(score).Notes.Select(n => Math.Round(n.Start, 6)));
        // On a grid of quarter triplets, the finer one is eighth triplets.
        var triplets = new List<Recorder.Held> { new(0, 0.2, 60, 0.8f), new(0.3, 0.6, 60, 0.8f) };
        var third = Score.New();
        Recorder.Write(third, third.Tracks[0], Recorder.Quantise(triplets, third, Playback.Perform(third), new Fraction(1, 6)));
        Assert.Equal(new[] { Fraction.Zero, new Fraction(1, 12) }, third.Tracks[0].Measures[0].Where(e => !e.IsRest).Select(e => e.Offset));

        // Quantize: two Cs a sixteenth apart, brought to a quarter grid, are still two, an eighth apart.
        var path = Path.Combine(_folder, "again.musicxml");
        var typed = Score.New();
        typed.Place(typed.Tracks[0], new Pos(0, Fraction.Zero), new Fraction(1, 16), new[] { new Pitch(0, 0, 4) });
        typed.Place(typed.Tracks[0], new Pos(0, new Fraction(1, 16)), new Fraction(1, 16), new[] { new Pitch(0, 0, 4) });
        File.WriteAllText(path, MusicXml.Write(typed));
        using var ui = Start(path);
        Keys(ui, "4", "ctrl+a", "q", "home");
        ui.Press("enter");
        ui.Press("ctrl+s");
        Assert.Equal(new[] { "v1 bar 1 0 1/8 60", "v1 bar 1 1/8 1/16 60" }, Written(MusicXml.Read(File.ReadAllText(path))));
    }

    /// <summary>In the Mixer dialog, beside where a strip's output goes is
    /// which input of the bus it goes to: its own, or a sidechain of its
    /// effect (Rory, 10 December 2026).</summary>
    [Fact]
    public void AStripsOutputGoesToAnInputOfABus()
    {
        using var ui = Start();
        var track = _engine.Strips.Keys.Single();
        Keys(ui, "ctrl+b", "enter");
        var bus = _engine.Strips.Single(s => s.Value).Key;
        Keys(ui, "alt+l", "alt+p");
        // To the output, a few sliders and boxes on.
        for (var i = 0; i < 12 && !ui.Spoken().Any(said => said.StartsWith("Output list")); i++)
            ui.Press("tab");
        // To the master there is only the one input, and no list of them.
        ui.Press("tab");
        Assert.DoesNotContain(ui.Spoken(), said => said.StartsWith("Destination list"));
        ui.Press("shift+tab");
        ui.Press("down");
        ui.Expect("Bus 1");
        ui.Press("tab");
        ui.Expect("Destination list Input");
        _engine.Asked.Clear();
        ui.Press("down");
        ui.Expect("Sidechain 1");
        // To the engine, no output and all of it sent to the bus's sidechain.
        Assert.Contains($"output {track} -1", _engine.Asked);
        Assert.Contains($"send {track} {bus} 1 1", _engine.Asked);
        ui.Press("escape");
        ui.Press("alt+shift+i");
        ui.Expect("Track 1: 0 dB, centre, Keyboard, to Bus 1 sidechain 1");
        // One step of undo puts it back on the bus's own input.
        ui.Press("ctrl+z");
        ui.Press("alt+shift+i");
        ui.Expect("Track 1: 0 dB, centre, Keyboard, to Bus 1");
        Assert.Equal($"output {track} {bus}", _engine.Asked.Last(asked => asked.StartsWith($"output {track} ")));
    }

    /// <summary>Going to another track gives the engine no notes, only the
    /// strip to play by hand; and a change to one track gives it that
    /// track's notes alone. Given notes while it plays, the engine lets
    /// go everything the strip is sounding (Rory, 10 December 2026).</summary>
    [Fact]
    public void AnotherTrackOrAChangeToOneGivesTheEngineNoMoreThanItNeeds()
    {
        using var ui = Start();
        var first = _engine.Strips.Keys.Single();
        Keys(ui, "c", "d", "ctrl+t", "enter", "e");
        ui.Wait(10);
        var second = _engine.Strips.Keys.Max();
        Assert.Equal(second, _engine.Live);
        _engine.NotesGiven.Clear();
        // To the first track and back.
        Keys(ui, "alt+t", "up");
        ui.Wait(10);
        Assert.Equal(first, _engine.Live);
        ui.Press("down");
        ui.Wait(10);
        Assert.Equal(second, _engine.Live);
        Assert.Empty(_engine.NotesGiven);
        // A note typed in the second is the second's to hear of.
        Keys(ui, "alt+l", "f");
        ui.Wait(10);
        Assert.Equal(new[] { second }, _engine.NotesGiven);
    }

    /// <summary>Control+I is the same dialog for the track that is
    /// there: its sound is kept unless another is chosen, and given a
    /// transposing appearance its notes are written again and sound as
    /// they did.</summary>
    [Fact]
    public void ControlIChangesWhatATrackAppearsAsAndKeepsItsSound()
    {
        var path = Path.Combine(_folder, "kept.musicxml");
        File.WriteAllText(path, MusicXml.Write(Score.New()));
        using var ui = Start(path);
        var strip = _engine.Strips.Keys.Single();
        Keys(ui, "c", "e");
        ui.Wait(10);
        var before = _engine.Plugins[(strip, false)];
        ui.Press("ctrl+i");
        ui.Expect("Instrument list Current sound, keeps this track's instrument as it is");
        ui.Press("tab");
        ui.Expect("Name edit selected Track 1");
        ui.Press("tab");
        ui.Expect("Appearance list Keyboard");
        Keys(ui, "a", "l", "t");
        ui.Expect("Alto Saxophone");
        ui.Press("enter");
        ui.Expect("timeline empty, 2 beats alt l");
        ui.Wait(10);
        // The same instrument, the same two notes sounding.
        Assert.Equal(before, _engine.Plugins[(strip, false)]);
        Assert.Equal(new[] { 60f, 64f }, _engine.NotesOf(strip).OrderBy(n => n.Start).Select(n => n.Pitch));
        // Written a major sixth higher, as an alto reads them, and named for what it is.
        Keys(ui, "ctrl+home");
        ui.Expect("eigh 4 quarter");
        ui.Press("tab");
        ui.Expect("Tracks list Alto Saxophone alt t");
        ui.Press("ctrl+s");
        Assert.Contains("<fifths>3</fifths>", File.ReadAllText(path));
        // Another sound is put on in place of the one it had.
        Keys(ui, "ctrl+i", "s");
        ui.Expect("Synth, loads your own CalmSynth initialize preset and makes no further changes");
        ui.Press("enter");
        ui.Wait(10);
        Assert.Equal(new byte[] { 1, 2, 3 }, _engine.Plugins[(strip, false)].State);
        ui.Press("ctrl+z");
        ui.Wait(10);
        Assert.Equal(before, _engine.Plugins[(strip, false)]);
        // The master has none.
        Keys(ui, "alt+t", "end");
        ui.Press("ctrl+i");
        ui.Expect("Only a track has an instrument");
    }

    /// <summary>A track can be made the same instrument as another: it
    /// starts with that track's patch, and from then on a change to
    /// either patch is a change to both, until it is given its own copy.</summary>
    [Fact]
    public void ATrackCanBeTheSameInstrumentAsAnother()
    {
        var path = Path.Combine(_folder, "same.musicxml");
        File.WriteAllText(path, MusicXml.Write(Score.New()));
        using var ui = Start(path);
        var first = _engine.Strips.Keys.Single();
        ui.Wait(10);
        ui.Spoken();
        Keys(ui, "ctrl+t", "end");
        ui.Expect("Same as Track 1, shares the patch of Track 1: each track has its own notes, level and effect, "
            + "and a change to the patch from either track changes both");
        ui.Press("tab");
        ui.Expect("Name edit selected Track 1 2");
        ui.Press("enter");
        ui.Wait(20);
        var second = _engine.Strips.Keys.Single(s => s != first && !_engine.Strips[s]);
        Assert.Equal(_engine.Plugins[(first, false)].State, _engine.Plugins[(second, false)].State);
        // A patch found changed half a second after its plugin said so is given to the other,
        // whichever of the two it was.
        _engine.EditPlugin(first, new byte[] { 7, 7 });
        ui.Wait(10);
        ui.Wait(600);
        Assert.Equal(new byte[] { 7, 7 }, _engine.Plugins[(second, false)].State);
        _engine.EditPlugin(second, new byte[] { 8 });
        ui.Wait(10);
        ui.Wait(600);
        Assert.Equal(new byte[] { 8 }, _engine.Plugins[(first, false)].State);
        ui.Spoken();
        ui.Press("alt+shift+i");
        Assert.Contains("same instrument as Track 1", ui.Spoken().Single());
        // Its own copy: the sound it has, and no longer the other's.
        ui.Press("ctrl+i");
        ui.Expect("Instrument list Current sound, keeps this track's instrument as it is, the same as Track 1");
        ui.Press("down");
        ui.Expect("Own copy, keeps the sound and stops sharing its patch with Track 1");
        ui.Press("enter");
        ui.Wait(20);
        _engine.EditPlugin(first, new byte[] { 9 });
        ui.Wait(10);
        ui.Wait(600);
        Assert.Equal(new byte[] { 8 }, _engine.Plugins[(second, false)].State);
        // Undone, it is the same as the other again, as that now is.
        ui.Press("ctrl+z");
        ui.Wait(20);
        Assert.Equal(new byte[] { 9 }, _engine.Plugins[(second, false)].State);
    }

    /// <summary>Which part a part is the same instrument as is kept in a
    /// file by the parts' places in the score.</summary>
    [Fact]
    public void TheSameInstrumentIsKeptInAFile()
    {
        var score = Score.New();
        score.Tracks[0].Part = 3;
        score.Tracks.Add(new Track { Name = "Two", Part = 5 });
        var mixer = new Mixer(_engine, () => "");
        mixer.Reconcile(score);
        mixer.SetSame(StripRef.Part(5), 3);
        mixer.Follow(settled: false);
        Assert.Equal(new[] { 3, 5 }, mixer.Same(5));
        // Made the same, each is given the one state, so that their modules are numbered alike.
        Assert.Equal(2, _engine.Asked.Count(a => a.StartsWith("state ")));
        var back = Mixer.Read(mixer.Save(score));
        Assert.Equal(0, back.Parts[1].Follows);
        Assert.Null(back.Parts[0].Follows);
        // Opened from the file, each is made from its own saved state, which is the same,
        // and neither is given one a second time: a patch is built once as a file opens.
        var opened = Score.New();
        opened.Tracks.Add(new Track { Name = "Two", Part = 1 });
        _engine.Asked.Clear();
        mixer.Load(back);
        mixer.Reconcile(opened);
        mixer.Follow(settled: false);
        Assert.Equal(new[] { 0, 1 }, mixer.Same(1));
        Assert.DoesNotContain(_engine.Asked, a => a.StartsWith("state "));
    }

    /// <summary>A new project asks what its first track is; Escape
    /// leaves the keyboard, and nothing to save either way.</summary>
    [Fact]
    public void ANewProjectAsksWhatItsFirstTrackIs()
    {
        using var ui = new ShellTestUi(MusicEditorProgram.Create(_engine.For));
        var plugin = Path.Combine(_folder, "CalmSynth.clap");
        File.WriteAllText(plugin, "");
        ui.Shell.Settings.Get("musiceditor", MusicEditorJsonContext.Default.MusicEditorSettings).PluginPath = plugin;
        ui.Spawn(MusicEditorProgram.ProgramName);
        var heard = ui.Spoken().ToList();
        ui.Wait(10);
        Assert.Contains("Instrument list " + KeyboardLine, heard.Concat(ui.Spoken()));
        ui.Press("escape");
        ui.Expect("timeline bar 1, empty, 4 beats alt l");
        ui.Press("tab");
        ui.Expect("Tracks list Track 1 alt t");
        // New asks again, and what is chosen is the project as it starts.
        ui.Press("ctrl+n");
        ui.Wait(10);
        ui.Spoken();
        Keys(ui, "m");
        ui.Expect("Monosynth, loads your own CalmSynth initialize preset and sets polyphony to mono with glide");
        ui.Press("enter");
        ui.Wait(10);
        ui.Spoken();
        ui.Press("alt+l");
        ui.Press("alt+t");
        ui.Expect("Tracks list Monosynth alt t");
        Assert.Equal(new byte[] { 1, 2, 3 }, _engine.Plugins[(_engine.Strips.Keys.Single(), false)].State);
        // Nothing to discard: New again does not ask whether to.
        ui.Press("ctrl+n");
        heard = ui.Spoken().ToList();
        ui.Wait(10);
        Assert.Contains("Instrument list " + KeyboardLine, heard.Concat(ui.Spoken()));
    }

    [Fact]
    public void QBringsNotesToTheGrid()
    {
        using var ui = Start();
        // Two sixteenths, then a quarter grid: both round to the beat, a quarter long, and are one chord.
        Keys(ui, "6", "c", "d", "4");
        // Quantize asks what is to go to the grid; what was chosen is there the next time.
        ui.Press("q");
        ui.Expect("Quantize list Position");
        ui.Press("down");
        ui.Expect("Position and length");
        ui.Press("enter");
        // Done from its dialog it says nothing of itself: where the user is is read.
        ui.Expect("timeline inside C 4, D 4 quarter, half a beat in alt l");
        ui.Press("ctrl+home");
        ui.Expect("C 4, D 4 quarter");
        ui.Press("q");
        ui.Expect("Quantize list Position and length");
        ui.Press("enter");
        ui.Expect("Already on the grid", "C 4, D 4 quarter");
        ui.Press("ctrl+z");
        ui.Expect("Undid quantize", "bar 1, empty, 3 and a half beats");
    }

    [Fact]
    public void HMovesNotesOffTheBeatInHowTheyArePlayedAndQPutsThemBack()
    {
        using var ui = Start();
        var strip = _engine.Strips.Keys.Single();
        Keys(ui, "c", "d", "e");
        ui.Press("h");
        ui.Expect("Timing slider 12 milliseconds");
        ui.Press("enter");
        ui.Expect("timeline empty, 1 beat alt l");
        ui.Wait(10);
        var played = _engine.NotesOf(strip);
        Assert.Equal(3, played.Count);
        // Twelve milliseconds at 120 is 0.024 of a beat; eight either way of mezzo forte.
        Assert.All(played.Zip(new[] { 0.0, 1.0, 2.0 }), p => Assert.InRange(Math.Abs(p.First.Start - p.Second), 0, 0.0241));
        Assert.Contains(played, p => p.Start != Math.Round(p.Start));
        Assert.All(played, p => Assert.InRange(p.Velocity * 127, 71.9, 88.1));
        // The notation is as it was.
        ui.Press("ctrl+home");
        ui.Expect("C 4 quarter");
        // A note moved keeps how it is played.
        var before = played.Select(p => p.Velocity).OrderBy(v => v).ToList();
        ui.Press("p");
        ui.Wait(10);
        Assert.Equal(before, _engine.NotesOf(strip).Select(p => p.Velocity).OrderBy(v => v).ToList());
        // Quantize plays them where they are written again, struck as they
        // were: the C, moved a beat on, is now a chord with the D.
        Keys(ui, "q", "enter");
        ui.Expect("timeline C 4, D 4 quarter alt l");
        ui.Wait(10);
        Assert.Equal(new[] { 1.0, 1.0, 2.0 }, _engine.NotesOf(strip).Select(p => p.Start));
        Assert.Equal(before, _engine.NotesOf(strip).Select(p => p.Velocity).OrderBy(v => v).ToList());
        // It goes to the file and comes back.
        var score = Score.New();
        score.Place(score.Tracks[0], new Pos(0, Fraction.Zero), new Fraction(1, 4), new[] { new Pitch(0, 0, 4) });
        score.Tracks[0].Measures[0][0].Notes[0].Late = -0.0125;
        var file = MusicXml.Write(score);
        Assert.Contains("attack=\"-0.0125\"", file);
        Assert.Equal(-0.0125, MusicXml.Read(file).Tracks[0].Measures[0][0].Notes[0].Late, 6);
    }

    [Fact]
    public void TheMixIsUndoneWithTheScore()
    {
        using var ui = Start();
        var strip = _engine.Strips.Keys.Single();
        ui.Press("c");
        // Three steps of the fader are one thing to undo, and nothing under
        // the cursor is read again for a step that changed only the mix.
        Keys(ui, "alt+-", "alt+-", "alt+-");
        ui.Press("f5");
        ui.Press("ctrl+z");
        ui.Expect("Undid mute");
        ui.Press("ctrl+z");
        ui.Expect("Undid volume of Track 1");
        Assert.Equal($"gain {strip} 1", _engine.Asked.Last(a => a.StartsWith("gain")));
        ui.Press("alt+shift+i");
        ui.Expect("Track 1: 0 dB, centre, Keyboard");
        ui.Press("ctrl+y");
        ui.Expect("Redid volume of Track 1");
        ui.Press("alt+shift+i");
        ui.Expect("Track 1: minus 3 dB, centre, Keyboard");
        // The note typed before any of it is still a step further back.
        Keys(ui, "ctrl+z");
        ui.Press("ctrl+z");
        ui.Expect("Undid note", "bar 1, empty, 4 beats");
    }

    [Fact]
    public void ABusAndAnEffectComeBackWithUndo()
    {
        using var ui = Start();
        var strip = _engine.Strips.Keys.Single();
        ui.Press("ctrl+shift+e");
        // The patch as it is when the effect is taken off.
        _engine.Plugins[(strip, true)] = (Mixer.EffectId, new byte[] { 4, 5, 6 });
        // A bus is named as it is made.
        ui.Press("ctrl+b");
        ui.Expect("edit selected Bus 1");
        ui.Press("enter");
        ui.Expect("timeline bar 1, empty, 4 beats alt l");
        Assert.Equal(2, _engine.Strips.Count);
        ui.Press("ctrl+z");
        ui.Expect("Undid new bus");
        ui.Wait(10);
        Assert.Single(_engine.Strips);
        ui.Press("ctrl+z");
        ui.Expect("Undid effect");
        Assert.False(_engine.Plugins.ContainsKey((strip, true)));
        // Redone, the effect is made again from its patch as it was.
        ui.Press("ctrl+y");
        ui.Expect("Redid effect");
        Assert.Equal(new byte[] { 4, 5, 6 }, _engine.Plugins[(strip, true)].State);
        ui.Press("ctrl+y");
        ui.Wait(10);
        Assert.Equal(2, _engine.Strips.Count);
        ui.Press("tab");
        ui.Expect("Tracks list Track 1 alt t");
        Keys(ui, "down");
        ui.Expect("Bus 1, bus");
    }

    [Fact]
    public void TheFaderHasALaneOfPointsBesideItInTheMixer()
    {
        using var ui = Start();
        var strip = _engine.Strips.Keys.Single();
        Keys(ui, "1", "c", "c", "ctrl+home");
        ui.Press("alt+p");
        ui.Press("tab");
        ui.Expect("Volume automation bar 1 beat 1, no points");
        // Enter puts a point where the cursor is, asking its value.
        ui.Press("enter");
        ui.Expect("edit selected 0 dB");
        ui.Type("-6");
        ui.Press("enter");
        ui.Expect("Volume automation bar 1 beat 1, minus 6 dB, linear");
        // Down is a grid unit later: a whole note, so the next bar.
        ui.Press("down");
        ui.Expect("bar 2 beat 1, minus 6 dB, no point");
        ui.Press("enter");
        ui.Type("minus 12 dB");
        ui.Press("enter");
        ui.Expect("Volume automation bar 2 beat 1, minus 12 dB, linear");
        // Jump and Where Am I are the timeline's, here too.
        ui.Press("ctrl+j");
        ui.Expect("edit selected 2.1");
        ui.Type("1");
        ui.Press("enter");
        ui.Expect("Volume automation bar 1 beat 1, minus 6 dB, linear");
        ui.Press("ctrl+shift+j");
        ui.Expect("bar 1 beat 1 0%. C major, eigh minor, 4 4 time, tempo 120");
        ui.Press("right");
        ui.Spoken();
        ui.Wait(10);
        Assert.Equal(new[] { (0.0, 0.501, 1), (4.0, 0.251, 1) },
            _engine.Lanes[(strip, 0, 0u)].Select(p => (p.Beat, Math.Round(p.Value, 3), p.Shape)));
        // Left and Right go from point to point; Shift with Up and Down turn its shape, Control nudge its value.
        ui.Press("left");
        ui.Expect("bar 1 beat 1, minus 6 dB, linear");
        ui.Press("shift+down");
        ui.Expect("slow start");
        ui.Press("ctrl+up");
        ui.Expect("minus 5 dB");
        ui.Press("right");
        ui.Expect("bar 2 beat 1, minus 12 dB, linear");
        ui.Press("right");
        ui.Expect("Last point");
        // The digits set the grid here too, and P moves a point by it.
        ui.Press("4");
        ui.Expect("quarter");
        ui.Press("p");
        ui.Expect("bar 2 beat 2");
        // Shift with Left takes in the point it lands on, and back again lets it go.
        ui.Press("shift+left");
        ui.Expect("bar 1 beat 1, minus 5 dB, slow start selected");
        ui.Press("shift+right");
        ui.Expect("bar 1 beat 1, minus 5 dB, slow start unselected");
        ui.Press("ctrl+a");
        ui.Expect("2 points selected");
        ui.Press("ctrl+c");
        ui.Expect("Copied 2 points");
        ui.Press("delete");
        ui.Expect("2 points deleted");
        ui.Wait(10);
        Assert.False(_engine.Lanes.ContainsKey((strip, 0, 0u)));
        ui.Press("ctrl+v");
        ui.Expect("Pasted 2 points");
        ui.Press("escape");
        ui.Expect("timeline inside C 4 whole, 1 beat in alt l");
        // Every change was a step of undo.
        ui.Press("ctrl+z");
        ui.Expect("Undid automation");
    }

    [Fact]
    public void StoppedTheEngineIsToldWhereTheCursorIs()
    {
        using var ui = Start();
        Keys(ui, "c", "d", "e");
        ui.Wait(10);
        // After three quarters, the cursor is on the fourth beat.
        Assert.Equal(3.0, _engine.Located);
        Keys(ui, "ctrl+home", "right");
        // Landing on a note sounds it, and the engine is told the place first.
        Assert.Equal(1.0, _engine.Located);
        // Playing, the song is where it plays; stopped again, where the cursor is.
        ui.Press("space");
        ui.Wait(600);
        ui.Press("space");
        ui.Wait(10);
        Assert.Equal(1.0, _engine.Located);
        // Past the end, as far past as it is written.
        Keys(ui, "ctrl+end", "pagedown");
        ui.Wait(10);
        Assert.Equal(4.0, _engine.Located);
    }

    [Fact]
    public void APointBelongsToItsBarAndIsPlayedEachTimeTheBarIs()
    {
        var score = Score.New();
        score.EnsureBars(2);
        score.Bars[0].RepeatEnd = 2;
        var mixer = new Mixer(_engine, () => "");
        mixer.Reconcile(score);
        var strip = mixer.StripOfPart(0)!.Value;
        mixer.Setting(StripRef.Part(0)).Lanes.Add(new LaneSetting
        {
            Target = LaneSetting.Pan,
            Points = { new LanePoint { Bar = 0, Num = 1, Den = 4, Value = -1, Shape = 0 }, new LanePoint { Bar = 1, Value = 1 } },
        });
        _engine.Params["filter cutoff"] = 9;
        mixer.Setting(StripRef.Part(0)).Lanes.Add(new LaneSetting
        {
            Target = LaneSetting.Instrument, Name = "filter cutoff", Points = { new LanePoint { Bar = 1, Value = 0.25 } },
        });
        mixer.Setting(StripRef.Part(0)).Lanes.Add(new LaneSetting
        {
            Target = LaneSetting.Effect, Name = "gone", Points = { new LanePoint { Bar = 0, Value = 0.5 } },
        });
        mixer.SyncLanes(Playback.Perform(score), score);
        // The first bar is played twice, then the second.
        Assert.Equal(new[] { (1.0, -1.0, 0), (5.0, -1.0, 0), (8.0, 1.0, 1) }, _engine.Lanes[(strip, 1, 0u)]);
        // A plugin's parameter is found by its name; one it no longer shows is not played, and is kept.
        Assert.Equal(new[] { (8.0, 0.25, 1) }, _engine.Lanes[(strip, 2, 9u)]);
        Assert.Equal(3, _engine.Lanes.Count + 1);
        Assert.Equal(3, mixer.Setting(StripRef.Part(0)).Lanes.Count);
        // A point at the double barline, where a lane is to end up, is in no bar that is
        // played: it is played once, at the end. (groove.mxl, 9 December 2026: a sweep over
        // four bars to a point at the end of the fourth stopped at the point before it.)
        mixer.Setting(StripRef.Part(0)).Lanes[0].Points.Add(new LanePoint { Bar = 2, Value = 0.5 });
        mixer.Setting(StripRef.Part(0)).Lanes[0].Points.Add(new LanePoint { Bar = 3, Num = 1, Den = 4, Value = 0 });
        mixer.SyncLanes(Playback.Perform(score), score);
        Assert.Equal(new[] { (1.0, -1.0, 0), (5.0, -1.0, 0), (8.0, 1.0, 1), (12.0, 0.5, 1), (17.0, 0.0, 1) },
            _engine.Lanes[(strip, 1, 0u)]);
        mixer.Setting(StripRef.Part(0)).Lanes[0].Points.RemoveRange(2, 2);
        // A lane goes to the file with the mix, and comes back.
        var back = Mixer.Read(mixer.Save(score));
        Assert.Equal(new[] { (0, 0.25, -1.0, 0), (1, 0.0, 1.0, 1) },
            back.Parts[0].Lanes[0].Points.Select(p => (p.Bar, p.Offset.ToDouble(), p.Value, p.Shape)));
        // Taken away, the engine's goes too.
        mixer.Setting(StripRef.Part(0)).Lanes.Clear();
        mixer.SyncLanes(Playback.Perform(score), score);
        Assert.Empty(_engine.Lanes);
    }

    [Fact]
    public void ProjectSettingsAreTheFirstBars()
    {
        using var ui = Start();
        ui.Press("alt+enter");
        ui.Expect("Tempo edit selected 120");
        ui.Press("ctrl+a");
        ui.Type("90");
        ui.Press("tab");
        ui.Press("ctrl+a");
        ui.Type("3/4");
        ui.Press("tab");
        ui.Expect("Key list C Major, A Minor");
        ui.Press("down");
        ui.Expect("G Major, E Minor");
        ui.Press("enter");
        ui.Expect("timeline empty, 3 beats alt l");
        ui.Press("ctrl+shift+j");
        ui.Expect("bar 1 beat 1 0%. G major, E minor, 3 4 time, tempo 90");
    }

    [Fact]
    public void ABusChosenInTheListIsWhatCommandsActOnWhereverTheyAreRunFrom()
    {
        using var ui = Start();
        var track = _engine.Strips.Keys.Single();
        Keys(ui, "c", "ctrl+b", "enter", "ctrl+b", "enter");
        var buses = _engine.Strips.Where(s => s.Value).Select(s => s.Key).OrderBy(k => k).ToList();
        Keys(ui, "tab", "down");
        ui.Expect("Bus 1, bus");
        // Its mixer is its own all the way through: a key pressed inside it is the bus's too.
        ui.Press("alt+p");
        _engine.Asked.Clear();
        ui.Press("f5");
        ui.Expect("Muted");
        Assert.Contains($"mute {buses[0]} True", _engine.Asked);
        Assert.DoesNotContain($"mute {track} True", _engine.Asked);
        Keys(ui, "f5", "escape");
        // A command of the score's, run from the palette, leaves the list on the bus.
        Command(ui, "Time 3 4");
        ui.Press("down");
        ui.Expect("Bus 2, bus");
        ui.Press("up");
        ui.Expect("Bus 1, bus");
        // Delete Track from the palette deletes the bus the list is on, and not a track.
        Command(ui, "Delete Track");
        ui.Expect("Delete the bus Bus 1? Yes button alt y");
        ui.Press("enter");
        ui.Expect("Deleted Bus 1");
        ui.Wait(10);
        Assert.Equal(new[] { buses[1] }, _engine.Strips.Where(s => s.Value).Select(s => s.Key));
        Assert.Single(_engine.Strips, s => !s.Value);
        // And so does Delete, in the list.
        ui.Press("down");
        ui.Expect("Bus 2, bus");
        ui.Press("delete");
        ui.Expect("Delete the bus Bus 2? Yes button alt y");
        ui.Press("enter");
        ui.Expect("Deleted Bus 2");
        ui.Wait(10);
        Assert.DoesNotContain(_engine.Strips, s => s.Value);
        ui.Press("down");
        ui.Expect("Master");
        ui.Press("delete");
        ui.Expect("Can't delete the master");
    }

    [Fact]
    public void ATakeIsWrittenOnTheGridAndPlayedAsItWasPlayed()
    {
        _engine.Keyboard = true;
        using var ui = Start();
        var strip = _engine.Strips.Keys.Single();
        ui.Press("f9");
        ui.Wait(2100);
        // A C a little early and short, an E a tenth of a beat late and held past the beat.
        _engine.Keys.Add(new KeyEvent(0.0, 60, 0.8f, true));
        _engine.Keys.Add(new KeyEvent(0.7, 60, 0, true));
        _engine.Keys.Add(new KeyEvent(1.1, 64, 0.5f, true));
        _engine.Keys.Add(new KeyEvent(2.3, 64, 0, true));
        ui.Wait(1500);
        ui.Press("f9");
        ui.Expect("Recorded 2 notes");
        // Written as two quarters on the beat.
        ui.Press("right");
        ui.Expect("E 4 quarter");
        ui.Wait(10);
        // Played where and for as long as the keys were.
        var played = _engine.NotesOf(strip);
        Assert.Equal(new[] { (0.0, 0.7), (1.1, 1.2) }, played.Select(n => (Math.Round(n.Start, 6), Math.Round(n.Length, 6))));
        // Quantize brings where they are played to the grid. The C, written up to
        // the E, is let go as long before the E is struck as it was; the E,
        // with nothing after it, sounds for as long as it did.
        Keys(ui, "ctrl+a", "q");
        ui.Expect("Quantize list Position");
        ui.Press("enter");
        ui.Wait(10);
        Assert.Equal(new[] { (0.0, 0.6), (1.0, 1.2) }, _engine.NotesOf(strip).Select(n => (n.Start, Math.Round(n.Length, 6))));
        // Legato throughout slurs each note into the next: held a little into it, so the two are down at once.
        Keys(ui, "ctrl+a", "q", "tab", "end", "up", "enter");
        ui.Wait(10);
        Assert.Equal(new[] { (0.0, 1.03), (1.0, 1.2) }, _engine.NotesOf(strip).Select(n => (n.Start, Math.Round(n.Length, 6))));
        // As it was played: the C was let go before the E, so it stops short of it again.
        Keys(ui, "ctrl+z", "ctrl+z", "ctrl+a", "q", "tab", "up", "enter");
        ui.Wait(10);
        Assert.Equal(new[] { (0.0, 0.6), (1.0, 1.2) }, _engine.NotesOf(strip).Select(n => (n.Start, Math.Round(n.Length, 6))));
        // With the lengths too, each is played as it is written.
        Keys(ui, "ctrl+a", "q", "down", "tab", "home", "enter");
        ui.Wait(10);
        Assert.Equal(new[] { 0.0, 1.0 }, _engine.NotesOf(strip).Select(n => n.Start));
        Assert.All(_engine.NotesOf(strip), n => Assert.InRange(n.Length, 0.9, 1.0));
        // And legato throughout is still a note held into the next.
        Keys(ui, "ctrl+a", "q", "tab", "end", "up", "enter");
        ui.Wait(10);
        Assert.Equal(1.03, _engine.NotesOf(strip)[0].Length, 6);
        // Both go to the file and come back.
        var score = Score.New();
        score.Place(score.Tracks[0], new Pos(0, Fraction.Zero), new Fraction(1, 4), new[] { new Pitch(0, 0, 4) });
        score.Tracks[0].Measures[0][0].Notes[0].Release = -0.25;
        var file = MusicXml.Write(score);
        Assert.Contains("release=\"-0.25\"", file);
        Assert.Equal(-0.25, MusicXml.Read(file).Tracks[0].Measures[0][0].Notes[0].Release);
        Assert.Null(MusicXml.Read(MusicXml.Write(Score.New())).Tracks[0].Measures[0].FirstOrDefault()?.Notes[0].Release);
    }

    [Fact]
    public void VStrikesANoteHarderAndShiftVSofter()
    {
        using var ui = Start();
        var strip = _engine.Strips.Keys.Single();
        ui.Press("c");
        // Mezzo forte, 80, where nothing has said.
        ui.Press("v");
        ui.Expect("velocity 81");
        ui.Press("alt+v");
        ui.Expect("velocity 91");
        ui.Press("shift+v");
        ui.Expect("velocity 90");
        ui.Press("alt+shift+v");
        ui.Expect("velocity 80");
        Keys(ui, "alt+v", "alt+v", "alt+v", "alt+v", "alt+v");
        ui.Press("alt+v");
        ui.Expect("velocity 127");
        ui.Wait(10);
        Assert.Equal(1f, _engine.NotesOf(strip).Single().Velocity);
        // The presses were one step of undo.
        ui.Press("ctrl+z");
        ui.Wait(10);
        Assert.Equal(80 / 127f, _engine.NotesOf(strip).Single().Velocity);
        // Every note selected, each from where it was.
        Keys(ui, "d", "ctrl+a");
        ui.Press("shift+v");
        ui.Wait(10);
        Assert.All(_engine.NotesOf(strip), n => Assert.Equal(79 / 127f, n.Velocity));
    }

    [Fact]
    public void UndoAndRedoAnswerEverywhere()
    {
        using var ui = Start();
        var strip = _engine.Strips.Keys.Single();
        Keys(ui, "c", "d");
        // In the mixer: the slider goes back with the mix, and says where it now is.
        ui.Press("alt+p");
        Keys(ui, "down", "down", "down");
        ui.Press("ctrl+z");
        ui.Expect("Undid volume of Track 1", "0 dB");
        Assert.Equal($"gain {strip} 1", _engine.Asked.Last(a => a.StartsWith("gain")));
        ui.Press("ctrl+y");
        ui.Expect("Redid volume of Track 1", "-3 dB");
        Assert.Equal($"gain {strip} 0.708", _engine.Asked.Last(a => a.StartsWith("gain")));
        // A step that is the score's is undone from here too, and said.
        Keys(ui, "ctrl+z");
        ui.Press("ctrl+z");
        ui.Expect("Undid note");
        ui.Press("escape");
        ui.Expect("timeline empty, 3 beats alt l");
        // In the track list.
        ui.Press("tab");
        ui.Press("ctrl+y");
        ui.Expect("Redid note");
        // In a box of text it is the box's own: the score is left alone.
        Command(ui, "Tempo");
        ui.Type("9");
        ui.Press("ctrl+z");
        ui.Press("escape");
        ui.Press("tab");
        ui.Expect("timeline empty, 2 beats alt l");
    }

    [Fact]
    public void OnABusThereIsNoTimeline()
    {
        using var ui = Start();
        Keys(ui, "c", "ctrl+b", "enter", "tab", "down");
        ui.Expect("Bus 1, bus");
        // Tab has nowhere else to go: the timeline is a track's.
        ui.Press("tab");
        ui.ExpectNoSpeech();
        // Undo still answers, from the list.
        ui.Press("f5");
        ui.Expect("Muted");
        ui.Press("ctrl+z");
        ui.Expect("Undid mute");
        // Back on a track, the timeline is there again.
        ui.Press("up");
        ui.Expect("Track 1");
        ui.Press("tab");
        ui.Expect("timeline empty, 3 beats alt l");
    }

    [Fact]
    public void RecordingWithNoKeyboardSaysSo()
    {
        using var ui = Start();
        ui.Press("f9");
        ui.Expect("No MIDI keyboard found");
    }

    [Fact]
    public void InStepModeAKeyOfTheKeyboardIsANoteTyped()
    {
        _engine.Keyboard = true;
        using var ui = Start();
        ui.Press("f8");
        ui.Expect("Step entry");
        _engine.Keys.Add(new KeyEvent(0, 61, 0.8f, false));
        ui.Wait(10);
        ui.Expect("C sharp 4");
        // With Shift held, the next keys join one chord.
        ui.Down(KeyCombo.WithShift(Key.Shift));
        _engine.Keys.Add(new KeyEvent(0, 64, 0.8f, false));
        ui.Wait(10);
        ui.Expect("E 4");
        _engine.Keys.Add(new KeyEvent(0, 67, 0.8f, false));
        ui.Wait(10);
        ui.Expect("G 4");
        ui.Up(KeyCombo.Plain(Key.Shift));
        Keys(ui, "home", "right");
        ui.Expect("E 4, G 4 quarter");
        ui.Press("f8");
        ui.Expect("Live");
    }

    [Fact]
    public void InStepModeTheKeyboardDialogTypesNotesAndHasTheTimeline()
    {
        using var ui = Start();
        ui.Press("alt+b");
        ui.Expect("Keyboard with help");
        // Live, there is no timeline in the dialog: the keyboard is its first stop.
        ui.Press("f8");
        ui.Expect("Step entry");
        // Z is middle C, typed for the grid.
        ui.Down(KeyCombo.Plain(Key.Char('z')));
        ui.Wait(10);
        ui.Expect("C 4");
        ui.Up(KeyCombo.Plain(Key.Char('z')));
        // The grid, with Control: an eighth, then stepped and turned.
        ui.Press("ctrl+8");
        ui.Expect("eighth");
        ui.Press("ctrl+=");
        ui.Expect("quarter");
        ui.Press("ctrl+shift+=");
        ui.Expect("dotted quarter");
        ui.Press("ctrl+shift+-");
        ui.Expect("plain, quarter");
        ui.Press("ctrl+8");
        ui.Spoken();
        // With Shift held the keys join one chord. Shift goes down as a real
        // keyboard sends it, with Shift among its own modifiers.
        ui.Down(KeyCombo.WithShift(Key.Shift));
        ui.Down(KeyCombo.WithShift(Key.Char('c')));
        ui.Wait(10);
        ui.Expect("E 4");
        ui.Up(KeyCombo.WithShift(Key.Char('c')));
        ui.Down(KeyCombo.WithShift(Key.Char('b')));
        ui.Wait(10);
        ui.Expect("G 4");
        ui.Up(KeyCombo.WithShift(Key.Char('b')));
        ui.Up(KeyCombo.Plain(Key.Shift));
        // The timeline is a Shift+Tab back, on the chord being built.
        ui.Press("shift+tab");
        ui.Expect("timeline E 4, G 4 eighth");
        ui.Press("left");
        ui.Expect("C 4 quarter");
        // There the keys are the timeline's own, as in the window: N a semitone up,
        // V a little harder, a letter a note typed by its name.
        ui.Press("n");
        ui.Expect("C sharp 4");
        ui.Press("shift+n");
        ui.Expect("C 4");
        ui.Press("v");
        ui.Expect("velocity 81");
        ui.Press("ctrl+z");
        ui.Spoken();
        ui.Press("ctrl+end");
        ui.Spoken();
        ui.Press("d");
        ui.Expect("D 4");
        ui.Press("ctrl+z");
        ui.Spoken();
        Keys(ui, "ctrl+home");
        ui.Spoken();
        // Live again, it goes, and the keyboard is where the user is.
        ui.Press("f8");
        ui.Expect("Live", "Keyboard with help");
        ui.Press("shift+tab");
        Assert.DoesNotContain("timeline", ui.Spoken());
        // Closed, the window's timeline has the grid the dialog came to.
        ui.Press("escape");
        ui.Spoken();
        ui.Press("end");
        ui.Spoken();
        ui.Press("d");
        ui.Spoken();
        ui.Press("left");
        ui.Expect("D 4 eighth");
    }

    /// <summary>The whole way through CalmDAW itself, with no device: the
    /// score's notes go to the native engine, which renders them with
    /// its saw to a file. Passes having done nothing on a machine where
    /// the library has not been built.</summary>
    [Fact]
    public void TheNativeEngineRendersTheScoreToAFile()
    {
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "calmdaw.dll")))
            return;
        var score = Score.New();
        score.Place(score.Tracks[0], new Pos(0, Fraction.Zero), new Fraction(1, 4), new[] { new Pitch(0, 0, 4), new Pitch(2, 0, 4) });
        score.Place(score.Tracks[0], new Pos(0, new Fraction(1, 4)), new Fraction(1, 4), new[] { new Pitch(4, 0, 4) });
        using var engine = new CalmDawEngine(48000.0);
        var mixer = new Mixer(engine, () => "");
        mixer.Reconcile(score);
        var playback = new Playback(engine, () => 0);
        playback.Sync(score, mixer.StripOfPart);
        var bus = mixer.AddBus("Room");
        mixer.Setting(StripRef.Part(0)).Sends.Add(new SendSetting { Bus = bus.Id, Db = -6 });
        mixer.Reconcile(score);
        mixer.Changed(StripRef.Part(0), routing: true);

        var path = Path.Combine(_folder, "out.wav");
        Assert.Null(engine.Bounce(path, 0, playback.Performance.Length, 0.5));
        var bytes = File.ReadAllBytes(path);
        // Four beats at 120 and half a second: 2.5 s of two channels of 32-bit floats.
        Assert.Equal(44 + 120_000 * 8, bytes.Length);
        var samples = new float[(bytes.Length - 44) / 4];
        Buffer.BlockCopy(bytes, 44, samples, 0, samples.Length * 4);
        float Loudest(int fromFrame, int toFrame) => samples.Skip(fromFrame * 2).Take((toFrame - fromFrame) * 2).Max(Math.Abs);
        Assert.InRange(Loudest(0, 24_000), 0.01f, 1f);      // the chord
        Assert.InRange(Loudest(24_000, 48_000), 0.01f, 1f); // the note after it
        Assert.True(Loudest(100_000, 120_000) < 1e-3f, "silent by the end");
        // The engine refuses what would have a strip hear itself, and says why.
        Assert.Equal("a strip cannot hear itself", engine.SetSend(mixer.StripOf(StripRef.Bus(bus.Id))!.Value, mixer.StripOfPart(0)!.Value, 0, 1));
        Assert.Null(engine.PluginState(mixer.StripOfPart(0)!.Value, effect: false));
    }

    /// <summary>The engine heard through this machine's sound device, with
    /// the master turned right down so nothing is heard: the device asks
    /// the native library for sound, and the song moves on. Only where
    /// MUSICEDITOR_DEVICE is set, since a test machine may have no device;
    /// SRUI's native libraries (its native\out folder) must then be on the
    /// path, as the headless suite carries none of them.</summary>
    [Fact]
    public void TheDeviceDrivesTheEngine()
    {
        if (Environment.GetEnvironmentVariable("MUSICEDITOR_DEVICE") is null)
            return;
        var app = SruiApp.Headless();
        using var engine = new CalmDawEngine(app);
        engine.SetGain(0, 0);
        var strip = engine.AddStrip(bus: false);
        engine.SetNotes(strip, new[] { new EngineNote(0, 1, 60, 0.8f) });
        engine.Play(0, 0);
        var before = engine.Beat;
        Thread.Sleep(500);
        engine.Tick();
        var after = engine.Beat;
        engine.Stop();
        // Half a second at 120 is a beat, less what the device holds.
        Assert.InRange(after - before, 0.7, 1.2);
    }

    /// <summary>CalmSynth's controller built in, the whole way through:
    /// the real engine with no device, the real plugin, and its patch
    /// tree reached over the controller's own socket. Passes having done
    /// nothing where the library or the plugin has not been built.</summary>
    [Fact]
    public void CalmSynthsTreeIsATabAway()
    {
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "calmdaw.dll"))
            || !File.Exists(Path.Combine(AppContext.BaseDirectory, "clap", "CalmSynth.clap")))
            return;
        using var ui = new ShellTestUi(MusicEditorProgram.Create(_ => new CalmDawEngine(48000.0), asks: false));
        ui.Spawn(MusicEditorProgram.ProgramName);
        // The plugin connects from a thread of its own, in its own time.
        void LetItConnect()
        {
            for (var i = 0; i < 100; i++)
            {
                Thread.Sleep(20);
                ui.Wait(25);
            }
        }
        LetItConnect();
        // Past the track list is the instrument's patch.
        ui.Press("tab");
        ui.Expect("Tracks list Track 1 alt t");
        ui.Press("tab");
        Assert.StartsWith("Instrument tree view ", ui.Spoken().Single());
        ui.Press("down");
        var line = ui.Spoken().Single();
        // A Tab on from the trees is the automation of the line the tree is on.
        // On a line that cannot be automated there is nothing after the tree.
        ui.Press("tab");
        ui.Expect("timeline bar 1, empty, 4 beats alt l");
        // Alt+I is the tree's shortcut from anywhere in the window, and is read with it.
        ui.Press("alt+i");
        ui.Expect($"Instrument tree view {line} alt i");
        // And Alt+L goes back from the tree: CalmSynth's safety dialog is on Alt+Shift+L.
        ui.Press("alt+l");
        ui.Expect("timeline bar 1, empty, 4 beats alt l");
        // The mixer has the tree too, after its controls, on the line it was left on.
        ui.Press("alt+p");
        ui.Expect("Volume slider 0 dB");
        Keys(ui, "tab", "tab", "tab", "tab", "tab", "tab", "tab");
        ui.Expect($"Instrument tree view {line} alt i");
        ui.Press("tab");
        ui.Expect("Close button");
        // And it is back in the window once the dialog has gone.
        ui.Press("escape");
        ui.Wait(10);
        Keys(ui, "tab", "tab");
        ui.Expect($"Instrument tree view {line} alt i");
        // An effect is a second tree after it.
        ui.Press("ctrl+shift+e");
        ui.Expect("Effect on Track 1");
        LetItConnect();
        ui.Press("tab");
        Assert.StartsWith("Effect tree view ", ui.Spoken().Single());
    }

    /// <summary>Two tracks that are the same instrument, the whole way:
    /// CalmDAW, two CalmSynths, and the controller. A value nudged in the
    /// tree of one is nudged in the other's patch by the same request
    /// sent to both, well before the half second after which a patch
    /// found different would be given whole. Passes having done nothing
    /// where the library or the plugin has not been built.</summary>
    [Fact]
    public void AChangeInOneTreeIsMadeInThePatchThatIsTheSame()
    {
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "calmdaw.dll"))
            || !File.Exists(Path.Combine(AppContext.BaseDirectory, "clap", "CalmSynth.clap")))
            return;
        CalmDawEngine? engine = null;
        using var ui = new ShellTestUi(MusicEditorProgram.Create(_ => engine = new CalmDawEngine(48000.0), asks: false));
        ui.Spawn(MusicEditorProgram.ProgramName);
        void Let(int ticks)
        {
            for (var i = 0; i < ticks; i++)
            {
                Thread.Sleep(20);
                ui.Wait(25);
            }
        }
        Let(100);
        Keys(ui, "ctrl+t", "end", "enter");
        Let(100);
        var strips = Enumerable.Range(1, 8).Where(s => engine!.PluginState(s, false) is not null).ToList();
        Assert.Equal(2, strips.Count);
        string Patch(int strip) => Mixer.Patch(engine!.PluginState(strip, false));
        var before = Patch(strips[0]);
        Assert.Equal(before, Patch(strips[1]));
        // The new track's tree: into it until Control+Up changes something.
        ui.Press("alt+i");
        Assert.StartsWith("Instrument tree view ", ui.Spoken().Last());
        var changed = false;
        var heard = new List<string>();
        for (var line = 0; line < 40 && !changed; line++)
        {
            // Right opens a line and then goes into it; down is the next line.
            ui.Press(line % 3 == 2 ? "down" : "right");
            heard.AddRange(ui.Spoken());
            ui.Press("ctrl+up");
            Let(10);
            heard.AddRange(ui.Spoken());
            changed = Patch(strips[1]) != before;
        }
        Assert.True(changed, "no line of the tree could be nudged: " + string.Join(" | ", heard));
        Let(2);
        Assert.Equal(Patch(strips[1]), Patch(strips[0]));
    }

    /// <summary>A track given another instrument, the whole way: what the
    /// new one is asked is asked as soon as it has connected, where it
    /// once waited a second and a half to be sure the old one had gone,
    /// and the tree shown is the new instrument's, where it was once the
    /// old one's and went with it. Passes having done nothing where the
    /// library or the plugin has not been built.</summary>
    [Fact]
    public void AnInstrumentPutInPlaceOfAnotherIsAskedAndShownAtOnce()
    {
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "calmdaw.dll"))
            || !File.Exists(Path.Combine(AppContext.BaseDirectory, "clap", "CalmSynth.clap")))
            return;
        CalmDawEngine? engine = null;
        using var ui = new ShellTestUi(MusicEditorProgram.Create(_ => engine = new CalmDawEngine(48000.0), asks: false));
        ui.Spawn(MusicEditorProgram.ProgramName);
        void Let(int ticks)
        {
            for (var i = 0; i < ticks; i++)
            {
                Thread.Sleep(20);
                ui.Wait(25);
            }
        }
        Let(100);
        var strip = Enumerable.Range(1, 8).First(s => engine!.PluginState(s, false) is not null);
        Assert.False(Mixer.MonoState(engine!.PluginState(strip, false)));
        Keys(ui, "ctrl+i", "m");
        ui.Expect("Monosynth, loads your own CalmSynth initialize preset and sets polyphony to mono with glide");
        ui.Press("enter");
        // A second of the app's time, under the second and a half it used to wait.
        Let(40);
        Assert.True(Mixer.MonoState(engine.PluginState(strip, false)));
        ui.Spoken();
        ui.Press("alt+i");
        Assert.StartsWith("Instrument tree view ", ui.Spoken().Single());
    }

    /// <summary>The instrument every track starts with, in the real
    /// plugin: the patch built in loads, plays the score to a file, and
    /// counts as untouched. Passes having done nothing where the
    /// library or the plugin has not been built.</summary>
    [Fact]
    public void TheInstrumentEveryTrackStartsWithPlaysInCalmSynth()
    {
        var plugin = Path.Combine(AppContext.BaseDirectory, "clap", "CalmSynth.clap");
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "calmdaw.dll")) || !File.Exists(plugin))
            return;
        var score = Score.New();
        score.Place(score.Tracks[0], new Pos(0, Fraction.Zero), new Fraction(1, 2), new[] { new Pitch(0, 0, 4), new Pitch(4, 0, 4) });
        using var engine = new CalmDawEngine(48000.0);
        var mixer = new Mixer(engine, () => plugin);
        mixer.Reconcile(score);
        Assert.Empty(mixer.Problems);
        var playback = new Playback(engine, () => 0);
        playback.Sync(score, mixer.StripOfPart);
        var path = Path.Combine(_folder, "saw.wav");
        Assert.Null(engine.Bounce(path, 0, playback.Performance.Length, 1));
        var bytes = File.ReadAllBytes(path);
        var samples = new float[(bytes.Length - 44) / 4];
        Buffer.BlockCopy(bytes, 44, samples, 0, samples.Length * 4);
        // Two notes of the saw patch: well above silence, well under full scale.
        Assert.InRange(samples.Take(48_000 * 2).Max(Math.Abs), 0.03f, 0.9f);
        Assert.True(samples.Skip(samples.Length - 9_600).Max(Math.Abs) < 0.01f, "died away by the end");
        // Nobody has changed its patch, so there is nothing of it to keep.
        Assert.False(mixer.HasSomethingToKeep(score));
        Assert.Empty(mixer.Save(score));
        // Its filter's cutoff is a parameter the plugin shows its host, worded in hertz,
        // and a lane of it is played without complaint.
        var strip = mixer.StripOfPart(0)!.Value;
        var cutoff = engine.FindParam(strip, effect: false, "filter cutoff");
        Assert.NotNull(cutoff);
        var worded = engine.ParamText(strip, false, cutoff.Value.Id, 0.5)!;
        Assert.EndsWith("Hz", worded);
        Assert.Equal(0.5, engine.ParseParam(strip, false, cutoff.Value.Id, worded)!.Value, 3);
        mixer.Setting(StripRef.Part(0)).Lanes.Add(new LaneSetting
        {
            Target = LaneSetting.Instrument, Name = "filter cutoff",
            Points = { new LanePoint { Bar = 0, Value = 0.0 }, new LanePoint { Bar = 0, Num = 1, Den = 2, Value = 0.3 } },
        });
        mixer.SyncLanes(playback.Performance, score);
        Assert.Null(engine.Bounce(Path.Combine(_folder, "swept.wav"), 0, playback.Performance.Length, 1));
        mixer.Setting(StripRef.Part(0)).Lanes.Clear();
        mixer.SyncLanes(playback.Performance, score);
    }
}
