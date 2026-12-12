using System.Diagnostics;
using System.Text.Json.Serialization;
using Lightspeed.Core;
using Lightspeed.Files;
using Srui;
using EmbeddedController = Lightspeed.CalmSynth.EmbeddedController;

// The loader reads this one attribute rather than scanning every type.
[assembly: ProgramAssembly(typeof(Lightspeed.MusicEditor.MusicEditorEntry))]

namespace Lightspeed.MusicEditor;

/// <summary>Music Editor - notation written by ear: a track list and a
/// timeline, MusicXML files, sound through CalmDAW, print through MuseScore.</summary>
public sealed class MusicEditorEntry : IProgramEntry
{
    /// <inheritdoc/>
    public IEnumerable<ProgramDefinition> Programs(ProgramServices services) =>
        new[] { MusicEditorProgram.Create(index: services.Index) };
}

public static class MusicEditorProgram
{
    public const string ProgramName = "Music Editor";
    public const string Extension = "mxl";
    public const string PlainExtension = "musicxml";

    /// <summary>The registration. Tests call this directly and hand the
    /// result to <c>ShellTestUi</c>.</summary>
    /// <param name="engine">What makes the sound; CalmDAW when null, and
    /// silence where CalmDAW cannot be loaded.</param>
    /// <param name="index">The shell's index, which the file dialogs
    /// browse; without it there is no Open or Save As.</param>
    /// <param name="render">Turns a MusicXML file into the file named,
    /// returning null or why it could not; MuseScore when null.</param>
    /// <param name="asks">Whether a new project asks what its first
    /// track is; a test that is about something else says no.</param>
    /// <param name="audio">Says which sound file Insert Audio puts in,
    /// or null for none; the file dialog when null.</param>
    public static ProgramDefinition Create(Func<SruiApp, IEngine>? engine = null, FileIndexService? index = null,
        Func<string, string, string, string?>? render = null, bool asks = true, Func<string?>? audio = null) => new()
    {
        Name = ProgramName,
        Tagline = "Write music in notation by ear",
        SettingsKey = "musiceditor",
        Capabilities = new Capability[]
        {
            new Capability.OpensFiles(Extension, PlainExtension),
            new Capability.DeclaresSettings(DeclareSettings),
        },
        Build = context => _ = new Instance(context, engine ?? StartEngine, index, render ?? MuseScore.Render, asks, audio),
    };

    /// <summary>CalmDAW, or silence with the reason kept to be said.</summary>
    private static IEngine StartEngine(SruiApp app)
    {
        try
        {
            return new CalmDawEngine(app);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException
                                      or InvalidOperationException or Srui.Audio.AudioException)
        {
            return new SilentEngine { Why = e.Message };
        }
    }

    /// <summary>The setting's choices in the order they are listed, which
    /// is not the order they were added in.</summary>
    private static readonly ChordNaming[] ChordChoices =
    {
        ChordNaming.Notes, ChordNaming.Jazz, ChordNaming.JazzShort, ChordNaming.Classical, ChordNaming.ClassicalShort,
        ChordNaming.Off,
    };

    private static IReadOnlyList<SettingDescriptor> DeclareSettings(Shell shell)
    {
        var s = shell.Settings.Get("musiceditor", MusicEditorJsonContext.Default.MusicEditorSettings);
        return new SettingDescriptor[]
        {
            new SettingDescriptor.Choice(
                "Note value names",
                "Whether a note is a quarter or a crotchet.",
                Options: () => new[] { "Whole, half, quarter", "Semibreve, minim, crotchet" },
                Get: () => s.BritishNames ? 1 : 0,
                Set: i =>
                {
                    s.BritishNames = i == 1;
                    return null;
                })
            {
                Keywords = new[] { "music", "crotchet", "quaver", "quarter", "names", "british", "american" },
            },
            new SettingDescriptor.Choice(
                "What is said of notes",
                "Whether notes are named one by one, a chord by its name as jazz or classical players say it, in full or shortened, or only lengths are said and the notes are heard.",
                Options: () => new[]
                {
                    "Note names", "Chord names, jazz", "Chord names, jazz, short", "Chord names, classical",
                    "Chord names, classical, short", "Lengths only",
                },
                Get: () => Math.Max(0, Array.IndexOf(ChordChoices, (ChordNaming)s.ChordNames)),
                Set: i =>
                {
                    s.ChordNames = (int)ChordChoices[Math.Clamp(i, 0, ChordChoices.Length - 1)];
                    return null;
                })
            {
                Keywords = new[] { "music", "chord", "jazz", "classical", "names", "inversion", "slash" },
            },
            new SettingDescriptor.Toggle(
                "Play notes as the cursor moves",
                "Landing on a note or chord in the timeline sounds it.",
                Get: () => s.SoundMoves,
                Set: v =>
                {
                    s.SoundMoves = v;
                    return null;
                })
            {
                Keywords = new[] { "music", "audition", "sound", "cursor" },
            },
            new SettingDescriptor.Text(
                "MuseScore program",
                "The MuseScore 4 program that prints scores. Blank looks in the usual place.",
                Get: () => s.MuseScorePath,
                Set: v =>
                {
                    s.MuseScorePath = v.Trim();
                    return null;
                })
            {
                Keywords = new[] { "music", "musescore", "print", "pdf" },
            },
            new SettingDescriptor.Text(
                "MIDI keyboard",
                "The name of the MIDI input to play and record from. Blank takes the first there is.",
                Get: () => s.MidiInput,
                Set: v =>
                {
                    s.MidiInput = v.Trim();
                    return null;
                })
            {
                Keywords = new[] { "music", "midi", "keyboard", "record", "input" },
            },
            new SettingDescriptor.Text(
                "CalmSynth plugin",
                "The CalmSynth.clap file instruments and effects are made from. Blank looks where CalmSynth puts it.",
                Get: () => s.PluginPath,
                Set: v =>
                {
                    s.PluginPath = v.Trim().Trim('"');
                    return null;
                })
            {
                Keywords = new[] { "music", "calmsynth", "clap", "plugin", "instrument", "effect" },
            },
        };
    }

    private static readonly string[] MajorKeyNames =
        { "C Flat", "G Flat", "D Flat", "A Flat", "E Flat", "B Flat", "F", "C", "G", "D", "A", "E", "B", "F Sharp", "C Sharp" };

    private static readonly string[] MinorKeyNames =
        { "A Flat", "E Flat", "B Flat", "F", "C", "G", "D", "A", "E", "B", "F Sharp", "C Sharp", "G Sharp", "D Sharp", "A Sharp" };

    private static readonly (int Beats, int Unit)[] CommonTimes =
        { (4, 4), (3, 4), (2, 4), (2, 2), (6, 8), (9, 8), (12, 8), (5, 4), (3, 8) };

    /// <summary>One running instance: one score.</summary>
    private sealed class Instance
    {
        private readonly ProgramContext _context;
        private readonly SruiApp _app;
        private readonly MusicEditorSettings _settings;
        private readonly FileDialogs? _dialogs;
        private readonly Func<string, string, string, string?> _render;
        private readonly Session _session = new();
        private readonly IEngine _engine;
        private readonly Mixer _mixer;
        private readonly Playback _playback;
        /// <summary>The window's timeline, and the one the Keyboard dialog
        /// has while it is open, which is then the timeline: a widget
        /// stays where it was made, so the dialog has one of its own on
        /// the same session, with the window's grid, given back as it
        /// closes.</summary>
        private readonly TimelineView _windowTimeline;
        private TimelineView? _dialogTimeline;
        private TimelineView _timeline => _dialogTimeline ?? _windowTimeline;
        private readonly ListBox _tracks;
        private readonly ListBox _sections;
        private readonly ListBox _audio;
        private readonly Group _treeSlot;
        private readonly Func<string?>? _pickAudio;
        private string? _path;
        private long _savedVersion;
        private long _savedMix;
        private long _syncedVersion = -1;
        private int _liveStrip = -1;
        private bool _recording;
        private Pos _recordFrom;
        private double _recordFromBeat;
        private readonly List<KeyEvent> _take = new();
        private Task<string?>? _bouncing;
        private string _bouncingName = "";
        private Task<string?>? _rendering;
        private string _renderingName = "";

        private readonly bool _asks;

        public Instance(ProgramContext context, Func<SruiApp, IEngine> engine, FileIndexService? index,
            Func<string, string, string, string?> render, bool asks = true, Func<string?>? audio = null)
        {
            _asks = asks;
            _pickAudio = audio;
            _context = context;
            _app = context.App;
            _engine = engine(_app);
            _render = render;
            _settings = context.Settings(MusicEditorJsonContext.Default.MusicEditorSettings);
            _dialogs = index is null ? null : new FileDialogs(_app, index, context.Shell.Bindings);
            // The plugin is the one that travels with the controller built
            // in, so the two are one build; else where CalmSynth installs it.
            _mixer = new Mixer(_engine, () => _settings.PluginPath.Length > 0 ? _settings.PluginPath
                : EmbeddedController.PluginPath ?? Mixer.UsualPluginPath);
            // The mix is undone with the score: each step of undo keeps the
            // mix as it was, and puts it back with the score it was kept with.
            _session.Keep = () => _mixer.Mix.Clone();
            _session.PutBack = kept =>
            {
                if (kept is Mix mix)
                    _mixer.Restore(mix, _session.Score);
                _mixerShows?.Invoke();
            };
            _tagPrefix = $"musiceditor{Environment.ProcessId:x}-{Interlocked.Increment(ref _instancesMade)}";
            // The controller is built in only where there is a real engine
            // for its instances to live in.
            if (_engine is CalmDawEngine)
            {
                var socket = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "CalmSynth", $"{_tagPrefix}.sock");
                _controller = new EmbeddedController(context, index, socket, "musiceditor-calmsynth");
                _mixer.BeforeLoad = (strip, effect) => _controller.Expect(Tag(strip, effect));
            }
            _playback = new Playback(_engine, () => _app.PreciseNow.TotalMilliseconds) {
                Metronome = (MetronomeMode)Math.Clamp(_settings.MetronomeMode, 0, 2),
                ClickDivisions = _settings.MetronomeDivisions,
            };
            _engine.SetClickGain(Mixer.Gain(_settings.MetronomeDb));
            _session.Names = _settings.BritishNames ? Names.British : Names.American;
            _session.Chords = (ChordNaming)Math.Clamp(_settings.ChordNames, 0, 5);
            _savedVersion = _session.Version;

            _bindings = context.Shell.Bindings;
            _windowTimeline = MakeTimeline(_app);
            _tracks = new ListBox(_app, "Tracks", TrackNames());
            _tracks.Changed += () =>
            {
                if (_syncingTracks || _tracks.SelectedIndex < 0)
                    return;
                // A bus or the master is chosen for the mixer's sake, and
                // leaves the timeline on its track.
                _listStrip = RowStrip(_tracks.SelectedIndex);
                // On a bus or the master there is no timeline: it is a track's.
                _windowTimeline.Hidden = _listStrip is not null;
                if (_listStrip is not null || _tracks.SelectedIndex == _session.TrackIndex)
                    return;
                _session.TrackIndex = _tracks.SelectedIndex;
                _timeline.Reset();
            };
            // Delete in the list deletes the track or bus it is on, as the
            // Delete Track command does.
            _tracks.BindKey(KeyCombo.Plain(Key.Delete), KeyPhase.Press, DeleteTrack);
            // W in the list too, ahead of the list's finding a row by its letter.
            _tracks.BindKey(KeyCombo.Plain(Key.Char('w')), KeyPhase.Press, () => _timeline.ToStart());
            // The timelines: the piece's own, then each section's. It is
            // there once there is a section.
            _sections = new ListBox(_app, "Sections", SectionNames()) { Hidden = true };
            _sections.Changed += () =>
            {
                if (_syncingTracks || _sections.SelectedIndex < 0)
                    return;
                var chosen = _sections.SelectedIndex == 0 ? (int?)null : _session.Root.Sections[_sections.SelectedIndex - 1].Id;
                if (chosen == _session.Scope)
                    return;
                if (chosen is { } id)
                    _session.EnterSection(id, from: null);
                else
                    _session.EnterPiece();
                _timeline.Reset();
            };
            _sections.BindKey(KeyCombo.Plain(Key.Delete), KeyPhase.Press, DeleteSection);
            // Where the patch trees and their lane go in the window: before the
            // audio list, which was before them (Rory, 12 December 2026). It has
            // no name, so it is structure only and nothing is said of it.
            _treeSlot = new Group(_app, null);
            // Every audio item of the project, there once there is one:
            // Enter opens the one it is on in the audio editor.
            // Enter is the list's own activating of its row, and is used up by
            // it: bound as a key it was Enter again in the editor it opened, which
            // took it for a statement to put in (Rory, 11 December 2026).
            _audio = new ListBox(_app, "Audio", AudioNames(), activateItems: true) { Hidden = true };
            _audio.Activated += () =>
            {
                if (_audio.SelectedIndex >= 0 && _audio.SelectedIndex < _audioRows.Count)
                    OpenAudioRow(_audioRows[_audio.SelectedIndex]);
            };
            // Sound files the engine does not read are read by SRUI, as CalmSynth's sampler has them.
            _mixer.Decode = path =>
            {
                try
                {
                    var decoded = Srui.Audio.Sound.Decode(path);
                    return (decoded.Samples, decoded.Channels, decoded.SampleRate);
                }
                catch (Exception e) when (e is Srui.Audio.AudioException or IOException or DllNotFoundException
                                              or EntryPointNotFoundException or UnauthorizedAccessException)
                {
                    return null;
                }
            };
            _audio.BindKey(KeyCombo.Plain(Key.Delete), KeyPhase.Press, DeleteAudio);
            _audio.AddShortcut(KeyCombo.WithAlt(Key.Char('a')));
            // The three places of the window, by SRUI's shortcuts, which
            // each reads as its widget's own (Rory, 10 December 2026).
            _tracks.AddShortcut(KeyCombo.WithAlt(Key.Char('t')));
            _sections.AddShortcut(KeyCombo.WithAlt(Key.Char('s')));
            _windowTimeline.AddShortcut(KeyCombo.WithAlt(Key.Char('l')));
            _windowTimeline.Focus();

            _app.StartTicker(5).Tick += Pulse;
            context.Hosted.Closed += () =>
            {
                _playback.Stop();
                _engine.Dispose();
            };
            // The keyboard is one program's at a time; whichever score was
            // opened first has it until it closes.
            context.Hosted.Activated += OpenKeyboard;
            OpenKeyboard();
            Sync();
            context.CloseGuard = OnCloseRequested;
            BuildCommands();
            if (context.Argument is { Length: > 0 } path)
                Load(path);
            else if (_asks)
                _app.Post(() => AskInstrument(InstrumentFor.NewProject));
            UpdateTaskName();
        }

        private readonly CommandBindings? _bindings;

        private TimelineView MakeTimeline(IWidgetContainer parent) =>
            new(parent, _session, _bindings)
            {
                Sound = pitches => Audition(pitches),
                SoundSlide = pitches => Audition(pitches, slide: true),
                SoundElement = (bar, element, only) =>
                {
                    if (_session.Version + _session.View != _syncedVersion)
                        Sync();
                    _playback.Follow(_session.Score, _session.Pos);
                    if (_mixer.StripOfPart(_session.Track.Part) is { } strip)
                        _playback.Audition(Playback.Hearing(_session.Score, _session.Track, bar, element, only), strip);
                },
                SkipsSilence = _settings.SkipSilence,
                SilenceTurned = skips => _settings.SkipSilence = skips,
                SoundsMoves = () => _settings.SoundMoves,
                TogglePlay = () => TogglePlay(fromStart: false),
                Playhead = () => _playback.Playhead(_session.Score),
                Jump = AskJump,
                AskGrid = AskGrid,
                AskReading = AskReading,
                AskHumanize = AskHumanize,
                AskQuantize = AskQuantize,
                Mono = () => _mixer.Mono(_session.Track.Part),
                MonoOf = part => _mixer.Mono(part),
                ScoreChanged = OnScoreChanged,
                AskSection = AskSection,
                AskTimes = AskTimes,
            };

        // -- CalmSynth's trees --

        private static int _instancesMade;
        private readonly string _tagPrefix;
        private readonly EmbeddedController? _controller;

        /// <summary>The dialog the trees are in while one that shows them
        /// is open, and the strip they are then of.</summary>
        private IWidgetContainer? _treeHome;
        private StripRef? _treeStrip;

        /// <summary>The strip whose trees are shown in the window: the one
        /// last chosen from the timeline or the track list, so that going
        /// into a tree does not change whose it is.</summary>
        private IWidgetContainer? _treesIn;
        private readonly List<string> _treesShown = new();

        /// <summary>Which connection each tree shown is of: another has the
        /// tag once its strip has been given another instrument, and the
        /// tree shown went with the instance it was of.</summary>
        private readonly Dictionary<string, int?> _treeConnection = new();
        private readonly Dictionary<string, Widget> _treeWidgets = new();

        /// <summary>Which strip's plugin each tree shown is of, and the
        /// tree the player was last in: the automation lane beside the
        /// trees is of the parameter that tree's cursor is on.</summary>
        private readonly Dictionary<string, (StripRef Strip, bool Effect)> _treeOf = new();
        private string? _lastTree;
        private EnvelopeView? _envelope;

        /// <summary>What an instance of CalmSynth on a strip calls itself
        /// to the controller built in, which is how its tree is found.</summary>
        private string Tag(StripRef strip, bool effect) => $"{_tagPrefix}-{strip.Kind}{strip.Id}-{(effect ? "e" : "i")}";

        /// <summary>Keeps the patch trees shown those of the strip the
        /// user is on: its instrument's, then its effect's, each once its
        /// instance has connected, a Tab on from the track list; or in the
        /// dialog that has them while it is open. A tree that stays is not
        /// touched, so the cursor in it stays where it is.</summary>
        private void PlaceTrees()
        {
            if (_controller is null)
                return;
            var strip = Target();
            var home = _treeHome ?? (IWidgetContainer)_treeSlot;
            var wanted = new List<(string Tag, string Name)>();
            // A strip that has gone, as a bus deleted, has no trees.
            if (_mixer.StripOf(strip) is not null)
            {
                var setting = _mixer.Setting(strip);
                if (strip.IsPart)
                    wanted.Add((Tag(strip, false), "Instrument"));
                if (setting.Effect is not null)
                    wanted.Add((Tag(strip, true), "Effect"));
                foreach (var (tag, name) in wanted)
                    _treeOf[tag] = (strip, name == "Effect");
                wanted.RemoveAll(w => !_controller.Has(w.Tag));
            }
            // A tree of an instance that another has taken the place of is shown again, as
            // the new one's (Rory, 11 December 2026: "sometimes the instrument panel doesn't
            // show up until I switch back and forth between tracks").
            _treesShown.RemoveAll(t => _treeConnection.GetValueOrDefault(t) != _controller.Connection(t));
            foreach (var gone in _treesShown.Where(t => wanted.All(w => w.Tag != t)).ToList())
            {
                _controller.Hide(gone);
                _treesShown.Remove(gone);
            }
            // Somewhere new: every tree is made there, each from where it was.
            if (!ReferenceEquals(home, _treesIn))
            {
                if (_treeHome is null && _app.HasOpenDialog)
                    return;
                _treesShown.Clear();
                _treesIn = home;
            }
            // A widget made in the window while a dialog is open is made in
            // the dialog's layer, and goes when it closes: the window's trees
            // wait until there is none.
            if (_treeHome is null && _app.HasOpenDialog)
                return;
            var shown = false;
            foreach (var (tag, name) in wanted.Where(w => !_treesShown.Contains(w.Tag)))
                if (_controller.Show(tag, home, name) is { } tree)
                {
                    _treeWidgets[tag] = tree;
                    _treesShown.Add(tag);
                    _treeConnection[tag] = _controller.Connection(tag);
                    // Alt+I is the Instrument tree's own, read with it, as
                    // the lists' and the timeline's are (Rory, 10 December
                    // 2026). A tree shown again is the widget it was.
                    tree.ClearShortcuts();
                    if (name == "Instrument")
                        tree.AddShortcut(KeyCombo.WithAlt(Key.Char('i')));
                    shown = true;
                }
            foreach (var tag in _treesShown)
                if (_controller.Focused(tag))
                    _lastTree = tag;
            if (_lastTree is null || !_treesShown.Contains(_lastTree))
                _lastTree = _treesShown.FirstOrDefault();
            // The lane of what the tree's cursor is on is a Tab on from the
            // trees, in the window, and there only while that line is one
            // that can be automated: made again after the trees whenever
            // one of them is, so that it stays after them. One the player
            // is in is left until they leave it.
            var automatable = _treeHome is null && _treesShown.Count > 0 && ParameterLane() is not null;
            if (!automatable && _envelope is { IsFocused: false })
            {
                _envelope.Remove();
                _envelope = null;
            }
            else if (automatable && (shown || _envelope is null) && !_app.HasOpenDialog)
            {
                _envelope?.Remove();
                _envelope = new EnvelopeView(_treeSlot, _session, _timeline, ParameterLane);
            }
        }

