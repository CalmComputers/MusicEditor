using System.Diagnostics;
using System.Text.Json.Serialization;
using Lightspeed.Core;
using Lightspeed.Files;
using Srui;

// The loader reads this one attribute rather than scanning every type.
[assembly: ProgramAssembly(typeof(Lightspeed.MusicEditor.MusicEditorEntry))]

namespace Lightspeed.MusicEditor;

/// <summary>Music Editor - notation written by ear: a track list and a
/// timeline, MusicXML files, MIDI playback, print through MuseScore.</summary>
public sealed class MusicEditorEntry : IProgramEntry
{
    /// <inheritdoc/>
    public IEnumerable<ProgramDefinition> Programs(ProgramServices services) =>
        new[] { MusicEditorProgram.Create(index: services.Index) };
}

public static class MusicEditorProgram
{
    public const string ProgramName = "Music Editor";
    public const string Extension = "musicxml";

    /// <summary>The registration. Tests call this directly and hand the
    /// result to <c>ShellTestUi</c>.</summary>
    /// <param name="midi">Where playback goes; Windows' own synth when null.</param>
    /// <param name="index">The shell's index, which the file dialogs
    /// browse; without it there is no Open or Save As.</param>
    /// <param name="render">Turns a MusicXML file into the file named,
    /// returning null or why it could not; MuseScore when null.</param>
    public static ProgramDefinition Create(Func<IMidiOut>? midi = null, FileIndexService? index = null,
        Func<string, string, string, string?>? render = null) => new()
    {
        Name = ProgramName,
        Tagline = "Write music in notation by ear",
        SettingsKey = "musiceditor",
        Capabilities = new Capability[]
        {
            new Capability.OpensFiles(Extension, "mxl"),
            new Capability.DeclaresSettings(DeclareSettings),
        },
        Build = context => _ = new Instance(context, (midi ?? (() => new WindowsMidiOut()))(), index, render ?? MuseScore.Render),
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
        private readonly IMidiOut _midi;
        private readonly Playback _playback;
        private readonly TimelineView _timeline;
        private readonly ListBox _tracks;
        private string? _path;
        private long _savedVersion;
        private Task<string?>? _rendering;
        private string _renderingName = "";

        public Instance(ProgramContext context, IMidiOut midi, FileIndexService? index,
            Func<string, string, string, string?> render)
        {
            _context = context;
            _app = context.App;
            _midi = midi;
            _render = render;
            _settings = context.Settings(MusicEditorJsonContext.Default.MusicEditorSettings);
            _dialogs = index is null ? null : new FileDialogs(_app, index, context.Shell.Bindings);
            _playback = new Playback(midi, () => _app.PreciseNow.TotalMilliseconds);
            _session.Names = _settings.BritishNames ? Names.British : Names.American;
            _savedVersion = _session.Version;

            _timeline = new TimelineView(_app, _session, context.Shell.Bindings)
            {
                Sound = Audition,
                SoundsMoves = () => _settings.SoundMoves,
                TogglePlay = () => TogglePlay(fromStart: false),
                Playhead = () => _playback.Playhead(_session.Score),
                Jump = AskJump,
                AskGrid = AskGrid,
                ScoreChanged = OnScoreChanged,
            };
            _tracks = new ListBox(_app, "Tracks", TrackNames());
            _tracks.Changed += () =>
            {
                if (_tracks.SelectedIndex == _session.TrackIndex || _tracks.SelectedIndex < 0)
                    return;
                _session.TrackIndex = _tracks.SelectedIndex;
                _timeline.Reset();
            };
            _timeline.Focus();

            _app.StartTicker(5).Tick += Pulse;
            context.Hosted.Closed += () =>
            {
                _playback.Stop();
                _midi.Dispose();
            };
            context.CloseGuard = OnCloseRequested;
            BuildCommands();
            if (context.Argument is { Length: > 0 } path)
                Load(path);
            UpdateTaskName();
        }

        private void Pulse()
        {
            _playback.Tick();
            // The names follow the setting, which the Settings screen can
            // change while this is open.
            _session.Names = _settings.BritishNames ? Names.British : Names.American;
            if (_rendering is { IsCompleted: true } done)
            {
                _rendering = null;
                var problem = done.IsFaulted ? done.Exception?.GetBaseException().Message : done.Result;
                _app.Announce(problem is null ? $"Exported {_renderingName}" : $"Couldn't export {_renderingName}: {problem}");
            }
        }

        private IReadOnlyList<string> TrackNames() => _session.Score.Tracks.Select(t => t.Name).ToList();

        /// <summary>The track list follows the score: after tracks come,
        /// go, or are renamed, and after an undo.</summary>
        private void SyncTracks()
        {
            var names = TrackNames();
            _tracks.SetItems(names);
            _session.TrackIndex = Math.Clamp(_session.TrackIndex, 0, names.Count - 1);
            _tracks.SelectedIndex = _session.TrackIndex;
        }

        private void OnScoreChanged()
        {
            if (!TrackNames().SequenceEqual(_tracks.Items.Select(i => i.Value ?? "")))
                SyncTracks();
            UpdateTaskName();
        }

        private void Audition(IReadOnlyList<Pitch> pitches)
        {
            var parts = _session.Score.Tracks.Select(t => t.Part).Distinct().ToList();
            _playback.Audition(pitches, Playback.ChannelFor(parts.IndexOf(_session.Track.Part)), _session.Track.Program);
        }

        private void TogglePlay(bool fromStart)
        {
            if (_playback.Playing)
            {
                _playback.Stop();
                return;
            }
            _playback.Play(_session.Score, fromStart ? new Pos(0, Fraction.Zero) : _session.Pos);
            if (!_playback.Playing)
                _app.Announce("Nothing to play from here");
        }

        // -- Files --

        private bool Dirty => _session.Version != _savedVersion;

        private string DocumentName => _path is null ? "Untitled" : Path.GetFileName(_path);

        private void UpdateTaskName() =>
            _context.Hosted.Name = $"{(Dirty ? "*" : "")}{DocumentName}, {ProgramName}";

        private void Load(string path)
        {
            Score score;
            try
            {
                score = MusicXml.ReadFile(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or Unreadable)
            {
                _app.ShowMessage(e is Unreadable ? e.Message : $"Couldn't open {Path.GetFileName(path)}: {e.Message}");
                return;
            }
            _playback.Stop();
            _session.Load(score);
            // A compressed file is read but not written: it is saved as
            // plain MusicXML under a new name.
            _path = Path.GetExtension(path).Equals(".mxl", StringComparison.OrdinalIgnoreCase) ? null : path;
            _savedVersion = _session.Version;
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
            var copy = _session.Score.Clone();
            copy.TrimEnd();
            return copy;
        }

        private void SaveTo(string path, Action? afterSave)
        {
            try
            {
                File.WriteAllText(path, MusicXml.Write(ForFile()));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _app.ShowMessage($"Couldn't save {Path.GetFileName(path)}: {e.Message}");
                return;
            }
            _path = path;
            _savedVersion = _session.Version;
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
                _session.Load(Score.New());
                _path = null;
                _savedVersion = _session.Version;
                SyncTracks();
                _timeline.Reset();
                UpdateTaskName();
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
        private void Ask(string current, Func<string, string?> take)
        {
            var dialog = _app.OpenDialog();
            var box = new EditBox(dialog, "") { Text = current };
            var ok = new Button(dialog, "OK");
            ok.Activated += () =>
            {
                if (take(box.Text.Trim()) is { } problem)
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

        private void AskJump()
        {
            var pos = _session.Pos;
            var time = _session.Score.TimeAt(pos.Bar);
            var beat = pos.Offset / time.Beat + Fraction.One;
            var current = beat.IsWhole
                ? $"{pos.Bar + 1}.{beat.Num}"
                : $"{pos.Bar + 1} {beat.ToDouble().ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)}";
            Ask(current, text =>
            {
                var split = text.IndexOfAny(new[] { ' ', '.', ':' });
                var measureText = split < 0 ? text : text[..split];
                var beatText = split < 0 ? "1" : text[(split + 1)..].Trim();
                if (!int.TryParse(measureText, out var measure) || measure < 1 || ParseDecimal(beatText) is not { } beats
                    || beats < Fraction.One)
                    return "Type a bar, or a bar and a beat, like 5 or 5.3";
                var bar = measure - 1;
                var offset = (beats - Fraction.One) * _session.Score.TimeAt(bar).Beat;
                return _timeline.JumpTo(bar, offset) ? null : "There is no such place";
            });
        }

        /// <summary>The grid, typed as a fraction of a whole note: two
        /// numbers with anything between them, or one for one over it.</summary>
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
            _app.Announce(_timeline.GridName);
            return null;
        });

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
            _app.Announce(said);
            SyncTracks();
            _timeline.Reset();
            _app.Quiet();
            UpdateTaskName();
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
                _app.Announce($"{Words.Time(time)} would cut notes off. Shorten or delete what is past its end first.");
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
            var name = $"Track {score.Tracks.Select(t => t.Part).Distinct().Count() + 1}";
            Change("new track", name, () => AddTrack(new Track
            {
                Name = name,
                PartName = name,
                Part = score.Tracks.Max(t => t.Part) + 1,
            }, score.Tracks.Count));
        }

        private void NewVoice()
        {
            var score = _session.Score;
            var current = _session.Track;
            var siblings = score.Tracks.Where(t => t.Part == current.Part).ToList();
            var voice = siblings.Max(t => t.Voice) + 1;
            var partName = current.PartName.Length > 0 ? current.PartName : current.Name;
            var name = $"{partName}, voice {siblings.Count(t => t.Staff == current.Staff) + 1}";
            Change("new voice", name, () => AddTrack(new Track
            {
                Name = name,
                PartName = partName,
                Part = current.Part,
                Staff = current.Staff,
                Voice = voice,
                Clef = current.Clef,
                Program = current.Program,
            }, score.Tracks.IndexOf(siblings[^1]) + 1));
        }

        private void RenameTrack()
        {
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
            var score = _session.Score;
            if (score.Tracks.Count == 1)
            {
                _app.Announce("A score keeps one track");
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

        private void AskInstrument()
        {
            var track = _session.Track;
            var dialog = _app.OpenDialog();
            var list = new FilterListBox(dialog, "Instrument", Instruments.Names);
            var ok = new Button(dialog, "OK");
            ok.Activated += () =>
            {
                if (list.SelectedItem?.Value is { } name && Array.IndexOf(Instruments.Names, name) is var program and >= 0)
                    Change("instrument", name, () =>
                    {
                        foreach (var other in _session.Score.Tracks.Where(t => t.Part == track.Part))
                            other.Program = program;
                    });
                dialog.Close();
            };
            _app.SetPrimary(ok);
            list.Focus();
            dialog.AnnounceOpened();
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
            Add("Play From Start", "Play", KeyCombo.WithCtrl(Key.Space), () => TogglePlay(fromStart: true));

            Add("New Track", "Tracks", KeyCombo.WithCtrl(Key.Char('t')), NewTrack, "Another instrument");
            Add("New Voice", "Tracks", KeyCombo.CtrlShift(Key.Char('t')), NewVoice,
                "Another voice of this track's instrument, on the same staff: for notes of different lengths at once");
            Add("Rename Track", "Tracks", KeyCombo.Plain(Key.F(2)), RenameTrack);
            Add("Delete Track", "Tracks", null, DeleteTrack);
            Add("Instrument", "Tracks", KeyCombo.WithCtrl(Key.Char('i')), AskInstrument, "The sound this track plays with");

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
            foreach (var clef in new[] { Clef.Treble, Clef.Bass, Clef.Alto, Clef.Tenor })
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
    public bool SoundMoves { get; set; } = true;
    public string MuseScorePath { get; set; } = "";
    public string LastFolder { get; set; } = "";
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(MusicEditorSettings))]
public sealed partial class MusicEditorJsonContext : JsonSerializerContext
{
}