        // -- Audio --

        /// <summary>A row of the audio list: an audio item, by its
        /// number, or a sample of a track's sampler that has no item yet,
        /// which Enter makes one for.</summary>
        private readonly record struct AudioRow(int? Id, int Part, uint Module, string Name, string? Path);

        private List<AudioRow> _audioRows = new();
        private AudioView? _audioView;

        /// <summary>The samples of the tracks' samplers, as CalmSynth's
        /// controller last had them, looked at twice a second.</summary>
        private List<AudioRow> _samplerRows = new();
        private int _sinceSamplers;

        /// <summary>The first track of a part, which the part is named by.</summary>
        private string PartName(int part) =>
            _session.Root.Tracks.FirstOrDefault(t => t.Part == part) is { } track
                ? track.PartName.Length > 0 ? track.PartName : track.Name : "no track";

        /// <summary>The list's rows: every audio item of the mix, then
        /// each sample of a track's sampler that is not yet one.</summary>
        private List<AudioRow> AudioRows()
        {
            var rows = _mixer.Audio().Select(a => new AudioRow(a.Audio.Id, a.Part, (uint)(a.Audio.Module ?? 0), a.Audio.Name, a.Audio.File)).ToList();
            rows.AddRange(_samplerRows.Where(s => !_mixer.Audio().Any(a => a.Part == s.Part && a.Audio.Module == (int)s.Module)));
            return rows;
        }

        /// <summary>A row as it is read: "kick, Drums, bar 3", for one in
        /// a section's timeline the section after it, and for a
        /// sampler's sample "kick, Drums, sample".</summary>
        private string AudioName(AudioRow row)
        {
            if (row.Id is not { } id || AudioOf(id)?.Audio is not { } audio || audio.Module is not null)
                return $"{row.Name}, {PartName(row.Part)}, sample";
            return $"{audio.Name}, {PartName(row.Part)}, bar {audio.Bar + 1}"
                + (audio.Section != 0 && _session.Root.Find(audio.Section) is { } section ? $", in {section.Name}" : "");
        }

        private List<string> AudioNames() => AudioRows().Select(AudioName).ToList();

        /// <summary>Keeps the audio list that of the mix and the tracks'
        /// samplers, and on the row it was on, found again by which it is.</summary>
        private void SyncAudioList()
        {
            if (_controller is not null && ++_sinceSamplers >= 100)
            {
                _sinceSamplers = 0;
                _samplerRows = _session.Root.Tracks.Select(t => t.Part).Distinct()
                    .SelectMany(part => _controller.SamplerSamples(Tag(StripRef.Part(part), false))
                        .Where(s => s.Path is not null && File.Exists(s.Path))
                        .Select(s => new AudioRow(null, part, s.Module, Path.GetFileNameWithoutExtension(s.Name), s.Path)))
                    .ToList();
                // Another sample opened in a sampler is the one its statements are then of
                // (Rory, 12 December 2026): the item is the sampler's, whatever it plays.
                foreach (var (part, audio) in _mixer.Audio().Where(a => a.Audio.Module is not null).ToList())
                    if (_samplerRows.FirstOrDefault(r => r.Part == part && r.Module == (uint)audio.Module!.Value) is { Path: { } path } row
                        && !string.Equals(path, audio.File, StringComparison.OrdinalIgnoreCase))
                    {
                        (audio.File, audio.Name, audio.Kept) = (path, row.Name, "");
                        _mixer.Touch();
                    }
            }
            var rows = AudioRows();
            var names = rows.Select(AudioName).ToList();
            if (_audio.Hidden != (names.Count == 0))
                _audio.Hidden = names.Count == 0;
            if (names.SequenceEqual(_audio.Items.Select(i => i.Value ?? "")) && rows.SequenceEqual(_audioRows))
                return;
            var on = _audio.SelectedIndex >= 0 && _audio.SelectedIndex < _audioRows.Count ? _audioRows[_audio.SelectedIndex] : default;
            _audioRows = rows;
            _audio.SetItems(names);
            if (names.Count > 0)
                _audio.SelectedIndex = Math.Max(0, rows.FindIndex(r => r.Part == on.Part && r.Module == on.Module && (r.Id == on.Id || r.Id is null || on.Id is null)));
        }

        /// <summary>Enter in the audio list: the editor on the row's item,
        /// made first for a sampler's sample that has none: its
        /// statements are then kept in seconds, whatever the tempo.</summary>
        private void OpenAudioRow(AudioRow row)
        {
            if (row.Id is { } id)
            {
                OpenAudio(id);
                return;
            }
            if (row.Path is null)
                return;
            var audio = new AudioSetting
            {
                Id = _mixer.NextAudio(), Name = row.Name, File = row.Path, Module = (int)row.Module, Synced = false,
            };
            audio.Ensure();
            if (_mixer.Seconds(audio) is null)
            {
                _app.Announce(_mixer.Problems.LastOrDefault() ?? $"Couldn't read {row.Name}");
                _mixer.Problems.Clear();
                return;
            }
            _session.Remember("edit sample", aside: true);
            _mixer.Setting(StripRef.Part(row.Part)).Audio.Add(audio);
            AudioChanged();
            OpenAudio(audio.Id);
        }

        /// <summary>What each sampler's sample was last given to its
        /// sampler as, and by which connection: it is given again when
        /// its statements change, and to an instance that has taken the
        /// place of the one it was given to.</summary>
        private readonly Dictionary<int, (string Key, int Part, uint Module, string File, bool Edited)> _samplesSent = new();

        /// <summary>Gives each sampler the audio its sample's statements
        /// make, in place of what it is playing, with no note cut
        /// (CalmSynth's docs/engine/state.md, section 10): worked out by
        /// CalmDAW at the sample's own rate, and sent by CalmSynth's
        /// controller. A sample whose item has gone, or has no
        /// statements left, is given as its file has it.</summary>
        private void SyncSamples()
        {
            if (_controller is null)
                return;
            var clock = new AudioClock(_session.Root);
            bool Give(int id, int part, uint module, string file, AudioSetting? audio)
            {
                var tag = Tag(StripRef.Part(part), false);
                if (!_controller.Has(tag) || _mixer.SoundOf(file) is not { } sound)
                    return false;
                // With the tempo, a statement's seconds are where the piece's tempo has them from its start.
                double After(double seconds) => audio is { Synced: true }
                    ? clock.SecondsAt(clock.Place(true, Fraction.Zero, Math.Max(0, seconds))) : Math.Max(0, seconds);
                var statements = audio is null || audio.Plain ? new() : Mixer.Asked(audio, After);
                var key = FormattableString.Invariant($"{_controller.Connection(tag)}|{file}|")
                    + string.Join('|', statements.Select(s => FormattableString.Invariant($"{s.At:R} {s.Kind} {s.Value:R} {s.Shape} {s.From:R} {s.To:R} {s.Flags}")));
                var edited = statements.Count > 0;
                if (_samplesSent.TryGetValue(id, out var sent) && sent.Key == key)
                    return true;
                // A sample nothing has been done to is the sampler's own already.
                if (!edited && !sent.Edited)
                {
                    _samplesSent[id] = (key, part, module, file, false);
                    return true;
                }
                if (_engine.Compile(sound, statements) is not var (samples, rate)
                    || !_controller.SupplyPlaying(tag, module, file, new Srui.Audio.DecodedAudio(samples, 2, (int)Math.Round(rate))))
                    return false;
                _samplesSent[id] = (key, part, module, file, edited);
                return true;
            }
            var items = _mixer.Audio().Where(a => a.Audio.Module is not null).ToList();
            foreach (var (part, audio) in items)
                Give(audio.Id, part, (uint)audio.Module!.Value, audio.File, audio);
            foreach (var (id, sent) in _samplesSent.Where(s => items.All(i => i.Audio.Id != s.Key)).ToList())
                if (!sent.Edited || Give(id, sent.Part, sent.Module, sent.File, null))
                    _samplesSent.Remove(id);
        }

        private (int Part, AudioSetting Audio)? AudioOf(int id) =>
            _mixer.Audio().Where(a => a.Audio.Id == id).Select(a => ((int, AudioSetting)?)a).FirstOrDefault();

        /// <summary>The audio changed: the engine works out again what
        /// has, and the mix is something to save.</summary>
        private void AudioChanged()
        {
            _mixer.SyncAudio(_playback.Performance, _session.Score);
            _mixer.Touch();
            SyncAudioList();
            UpdateTaskName();
        }

        private static string Seconds(double seconds) => seconds >= 60
            ? $"{(int)(seconds / 60)} min {Math.Round(seconds % 60)} s"
            : $"{seconds.ToString(seconds < 10 ? "0.##" : "0.#", System.Globalization.CultureInfo.InvariantCulture)} s";

        /// <summary>Insert Audio: a sound file on the current track, from
        /// where the cursor is. It is heard with the track's instrument,
        /// through its effect and fader.</summary>
        private void InsertAudio()
        {
            var (part, pos, scope) = (_session.Track.Part, _session.Pos, _session.Scope ?? 0);
            void Add(string? picked)
            {
                if (picked is null)
                    return;
                _settings.LastAudioFolder = Path.GetDirectoryName(picked) ?? "";
                var audio = new AudioSetting
                {
                    Id = _mixer.NextAudio(), Name = Path.GetFileNameWithoutExtension(picked), File = picked,
                    Bar = pos.Bar, Num = pos.Offset.Num, Den = pos.Offset.Den, Section = scope,
                };
                audio.Ensure();
                if (_mixer.Seconds(audio) is not { } seconds)
                {
                    _app.Announce(_mixer.Problems.LastOrDefault() ?? $"Couldn't read {Path.GetFileName(picked)}");
                    _mixer.Problems.Clear();
                    return;
                }
                _session.Remember("insert audio", aside: true);
                _mixer.Setting(StripRef.Part(part)).Audio.Add(audio);
                AudioChanged();
                _app.Announce($"{audio.Name}, {Seconds(seconds)}");
            }
            if (_pickAudio is not null)
                Add(_pickAudio());
            else
                _dialogs?.PushOpenFile(FileDialogs.StartFolder(_settings.LastAudioFolder, StartFolder()), Add);
        }

        /// <summary>Delete in the audio list: the item it is on goes,
        /// with its statements; its file is left alone.</summary>
        private void DeleteAudio()
        {
            if (_audio.SelectedIndex < 0 || _audio.SelectedIndex >= _audioRows.Count
                || _audioRows[_audio.SelectedIndex].Id is not { } row || AudioOf(row) is not var (part, audio))
                return;
            _session.Remember("delete audio", aside: true);
            _mixer.Setting(StripRef.Part(part)).Audio.RemoveAll(a => a.Id == audio.Id);
            AudioChanged();
            _app.Announce($"Deleted {audio.Name}");
        }

        /// <summary>The audio editor, on one item: its statements as a
        /// widget, and a button that keeps what they make as a file of its
        /// own. The cursor goes to where the audio starts, in its own
        /// timeline and on its own track. Escape closes it.</summary>
        private void OpenAudio(int id)
        {
            if (AudioOf(id) is not var (part, audio))
                return;
            if (audio.Section != (_session.Scope ?? 0))
            {
                if (audio.Section != 0 && _session.Root.Find(audio.Section) is not null)
                    _session.EnterSection(audio.Section, from: null);
                else
                    _session.EnterPiece();
                SyncTracks();
            }
            if (_session.Track.Part != part && _session.Score.Tracks.FindIndex(t => t.Part == part) is >= 0 and var track)
            {
                _session.TrackIndex = track;
                SyncTracks();
            }
            // A sampler's sample is in no timeline: the cursor is a ruler from the piece's start.
            _session.Pos = audio.Module is null ? new Pos(Math.Min(audio.Bar, _session.Score.Bars.Count), audio.Offset)
                : new Pos(0, Fraction.Zero);
            _timeline.CursorMoved();
            var dialog = _app.OpenDialog();
            _editing = id;
            var view = new AudioView(dialog, _session, _timeline, new AudioBinding
            {
                Audio = () => AudioOf(id)?.Audio,
                Place = seconds => AudioPlace(id, seconds),
                Seconds = at => AudioSeconds(id, at),
                Heard = seconds => AudioHeard(id, seconds),
                Unheard = heard => AudioOf(id)?.Audio is { } now
                    ? new AudioClock(_session.Score).Seconds(now.Synced, AudioStart(now), new AudioClock(_session.Score).Place(false, AudioStart(now), heard)) : heard,
                InTimeline = audio.Module is null,
                Turn = () => TurnAudioTime(id),
                Remember = what => _session.Remember(what, aside: true),
                Changed = AudioChanged,
                Ask = AskStatements,
                Probe = heard => AudioOf(id)?.Audio is { } now && _mixer.SoundOf(now.File) is { } sound
                    ? _engine.Probe(sound, Mixer.Asked(now, seconds => Math.Max(0, AudioHeard(id, seconds))), heard) : null,
                Outline = () => AudioOf(id)?.Audio is { } now && _mixer.SoundOf(now.File) is { } sound
                    ? _engine.Outline(sound, Mixer.Asked(now, seconds => Math.Max(0, AudioHeard(id, seconds)))) : null,
                Audition = (from, raw) => AuditionAudio(id, from, raw),
                StopAudition = _engine.StopAudition,
                Jump = AskAudioJump,
            });
            // A sample's file is its sampler's to name; what is kept as a file is a track's audio.
            if (audio.Module is null)
            {
                var keep = new Button(dialog, "Keep as a new file");
                keep.Activated += () => KeepAudio(id);
            }
            dialog.Dismissed += () =>
            {
                _audioView = null;
                _engine.StopAudition();
                // The timeline has no place past its double barline.
                _session.Beyond = false;
                if (_session.Score.Absolute(_session.Pos) > _session.Score.Absolute(new Pos(_session.Score.Bars.Count, Fraction.Zero)))
                {
                    _session.Pos = new Pos(_session.Score.Bars.Count, Fraction.Zero);
                    _timeline.CursorMoved();
                }
                dialog.Close();
            };
            _session.Beyond = true;
            _audioView = view;
            view.Focus();
            dialog.AnnounceOpened();
        }

        /// <summary>The audio item the editor is open on, by its number.</summary>
        private int _editing;

        /// <summary>Where an audio item starts, as time from the start of its timeline.</summary>
        private Fraction AudioStart(AudioSetting audio) =>
            audio.Module is null ? _session.Score.Absolute(new Pos(audio.Bar, audio.Offset)) : Fraction.Zero;

        private Fraction AudioPlace(int id, double seconds) => AudioOf(id)?.Audio is { } audio
            ? new AudioClock(_session.Score).Place(audio.Synced, AudioStart(audio), seconds) : Fraction.Zero;

        private double AudioSeconds(int id, Fraction at) => AudioOf(id)?.Audio is { } audio
            ? new AudioClock(_session.Score).Seconds(audio.Synced, AudioStart(audio), at) : 0;

        /// <summary>A statement's seconds as seconds heard from where its
        /// audio starts: themselves, but where they follow the tempo.</summary>
        private double AudioHeard(int id, double seconds)
        {
            if (AudioOf(id)?.Audio is not { } audio)
                return seconds;
            var (clock, start) = (new AudioClock(_session.Score), AudioStart(audio));
            return clock.Seconds(false, start, clock.Place(audio.Synced, start, seconds));
        }

        /// <summary>Plays an audio item alone, past the mixer, from so many
        /// seconds heard into it (Rory, 12 December 2026): as its
        /// statements make it, or with <paramref name="raw"/> its file as
        /// it is, from where in it is being read there.</summary>
        private void AuditionAudio(int id, double from, bool raw)
        {
            if (AudioOf(id)?.Audio is not { } audio || _mixer.SoundOf(audio.File) is not { } sound)
                return;
            var statements = Mixer.Asked(audio, seconds => Math.Max(0, AudioHeard(id, seconds)));
            if (raw)
            {
                if (_engine.Probe(sound, statements, from) is { } probe && double.IsFinite(probe.File))
                    from = probe.File;
                statements = new();
            }
            if (_engine.Compile(sound, statements) is not var (samples, rate))
                return;
            var skip = 2 * (long)Math.Round(from * rate);
            if (skip >= samples.Length)
            {
                _app.Announce("Nothing to play from here");
                return;
            }
            // Played from part way in, the sound comes in over 5 milliseconds and goes out
            // over as long at its end, so neither is a click.
            var heard = skip <= 0 ? samples : samples[(int)skip..];
            var fade = Math.Min((int)Math.Round(rate * 0.005), heard.Length / 4);
            for (var i = 0; i < fade; i++)
            {
                var gain = (float)i / fade;
                (heard[2 * i], heard[2 * i + 1]) = (heard[2 * i] * gain, heard[2 * i + 1] * gain);
                var end = heard.Length / 2 - 1 - i;
                (heard[2 * end], heard[2 * end + 1]) = (heard[2 * end] * gain, heard[2 * end + 1] * gain);
            }
            _engine.Audition(heard, rate);
        }

        /// <summary>T in the audio editor: the item's statements follow
        /// the tempo, or stay so many seconds in (Rory, 11 December
        /// 2026). Each stays where it is now heard; what changes is where
        /// it goes when the tempo does.</summary>
        private void TurnAudioTime(int id)
        {
            if (AudioOf(id)?.Audio is null)
                return;
            _session.Remember("audio time", aside: true);
            if (AudioOf(id)?.Audio is not { } audio)
                return;
            var (clock, start) = (new AudioClock(_session.Score), AudioStart(audio));
            double Turned(double seconds) => clock.Seconds(!audio.Synced, start, clock.Place(audio.Synced, start, seconds));
            foreach (var statement in audio.Statements)
            {
                // The file's stretch is of the file, in its own seconds, whatever the tempo.
                if (statement.Kind != AudioStatement.File)
                    (statement.From, statement.To) = (Turned(statement.From), Turned(statement.To));
                statement.Seconds = Turned(statement.Seconds);
            }
            audio.Synced = !audio.Synced;
            AudioChanged();
            _app.Announce(audio.Synced ? "Bars: statements follow the tempo" : "Seconds: statements stay where they are whatever the tempo");
        }

        /// <summary>A statement's place as it is typed in the editor that
        /// is open: a bar and a beat as in Jump, or seconds.</summary>
        private string StretchText(double seconds) => AudioOf(_editing)?.Audio is { Synced: false }
            ? Math.Round(seconds, 3).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
            : PlaceText(_session.Score.Locate(AudioPlace(_editing, seconds)));

        private double? ParseStretch(string text)
        {
            if (AudioOf(_editing)?.Audio is { Synced: false })
                return double.TryParse(text.Trim().TrimEnd('s', ' '), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var seconds) ? seconds : null;
            return ParsePlace(text) is { } pos ? AudioSeconds(_editing, _session.Score.Absolute(pos)) : null;
        }

        /// <summary>The kinds of statement in the order the list of them
        /// was last left in, which is the order those chosen together are
        /// done in.</summary>
        private readonly List<int> _statementOrder = Enumerable.Range(0, AudioStatement.Kinds.Length).ToList();

        /// <summary>A place as it is typed: "5.3", or "5" for a bar's start.</summary>
        private string PlaceText(Pos pos)
        {
            var beat = pos.Offset / _session.Score.TimeAt(Math.Min(pos.Bar, _session.Score.Bars.Count - 1)).Beat + Fraction.One;
            return beat.IsWhole ? $"{pos.Bar + 1}.{beat.Num}"
                : $"{pos.Bar + 1} {beat.ToDouble().ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)}";
        }

        /// <summary>The place typed as a bar, or a bar and a beat; null where it is neither.</summary>
        private Pos? ParsePlace(string text)
        {
            text = text.Trim();
            var split = text.IndexOfAny(new[] { ' ', '.', ':' });
            var measureText = split < 0 ? text : text[..split];
            var beatText = split < 0 ? "1" : text[(split + 1)..].Trim();
            if (!int.TryParse(measureText, out var measure) || measure < 1 || ParseDecimal(beatText) is not { } beats
                || beats < Fraction.One)
                return null;
            var bar = measure - 1;
            return new Pos(bar, (beats - Fraction.One) * _session.Score.TimeAt(Math.Min(bar, _session.Score.Bars.Count - 1)).Beat);
        }

        private static double? ParseSeconds(string text) =>
            double.TryParse(text.Trim().TrimEnd('s', ' '), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var seconds) ? seconds : null;

        private static string SecondsTyped(double seconds) =>
            Math.Round(seconds, 3).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>The boxes of one play in the statements dialog.</summary>
        private sealed record PlayBoxes(EditBox From, EditBox To, EditBox Times, CheckBox Backwards, CheckBox Original, CheckBox Crossfade)
        {
            public Widget[] All => new Widget[] { From, To, Times, Backwards, Original, Crossfade };
        }

        /// <summary>The most plays one place is asked for.</summary>
        private const int MostPlays = 8;

        /// <summary>What the statements at the cursor's place are to be
        /// (Rory, 12 December 2026): one dialog, a list of the kinds with
        /// those that are there checked, and after it the boxes of each
        /// kind that is checked, a Tab on, there only while it is. Space
        /// checks a kind and unchecks it, which takes its statement away.
        /// A play can be several: a slider says how many, and each has
        /// its boxes. Shift with Up and Down move a kind earlier and
        /// later, since those at one place are done in the list's order
        /// (a reverse and a play at one place mean two things, by which
        /// is first); the order is kept for the next time, those that
        /// are there coming first as they are. With nothing there and
        /// none checked, it is the kind the list is on, as it starts.
        /// Opened on statements, it is on the first one's own box, the
        /// list a Shift+Tab back.</summary>
        private void AskStatements(AudioAsk ask)
        {
            var dialog = _app.OpenDialog();
            var here = ask.Here;
            var order = here.Select(s => s.Kind).Distinct().Concat(_statementOrder.Where(k => here.All(s => s.Kind != k))).ToList();
            var list = new ListBox(dialog, "Statements", order.Select(k => AudioStatement.Kinds[k]).ToList(),
                numbered: true, multiSelect: true, toggleWithSpace: true);
            for (var i = 0; i < order.Count; i++)
                if (here.Any(s => s.Kind == order[i]))
                    list.SetChecked(i, true);
            list.SelectedIndex = 0;
            bool Checked(int kind) => list.IsChecked(order.IndexOf(kind));
            AudioStatement? Was(int kind) => here.FirstOrDefault(s => s.Kind == kind);

            // A play starts as the grid unit before the cursor, once: a stutter's first step.
            var cursor = _session.Score.Absolute(_session.Pos);
            var before = Fraction.Max(Fraction.Zero, cursor - _timeline.CurrentDuration);
            var stutter = new AudioStatement
            {
                Kind = AudioStatement.Play, Value = 1, From = AudioSeconds(_editing, before), To = AudioSeconds(_editing, cursor),
            };
            var boxes = new Dictionary<int, Widget[]>();
            EditBox? volume = null, rate = null, fileFrom = null, fileTo = null;
            ListBox? volumeCurve = null, rateCurve = null;
            CheckBox? resync = null, fileCrossfade = null;
            Slider? plays = null, endings = null;
            var playBoxes = new List<PlayBoxes>();
            ListBox Curve(string name, int kind)
            {
                var curve = new ListBox(dialog, name, EnvelopeView.Shapes);
                curve.SelectedIndex = Math.Clamp(Was(kind)?.Shape ?? 1, 0, 3);
                return curve;
            }
            // In the list's order, which is the order Tab goes through them.
            foreach (var kind in order)
                switch (kind)
                {
                    case AudioStatement.Volume:
                        volume = new EditBox(dialog, "Volume") { Text = Mixer.Db(Was(kind)?.Value ?? 0) };
                        boxes[kind] = new Widget[] { volume, volumeCurve = Curve("Volume curve to the next", kind) };
                        break;
                    case AudioStatement.Rate:
                        rate = new EditBox(dialog, "Rate") { Text = AudioStatement.RateText(Was(kind)?.Value ?? 1) };
                        boxes[kind] = new Widget[] { rate, rateCurve = Curve("Rate curve to the next", kind) };
                        break;
                    case AudioStatement.Play:
                        var there = here.Where(s => s.Kind == kind).Take(MostPlays).ToList();
                        plays = new Slider(dialog, "Plays", Math.Max(1, there.Count), 1, MostPlays, 1, 1);
                        boxes[kind] = new Widget[] { plays };
                        for (var i = 0; i < MostPlays; i++)
                        {
                            var play = i < there.Count ? there[i] : stutter;
                            playBoxes.Add(new PlayBoxes(
                                new EditBox(dialog, i == 0 ? "Play, from" : $"Play {i + 1}, from") { Text = StretchText(play.From) },
                                new EditBox(dialog, "To") { Text = StretchText(play.To) },
                                new EditBox(dialog, "Times") { Text = play.Value.ToString("0", System.Globalization.CultureInfo.InvariantCulture) },
                                new CheckBox(dialog, "Backwards", play.Backwards),
                                new CheckBox(dialog, "The file as it is, not as it is heard", play.Original),
                                new CheckBox(dialog, "Crossfade", !play.Sudden)));
                        }
                        break;
                    case AudioStatement.End:
                        // An end ends one reverse, or stops a play: several end several.
                        endings = new Slider(dialog, "Ends", Math.Clamp(here.Count(s => s.Kind == kind), 1, MostPlays), 1, MostPlays, 1, 1);
                        boxes[kind] = new Widget[] { endings };
                        break;
                    case AudioStatement.Resync:
                        resync = new CheckBox(dialog, "Resync crossfade", Was(kind)?.Sudden != true);
                        boxes[kind] = new Widget[] { resync };
                        break;
                    case AudioStatement.File:
                        fileFrom = new EditBox(dialog, "File, from second") { Text = SecondsTyped(Was(kind)?.From ?? ask.FileFrom) };
                        fileTo = new EditBox(dialog, "To second, or empty for its end") { Text = Was(kind) is { Open: false } ends ? SecondsTyped(ends.To) : "" };
                        fileCrossfade = new CheckBox(dialog, "File crossfade", Was(kind)?.Sudden != true);
                        boxes[kind] = new Widget[] { fileFrom, fileTo, fileCrossfade };
                        break;
                }
            // Only the boxes of the kinds that are checked are there.
            void Show()
            {
                static void Hide(Widget widget, bool hidden)
                {
                    if (widget.Hidden != hidden)
                        widget.Hidden = hidden;
                }
                foreach (var (kind, widgets) in boxes)
                    foreach (var widget in widgets)
                        Hide(widget, !Checked(kind));
                for (var i = 0; i < playBoxes.Count; i++)
                    foreach (var widget in playBoxes[i].All)
                        Hide(widget, !Checked(AudioStatement.Play) || i >= (int)plays!.Number);
            }
            list.ItemToggled += (_, _) => Show();
            if (plays is not null)
                plays.Changed += Show;
            Show();
            void Move(int by)
            {
                var (at, to) = (list.SelectedIndex, list.SelectedIndex + by);
                if (at < 0 || to < 0 || to >= order.Count)
                    return;
                var were = order.Where(Checked).ToHashSet();
                (order[at], order[to]) = (order[to], order[at]);
                _statementOrder.Clear();
                _statementOrder.AddRange(order);
                list.SetItems(order.Select(k => AudioStatement.Kinds[k]).ToList());
                for (var i = 0; i < order.Count; i++)
                    if (were.Contains(order[i]))
                        list.SetChecked(i, true);
                // Which the list reads, with where it now is: "Volume 2 of 7".
                list.SelectedIndex = to;
                Show();
            }
            list.BindKey(KeyCombo.WithShift(Key.Up), KeyPhase.Press, () => Move(-1));
            list.BindKey(KeyCombo.WithShift(Key.Down), KeyPhase.Press, () => Move(1));
            var ok = new Button(dialog, "OK");
            ok.Activated += () =>
            {
                var chosen = order.Where(Checked).ToList();
                if (chosen.Count == 0 && here.Count == 0 && list.SelectedIndex >= 0)
                    chosen.Add(order[list.SelectedIndex]);
                var made = new List<AudioStatement>();
                string? wrong = null;
                AudioStatement? Curved(int kind, EditBox box, ListBox curve, string otherwise)
                {
                    if (AudioStatement.Parse(kind, box.Text) is { } value)
                        return new AudioStatement { Kind = kind, Value = value, Shape = Math.Max(0, curve.SelectedIndex) };
                    wrong ??= otherwise;
                    return null;
                }
                AudioStatement? Played(PlayBoxes play)
                {
                    if (AudioStatement.Parse(AudioStatement.Play, play.Times.Text) is not { } times)
                        wrong ??= "Type how many times, from 1";
                    else if (ParseStretch(play.From.Text) is not { } from || ParseStretch(play.To.Text) is not { } to)
                        wrong ??= AudioOf(_editing)?.Audio is { Synced: false } ? "Type seconds, like 1.5"
                            : "Type a bar, or a bar and a beat, like 5 or 5.3";
                    else if (to <= from)
                        wrong ??= "The stretch ends before it starts";
                    else
                        return new AudioStatement
                        {
                            Kind = AudioStatement.Play, Value = times, From = from, To = to, Backwards = play.Backwards.Checked,
                            Original = play.Original.Checked, Sudden = !play.Crossfade.Checked,
                        };
                    return null;
                }
                AudioStatement? Filed()
                {
                    var open = fileTo!.Text.Trim().Length == 0;
                    if (ParseSeconds(fileFrom!.Text) is not { } from || from < 0 || (!open && ParseSeconds(fileTo.Text) is null))
                        wrong ??= "Type seconds of the file, like 1.5";
                    else if (!open && ParseSeconds(fileTo.Text)!.Value <= from)
                        wrong ??= "The file ends before it starts";
                    else
                        return new AudioStatement
                        {
                            Kind = AudioStatement.File, From = from, To = open ? from : ParseSeconds(fileTo.Text)!.Value, Open = open,
                            Sudden = !fileCrossfade!.Checked,
                        };
                    return null;
                }
                foreach (var kind in chosen)
                    switch (kind)
                    {
                        case AudioStatement.Volume:
                            if (Curved(kind, volume!, volumeCurve!, "Type a level in dB, like minus 6, or off") is { } level)
                                made.Add(level);
                            break;
                        case AudioStatement.Rate:
                            if (Curved(kind, rate!, rateCurve!, "Type a rate from 0 to 16, like 0.5, or semitones, like minus 12 st") is { } speed)
                                made.Add(speed);
                            break;
                        case AudioStatement.Play:
                            foreach (var play in playBoxes.Take((int)plays!.Number))
                                if (Played(play) is { } played)
                                    made.Add(played);
                            break;
                        case AudioStatement.File:
                            if (Filed() is { } filed)
                                made.Add(filed);
                            break;
                        case AudioStatement.End:
                            for (var i = 0; i < (int)endings!.Number; i++)
                                made.Add(new AudioStatement { Kind = kind, Value = 1 });
                            break;
                        default:
                            made.Add(new AudioStatement { Kind = kind, Value = 1, Sudden = kind == AudioStatement.Resync && !resync!.Checked });
                            break;
                    }
                if (wrong is null)
                    FromDialog(() => wrong = ask.Take(made));
                if (wrong is not null)
                {
                    _app.Announce(wrong);
                    return;
                }
                dialog.Close();
            };
            var cancel = new Button(dialog, "Cancel");
            cancel.Activated += dialog.Close;
            _app.SetPrimary(ok);
            _app.SetCancel(cancel);
            // On statements, the first one's own box; the list is a Shift+Tab back.
            Widget first = list;
            if (!ask.ToList && here.Select(s => s.Kind).FirstOrDefault(k => k == AudioStatement.Play || boxes.ContainsKey(k), -1) is >= 0 and var on)
                first = on == AudioStatement.Play ? playBoxes[0].From : boxes[on][0];
            first.Focus();
            dialog.AnnounceOpened();
        }

        /// <summary>Keeps an audio item as its statements make it: what
        /// is heard is written to a new file beside the one it was read
        /// from, which is left as it was, and the item is then that file
        /// with no statements. One step of undo, which goes back to the
        /// first file and its statements.</summary>
        private void KeepAudio(int id)
        {
            if (AudioOf(id) is not var (part, audio) || _mixer.StripOfPart(part) is not { } strip)
                return;
            if (audio.Plain)
            {
                _app.Announce("No statements to keep");
                return;
            }
            _mixer.SyncAudio(_playback.Performance, _session.Score);
            _engine.SettleClips();
            var folder = Path.GetDirectoryName(audio.File) ?? "";
            var stem = Path.GetFileNameWithoutExtension(audio.File);
            var number = 1;
            string Target() => Path.Combine(folder, $"{stem} edit {number}.wav");
            while (File.Exists(Target()))
                number++;
            var target = Target();
            if (_engine.WriteClip(strip, id, target) is { } problem)
            {
                _app.Announce($"Couldn't write {Path.GetFileName(target)}: {problem}");
                return;
            }
            _session.Remember("keep audio", aside: true);
            if (AudioOf(id) is not var (_, now))
                return;
            (now.File, now.Name) = (target, Path.GetFileNameWithoutExtension(target));
            now.Statements.Clear();
            now.Ensure();
            AudioChanged();
            _audioView?.Refresh();
            _app.Announce($"Kept as {Path.GetFileName(target)}");
        }

        // -- Automation --

        private void LaneChanged()
        {
            _mixer.SyncLanes(_playback.Performance, _session.Score.Flatten(), _session.Score);
            _mixer.Touch();
            UpdateTaskName();
        }

        private LaneSetting? LaneOf(StripRef strip, int target, string name, bool make)
        {
            // The lane of the timeline the user is in: the piece's, or a section's own.
            var section = _session.Scope ?? 0;
            var lanes = _mixer.Setting(strip).Lanes;
            var lane = lanes.FirstOrDefault(l => l.Target == target && l.Name == name && l.Section == section);
            if (lane is null && make)
                lanes.Add(lane = new LaneSetting { Target = target, Name = name, Section = section });
            return lane;
        }

        /// <summary>A number at the start of what was typed, as "-6 dB" or "30".</summary>
        private static double? Number(string text)
        {
            var end = 0;
            while (end < text.Length && (char.IsAsciiDigit(text[end]) || text[end] is '-' or '.' or '+'))
                end++;
            return double.TryParse(text[..end], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var number) ? number : null;
        }

        /// <summary>The lane of a strip's fader, in dB, or of its pan.</summary>
        private LaneBinding FaderLane(StripRef strip, bool pan) => new()
        {
            Name = pan ? "Pan" : "Volume",
            Lane = make => LaneOf(strip, pan ? LaneSetting.Pan : LaneSetting.Gain, "", make),
            Say = pan ? Mixer.PanName : Mixer.Db,
            Parse = text => pan
                ? text.StartsWith("cent", StringComparison.OrdinalIgnoreCase) ? 0
                    : Number(text) is { } percent
                        ? (text.Contains("left", StringComparison.OrdinalIgnoreCase) ? -Math.Abs(percent) : percent) / 100 : null
                : text.StartsWith("off", StringComparison.OrdinalIgnoreCase) ? -90
                    : text.StartsWith("minus", StringComparison.OrdinalIgnoreCase) && Number(text[5..].Trim()) is { } under ? -under
                    : text.StartsWith("plus", StringComparison.OrdinalIgnoreCase) ? Number(text[4..].Trim()) : Number(text),
            Current = () => pan ? _mixer.Setting(strip).Pan : _mixer.Setting(strip).Db,
            Min = pan ? -1 : -90,
            Max = pan ? 1 : 12,
            Step = pan ? 0.05 : 1,
            Remember = what => _session.Remember(what, aside: true),
            Changed = LaneChanged,
            Ask = Ask,
        };

        /// <summary>The lane of the parameter the cursor of the tree last
        /// in is on, found among its plugin's by name; null on a line the
        /// plugin gives its host no parameter for.</summary>
        private LaneBinding? ParameterLane()
        {
            if (_controller is null || _lastTree is not { } tag || !_treeOf.TryGetValue(tag, out var of)
                || _controller.Parameter(tag) is not { } name || _mixer.StripOf(of.Strip) is not { } strip
                || _engine.FindParam(strip, of.Effect, name) is not var (id, min, max))
                return null;
            return new LaneBinding
            {
                Name = name,
                Lane = make => LaneOf(of.Strip, of.Effect ? LaneSetting.Effect : LaneSetting.Instrument, name, make),
                Say = value => _engine.ParamText(strip, of.Effect, id, value)
                    ?? value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
                Parse = text => _engine.ParseParam(strip, of.Effect, id, text),
                Current = () => _engine.ParamValue(strip, of.Effect, id) ?? min,
                Min = min,
                Max = max,
                Step = (max - min) / 100,
                Remember = what => _session.Remember(what, aside: true),
                Changed = LaneChanged,
                Ask = Ask,
            };
        }

        /// <summary>Puts a strip's trees in a dialog for as long as it is
        /// open; <see cref="ReleaseTrees"/> puts them back.</summary>
        private void HoldTrees(IWidgetContainer dialog, StripRef strip)
        {
            _treeHome = dialog;
            _treeStrip = strip;
            PlaceTrees();
        }

        /// <summary>Takes the trees out of the dialog, which is about to
        /// close; the next tick, with it gone, puts them back in the window.</summary>
        private void ReleaseTrees()
        {
            _treeHome = null;
            _treeStrip = null;
            if (_controller is not null)
                foreach (var tag in _treesShown)
                    _controller.Hide(tag);
            _treesShown.Clear();
            _treesIn = null;
        }

        /// <summary>A dialog that held the patch trees has closed. Opened
        /// from a tree, focus would go back to a tree that is only put
        /// in the window again on the next tick, and nothing would be
        /// read: it goes to the timeline, or on a bus, where there is
        /// none, to the track list. The keyboard always leaves the
        /// user on the timeline, where what was played is written.</summary>
        private void LandOffTrees(bool always)
        {
            var on = _app.FocusedWidget;
            if (!always && (on == _windowTimeline || on == _tracks))
                return;
            if (_windowTimeline.Hidden)
                _tracks.Focus();
            else
                _windowTimeline.Focus();
        }

        private void OpenKeyboard()
        {
            if (!_keyboardOpen)
                _keyboardOpen = _engine.OpenMidi(_settings.MidiInput) is null;
        }

        private bool _keyboardOpen;

        /// <summary>Makes the engine's strips and notes those of the
        /// score, and the strip played by hand the current track's.</summary>
        private void Sync()
        {
            _session.Settle();
            _syncedVersion = _session.Version + _session.View;
            // What is heard is the timeline the user is in, with the
            // sections in it written out as their notes.
            var heard = _session.Score.Flatten();
            _mixer.Reconcile(_session.Root);
            // A section on its own goes round and round.
            _playback.Sync(heard, _mixer.StripOfPart, Loops);
            _mixer.SyncLanes(_playback.Performance, heard, _session.Score);
            _mixer.SyncAudio(_playback.Performance, _session.Score);
            var live = _mixer.StripOfPart(_session.Track.Part) ?? -1;
            if (live != _liveStrip)
                _engine.SetLive(_liveStrip = live);
            if (_mixer.Problems.Count > 0)
            {
                _app.Announce(_mixer.Problems[0]);
                _mixer.Problems.Clear();
            }
        }

        /// <summary>The session's version and its count of moves as the
        /// ticker last saw them: a move under the same version is a move
        /// of the cursor and no edit, whether or not it went anywhere.</summary>
        private long _seenVersion = -1;
        private long _seenMoves;

        private void Pulse()
        {
            // A plugin's own state changing, as its patch being edited in
            // CalmSynth, is a change to save.
            var patched = _engine.Tick();
            if (patched)
            {
                _mixer.Touch();
                UpdateTaskName();
            }
            if (_session.Version + _session.View != _syncedVersion)
                Sync();
            // Another track is only another strip to play by hand: nothing of the score has
            // changed, and the engine is told nothing else.
            else if ((_mixer.StripOfPart(_session.Track.Part) ?? -1) is var live && live != _liveStrip)
                _engine.SetLive(_liveStrip = live);
            // The cursor moved while the piece plays, with nothing changed and in the same
            // timeline: the playing goes there (Rory, 11 December 2026). A note typed moves the
            // cursor too, and is a change, so the playing stays where it is. A move to where
            // the cursor is already is a move: the playing is somewhere else by then.
            var seen = _session.Version + _session.View;
            if (seen == _seenVersion && _session.Moves != _seenMoves)
                _playback.Jump(_session.Score, _session.Pos);
            (_seenVersion, _seenMoves) = (seen, _session.Moves);
            KeepSame(patched);
            _playback.Follow(_session.Score, _session.Pos);
            AfterLoads();
            PlaceTrees();
            _envelope?.Refresh();
            SyncAudioList();
            SyncSamples();
            _audioView?.Refresh();
            // Audio may run on past the last bar, and is played to its end.
            _playback.AudioEnd = _session.Scope is null ? _mixer.AudioEnd() : 0;
            var wasPlaying = _playback.Playing;
            _playback.Tick();
            HearKeys();
            WritePasses();
            if (wasPlaying && !_playback.Playing && _recording)
                EndTake();
            if (_engine is SilentEngine { Why: { } why } silent)
            {
                silent.Why = null;
                _app.Announce($"No sound: {why}");
            }
            if (_bouncing is { IsCompleted: true } bounced)
            {
                _bouncing = null;
                var trouble = bounced.IsFaulted ? bounced.Exception?.GetBaseException().Message : bounced.Result;
                _app.Announce(trouble is null ? $"Exported {_bouncingName}" : $"Couldn't export {_bouncingName}: {trouble}");
            }
            // The names follow the setting, which the Settings screen can
            // change while this is open.
            _session.Names = _settings.BritishNames ? Names.British : Names.American;
            _session.Chords = (ChordNaming)Math.Clamp(_settings.ChordNames, 0, 5);
            if (_rendering is { IsCompleted: true } done)
            {
                _rendering = null;
                var problem = done.IsFaulted ? done.Exception?.GetBaseException().Message : done.Result;
                _app.Announce(problem is null ? $"Exported {_renderingName}" : $"Couldn't export {_renderingName}: {problem}");
            }
        }

        /// <summary>The list beside the timeline: the score's tracks, then
        /// the buses, then the master.</summary>
        private IReadOnlyList<string> TrackNames() => _session.Score.Tracks.Select(t => t.Name)
            .Concat(_mixer.Mix.Buses.Select(b => $"{b.Name}, bus")).Append("Master").ToList();

        /// <summary>The strip the mixer's commands act on: in the track
        /// list, the one chosen there; in the timeline, its track's.</summary>
        private StripRef Target()
        {
            // A dialog opened on a strip is that strip's throughout.
            if (_treeStrip is { } held)
                return held;
            // The list on a bus or the master: that is the strip, wherever
            // the player is, until the list is on a track again. The
            // timeline is out of reach meanwhile, so nothing of a track is.
            if (_listStrip is { } chosen && _mixer.StripOf(chosen) is not null)
                return chosen;
            return StripRef.Part(_session.Track.Part);
        }

        /// <summary>The bus, or the master, the track list is on; null
        /// while it is on a track, which is then the timeline's.</summary>
        private StripRef? _listStrip;

        private StripRef? RowStrip(int row)
        {
            var tracks = _session.Score.Tracks.Count;
            if (row < tracks)
                return null;
            return row - tracks < _mixer.Mix.Buses.Count ? StripRef.Bus(_mixer.Mix.Buses[row - tracks].Id) : StripRef.Master;
        }

        private string StripName(StripRef strip) => strip.Kind switch
        {
            'b' => _mixer.Mix.Buses.First(b => b.Id == strip.Id).Name,
            'm' => "Master",
            _ => _session.Score.Tracks.First(t => t.Part == strip.Id) is var t && t.PartName.Length > 0 ? t.PartName : t.Name,
        };

        /// <summary>The track list follows the score: after tracks come,
        /// go, or are renamed, and after an undo.</summary>
        private void SyncTracks()
        {
            SyncSections();
            var names = TrackNames();
            var tracks = _session.Score.Tracks.Count;
            _session.TrackIndex = Math.Clamp(_session.TrackIndex, 0, tracks - 1);
            // The list stays on the bus or the master it was on, found again
            // by what it is and not by where it was, since tracks and buses
            // come and go; on a track, it follows the timeline's.
            var row = _listStrip switch
            {
                { IsBus: true } bus when _mixer.Mix.Buses.FindIndex(b => b.Id == bus.Id) is >= 0 and var at => tracks + at,
                { IsMaster: true } => names.Count - 1,
                _ => _session.TrackIndex,
            };
            if (row < tracks)
                _listStrip = null;
            _windowTimeline.Hidden = _listStrip is not null;
            _syncingTracks = true;
            if (!names.SequenceEqual(_tracks.Items.Select(i => i.Value ?? "")))
                _tracks.SetItems(names);
            if (_tracks.SelectedIndex != row)
                _tracks.SelectedIndex = row;
            _syncingTracks = false;
        }

        private bool _syncingTracks;

        private List<string> SectionNames() =>
            new[] { "Song" }.Concat(_session.Root.Sections.Select(s => s.Name)).ToList();

        /// <summary>The sections list as the piece has them, on the
        /// timeline the user is in.</summary>
        private void SyncSections()
        {
            var names = SectionNames();
            var row = _session.Scope is { } id ? _session.Root.Sections.FindIndex(s => s.Id == id) + 1 : 0;
            var was = _syncingTracks;
            _syncingTracks = true;
            _sections.Hidden = names.Count == 1;
            if (!names.SequenceEqual(_sections.Items.Select(i => i.Value ?? "")))
                _sections.SetItems(names);
            if (_sections.SelectedIndex != row)
                _sections.SelectedIndex = row;
            _syncingTracks = was;
        }

        private void NewSection() => AskSection(null);

        /// <summary>F2 in the sections list: the section's properties.</summary>
        private void RenameSection()
        {
            if (_sections.SelectedIndex < 1 || _sections.SelectedIndex > _session.Root.Sections.Count)
            {
                _app.Announce("Can't rename the song");
                return;
            }
            AskSection(_session.Root.Sections[_sections.SelectedIndex - 1].Id);
        }

        /// <summary>The section the user is in, its properties.</summary>
        private void SectionProperties()
        {
            if (_session.Scope is { } id)
                AskSection(id);
            else
                _app.Announce("Not in a section");
        }

        /// <summary>A section's properties (Rory, 10 December 2026): its
        /// name, how long it is, and whether it goes round when it is
        /// heard on its own. With no section, a new one is made of them
        /// and gone into; Escape makes none. The length is in bars, "4",
        /// or bars and the beats of a last bar cut short, "3.2": a
        /// section's length is its own to say, and is not what happens
        /// to be in it.</summary>
        private void AskSection(int? id)
        {
            var score = _session.Score;
            var bar = Math.Min(_session.Pos.Bar, score.Bars.Count - 1);
            var existing = id is { } known ? _session.Root.Find(known) : null;
            if (id is not null && existing is null)
                return;
            var taken = _session.Root.Sections.Select(s => s.Name).ToHashSet();
            var number = 1;
            while (taken.Contains($"Section {number}"))
                number++;
            var dialog = _app.OpenDialog();
            var name = new EditBox(dialog, "Name") { Text = existing?.Name ?? $"Section {number}" };
            var length = new EditBox(dialog, "Length in bars") { Text = existing?.Body.LengthText() ?? "1" };
            var loops = new CheckBox(dialog, "Loops when played on its own", existing?.Loops ?? true);
            var ok = new Button(dialog, "OK");
            var cancel = new Button(dialog, "Cancel");
            ok.Activated += () =>
            {
                var named = name.Text.Trim();
                if (named.Length == 0)
                {
                    _app.Announce("Type a name");
                    return;
                }
                // Whole bars, then after a point the beats of a last bar cut short.
                var typed = length.Text.Trim().Split('.', 2);
                var beats = typed.Length == 2 ? ParseDecimal(typed[1]) : Fraction.Zero;
                if (!int.TryParse(typed[0], out var whole) || whole < 0 || whole > 9999 || beats is not { } extra
                    || (whole == 0 && extra.IsZero))
                {
                    _app.Announce("Type a length in bars, or bars and beats, like 4 or 3.2");
                    return;
                }
                var time = existing is null ? score.TimeAt(bar)
                    : existing.Body.TimeAt(Math.Min(whole, existing.Body.Bars.Count - 1));
                var cut = extra.IsZero ? (Fraction?)null : extra * time.Beat;
                if (cut >= time.Length)
                {
                    _app.Announce("Type fewer beats than a bar has");
                    return;
                }
                _session.Remember(existing is null ? "new section" : "section properties");
                var section = existing is null
                    ? _session.Root.AddSection(named, score.TimeAt(bar), score.KeyAt(bar))
                    : _session.Root.Find(existing.Id)!;
                var body = section.Body;
                if (body.SetLength(whole + (cut is null ? 0 : 1), cut) is { } refusal)
                {
                    _session.Forget();
                    _app.Announce(refusal);
                    return;
                }
                (section.Name, section.Loops) = (named, loops.Checked);
                dialog.Close();
                if (existing is null)
                    _session.EnterSection(section.Id, from: null);
                else
                    _session.Settle();
                SyncTracks();
                if (existing is null)
                    _timeline.Reset();
                else
                    _timeline.Landing();
                UpdateTaskName();
            };
            cancel.Activated += dialog.Close;
            _app.SetPrimary(ok);
            _app.SetCancel(cancel);
            name.Focus();
            dialog.AnnounceOpened();
        }

        private void DeleteSection()
        {
            if (_sections.SelectedIndex < 1 || _sections.SelectedIndex > _session.Root.Sections.Count)
            {
                _app.Announce("Can't delete the song");
                return;
            }
            var section = _session.Root.Sections[_sections.SelectedIndex - 1];
            var hosts = _session.Root.Sections.Select(s => s.Body).Append(_session.Root).ToList();
            var places = hosts.Sum(h => h.Instances.Count(i => i.Section == section.Id));
            void Go()
            {
                _session.Remember("delete section");
                if (_session.Scope == section.Id)
                    _session.EnterPiece();
                foreach (var host in hosts)
                    foreach (var instance in host.Instances.Where(i => i.Section == section.Id).ToList())
                        host.RemoveInstance(instance);
                _session.Root.Sections.Remove(section);
                // Its automation goes with it.
                foreach (var setting in _mixer.Mix.Parts.Values.Concat(_mixer.Mix.Buses).Append(_mixer.Mix.Master))
                {
                    setting.Lanes.RemoveAll(l => l.Section == section.Id);
                    setting.Audio.RemoveAll(a => a.Section == section.Id);
                }
                _mixer.Touch();
                _session.Settle();
                SyncTracks();
                _timeline.Reset();
                _app.Quiet();
                UpdateTaskName();
            }
            if (places > 0)
                _app.Confirm($"Delete {section.Name}? It is used in {(places == 1 ? "1 place" : $"{places} places")}, which go with it.", Go);
            else
                Go();
        }

        /// <summary>Which section to put in at the cursor: a list of
        /// those that can go there, and whether its automation is
        /// followed. It goes in at the start of the bar the cursor is in,
        /// or of the next where the cursor is part way through one.</summary>
        private void AskSection(bool everyTrack)
        {
            var score = _session.Score;
            var own = score.Own;
            var sections = _session.Root.Sections.Where(s => own is null || (s.Id != own.Id && !score.Uses(s.Id, own.Id))).ToList();
            if (sections.Count == 0)
            {
                _app.Announce(_session.Root.Sections.Count == 0 ? "No sections in this project yet"
                    : "No other section can go inside this one");
                return;
            }
            var dialog = _app.OpenDialog();
            var list = new ListBox(dialog, everyTrack ? "Section for every track" : "Section", sections.Select(s => s.Name).ToList());
            list.SelectedIndex = 0;
            var follow = new CheckBox(dialog, "Follow section automation", true);
            var ok = new Button(dialog, "OK");
            ok.Activated += () =>
            {
                var section = sections[Math.Max(0, list.SelectedIndex)];
                var pos = _session.Pos;
                var bar = pos.Offset.IsZero ? pos.Bar : pos.Bar + 1;
                _session.Remember("insert section");
                if (_session.Score.InsertInstance(everyTrack ? null : _session.Track, bar, section.Id, follow.Checked) is { } refusal)
                {
                    _session.Forget();
                    _app.Announce(refusal);
                    return;
                }
                _session.Pos = new Pos(bar, Fraction.Zero);
                _session.Touch(section.Id, bar);
                dialog.Close();
                SyncTracks();
                _timeline.Landing();
                UpdateTaskName();
            };
            var cancel = new Button(dialog, "Cancel");
            cancel.Activated += dialog.Close;
            _app.SetPrimary(ok);
            _app.SetCancel(cancel);
            list.Focus();
            dialog.AnnounceOpened();
        }

        /// <summary>Insert Emptiness: how many bars of it, put in at the
        /// cursor in every track, what is there moving later.</summary>
        private void AskEmptiness() => AskFor("Bars of emptiness", "1", text =>
        {
            if (!int.TryParse(text, out var bars) || bars < 1 || bars > 999)
                return "Type how many bars, from 1 to 999";
            _session.Remember("insert emptiness");
            if (_session.Score.InsertEmpty(_session.Pos, bars) is { } refusal)
            {
                _session.Forget();
                return refusal;
            }
            _session.Settle();
            SyncTracks();
            _timeline.Landing();
            UpdateTaskName();
            return null;
        });

        private void AskTimes()
        {
            if (_timeline.SectionHere is not { } instance)
            {
                _app.Announce("No section here");
                return;
            }
            Ask(instance.Times.ToString(), text =>
            {
                if (!int.TryParse(text, out var times) || times < 1 || times > 64)
                    return "Type how many times, from 1 to 64";
                // The section as the score has it now, found again by where it is.
                if (_timeline.SectionHere is not { } now)
                    return "No section here";
                _session.Remember("section times");
                now.Times = times;
                _session.Settle();
                _timeline.Landing();
                UpdateTaskName();
                return null;
            });
        }

        private void OnScoreChanged()
        {
            SyncSections();
            if (!TrackNames().SequenceEqual(_tracks.Items.Select(i => i.Value ?? "")))
                SyncTracks();
            UpdateTaskName();
        }

        private void Audition(IReadOnlyList<Pitch> pitches, bool slide = false)
        {
            if (_session.Version + _session.View != _syncedVersion)
                Sync();
            // The lanes are where the cursor is before the note sounds.
            _playback.Follow(_session.Score, _session.Pos);
            if (_mixer.StripOfPart(_session.Track.Part) is { } strip)
                _playback.Audition(pitches, strip, chromatic: _session.Track.Chromatic, slide: slide);
        }

        private void TogglePlay(bool fromStart)
        {
            if (_playback.Playing)
            {
                _playback.Stop();
                if (_recording)
                    EndTake();
                return;
            }
            Sync();
            if (!_playback.Play(_session.Score, fromStart ? new Pos(0, Fraction.Zero) : _session.Pos))
                _app.Announce("Nothing to play from here");
        }

        // -- The keyboard --

        /// <summary>What the MIDI keyboard played since the last look.
        /// Recording, it is kept for the take; stopped, in step mode,
        /// each key is a note typed.</summary>
        private void HearKeys()
        {
            // The keys of the MIDI keyboard, and of the one played from the
            // computer's, which are stamped here as they are pressed.
            IReadOnlyList<KeyEvent> keys = _engine.TakeKeys();
            if (_computerKeys.Count > 0)
            {
                keys = keys.Concat(_computerKeys).OrderBy(k => k.Beat).ToList();
                _computerKeys.Clear();
            }
            if (keys.Count == 0)
                return;
            if (_recording)
            {
                _take.AddRange(keys.Where(k => k.Beat >= _recordFromBeat - 0.25));
                return;
            }
            // Typed where the timeline is, or on the Keyboard dialog's keyboard, whose timeline it then is.
            if (!_settings.KeyboardSteps || _playback.Playing || !(_timeline.IsFocused || _pianoKeys?.IsFocused == true))
                return;
            foreach (var key in keys.Where(k => k.Velocity > 0))
                _timeline.EnterKey(key.Key);
        }

        /// <summary>Starts a take from the cursor, after a bar counted
        /// in; or ends the one under way.</summary>
        /// <summary>How many times a section heard on its own goes round
        /// before it stops.</summary>
        private const int SectionLoops = 64;

        /// <summary>How many times over what is heard goes: a section
        /// that loops, heard on its own, many; the piece, and a section
        /// that does not, once.</summary>
        private int Loops => _session.Section is { Loops: true } ? SectionLoops : 1;

        // What a take has written so far, where it goes round a section
        // and is written a pass at a time, and which pass it is in.
        private (int Notes, int Voices, int Dropped) _recorded;
        private int _recordPass;

        /// <summary>Writes what was played up to a beat into the score,
        /// and keeps a key still down then as one struck there.</summary>
        private void WriteTake(double upTo, bool carryOn)
        {
            _take.AddRange(_engine.TakeKeys());
            _take.AddRange(_computerKeys);
            _computerKeys.Clear();
            var keys = _take.Where(k => k.Beat >= _recordFromBeat - 0.25)
                .Select(k => k with { Beat = Math.Max(k.Beat, _recordFromBeat) }).OrderBy(k => k.Beat).ToList();
            var now = keys.Where(k => k.Beat < upTo || !carryOn).ToList();
            var later = keys.Where(k => k.Beat >= upTo && carryOn).ToList();
            _take.Clear();
            if (carryOn)
            {
                // A key down across the turn is two notes, one each side of it.
                var down = new Dictionary<int, KeyEvent>();
                foreach (var key in now)
                    if (key.Velocity > 0)
                        down[key.Key] = key;
                    else
                        down.Remove(key.Key);
                _take.AddRange(down.Values.Select(k => k with { Beat = upTo }));
                _take.AddRange(later);
            }
            var held = Recorder.Pair(now, carryOn ? upTo : now.Count == 0 ? _recordFromBeat : Math.Max(now.Max(k => k.Beat), _recordFromBeat));
            if (held.Count == 0)
                return;
            var score = _session.Score;
            var mono = _mixer.Mono(_session.Track.Part);
            // MUSICEDITOR_TAKES names a folder that every take is kept in as
            // it was played, to be gone through again when one comes out wrong.
            if (Environment.GetEnvironmentVariable("MUSICEDITOR_TAKES") is { Length: > 0 } folder)
            {
                try
                {
                    Directory.CreateDirectory(folder);
                    File.WriteAllText(Path.Combine(folder, $"take-{DateTime.Now:yyyyMMdd-HHmmss-fff}.json"),
                        Recorder.Capture(held, score, _timeline.CurrentDuration, mono, Loops));
                }
                catch (Exception)
                {
                    // Keeping it is a help and never the take's business: the take is written all the same.
                }
            }
            var written = Recorder.Quantise(held, score, _playback.Performance, _timeline.CurrentDuration, mono);
            var outcome = Recorder.Write(score, _session.Track, written,
                mono && _session.Track.Unpitched ? Track.DrumLine : null);
            _recorded = (_recorded.Notes + outcome.Notes, _recorded.Voices + outcome.Voices, _recorded.Dropped + outcome.Dropped);
            // The take goes into the score long after the step of undo it
            // belongs to was begun: the engine is given the score again now.
            Sync();
        }

        /// <summary>While a take goes round a section, each pass is
        /// written as it ends, so it is heard on the next.</summary>
        private void WritePasses()
        {
            if (!_recording || Loops == 1 || !_playback.Playing)
                return;
            var length = _playback.Performance.Length / Loops;
            if (length <= 0)
                return;
            var pass = (int)Math.Floor(_engine.Beat / length);
            if (pass <= _recordPass)
                return;
            _recordPass = pass;
            WriteTake(pass * length, carryOn: true);
        }

        private void Record()
        {
            if (_recording)
            {
                _playback.Stop();
                EndTake();
                return;
            }
            if (_playback.Playing)
                _playback.Stop();
            if (!_keyboardOpen && !_computerKeyboard)
            {
                OpenKeyboard();
                if (!_keyboardOpen)
                {
                    _app.Announce("No MIDI keyboard found");
                    return;
                }
            }
            // The take is one change, begun here: recording at the double
            // barline makes its bar.
            _session.Remember("record");
            // A section that goes round has no bar after its last to record into: from
            // its double barline the take starts where the section does.
            if (Loops > 1 && _session.Pos.Bar >= _session.Score.Bars.Count)
                _session.Pos = new Pos(0, Fraction.Zero);
            _session.Score.EnsureBars(_session.Pos.Bar + 1);
            Sync();
            _engine.TakeKeys();
            _computerKeys.Clear();
            _take.Clear();
            _recordFrom = _session.Pos;
            _recordFromBeat = _playback.Performance.BeatOf(_recordFrom) ?? 0;
            _recorded = default;
            _recordPass = Loops == 1 ? 0
                : (int)Math.Floor(_recordFromBeat / Math.Max(1e-9, _playback.Performance.Length / Loops));
            _recording = _playback.Play(_session.Score, _recordFrom, recording: true);
            if (!_recording)
                _session.Revert();
        }

        /// <summary>Writes the take into the score as one change, or takes
        /// the change back where nothing was played.</summary>
        private void EndTake()
        {
            _recording = false;
            WriteTake(double.MaxValue, carryOn: false);
            var outcome = _recorded;
            if (outcome.Notes == 0)
            {
                _session.Revert();
                _app.Announce("Nothing recorded");
                SyncTracks();
                _timeline.Reset();
                _app.Quiet();
                return;
            }
            _session.Pos = _recordFrom;
            Sync();
            var said = $"Recorded {outcome.Notes} {(outcome.Notes == 1 ? "note" : "notes")}";
            if (outcome.Voices > 0)
                said += $", {outcome.Voices} {(outcome.Voices == 1 ? "voice" : "voices")} added";
            if (outcome.Dropped > 0)
                said += $", {outcome.Dropped} left out";
            _app.Announce(said);
            SyncTracks();
            _timeline.Reset();
            _app.Quiet();
            UpdateTaskName();
        }

        // -- Files --

        private bool Dirty => _session.Version != _savedVersion || _mixer.Version != _savedMix;

        private string DocumentName => _path is null ? "Untitled" : Path.GetFileName(_path);

        private void UpdateTaskName() =>
            _context.Hosted.Name = $"{(Dirty ? "*" : "")}{DocumentName}, {ProgramName}";

        private void Load(string path)
        {
            Score score;
            Dictionary<string, byte[]> extras;
            try
            {
                score = MusicXml.ReadFile(path, out extras);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or Unreadable)
            {
                _app.ShowMessage(e is Unreadable ? e.Message : $"Couldn't open {Path.GetFileName(path)}: {e.Message}");
                return;
            }
            _playback.Stop();
            _recording = false;
            SectionFiles.Load(score, extras);
            _session.Load(score);
            _mixer.Load(Mixer.Read(extras));
            Sync();
            _path = path;
            _savedVersion = _session.Version;
            _savedMix = _mixer.Version;
            _settings.LastFolder = Path.GetDirectoryName(path) ?? "";
            SyncTracks();
            _timeline.Reset();
            UpdateTaskName();
            _context.Shell.Recency.Touch(path, isDirectory: false);
        }

        /// <summary>The score as it is saved: empty measures at the end
        /// are not part of the piece.</summary>
        private Score ForFile()
        {
            // The piece, whichever timeline the user is in, with its
            // sections written out: another program reads the notes.
            _session.Settle();
            var copy = _session.Root.Flatten();
            copy.TrimEnd();
            return copy;
        }

        private void SaveTo(string path, Action? afterSave)
        {
            // A compressed file carries the mix and the plugins' patches
            // beside the score; a plain one is the score alone.
            var compressed = Path.GetExtension(path).Equals(".mxl", StringComparison.OrdinalIgnoreCase);
            var score = ForFile();
            try
            {
                if (compressed)
                {
                    var extras = _mixer.Save(score);
                    foreach (var (name, bytes) in SectionFiles.Save(_session.Root))
                        extras[name] = bytes;
                    MusicXml.WriteCompressed(path, MusicXml.Write(score), extras);
                }
                else
                    File.WriteAllText(path, MusicXml.Write(score));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _app.ShowMessage($"Couldn't save {Path.GetFileName(path)}: {e.Message}");
                return;
            }
            var sections = _session.Root.Sections.Count > 0;
            if (!compressed && (sections || _mixer.HasSomethingToKeep(score)))
            {
                // The mix is not in the file, and still wants saving.
                _path = path;
                _savedVersion = _session.Version;
                UpdateTaskName();
                _app.Announce($"Saved {DocumentName} without its {(sections ? "sections and mix" : "mix")}: a plain MusicXML file holds only the score{(sections ? ", with each section written out as its notes" : "")}. Save As an m x l file to keep {(sections ? "them" : "both")}.");
                afterSave?.Invoke();
                return;
            }
            _path = path;
            _savedVersion = _session.Version;
            _savedMix = _mixer.Version;
            _settings.LastFolder = Path.GetDirectoryName(path) ?? "";
            UpdateTaskName();
            _context.Shell.Recency.Touch(path, isDirectory: false);
            _app.Announce($"Saved {DocumentName}");
            afterSave?.Invoke();
        }

        private string StartFolder() => FileDialogs.StartFolder(
            _path is null ? null : Path.GetDirectoryName(_path), _settings.LastFolder, FileDialogs.Documents);

        private void Save(Action? afterSave = null)
        {
            if (_path is { } path)
                SaveTo(path, afterSave);
            else
                SaveAs(afterSave);
        }

        private void SaveAs(Action? afterSave = null)
        {
            if (_dialogs is null)
                return;
            _dialogs.PushSaveFile(StartFolder(), _path is null ? "" : DocumentName, picked =>
            {
                if (picked is null)
                    return;
                if (!Path.GetFileName(picked).Contains('.'))
                    picked += "." + Extension;
                SaveTo(picked, afterSave);
            });
        }

        private void Open()
        {
            if (_dialogs is null)
                return;
            void PushDialog() => _dialogs.PushOpenFile(StartFolder(), picked =>
            {
                if (picked is not null)
                    Load(picked);
            });
            if (Dirty)
                _app.Confirm($"Discard unsaved changes to {DocumentName}?", PushDialog);
            else
                PushDialog();
        }

        private void NewScore()
        {
            void Make()
            {
                _playback.Stop();
                _recording = false;
                _session.Load(Score.New());
                _mixer.Load(new Mix());
                Sync();
                _path = null;
                _savedVersion = _session.Version;
                _savedMix = _mixer.Version;
                SyncTracks();
                _timeline.Reset();
                UpdateTaskName();
                // What its first track is, is asked as a new track's is; Escape leaves the keyboard.
                if (_asks)
                    _app.Post(() => AskInstrument(InstrumentFor.NewProject));
            }
            if (Dirty)
                _app.Confirm($"Discard unsaved changes to {DocumentName}?", Make);
            else
                Make();
        }

        private bool OnCloseRequested()
        {
            if (!Dirty)
                return true;
            var dialog = _app.OpenDialog();
            _ = new Label(dialog, $"{DocumentName} has unsaved changes.");
            var save = new Button(dialog, "Save");
            var discard = new Button(dialog, "Don't Save");
            var cancel = new Button(dialog, "Cancel");
            save.Activated += () =>
            {
                Save(afterSave: () => _context.Hosted.Close());
                dialog.Close();
            };
            discard.Activated += () =>
            {
                _savedVersion = _session.Version;
                _savedMix = _mixer.Version;
                _context.Hosted.Close();
                dialog.Close();
            };
            cancel.Activated += dialog.Close;
            _app.SetPrimary(save);
            _app.SetCancel(cancel);
            dialog.AnnounceOpened();
            return false;
        }

        /// <summary>Print: the score goes to MuseScore as a file with its
        /// empty space written as rests, and MuseScore lays it out.</summary>
        private void ExportPdf()
        {
            if (_dialogs is null)
                return;
            if (_rendering is not null)
            {
                _app.Announce("Still exporting");
                return;
            }
            var suggested = Path.GetFileNameWithoutExtension(_path ?? "Untitled") + ".pdf";
            _dialogs.PushSaveFile(StartFolder(), suggested, picked =>
            {
                if (picked is null)
                    return;
                if (!Path.GetFileName(picked).Contains('.'))
                    picked += ".pdf";
                var xml = MusicXml.Write(ForFile(), fillGaps: true);
                var program = _settings.MuseScorePath;
                var render = _render;
                var target = picked;
                _renderingName = Path.GetFileName(picked);
                _app.Announce($"Exporting {_renderingName}");
                // The worker holds strings and the renderer, nothing of
                // this instance.
                _rendering = Task.Run(() => render(program, xml, target));
            });
        }

        // -- Dialogs --

        /// <summary>A box with what is there now in it, and OK: the box is
        /// the whole prompt. <paramref name="take"/> returns null, or what
        /// is wrong, which is said and leaves the dialog open.</summary>
        private void Ask(string current, Func<string, string?> take) => AskFor("", current, take);

        /// <summary>As <see cref="Ask"/>, the box named for what is asked.</summary>
        private void AskFor(string label, string current, Func<string, string?> take)
        {
            var dialog = _app.OpenDialog();
            var box = new EditBox(dialog, label) { Text = current };
            var ok = new Button(dialog, "OK");
            ok.Activated += () =>
            {
                string? problem = null;
                FromDialog(() => problem = take(box.Text.Trim()));
                if (problem is not null)
                {
                    _app.Announce(problem);
                    return;
                }
                dialog.Close();
            };
            _app.SetPrimary(ok);
            box.Focus();
            dialog.AnnounceOpened();
        }

        /// <summary>Jump in the audio editor: to a bar and beat where the
        /// item's statements follow the tempo, else to so many seconds
        /// from where the audio starts.</summary>
        private void AskAudioJump()
        {
            if (AudioOf(_editing)?.Audio is not { Synced: false })
            {
                AskJump(beyond: true);
                return;
            }
            AskFor("Seconds into the audio", SecondsTyped(AudioSeconds(_editing, _session.Score.Absolute(_session.Pos))), text =>
            {
                if (ParseSeconds(text) is not { } seconds)
                    return "Type seconds, like 1.5";
                var at = AudioPlace(_editing, seconds);
                var pos = at < Fraction.Zero ? (Pos?)null : _session.Score.Locate(at);
                return pos is { } to && _timeline.JumpTo(to.Bar, to.Offset, beyond: true) ? null : "No such place";
            });
        }

        private void AskJump() => AskJump(beyond: false);

        /// <summary>Jump: to a bar and beat. Past the end of the piece
        /// the bars up to it are made; <paramref name="beyond"/>, in the
        /// audio editor, the cursor goes there and none is.</summary>
        private void AskJump(bool beyond)
        {
            Ask(PlaceText(_session.Pos), text =>
            {
                var split = text.IndexOfAny(new[] { ' ', '.', ':' });
                var measureText = split < 0 ? text : text[..split];
                var beatText = split < 0 ? "1" : text[(split + 1)..].Trim();
                if (!int.TryParse(measureText, out var measure) || measure < 1 || ParseDecimal(beatText) is not { } beats
                    || beats < Fraction.One)
                    return "Type a bar, or a bar and a beat, like 5 or 5.3";
                var bar = measure - 1;
                var offset = (beats - Fraction.One) * _session.Score.TimeAt(bar).Beat;
                return _timeline.JumpTo(bar, offset, beyond) ? null : "No such bar or beat";
            });
        }

        /// <summary>The grid, typed as a fraction of a whole note: two
        /// numbers with anything between them, or one for one over it.</summary>
        /// <summary>The ways a chord can be read, as a list: Respell's.</summary>
        private void AskReading(IReadOnlyList<string> names, int current, Action<int> take)
        {
            var dialog = _app.OpenDialog();
            var list = new ListBox(dialog, "Chord", names.ToList());
            list.SelectedIndex = Math.Clamp(current, 0, names.Count - 1);
            var ok = new Button(dialog, "OK");
            var cancel = new Button(dialog, "Cancel");
            ok.Activated += () =>
            {
                var chosen = list.SelectedIndex;
                dialog.Close();
                if (chosen < 0)
                    return;
                FromDialog(() => take(chosen));
                _timeline.Landing();
                UpdateTaskName();
            };
            cancel.Activated += dialog.Close;
            _app.SetPrimary(ok);
            _app.SetCancel(cancel);
            list.Focus();
            dialog.AnnounceOpened();
        }

        private void AskGrid() => Ask(_timeline.GridText, text =>
        {
            var numbers = text.Split(new[] { ' ', '/', ':', ',', '.', '-' }, StringSplitOptions.RemoveEmptyEntries);
            if (numbers.Length is < 1 or > 2 || numbers.Any(n => n.Length > 4 || !n.All(char.IsAsciiDigit)))
                return "Type a length as a fraction of a whole note, like 1/8";
            var top = numbers.Length == 2 ? long.Parse(numbers[0]) : 1;
            var bottom = long.Parse(numbers[^1]);
            if (top == 0 || bottom == 0)
                return "Type a length as a fraction of a whole note, like 1/8";
            if (_timeline.SetGrid(new Fraction(top, bottom)) is { } problem)
                return problem;
            return null;
        });

        /// <summary>What the piece starts with: its tempo, its time
        /// signature and its key, which are the first bar's.</summary>
        private void ProjectSettings()
        {
            var score = _session.Score;
            var dialog = _app.OpenDialog();
            var tempo = new EditBox(dialog, "Tempo")
            {
                Text = score.TempoAt(0).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
            };
            var time = new EditBox(dialog, "Time signature") { Text = $"{score.TimeAt(0).Beats}/{score.TimeAt(0).Unit}" };
            var keys = Enumerable.Range(-7, 15).Select(f => $"{MajorKeyNames[f + 7]} Major, {MinorKeyNames[f + 7]} Minor").ToList();
            var key = new ListBox(dialog, "Key", keys);
            key.SelectedIndex = Math.Clamp(score.KeyAt(0).Fifths + 7, 0, 14);
            var ok = new Button(dialog, "OK");
            var cancel = new Button(dialog, "Cancel");
            ok.Activated += () =>
            {
                if (!double.TryParse(tempo.Text.Trim(), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var bpm) || bpm < 10 || bpm > 400)
                {
                    _app.Announce("Type the tempo in quarter notes a minute, from 10 to 400");
                    return;
                }
                var parts = time.Text.Split(new[] { '/', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 2 || !int.TryParse(parts[0], out var beats) || !int.TryParse(parts[1], out var unit)
                    || beats < 1 || beats > 32 || unit is not (1 or 2 or 4 or 8 or 16 or 32))
                {
                    _app.Announce("Type a time signature like 3/4");
                    return;
                }
                var signature = new TimeSig(beats, unit);
                if (signature != score.TimeAt(0) && score.TimeWouldCut(0, signature))
                {
                    _app.Announce($"{Words.Time(signature)} can't be set: notes would be cut off. Shorten or delete what is past its end first.");
                    return;
                }
                var fifths = Math.Max(0, key.SelectedIndex) - 7;
                dialog.Close();
                // Only what was changed is said, and with nothing changed
                // there is nothing to say or to undo.
                var changed = new List<string>();
                if (Math.Abs(bpm - score.TempoAt(0)) > 0.005)
                    changed.Add(Words.Tempo(bpm));
                if (signature != score.TimeAt(0))
                    changed.Add(Words.Time(signature));
                if (fifths != score.KeyAt(0).Fifths)
                    changed.Add(keys[fifths + 7]);
                if (changed.Count == 0)
                    return;
                FromDialog(() => Change("project settings", string.Join(", ", changed), () =>
                {
                    var first = _session.Score.Bars[0];
                    first.Tempo = bpm;
                    first.Time = signature;
                    if (_session.Score.KeyAt(0).Fifths != fifths)
                        first.Key = new KeySig(fifths, false, Paired: true);
                    if (_session.Pos.Bar == 0 && _session.Pos.Offset >= signature.Length)
                        _session.Pos = new Pos(0, Fraction.Zero);
                }));
            };
            cancel.Activated += dialog.Close;
            _app.SetPrimary(ok);
            _app.SetCancel(cancel);
            tempo.Focus();
            dialog.AnnounceOpened();
        }

        /// <summary>How much to humanize by, as two sliders, kept for
        /// the next time: nothing in either leaves that side alone.</summary>
        private void AskHumanize()
        {
            var dialog = _app.OpenDialog();
            var timing = new Slider(dialog, "Timing", _settings.HumanizeMilliseconds, 0, 60, 1, 5, " milliseconds");
            var velocity = new Slider(dialog, "Velocity", _settings.HumanizeVelocity, 0, 40, 1, 5);
            var ok = new Button(dialog, "OK");
            var cancel = new Button(dialog, "Cancel");
            ok.Activated += () =>
            {
                _settings.HumanizeMilliseconds = timing.Number;
                _settings.HumanizeVelocity = (int)velocity.Number;
                dialog.Close();
                _timeline.Humanize(timing.Number, (int)velocity.Number);
            };
            cancel.Activated += dialog.Close;
            _app.SetPrimary(ok);
            _app.SetCancel(cancel);
            timing.Focus();
            dialog.AnnounceOpened();
        }

        /// <summary>What Quantize is to do, as two lists, kept for the
        /// next time: what goes to the grid, and what becomes of notes
        /// that run into the next.</summary>
        private void AskQuantize()
        {
            var dialog = _app.OpenDialog();
            var what = new ListBox(dialog, "Quantize", new[] { "Position", "Position and length" });
            what.SelectedIndex = Math.Clamp(_settings.QuantizeWhat, 0, 1);
            var legato = new ListBox(dialog, "Slurs", new[] { "Keep as they are", "Where notes overlap", "Every note", "None" });
            legato.SelectedIndex = Math.Clamp(_settings.QuantizeSlurs, 0, 3);
            var ok = new Button(dialog, "OK");
            var cancel = new Button(dialog, "Cancel");
            ok.Activated += () =>
            {
                _settings.QuantizeWhat = Math.Max(0, what.SelectedIndex);
                _settings.QuantizeSlurs = Math.Max(0, legato.SelectedIndex);
                dialog.Close();
                _timeline.Quantize((TimelineView.QuantizeWhat)_settings.QuantizeWhat,
                    (TimelineView.QuantizeSlurs)_settings.QuantizeSlurs);
            };
            cancel.Activated += dialog.Close;
            _app.SetPrimary(ok);
            _app.SetCancel(cancel);
            what.Focus();
            dialog.AnnounceOpened();
        }

        /// <summary>A decimal as an exact fraction: 2.5 is 5 over 2.</summary>
        private static Fraction? ParseDecimal(string text)
        {
            var point = text.IndexOf('.');
            var digits = point < 0 ? text : text.Remove(point, 1);
            if (digits.Length == 0 || digits.Length > 9 || !digits.All(char.IsAsciiDigit))
                return null;
            var places = point < 0 ? 0 : text.Length - point - 1;
            return new Fraction(long.Parse(digits), (long)Math.Pow(10, places));
        }

        // -- Events and tracks --

        /// <summary>A change to the score from a command: kept for undo,
        /// said, and the timeline read again where it now differs.</summary>
        private void Change(string what, string said, Action change)
        {
            _session.Remember(what);
            change();
            SyncTracks();
            if (_fromDialog)
            {
                // Where the dialog goes back to is read, and is the whole of it.
                _timeline.Landing();
                UpdateTaskName();
                return;
            }
            _app.Announce(said);
            _timeline.Reset();
            _app.Quiet();
            UpdateTaskName();
        }

        /// <summary>A dialog's OK is being taken. What it did is not said:
        /// the user typed it, nothing went wrong, and they are going back
        /// to where they were, which is read as any landing is. What is
        /// wrong is still said.</summary>
        private bool _fromDialog;

        /// <summary>Says how a command came out, unless a dialog asked.</summary>
        private void Tell(string outcome)
        {
            if (!_fromDialog)
                _app.Announce(outcome);
        }

        private void FromDialog(Action take)
        {
            _fromDialog = true;
            try
            {
                take();
            }
            finally
            {
                _fromDialog = false;
            }
        }

        private int EventBar()
        {
            var bar = _session.Pos.Bar;
            _session.Score.EnsureBars(bar + 1);
            return bar;
        }

        private void SetKey(KeySig key) =>
            Change("key", Words.Key(key), () => _session.Score.Bars[EventBar()].Key = key);

        private void SetTime(TimeSig time)
        {
            var bar = _session.Pos.Bar;
            if (_session.Score.TimeWouldCut(bar, time))
            {
                _app.Announce($"{Words.Time(time)} can't be set: notes would be cut off. Shorten or delete what is past its end first.");
                return;
            }
            Change("time signature", Words.Time(time), () =>
            {
                _session.Score.Bars[EventBar()].Time = time;
                if (_session.Pos.Offset >= time.Length)
                    _session.Pos = new Pos(bar, Fraction.Zero);
            });
        }

        private void AskTime()
        {
            var now = _session.Score.TimeAt(_session.Pos.Bar);
            Ask($"{now.Beats}/{now.Unit}", text =>
            {
                var parts = text.Split(new[] { '/', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 2 || !int.TryParse(parts[0], out var beats) || !int.TryParse(parts[1], out var unit)
                    || beats < 1 || beats > 32 || unit is not (1 or 2 or 4 or 8 or 16 or 32))
                    return "Type a time signature like 3/4";
                SetTime(new TimeSig(beats, unit));
                return null;
            });
        }

        private void AskTempo()
        {
            var now = _session.Score.TempoAt(_session.Pos.Bar);
            Ask(now.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), text =>
            {
                if (!double.TryParse(text, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var tempo) || tempo < 10 || tempo > 400)
                    return "Type quarter notes a minute, from 10 to 400";
                Change("tempo", Words.Tempo(tempo), () => _session.Score.Bars[EventBar()].Tempo = tempo);
                return null;
            });
        }

        private void SetClef(Clef clef)
        {
            var track = _session.Track;
            Change("clef", Words.ClefName(clef), () =>
            {
                foreach (var other in _session.Score.Tracks.Where(t => t.Part == track.Part && t.Staff == track.Staff))
                    other.Clef = clef;
            });
        }

        private Track AddTrack(Track track, int index)
        {
            var score = _session.Score;
            while (track.Measures.Count < score.Bars.Count)
                track.Measures.Add(new List<Element>());
            score.Tracks.Insert(index, track);
            _session.TrackIndex = index;
            return track;
        }

        private void NewTrack()
        {
            var score = _session.Score;
            // Its name is asked for as it is made, with the next number's
            // there to take; Escape makes no track.
            AskInstrument(InstrumentFor.NewTrack);
        }

        private void NewVoice()
        {
            var score = _session.Score;
            var current = _session.Track;
            var siblings = score.Tracks.Where(t => t.Part == current.Part).ToList();
            var voice = siblings.Max(t => t.Voice) + 1;
            var partName = current.PartName.Length > 0 ? current.PartName : current.Name;
            // Named as it is made, as a track is; Escape makes none.
            Ask($"{partName}, voice {siblings.Count(t => t.Staff == current.Staff) + 1}", name =>
            {
                if (name.Length == 0)
                    return "Type a name";
                Change("new voice", name, () => AddTrack(new Track
                {
                    Name = name,
                    PartName = partName,
                    Part = current.Part,
                    Staff = current.Staff,
                    Voice = voice,
                    Clef = current.Clef,
                    Program = current.Program,
                }, _session.Score.Tracks.FindLastIndex(t => t.Part == current.Part) + 1));
                return null;
            });
        }

        private void RenameTrack()
        {
            // In the sections list, F2 names the section.
            if (_app.FocusedWidget == _sections)
            {
                RenameSection();
                return;
            }
            if (Target() is { IsBus: true } strip)
            {
                var bus = _mixer.Mix.Buses.First(b => b.Id == strip.Id);
                Ask(bus.Name, text =>
                {
                    if (text.Length == 0)
                        return "Type a name";
                    _session.Remember("rename", aside: true);
                    // The bus as the mix has it now: a step of undo may have put another in its place.
                    _mixer.Mix.Buses.First(b => b.Id == strip.Id).Name = text;
                    _mixer.Touch();
                    AfterMix();
                    return null;
                });
                return;
            }
            if (Target().IsMaster)
            {
                _app.Announce("Can't rename the master");
                return;
            }
            var track = _session.Track;
            Ask(track.Name, text =>
            {
                if (text.Length == 0)
                    return "Type a name";
                Change("rename", text, () =>
                {
                    // The only track of its part names the part too.
                    if (_session.Score.Tracks.Count(t => t.Part == track.Part) == 1)
                        track.PartName = text;
                    track.Name = text;
                });
                return null;
            });
        }

        private void DeleteTrack()
        {
            if (Target() is { IsBus: true } strip)
            {
                var name = StripName(strip);
                _app.Confirm($"Delete the bus {name}?", () =>
                {
                    _session.Remember("delete bus", aside: true);
                    _mixer.RemoveBus(strip.Id);
                    _app.Announce($"Deleted {name}");
                    AfterMix();
                });
                return;
            }
            if (Target().IsMaster)
            {
                _app.Announce("Can't delete the master");
                return;
            }
            var score = _session.Score;
            if (score.Tracks.Count == 1)
            {
                _app.Announce("Can't delete the only track");
                return;
            }
            var track = _session.Track;
            void Remove() => Change("delete track", $"Deleted {track.Name}", () =>
            {
                score.Tracks.Remove(track);
                _session.TrackIndex = Math.Min(_session.TrackIndex, score.Tracks.Count - 1);
            });
            if (track.Measures.Any(m => m.Count > 0))
                _app.Confirm($"Delete {track.Name} and everything in it?", Remove);
            else
                Remove();
        }

        // -- The mixer --

        /// <summary>After the mix changed: the engine's strips, the list
        /// beside the timeline, and the name that says there is
        /// something to save.</summary>
        private void AfterMix()
        {
            _mixer.Reconcile(_session.Score);
            _playback.Sync(_session.Score, _mixer.StripOfPart);
            SyncTracks();
            if (!_fromDialog)
                _app.Quiet();
            UpdateTaskName();
        }

        /// <summary>The strip's settings as a dialog of sliders, each
        /// heard as it moves: its level, pan, mute and solo, and the level
        /// of each of its sends. A level at the bottom of its slider is off.</summary>
        private bool _mixerOpen;

        /// <summary>Puts the mixer dialog's controls where the mix has
        /// them, while it is open: after an undo or redo, which puts
        /// another mix in the place of the one they were set from.</summary>
        private Action? _mixerShows;

        private void OpenMixer()
        {
            // One at a time: the program's commands answer in a dialog too.
            if (_mixerOpen)
                return;
            _mixerOpen = true;
            var strip = Target();
            // The strip's settings as the mix has them now, asked for each
            // time: a step of undo replaces the mix, and what was held
            // from before it would be nobody's.
            StripSetting Now() => _mixer.Setting(strip);
            const double Bottom = -60;
            var shows = new List<Action>();
            var dialog = _app.OpenDialog();
            var volume = new Slider(dialog, "Volume", Math.Max(Now().Db, Bottom), Bottom, 12, 1, 6, " dB");
            volume.Changed += () =>
            {
                // Set from the mix, as after an undo, it is no change to keep.
                var db = volume.Number <= Bottom ? -90 : volume.Number;
                if (db == Now().Db || (db == -90 && Now().Db <= Bottom))
                    return;
                _session.RememberOnce($"volume of {StripName(strip)}", aside: true);
                Now().Db = db;
                _mixer.Changed(strip);
                UpdateTaskName();
            };
            shows.Add(() => volume.Number = Math.Max(Now().Db, Bottom));
            // Space plays from a slider, as it does from the timeline; on a
            // check box it is the box's own.
            void Plays(Slider slider) =>
                slider.BindKey(KeyCombo.Plain(Key.Space), KeyPhase.Press, () => TogglePlay(fromStart: false));
            Plays(volume);
            // Each with its automation a Tab on.
            var volumeLane = new EnvelopeView(dialog, _session, _timeline, () => FaderLane(strip, pan: false));
            var pan = new Slider(dialog, "Pan", Now().Pan * 100, -100, 100, 5, 25, "%");
            pan.Changed += () =>
            {
                if (pan.Number / 100 == Now().Pan)
                    return;
                _session.RememberOnce($"pan of {StripName(strip)}", aside: true);
                Now().Pan = pan.Number / 100;
                _mixer.Changed(strip);
                UpdateTaskName();
            };
            shows.Add(() => pan.Number = Now().Pan * 100);
            Plays(pan);
            var panLane = new EnvelopeView(dialog, _session, _timeline, () => FaderLane(strip, pan: true));
            shows.Add(volumeLane.Refresh);
            shows.Add(panLane.Refresh);
            var mute = new CheckBox(dialog, "Mute", Now().Mute);
            mute.Changed += () =>
            {
                if (mute.Checked == Now().Mute)
                    return;
                _session.Remember(mute.Checked ? "mute" : "unmute", aside: true);
                Now().Mute = mute.Checked;
                _mixer.Changed(strip);
                UpdateTaskName();
            };
            shows.Add(() => mute.Checked = Now().Mute);
            if (strip.IsPart)
            {
                var solo = new CheckBox(dialog, "Solo", Now().Solo);
                solo.Changed += () =>
                {
                    if (solo.Checked == Now().Solo)
                        return;
                    _session.Remember(solo.Checked ? "solo" : "unsolo", aside: true);
                    Now().Solo = solo.Checked;
                    _mixer.Changed(strip);
                    UpdateTaskName();
                };
                shows.Add(() => solo.Checked = Now().Solo);
            }
            if (Now().Effect is not null)
            {
                var bypass = new CheckBox(dialog, "Bypass effect", Now().Bypass);
                bypass.Changed += () =>
                {
                    if (bypass.Checked == Now().Bypass)
                        return;
                    _session.Remember(bypass.Checked ? "bypass" : "effect on", aside: true);
                    Now().Bypass = bypass.Checked;
                    _mixer.Changed(strip);
                    UpdateTaskName();
                };
                shows.Add(() => bypass.Checked = Now().Bypass);
            }
            // Where the strip goes: the master, a bus, or nowhere but its sends.
            if (!strip.IsMaster)
            {
                var buses = _mixer.Mix.Buses.Where(b => !(strip.IsBus && b.Id == strip.Id)).Select(b => (b.Id, b.Name)).ToList();
                var options = new[] { "Master" }.Concat(buses.Select(b => b.Name)).Append("Nothing").ToList();
                int Chosen() => Now().Output == -1 ? 0 : Now().Output == -2 ? options.Count - 1
                    : Math.Max(0, buses.FindIndex(b => b.Id == Now().Output) + 1);
                var output = new ListBox(dialog, "Output", options);
                output.SelectedIndex = Chosen();
                // Which input of the bus it goes to, beside where it goes (Rory, 10 December
                // 2026): the bus's own, or a sidechain of its effect. There only for a bus.
                var input = new ListBox(dialog, "Destination", new[] { "Input", "Sidechain 1", "Sidechain 2", "Sidechain 3" });
                void ShowInput()
                {
                    input.Hidden = Now().Output < 0;
                    if (input.SelectedIndex != Now().OutputPort)
                        input.SelectedIndex = Now().OutputPort;
                }
                ShowInput();
                output.Changed += () =>
                {
                    var chosen = output.SelectedIndex;
                    if (chosen < 0 || chosen == Chosen())
                        return;
                    var wanted = chosen == 0 ? -1 : chosen == options.Count - 1 ? -2 : buses[chosen - 1].Id;
                    _session.Remember("output", aside: true);
                    Now().Output = wanted;
                    _mixer.Changed(strip, routing: true);
                    UpdateTaskName();
                    // The engine refuses what would have a strip hear itself.
                    if (Now().Output != wanted)
                    {
                        _app.Announce("Can't send a strip to itself");
                        output.SelectedIndex = Chosen();
                    }
                    ShowInput();
                };
                input.Changed += () =>
                {
                    var chosen = input.SelectedIndex;
                    if (chosen < 0 || chosen == Now().OutputPort || Now().Output < 0)
                        return;
                    _session.Remember("output", aside: true);
                    Now().OutputPort = chosen;
                    _mixer.Changed(strip, routing: true);
                    UpdateTaskName();
                    if (Now().OutputPort != chosen)
                    {
                        _app.Announce("Can't send a strip to itself");
                        output.SelectedIndex = Chosen();
                        ShowInput();
                    }
                };
                shows.Add(() =>
                {
                    if (output.SelectedIndex != Chosen())
                        output.SelectedIndex = Chosen();
                    ShowInput();
                });
            }
            foreach (var (bus, port) in Now().Sends.Select(send => (send.Bus, send.Port)).ToList())
            {
                // The send as the mix has it now; gone, as after an undo, its slider moves nothing.
                SendSetting? Send() => Now().Sends.FirstOrDefault(send => send.Bus == bus && send.Port == port);
                var where = $"{StripName(StripRef.Bus(bus))}{(port > 0 ? " " + Mixer.PortNames[port] : "")}";
                var level = new Slider(dialog, $"Send to {where}", Math.Max(Send()!.Db, Bottom), Bottom, 12, 1, 6, " dB");
                Plays(level);
                level.Changed += () =>
                {
                    var db = level.Number <= Bottom ? -90 : level.Number;
                    if (Send() is not { } now || db == now.Db || (db == -90 && now.Db <= Bottom))
                        return;
                    // At the bottom the send is off, and is gone once the dialog is.
                    _session.RememberOnce($"send to {where}", aside: true);
                    Send()!.Db = level.Number <= Bottom ? -90 : level.Number;
                    _mixer.Changed(strip, routing: true);
                    UpdateTaskName();
                };
                shows.Add(() =>
                {
                    if (Send() is { } send)
                        level.Number = Math.Max(send.Db, Bottom);
                });
            }
            // The strip's CalmSynth, a Tab on from its sliders.
            HoldTrees(dialog, strip);
            _mixerShows = () =>
            {
                foreach (var show in shows)
                    show();
            };
            var close = new Button(dialog, "Close");
            close.Activated += () =>
            {
                Now().Sends.RemoveAll(s => s.Db <= -90);
                _mixerOpen = false;
                _mixerShows = null;
                ReleaseTrees();
                dialog.Close();
                LandOffTrees(always: false);
            };
            _app.SetPrimary(close);
            _app.SetCancel(close);
            volume.Focus();
            dialog.AnnounceOpened();
        }

        /// <summary>The rows of the computer's keyboard as a piano's keys,
        /// as REAPER's virtual keyboard has them: Z to M the white keys of
        /// one octave with S, D, G, H, J its black keys, and Q to P with
        /// the digits above the octave over it. Each row carries on to its
        /// right-hand end (Rory, 11 December 2026): the lower to Slash, an
        /// E, with Semicolon the black key before it, and the upper to the
        /// right bracket, a G, with Equals the black key between the
        /// brackets.</summary>
        private static readonly (char Key, int Semitone)[] ComputerKeys =
        {
            ('z', 0), ('s', 1), ('x', 2), ('d', 3), ('c', 4), ('v', 5), ('g', 6), ('b', 7), ('h', 8), ('n', 9), ('j', 10),
            ('m', 11), (',', 12), ('l', 13), ('.', 14), (';', 15), ('/', 16),
            ('q', 12), ('2', 13), ('w', 14), ('3', 15), ('e', 16), ('r', 17), ('5', 18), ('t', 19), ('6', 20), ('y', 21),
            ('7', 22), ('u', 23), ('i', 24), ('9', 25), ('o', 26), ('0', 27), ('p', 28), ('[', 29), ('=', 30), (']', 31),
        };

        private readonly List<KeyEvent> _computerKeys = new();
        private bool _computerKeyboard;

        /// <summary>The keyboard of the Keyboard dialog, while it is open:
        /// there a letter is a key of the piano, and no command.</summary>
        private Widget? _pianoKeys;
        /// <summary>The note Z plays: the keyboard's centre note, middle C
        /// until it is moved.</summary>
        private int _centre = 60;
        private float _keyVelocity = 0.8f;

        /// <summary>A keyboard played from the computer's: while its dialog
        /// is open the letter keys play the current track, held for as long
        /// as they are held, and what they play is recorded as a MIDI
        /// keyboard's is. Left and Right move it an octave, Up and Down
        /// set how hard it strikes; F9 records and Space plays, as in the
        /// timeline.</summary>
        private void OpenComputerKeyboard()
        {
            if (_computerKeyboard)
                return;
            if (_session.Version + _session.View != _syncedVersion)
                Sync();
            var dialog = _app.OpenDialog();
            // The timeline, a Shift+Tab back from the keyboard, there in step
            // entry, where the keys are notes typed into it (Rory, 12 December
            // 2026). It is the timeline for as long as the dialog is open.
            var timeline = MakeTimeline(dialog);
            timeline.TakeGridOf(_windowTimeline);
            timeline.Hidden = !_settings.KeyboardSteps;
            _dialogTimeline = timeline;
            var versionAtOpen = _session.Version;
            var keys = new CustomWidget(dialog, "Keyboard")
            {
                KeyHelp = "Z plays the centre note, and Z to M the white keys up from it where it is a C, with the keys above "
                    + "the row its black keys, on to Slash; Q to the right bracket are the octave above and on. Left and Right move an octave, Up and Down set "
                    + "the velocity. Control with the right and left brackets are the instrument's next and previous patch. "
                    + "Control with a digit sets the grid, Control with Equals and Dash step it, and with Shift too turn its type. "
                    + "F8 turns step entry on, where each key is a note typed, with Shift held a chord. "
                    + "F9 records, Space plays, Escape closes.",
            };
            _pianoKeys = keys;
            var sounding = new Dictionary<char, int>();
            void Release(char c)
            {
                if (!sounding.Remove(c, out var key))
                    return;
                _engine.NoteOff(_liveStrip, 0x2000_0000 | (uint)key, key);
                _computerKeys.Add(new KeyEvent(_engine.Beat, key, 0, _playback.Playing));
            }
            foreach (var (c, semitone) in ComputerKeys)
            {
                void Strike()
                {
                    var key = _centre + semitone;
                    if (key is < 0 or > 127 || sounding.ContainsKey(c))
                        return;
                    sounding[c] = key;
                    _engine.NoteOn(_liveStrip, 0x2000_0000 | (uint)key, key, _keyVelocity);
                    _computerKeys.Add(new KeyEvent(_engine.Beat, key, _keyVelocity, _playback.Playing));
                }
                // With Shift too, which in step entry holds a chord together;
                // a key coming up is the one binding, whatever is held with it.
                keys.BindKey(KeyCombo.Plain(Key.Char(c)), KeyPhase.Press, Strike);
                keys.BindKey(KeyCombo.WithShift(Key.Char(c)), KeyPhase.Press, () =>
                {
                    // Shift is down, however it was said to be.
                    timeline.ShiftHeld(true);
                    Strike();
                });
                keys.BindKey(KeyCombo.Plain(Key.Char(c)), KeyPhase.Release, () => Release(c));
            }
            keys.BindKey(KeyCombo.Plain(Key.Shift), KeyPhase.Press, () => timeline.ShiftHeld(true));
            // As a real keyboard sends it, with Shift among its own modifiers.
            keys.BindKey(KeyCombo.WithShift(Key.Shift), KeyPhase.Press, () => timeline.ShiftHeld(true));
            keys.BindKey(KeyCombo.Plain(Key.Shift), KeyPhase.Release, () => timeline.ShiftHeld(false));
            // The grid, with Control, the digits and Equals and Dash being keys
            // of the piano, alone and with Shift (Rory, 12 December 2026).
            foreach (var digit in "123456789")
                keys.BindKey(KeyCombo.WithCtrl(Key.Char(digit)), KeyPhase.Press, () =>
                {
                    if (timeline.TakeGridDigit(digit))
                        _app.Announce(timeline.GridName);
                });
            keys.BindKey(KeyCombo.WithCtrl(Key.Char('=')), KeyPhase.Press, () => timeline.StepGrid(1));
            keys.BindKey(KeyCombo.WithCtrl(Key.Char('-')), KeyPhase.Press, () => timeline.StepGrid(-1));
            keys.BindKey(KeyCombo.CtrlShift(Key.Char('=')), KeyPhase.Press, () => timeline.TurnGridType(1));
            keys.BindKey(KeyCombo.CtrlShift(Key.Char('-')), KeyPhase.Press, () => timeline.TurnGridType(-1));
            int Fifths() => _session.Score.KeyAt(Math.Min(_session.Pos.Bar, Math.Max(0, _session.Score.Bars.Count - 1))).Fifths;
            NoteSlider? centre = null;
            void Octave(int by)
            {
                if (_centre + by * 12 is var moved and >= NoteSlider.Lowest and <= NoteSlider.Highest)
                    _centre = moved;
                if (centre is not null)
                    centre.Note = _centre;
                _app.Announce(Words.PitchName(NoteSlider.Spelled(_centre, Fifths())));
            }
            void Velocity(int by)
            {
                _keyVelocity = Math.Clamp((float)Math.Round(_keyVelocity * 10 + by) / 10, 0.1f, 1f);
                _app.Announce($"Velocity {Math.Round(_keyVelocity * 100)}%");
            }
            keys.BindKey(KeyCombo.Plain(Key.Left), KeyPhase.Press, () => Octave(-1));
            keys.BindKey(KeyCombo.Plain(Key.Right), KeyPhase.Press, () => Octave(1));
            keys.BindKey(KeyCombo.Plain(Key.Up), KeyPhase.Press, () => Velocity(1));
            keys.BindKey(KeyCombo.Plain(Key.Down), KeyPhase.Press, () => Velocity(-1));
            // Record is the program's command, and reaches here as it is.
            keys.BindKey(KeyCombo.Plain(Key.Space), KeyPhase.Press, () => TogglePlay(fromStart: false));
            // The instrument's next and previous patch, as Control with the
            // brackets is in its tree: CalmSynth's own, passed on to it.
            void StepPatch(int by)
            {
                if (_controller?.StepPatch(Tag(StripRef.Part(_session.Track.Part), false), by) != true)
                    _app.Announce("No instrument connected on this track yet");
            }
            keys.BindKey(KeyCombo.WithCtrl(Key.Char(']')), KeyPhase.Press, () => StepPatch(1));
            keys.BindKey(KeyCombo.WithCtrl(Key.Char('[')), KeyPhase.Press, () => StepPatch(-1));
            // The note Z plays, a Tab on, as a slider that takes a note typed.
            centre = new NoteSlider(dialog, "Centre note", _centre, Fifths);
            centre.Changed += () => _centre = centre.Note;
            // Then the instrument being played, and its effect.
            HoldTrees(dialog, StripRef.Part(_session.Track.Part));
            // No Close button: Escape is the way out, and one stop fewer
            // between the keyboard and the patch (Rory, 11 December 2026).
            // The dialog is closed here, and SRUI's own close after this
            // finds it shut, so the landing comes after the close as it did.
            dialog.Dismissed += () =>
            {
                foreach (var c in sounding.Keys.ToList())
                    Release(c);
                _computerKeyboard = false;
                _pianoKeys = null;
                // The window's timeline is the timeline again, on the grid
                // this one came to, and reads where the cursor now is.
                _dialogTimeline = null;
                _windowTimeline.TakeGridOf(timeline);
                if (_session.Version != versionAtOpen)
                    _windowTimeline.Reread();
                else
                    _windowTimeline.Landing();
                ReleaseTrees();
                dialog.Close();
                LandOffTrees(always: true);
            };
            _computerKeyboard = true;
            keys.Focus();
            dialog.AnnounceOpened();
        }

        private void Fader(double by)
        {
            var strip = Target();
            var setting = _mixer.Setting(strip);
            _session.RememberOnce($"volume of {StripName(strip)}", aside: true);
            setting.Db = Math.Clamp(Math.Round(setting.Db + by, 1), -90, 12);
            _mixer.Changed(strip);
            _app.Announce(Mixer.Db(setting.Db));
            UpdateTaskName();
        }

        private void AskVolume()
        {
            var strip = Target();
            var setting = _mixer.Setting(strip);
            Ask(setting.Db.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture), text =>
            {
                if (!double.TryParse(text.Replace("dB", "", StringComparison.OrdinalIgnoreCase).Trim(),
                        System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var db)
                    || db > 12)
                    return "Type a level in dB, 12 at most; 0 is as it comes";
                _session.RememberOnce($"volume of {StripName(strip)}", aside: true);
                setting.Db = Math.Max(db, -90);
                _mixer.Changed(strip);
                UpdateTaskName();
                return null;
            });
        }

        private void Pan(double by)
        {
            var strip = Target();
            var setting = _mixer.Setting(strip);
            _session.RememberOnce($"pan of {StripName(strip)}", aside: true);
            setting.Pan = by == 0 ? 0 : Math.Clamp(Math.Round(setting.Pan + by, 2), -1, 1);
            _mixer.Changed(strip);
            _app.Announce(Mixer.PanName(setting.Pan));
            UpdateTaskName();
        }

        private void ToggleMute()
        {
            var strip = Target();
            var setting = _mixer.Setting(strip);
            _session.Remember(setting.Mute ? "unmute" : "mute", aside: true);
            setting.Mute = !setting.Mute;
            _mixer.Changed(strip);
            _app.Announce(setting.Mute ? "Muted" : "Unmuted");
            UpdateTaskName();
        }

        private void ToggleSolo()
        {
            var strip = Target();
            if (!strip.IsPart)
            {
                _app.Announce("Can't solo a bus or the master");
                return;
            }
            var setting = _mixer.Setting(strip);
            _session.Remember(setting.Solo ? "unsolo" : "solo", aside: true);
            setting.Solo = !setting.Solo;
            _mixer.Changed(strip);
            _app.Announce(setting.Solo ? "Soloed" : "Unsoloed");
            UpdateTaskName();
        }

        /// <summary>Everything a strip is set to, in one sentence.</summary>
        private void SayStrip()
        {
            var strip = Target();
            var setting = _mixer.Setting(strip);
            var said = new List<string> { Mixer.Db(setting.Db), Mixer.PanName(setting.Pan) };
            if (setting.Mute)
                said.Add("muted");
            if (setting.Solo)
                said.Add("soloed");
            if (strip.IsPart)
                said.Add(Appearances.NameOf(_session.Score.Tracks.First(t => t.Part == strip.Id)));
            if (strip.IsPart && SameAs(strip.Id) is { Length: > 0 } same)
                said.Add($"same instrument as {same}");
            if (setting.Effect is not null)
                said.Add(setting.Bypass ? "effect bypassed" : "effect");
            if (!strip.IsMaster && setting.Output != -1)
                said.Add(setting.Output == -2 ? "to nothing" : $"to {StripName(StripRef.Bus(setting.Output))}"
                    + (setting.OutputPort > 0 ? " " + Mixer.PortNames[setting.OutputPort] : ""));
            foreach (var send in setting.Sends)
                said.Add($"sends to {StripName(StripRef.Bus(send.Bus))}{(send.Port > 0 ? " " + Mixer.PortNames[send.Port] : "")} at {Mixer.Db(send.Db)}");
            _app.Announce($"{StripName(strip)}: {string.Join(", ", said)}");
        }

        /// <summary>A list to choose one of, and OK.</summary>
        private void Choose(string name, IReadOnlyList<string> options, int current, Action<int> take)
        {
            var dialog = _app.OpenDialog();
            var list = new ListBox(dialog, name, options);
            list.SelectedIndex = Math.Clamp(current, 0, Math.Max(0, options.Count - 1));
            var ok = new Button(dialog, "OK");
            ok.Activated += () =>
            {
                var chosen = list.SelectedIndex;
                dialog.Close();
                if (chosen >= 0)
                    take(chosen);
            };
            _app.SetPrimary(ok);
            list.Focus();
            dialog.AnnounceOpened();
        }

        /// <summary>Which instrument the track is: its name in the score
        /// and in print. Every one of them plays the same patch for now,
        /// a CalmSynth with a filtered saw, which is the track's own to
        /// change in its tree.</summary>
        // -- Instruments --

        /// <summary>What a track can be made as: a sound to start from,
        /// what it appears as unless another is chosen, and what is
        /// asked of its CalmSynth once that has connected (Rory, 10
        /// December 2026). Each is listed by its name, a comma, and what
        /// it does.</summary>
        /// <param name="Opens">What is asked opens a dialog.</param>
        private sealed record Preset(string Name, string Description, string Appearance, Func<byte[]?> State,
            Func<EmbeddedController, string, bool>? Then = null, bool Opens = false);

        private static readonly Preset[] Presets =
        {
            // No state of its own: the instrument every track has started with.
            new("Keyboard", "starts with a basic but tasteful polyphonic velocity-sensitive synthesizer sound, "
                + "useful for composing but not a good start for raw sound design", "keyboard", () => null),
            new("Synth", "loads your own CalmSynth initialize preset and makes no further changes", "synth",
                () => Mixer.OwnStart),
            new("Monosynth", "loads your own CalmSynth initialize preset and sets polyphony to mono with glide", "synth",
                () => Mixer.OwnStart, (controller, tag) => controller.MakeMono(tag)),
            new("Drum", "creates a monophonic, velocity-sensitive sampler and takes you to its preview-automatic browse "
                + "dialog. Key tracking will be disabled, so every note plays the sample at its original pitch",
                "drum.group.set", () => Mixer.StateOf("drum.calmsynth"),
                (controller, tag) => controller.ChooseSample(tag, findRoot: false), Opens: true),
            new("Sample note", "creates a polyphonic, velocity-sensitive sampler and takes you to its preview-automatic "
                + "browse dialog. Key tracking will be enabled and we will attempt to detect the root key automatically",
                "keyboard", () => Mixer.StateOf("sample.calmsynth"),
                (controller, tag) => controller.ChooseSample(tag, findRoot: true), Opens: true),
        };

        private const string KeepSound = "Current sound, keeps this track's instrument as it is";

        /// <summary>What a part is called: its instrument's name.</summary>
        private string PartCalled(int part) =>
            _session.Score.Tracks.FirstOrDefault(t => t.Part == part) is { } track
                ? track.PartName.Length > 0 ? track.PartName : track.Name : "";

        /// <summary>The names of the tracks whose instrument a part's is
        /// the same as, "Bass and Lead"; empty where it is its own.</summary>
        private string SameAs(int part) =>
            string.Join(" and ", _mixer.Same(part).Where(p => p != part).Select(PartCalled));

        /// <summary>What <see cref="Mixer.Links"/> was when CalmSynth's
        /// controller was last told which instances are the same.</summary>
        private long _links = -1;

        /// <summary>When a plugin last said its patch had changed, until
        /// the parts that are the same instrument have been looked at.</summary>
        private double? _patchChanged;

        /// <summary>Keeps the tracks that are the same instrument the same
        /// (Rory, 11 December 2026). CalmSynth's controller is told which
        /// instances they are, and sends what is done in the tree of one
        /// to the others as it is done (<c>EmbeddedController.Mirror</c>):
        /// Rory's way, each change by itself, where giving each the
        /// other's whole state would start its sounding notes afresh at
        /// every one. The whole state is for the start, and for patches
        /// found no longer the same half a second after the last change.</summary>
        private void KeepSame(bool changed)
        {
            var now = _app.PreciseNow.TotalMilliseconds;
            if (_mixer.Links != _links)
            {
                _links = _mixer.Links;
                foreach (var track in _session.Root.Tracks.DistinctBy(t => t.Part))
                    _controller?.Mirror(Tag(StripRef.Part(track.Part), false),
                        _mixer.Same(track.Part).Where(p => p != track.Part).Select(p => Tag(StripRef.Part(p), false)).ToList());
            }
            if (changed)
                _patchChanged = now;
            var settled = _patchChanged is { } since && now - since > 500;
            if (settled)
                _patchChanged = null;
            _mixer.Follow(settled, part => _controller?.Focused(Tag(StripRef.Part(part), false)) == true);
        }

        /// <summary>What is still to be asked of an instrument's
        /// CalmSynth, which connects a moment after it is made: by its
        /// tag, since when, and which connection had that tag before it
        /// was made, so that what answers is not the instrument that was
        /// there before. Until 11 December 2026 that was told by seeing
        /// the tag with no instance, or failing that by a second and a
        /// half going by: and an instrument put in place of another is
        /// never seen so, the new one connecting before the old is heard
        /// to go, which was a second and a half before a first drum
        /// track's file dialog (Rory: "making a drum track the first time
        /// makes you wait about 1.5 seconds").</summary>
        private readonly List<(string Tag, Func<EmbeddedController, string, bool> Then, double Since, int? Before)> _afterLoad = new();

        /// <summary>Asks each instrument made what its preset asks of it,
        /// once it has connected and no dialog is in the way; one that
        /// has not answered in fifteen seconds is not coming.</summary>
        private void AfterLoads()
        {
            var now = _app.PreciseNow.TotalMilliseconds;
            if (_controller is null)
                _afterLoad.Clear();
            // The reading held for a dialog that is coming is let go once it
            // has come, and after three seconds if it has not.
            if (_heldSince is { } held && (_afterLoad.Count == 0 || now - held > 3000))
            {
                _heldSince = null;
                _app.ReleaseReading();
            }
            if (_afterLoad.Count == 0 || _controller is null)
                return;
            for (var i = _afterLoad.Count - 1; i >= 0; i--)
            {
                var (tag, then, since, before) = _afterLoad[i];
                var late = now - since > 15_000;
                if (_controller.Connection(tag) is { } connection && connection != before && !_app.HasOpenDialog
                    && then(_controller, tag))
                    late = true;
                if (late)
                    _afterLoad.RemoveAt(i);
            }
        }

        /// <summary>Since when the reading has been held: an instrument
        /// whose preset opens a dialog of its own, a sampler's file
        /// dialog, a moment after the instrument dialog has closed. The
        /// timeline between the two is not read, to be cut off by the
        /// dialog that follows (Rory, 10 December 2026: "you briefly see
        /// the main window flash before the dialog appears").</summary>
        private double? _heldSince;

        private enum InstrumentFor { NewTrack, NewProject, Track }

        /// <summary>The instrument dialog (Rory, 10 December 2026): what a
        /// new track is made as, or a new project's first track, or with
        /// Control+I what the current track becomes. Its tab stops are
        /// the instrument, the name, and the appearance. For a track
        /// that is there already the first instrument is the one it
        /// has, so that a name or an appearance is changed without the
        /// sound being lost. The appearance follows the instrument until
        /// one is chosen, and the name follows both until it is typed
        /// over; a track's own name, typed some other time, is left.</summary>
        private void AskInstrument(InstrumentFor what)
        {
            if (what == InstrumentFor.Track && Target() is { IsPart: false })
            {
                _app.Announce("Only a track has an instrument");
                return;
            }
            var score = _session.Score;
            var existing = what == InstrumentFor.NewTrack ? null : _session.Track;
            var keeps = what == InstrumentFor.Track;
            var others = score.Tracks.Where(t => existing is null || t.Part != existing.Part)
                .Select(t => t.PartName.Length > 0 ? t.PartName : t.Name).ToHashSet();
            string Numbered(string name)
            {
                if (!others.Contains(name))
                    return name;
                var number = 2;
                while (others.Contains($"{name} {number}"))
                    number++;
                return $"{name} {number}";
            }
            var was = existing is null ? "" : existing.PartName.Length > 0 ? existing.PartName : existing.Name;
            // A name the program gave is one it may change: a preset's, an
            // appearance's, or Track and a number, numbered or not.
            bool Given(string name)
            {
                var bare = name.TrimEnd("0123456789".ToCharArray()).TrimEnd();
                return bare == "Track" || Presets.Any(p => p.Name == bare || p.Name == name)
                    || Appearances.All.Any(a => a.Name == bare || a.Name == name);
            }

            // What the list offers: the sound the track has; that sound to itself, where it
            // is the same as another track's; the presets; and each other track's instrument,
            // to be the same as (Rory, 11 December 2026).
            var entries = new List<(string Text, Preset? Preset, int? Same, bool Apart)>();
            var shared = existing is null ? "" : SameAs(existing.Part);
            if (keeps)
                entries.Add((shared.Length > 0 ? $"{KeepSound}, the same as {shared}" : KeepSound, null, null, false));
            if (keeps && shared.Length > 0)
                entries.Add(($"Own copy, keeps the sound and stops sharing its patch with {shared}", null, null, true));
            entries.AddRange(Presets.Select(p => ($"{p.Name}, {p.Description}", (Preset?)p, (int?)null, false)));
            if (what != InstrumentFor.NewProject)
                foreach (var part in score.Tracks.Select(t => t.Part).Distinct()
                             .Where(p => existing is null || _mixer.Root(p) != _mixer.Root(existing.Part)))
                    entries.Add(($"Same as {PartCalled(part)}, shares the patch of {PartCalled(part)}: each track has its own notes, "
                        + "level and effect, and a change to the patch from either track changes both", null, part, false));
            var dialog = _app.OpenDialog();
            var list = new ListBox(dialog, "Instrument", entries.Select(e => e.Text).ToList());
            var box = new EditBox(dialog, "Name");
            var appearances = new ListBox(dialog, "Appearance", Appearances.All.Select(a => a.Name).ToList());
            var ok = new Button(dialog, "OK");
            var cancel = new Button(dialog, "Cancel");

            (string Text, Preset? Preset, int? Same, bool Apart) Entry() => entries[Math.Clamp(list.SelectedIndex, 0, entries.Count - 1)];
            Preset? Chosen() => Entry().Preset;
            int Usual() =>
                Chosen() is { } preset ? Math.Max(0, Appearances.All.ToList().FindIndex(a => a.Id == preset.Appearance))
                    : Math.Max(0, Appearances.All.ToList().FindIndex(a =>
                        a.Id == (Entry().Same is { } like ? score.Tracks.First(t => t.Part == like).Instrument : existing?.Instrument)));
            var picked = false;
            var syncing = true;
            appearances.SelectedIndex = Usual();
            syncing = false;
            string Auto() => picked ? Numbered(Appearances.All[Math.Max(0, appearances.SelectedIndex)].Name)
                : Chosen() is { } preset ? Numbered(preset.Name) : Entry().Same is { } like ? Numbered(PartCalled(like)) : was;
            var named = what == InstrumentFor.NewTrack || Given(was);
            var auto = what == InstrumentFor.Track ? was : Auto();
            box.Text = auto;
            void Rename()
            {
                if (!named || box.Text.Trim() != auto)
                    return;
                box.Text = auto = Auto();
            }
            list.Changed += () =>
            {
                if (!picked)
                {
                    syncing = true;
                    appearances.SelectedIndex = Usual();
                    syncing = false;
                }
                Rename();
            };
            appearances.Changed += () =>
            {
                if (syncing)
                    return;
                picked = true;
                Rename();
            };
            ok.Activated += () =>
            {
                var name = box.Text.Trim();
                if (name.Length == 0)
                {
                    _app.Announce("Type a name");
                    return;
                }
                var preset = Chosen();
                var entry = Entry();
                var appearance = Appearances.All[Math.Max(0, appearances.SelectedIndex)];
                dialog.Close();
                FromDialog(() => Change(what == InstrumentFor.NewTrack ? "new track" : "instrument", name, () =>
                {
                    var now = _session.Score;
                    int part;
                    if (existing is null)
                    {
                        part = now.Tracks.Max(t => t.Part) + 1;
                        var two = appearance.Second is not null;
                        var first = AddTrack(new Track { Name = two ? $"{name}, staff 1" : name, PartName = name, Part = part },
                            now.Tracks.Count);
                        if (two)
                            AddTrack(new Track { Name = $"{name}, staff 2", PartName = name, Part = part, Staff = 2 }, now.Tracks.Count);
                        _session.TrackIndex = now.Tracks.IndexOf(first);
                    }
                    else
                    {
                        part = existing.Part;
                        var tracks = now.Tracks.Where(t => t.Part == part).ToList();
                        // A track of the part is named for it and for its staff or voice.
                        foreach (var track in tracks)
                        {
                            track.Name = track.Name == was ? name
                                : track.Name.StartsWith(was + ",", StringComparison.Ordinal) ? name + track.Name[was.Length..] : track.Name;
                            track.PartName = name;
                        }
                        // A new project's first track is of two staves where its appearance is.
                        if (what == InstrumentFor.NewProject && appearance.Second is not null && tracks.Count == 1)
                        {
                            tracks[0].Name = $"{name}, staff 1";
                            var at = _session.TrackIndex;
                            AddTrack(new Track { Name = $"{name}, staff 2", PartName = name, Part = part, Staff = 2 }, now.Tracks.Count);
                            _session.TrackIndex = at;
                        }
                    }
                    Appearances.Apply(now, part, appearance);
                    if (entry.Same is { } leader)
                        _mixer.SetSame(StripRef.Part(part), leader);
                    else if (entry.Apart)
                        _mixer.SetApart(StripRef.Part(part));
                    if (preset is null)
                        return;
                    _mixer.SetInstrument(StripRef.Part(part), preset.State());
                    if (preset.Then is { } then)
                        _afterLoad.Add((Tag(StripRef.Part(part), false), then, _app.PreciseNow.TotalMilliseconds,
                            _controller?.Connection(Tag(StripRef.Part(part), false))));
                }));
                // A new project starts as it is made: nothing to save yet.
                if (what == InstrumentFor.NewProject)
                {
                    Sync();
                    _savedVersion = _session.Version;
                    _savedMix = _mixer.Version;
                    UpdateTaskName();
                }
                // After the dialog has closed, which ends a hold of its own accord.
                if (preset is { Opens: true } && _afterLoad.Count > 0)
                {
                    _app.HoldReading();
                    _heldSince = _app.PreciseNow.TotalMilliseconds;
                }
            };
            cancel.Activated += dialog.Close;
            _app.SetPrimary(ok);
            _app.SetCancel(cancel);
            list.Focus();
            dialog.AnnounceOpened();
        }

        /// <summary>Passes the strip's effect over, or stops passing it over.</summary>
        private void ToggleBypass()
        {
            var strip = Target();
            var setting = _mixer.Setting(strip);
            if (setting.Effect is null)
            {
                _app.Announce($"{StripName(strip)} has no effect");
                return;
            }
            _session.Remember(setting.Bypass ? "effect on" : "bypass", aside: true);
            setting.Bypass = !setting.Bypass;
            _mixer.Changed(strip);
            _app.Announce(setting.Bypass ? "Bypassed" : "Effect on");
            UpdateTaskName();
        }

        private void ToggleEffect()
        {
            var strip = Target();
            var setting = _mixer.Setting(strip);
            if (setting.Effect is null)
            {
                _session.Remember("effect", aside: true);
                if (_mixer.SetPlugin(strip, effect: true, Mixer.EffectId) is { } problem)
                {
                    _session.Forget();
                    _app.Announce(problem);
                }
                else
                {
                    _app.Announce($"Effect on {StripName(strip)}");
                    AfterMix();
                }
                return;
            }
            _app.Confirm($"Take the effect off {StripName(strip)}? Its patch goes with it.", () =>
            {
                _session.Remember("remove effect", aside: true);
                _mixer.SetPlugin(strip, effect: true, null);
                _app.Announce("Effect removed");
                AfterMix();
            });
        }

        private void NewBus()
        {
            Ask($"Bus {_mixer.Mix.Buses.Count + 1}", name =>
            {
                if (name.Length == 0)
                    return "Type a name";
                _session.Remember("new bus", aside: true);
                _mixer.AddBus(name);
                AfterMix();
                return null;
            });
        }

        private void AskOutput()
        {
            var strip = Target();
            if (strip.IsMaster)
            {
                _app.Announce("Can't change the master's output");
                return;
            }
            var setting = _mixer.Setting(strip);
            var buses = _mixer.Mix.Buses.Where(b => !(strip.IsBus && b.Id == strip.Id)).ToList();
            var options = new[] { "Master" }.Concat(buses.Select(b => b.Name)).Append("Nothing").ToList();
            var current = setting.Output == -1 ? 0 : setting.Output == -2 ? options.Count - 1
                : buses.FindIndex(b => b.Id == setting.Output) + 1;
            Choose("Output", options, current, chosen =>
            {
                var wanted = chosen == 0 ? -1 : chosen == options.Count - 1 ? -2 : buses[chosen - 1].Id;
                _session.Remember("output", aside: true);
                setting.Output = wanted;
                _mixer.Changed(strip, routing: true);
                // The engine refuses what would have a strip hear itself.
                // Done, nothing is said. The engine refuses what would have a strip hear itself.
                if (setting.Output != wanted)
                    _app.Announce("Can't send a strip to itself");
                UpdateTaskName();
            });
        }

        /// <summary>A send: the bus, which of its inputs, and how loud.
        /// A level of "off" takes it away.</summary>
        private void AskSend()
        {
            var strip = Target();
            if (strip.IsMaster)
            {
                _app.Announce("Can't send from the master");
                return;
            }
            var buses = _mixer.Mix.Buses.Where(b => !(strip.IsBus && b.Id == strip.Id)).ToList();
            if (buses.Count == 0)
            {
                _app.Announce("No buses in this project yet");
                return;
            }
            var setting = _mixer.Setting(strip);
            var dialog = _app.OpenDialog();
            var to = new ListBox(dialog, "Send to", buses.Select(b => b.Name).ToList());
            var port = new ListBox(dialog, "Input", new[] { "Input", "Sidechain 1", "Sidechain 2", "Sidechain 3" });
            var level = new EditBox(dialog, "Level in dB") { Text = "0" };
            void ShowLevel()
            {
                if (to.SelectedIndex < 0 || port.SelectedIndex < 0)
                    return;
                var now = setting.Sends.FirstOrDefault(s => s.Bus == buses[to.SelectedIndex].Id && s.Port == port.SelectedIndex);
                level.Text = now is null ? "0" : now.Db.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
            }
            to.Changed += ShowLevel;
            port.Changed += ShowLevel;
            to.SelectedIndex = 0;
            port.SelectedIndex = 0;
            ShowLevel();
            var ok = new Button(dialog, "OK");
            ok.Activated += () =>
            {
                var text = level.Text.Replace("dB", "", StringComparison.OrdinalIgnoreCase).Trim();
                var off = text.Equals("off", StringComparison.OrdinalIgnoreCase) || text.Length == 0;
                if (!off && (!double.TryParse(text, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out _) || double.Parse(text,
                        System.Globalization.CultureInfo.InvariantCulture) > 12))
                {
                    _app.Announce("Type a level in dB, 12 at most, or off");
                    return;
                }
                var bus = buses[Math.Max(0, to.SelectedIndex)];
                var input = Math.Max(0, port.SelectedIndex);
                _session.Remember("send", aside: true);
                setting.Sends.RemoveAll(s => s.Bus == bus.Id && s.Port == input);
                var db = off ? -90 : Math.Max(-90, double.Parse(text, System.Globalization.CultureInfo.InvariantCulture));
                if (db > -90)
                    setting.Sends.Add(new SendSetting { Bus = bus.Id, Port = input, Db = db });
                _mixer.Changed(strip, routing: true);
                dialog.Close();
                UpdateTaskName();
            };
            _app.SetPrimary(ok);
            to.Focus();
            dialog.AnnounceOpened();
        }

        /// <summary>Turns the metronome through its three ways: off,
        /// while recording, and whenever the piece plays.</summary>
        private void CycleMetronome()
        {
            _playback.Metronome = (MetronomeMode)(((int)_playback.Metronome + 1) % 3);
            _settings.MetronomeMode = (int)_playback.Metronome;
            _playback.MetronomeChanged(_session.Score);
            _app.Announce(_playback.Metronome switch
            {
                MetronomeMode.Off => "Metronome off",
                MetronomeMode.Recording => "Metronome when recording",
                _ => "Metronome on",
            });
        }

        /// <summary>How loud the metronome is, and whether it clicks the
        /// divisions of a beat in compound time. The level is heard from
        /// the next click; the divisions from the next time it plays.</summary>
        private void MetronomeSettings()
        {
            var dialog = _app.OpenDialog();
            var volume = new Slider(dialog, "Volume", _settings.MetronomeDb, -30, 6, 1, 6, " dB");
            volume.Changed += () =>
            {
                _settings.MetronomeDb = volume.Number;
                _engine.SetClickGain(Mixer.Gain(volume.Number));
            };
            var divisions = new CheckBox(dialog, "Tap division for compound or unusual time signature",
                _settings.MetronomeDivisions);
            divisions.Changed += () =>
            {
                _settings.MetronomeDivisions = _playback.ClickDivisions = divisions.Checked;
                _playback.MetronomeChanged(_session.Score);
            };
            var close = new Button(dialog, "Close");
            close.Activated += dialog.Close;
            _app.SetPrimary(close);
            _app.SetCancel(close);
            volume.Focus();
            dialog.AnnounceOpened();
        }

        private void ToggleKeyboardMode()
        {
            _settings.KeyboardSteps = !_settings.KeyboardSteps;
            // The Keyboard dialog has its timeline only in step entry.
            if (_dialogTimeline is { } timeline)
            {
                if (!_settings.KeyboardSteps && timeline.IsFocused)
                    _pianoKeys?.Focus();
                timeline.Hidden = !_settings.KeyboardSteps;
            }
            _app.Announce(_settings.KeyboardSteps ? "Step entry" : "Live");
        }

        private void ToggleQuickMonitoring()
        {
            _settings.QuickMonitoring = !_settings.QuickMonitoring;
            _engine.SetQuickMonitoring(_settings.QuickMonitoring);
            _app.Announce(_settings.QuickMonitoring
                ? "Quick monitoring on: slow effects on the track being played are passed over"
                : "Quick monitoring off");
        }

        /// <summary>The whole piece as sound, to a WAV file.</summary>
        private void ExportAudio()
        {
            if (_dialogs is null)
                return;
            // What the engine has is the timeline the user is in.
            if (_session.Section is { } inside)
            {
                _app.Announce($"Can't export from inside {inside.Name}. Leave the section first.");
                return;
            }
            if (_bouncing is not null)
            {
                _app.Announce("Still exporting");
                return;
            }
            Sync();
            var audioEnd = _mixer.AudioEnd();
            if (_playback.Performance.Notes.Count == 0 && audioEnd <= 0)
            {
                _app.Announce("Nothing to export");
                return;
            }
            var suggested = Path.GetFileNameWithoutExtension(_path ?? "Untitled") + ".wav";
            _dialogs.PushSaveFile(StartFolder(), suggested, picked =>
            {
                if (picked is null)
                    return;
                if (!Path.GetFileName(picked).Contains('.'))
                    picked += ".wav";
                _playback.Stop();
                // Every sound as its statements make it, before it is rendered.
                _engine.SettleClips();
                var (engine, target, length) = (_engine, picked, Math.Max(_playback.Performance.Length, _mixer.AudioEnd()));
                _bouncingName = Path.GetFileName(picked);
                _app.Announce($"Exporting {_bouncingName}");
                // Three seconds past the last bar, for what rings on. The
                // worker holds the engine and strings, nothing of this instance.
                _bouncing = Task.Run(() => engine.Bounce(target, 0, length, 3));
            });
        }

        private void BuildCommands()
        {
            var commands = _context.AppCommands;
            void Add(string name, string category, KeyCombo? binding, Action execute, string? description = null,
                Func<bool>? enabled = null) =>
                commands.Add(new Command
                {
                    Name = name,
                    Category = category,
                    Description = description,
                    Binding = binding,
                    Execute = execute,
                    Enabled = enabled,
                });

            Add("New", "File", KeyCombo.WithCtrl(Key.Char('n')), NewScore);
            Add("Open", "File", KeyCombo.WithCtrl(Key.Char('o')), Open, enabled: () => _dialogs is not null);
            Add("Save", "File", KeyCombo.WithCtrl(Key.Char('s')), () => Save(),
                enabled: () => _path is not null || _dialogs is not null);
            Add("Save As", "File", KeyCombo.CtrlShift(Key.Char('s')), () => SaveAs(), enabled: () => _dialogs is not null);
            Add("Export PDF", "File", KeyCombo.WithCtrl(Key.Char('p')), ExportPdf,
                "Print notation, laid out by MuseScore", () => _dialogs is not null);
            // Undo and Redo answer everywhere in the program: in the track
            // list, a dialog, an automation lane. Where a widget has its
            // own, as a box of text or a patch tree, the widget's is first.
            Add("Undo", "Edit", KeyCombo.WithCtrl(Key.Char('z')), () => _timeline.Undo());
            Add("Redo", "Edit", KeyCombo.WithCtrl(Key.Char('y')), () => _timeline.Redo());
            // W is the start of the track from anywhere, as it is in the
            // timeline; where a widget takes letters, they are the widget's.
            Add("Go To Start", "Move", KeyCombo.Plain(Key.Char('w')), () =>
            {
                // On the Keyboard dialog's keyboard W is a key of the piano.
                if (_pianoKeys is null || _app.FocusedWidget != _pianoKeys)
                    _timeline.ToStart();
            });
            Add("Insert Emptiness", "Edit", KeyCombo.WithCtrl(Key.Char('e')), AskEmptiness,
                "Puts bars of empty space in at the cursor, in every track, and moves what is there later");
            Add("Play From Start", "Play", KeyCombo.WithCtrl(Key.Space), () => TogglePlay(fromStart: true));
            Add("Project Settings", "File", KeyCombo.WithAlt(Key.Enter), ProjectSettings,
                "What the piece starts with: its tempo, time signature and key");

            Add("Section Properties", "Sections", null, SectionProperties,
                "The name and length of the section you are in, and whether it loops when played on its own");
            Add("New Section", "Sections", KeyCombo.CtrlShift(Key.Char('n')), NewSection,
                "A stretch of music with a timeline of its own, to put in the piece wherever it is wanted");
            Add("New Track", "Tracks", KeyCombo.WithCtrl(Key.Char('t')), NewTrack, "Another instrument");
            Add("New Voice", "Tracks", KeyCombo.CtrlShift(Key.Char('t')), NewVoice,
                "Another voice of this track's instrument, on the same staff: for notes of different lengths at once");
            Add("Rename Track", "Tracks", KeyCombo.Plain(Key.F(2)), RenameTrack);
            Add("Delete Track", "Tracks", null, DeleteTrack);
            Add("Instrument", "Tracks", KeyCombo.WithCtrl(Key.Char('i')), () => AskInstrument(InstrumentFor.Track),
                "Which instrument this track is");
            Add("Effect", "Mixer", KeyCombo.CtrlShift(Key.Char('e')), ToggleEffect,
                "Puts a CalmSynth effect on this track, bus, or the master, or takes it off");
            Add("Volume Up", "Mixer", KeyCombo.WithAlt(Key.Char('=')), () => Fader(1));
            Add("Volume Down", "Mixer", KeyCombo.WithAlt(Key.Char('-')), () => Fader(-1));
            Add("Volume", "Mixer", null, AskVolume, "This strip's level, typed in dB");
            Add("Pan Left", "Mixer", KeyCombo.WithAlt(Key.Char(',')), () => Pan(-0.1));
            Add("Pan Right", "Mixer", KeyCombo.WithAlt(Key.Char('.')), () => Pan(0.1));
            Add("Pan Centre", "Mixer", null, () => Pan(0));
            Add("Mute", "Mixer", KeyCombo.Plain(Key.F(5)), ToggleMute);
            Add("Solo", "Mixer", KeyCombo.Plain(Key.F(6)), ToggleSolo);
            Add("Bypass Effect", "Mixer", KeyCombo.Plain(Key.F(7)), ToggleBypass,
                "Passes this strip's effect over, or stops passing it over");
            Add("Mixer Status", "Mixer", KeyCombo.AltShift(Key.Char('i')), SayStrip, "Says what this strip is set to");
            Add("Mixer", "Mixer", KeyCombo.WithAlt(Key.Char('p')), OpenMixer,
                "This strip's level, pan, mute, solo and sends, as sliders");
            Add("Keyboard", "Play", KeyCombo.WithAlt(Key.Char('b')), OpenComputerKeyboard,
                "Plays the current track from the computer's keyboard, and records what it plays");
            Add("New Bus", "Mixer", KeyCombo.WithCtrl(Key.Char('b')), NewBus,
                "A strip other strips are sent to, with an effect of its own");
            Add("Send", "Mixer", null, AskSend, "Sends this strip to a bus, or to a sidechain of its effect");
            Add("Output", "Mixer", null, AskOutput, "Where this strip goes: the master, a bus, or nowhere but its sends");
            Add("Metronome", "Play", KeyCombo.CtrlShift(Key.Char('m')), CycleMetronome,
                "Off, while recording, or whenever the piece plays");
            Add("Metronome Settings", "Play", KeyCombo.AltShift(Key.Char('m')), MetronomeSettings,
                "How loud it is, and whether it clicks the divisions of a beat");
            Add("Record", "Play", KeyCombo.Plain(Key.F(9)), Record,
                "Writes down what the MIDI keyboard plays from here, after a bar counted in");
            Add("Keyboard Mode", "Play", KeyCombo.Plain(Key.F(8)), ToggleKeyboardMode,
                "Whether the MIDI keyboard plays, or types notes");
            Add("Quick Monitoring", "Play", null, ToggleQuickMonitoring,
                "Passes over slow effects on the track being played");
            Add("Insert Audio", "Tracks", KeyCombo.CtrlShift(Key.Char('a')), InsertAudio,
                "Puts a sound file on this track from where the cursor is; it is edited in the Audio list, by statements",
                () => _dialogs is not null || _pickAudio is not null);
            Add("Export Audio", "File", KeyCombo.WithAlt(Key.Char('r')), ExportAudio,
                "The piece as sound, in a WAV file", () => _dialogs is not null);

            for (var fifths = -7; fifths <= 7; fifths++)
            {
                var f = fifths;
                // One command for the pair that shares a signature.
                Add($"Key {MajorKeyNames[f + 7]} Major, {MinorKeyNames[f + 7]} Minor", "Key", null,
                    () => SetKey(new KeySig(f, false, Paired: true)));
            }
            foreach (var (beats, unit) in CommonTimes)
                Add($"Time {beats} {unit}", "Time", null, () => SetTime(new TimeSig(beats, unit)));
            Add("Time Signature", "Time", null, AskTime, "Any time signature, typed");
            Add("Tempo", "Time", null, AskTempo, "Quarter notes a minute, from this bar");
            foreach (var clef in new[] { Clef.Treble, Clef.Bass, Clef.Alto, Clef.Tenor, Clef.Percussion })
                Add($"Clef {clef}", "Tracks", null, () => SetClef(clef), "Which clef this track is printed in");
        }
    }
}

/// <summary>MuseScore as the engraver: it is run as a program of its own,
/// with a file in and a file out, and does the whole layout.</summary>
public static class MuseScore
{
    public const string UsualPlace = @"C:\Program Files\MuseScore 4\bin\MuseScore4.exe";

    /// <summary>Writes the MusicXML to a temporary file and has MuseScore
    /// convert it to the file named; the output's extension says what it
    /// is. Returns null, or why it failed.</summary>
    public static string? Render(string program, string xml, string output)
    {
        var exe = program.Length > 0 ? program : UsualPlace;
        if (!File.Exists(exe))
            return "MuseScore 4 was not found. Install it, or say where it is in Settings.";
        var input = Path.Combine(Path.GetTempPath(), $"lightspeed-score-{Guid.NewGuid():N}.musicxml");
        try
        {
            File.WriteAllText(input, xml);
            var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add("-o");
            start.ArgumentList.Add(output);
            start.ArgumentList.Add(input);
            using var process = Process.Start(start);
            if (process is null)
                return "MuseScore did not start.";
            if (!process.WaitForExit(120_000))
            {
                process.Kill();
                return "MuseScore took too long.";
            }
            return process.ExitCode == 0 && File.Exists(output) ? null : $"MuseScore gave error {process.ExitCode}.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return e.Message;
        }
        finally
        {
            try
            {
                File.Delete(input);
            }
            catch (IOException)
            {
            }
        }
    }
}

/// <summary>The program's settings document. Source-generated JSON,
/// like every document in Lightspeed: no reflection over user data.</summary>
public sealed class MusicEditorSettings
{
    public bool BritishNames { get; set; }

    /// <summary>What is said of the notes at a place, a <see cref="ChordNaming"/>.</summary>
    public int ChordNames { get; set; }
    public bool SoundMoves { get; set; } = true;

    /// <summary>Whether the timeline's cursor passes over rests and empty space.</summary>
    public bool SkipSilence { get; set; }
    public string MuseScorePath { get; set; } = "";
    public string LastFolder { get; set; } = "";

    /// <summary>The folder a sound file was last put in from.</summary>
    public string LastAudioFolder { get; set; } = "";

    /// <summary>The MIDI input's name; blank is the first there is.</summary>
    public string MidiInput { get; set; } = "";

    /// <summary>Whether the MIDI keyboard types notes; otherwise it
    /// plays, and Record writes it down.</summary>
    public bool KeyboardSteps { get; set; }
    /// <summary>When the metronome clicks: 0 never, 1 while recording,
    /// 2 whenever the piece plays.</summary>
    public int MetronomeMode { get; set; } = 1;

    /// <summary>The metronome's level in dB, against the engine's own.</summary>
    public double MetronomeDb { get; set; } = -3;

    /// <summary>Whether compound time is clicked on its divisions.</summary>
    public bool MetronomeDivisions { get; set; }
    public bool QuickMonitoring { get; set; }

    /// <summary>How far Humanize moves a note either way, and how much
    /// it changes its velocity either way, as last set.</summary>
    public double HumanizeMilliseconds { get; set; } = 12;
    public int HumanizeVelocity { get; set; } = 8;

    /// <summary>What Quantize brings to the grid, 0 where notes start and
    /// 1 that and their lengths; and what it does about notes that run
    /// into the next, 0 keeps the slurs there are, 1 slurs where notes
    /// overlap, 2 slurs every note, 3 slurs none: as last chosen.</summary>
    public int QuantizeWhat { get; set; }
    public int QuantizeSlurs { get; set; } = 1;

    /// <summary>Where CalmSynth.clap is; blank is where CalmSynth puts it.</summary>
    public string PluginPath { get; set; } = "";
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(MusicEditorSettings))]
public sealed partial class MusicEditorJsonContext : JsonSerializerContext
{
}
