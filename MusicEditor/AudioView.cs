using System.Globalization;
using Srui;

namespace Lightspeed.MusicEditor;

/// <summary>What Enter asks of the statements at one place: those that
/// are there, as copies; whether the list of kinds is gone to, and not
/// the first statement's own boxes; where in the file a file statement
/// newly put there starts, which is what is being read there; and what
/// takes the statements the place is then to have, in their order, each
/// as it is to be but for where it is, and gives back null, or why they
/// cannot be, which is said and leaves the asking open.</summary>
public sealed record AudioAsk(IReadOnlyList<AudioStatement> Here, bool ToList, double FileFrom, Func<List<AudioStatement>, string?> Take);

/// <summary>What an <see cref="AudioView"/> edits: one audio item of a
/// track, and how a change to it is kept and told. The item is asked
/// for each time, since a step of undo puts another mix in the place of
/// the one it was in.</summary>
public sealed class AudioBinding
{
    /// <summary>The item as the mix has it now; null once it is gone.</summary>
    public required Func<AudioSetting?> Audio { get; init; }

    /// <summary>Where in the timeline a statement so many seconds in
    /// is heard, as time from the timeline's start, and a place of the
    /// timeline as a statement's seconds (<see cref="AudioClock"/>).</summary>
    public required Func<double, Fraction> Place { get; init; }
    public required Func<Fraction, double> Seconds { get; init; }

    /// <summary>A statement's seconds as seconds heard from where the
    /// audio starts, which they are but where they follow the tempo, and
    /// seconds heard as a statement's.</summary>
    public required Func<double, double> Heard { get; init; }
    public required Func<double, double> Unheard { get; init; }

    /// <summary>Whether the audio is in a timeline, which Space plays; a
    /// sampler's sample is in none, and Space plays it alone.</summary>
    public required bool InTimeline { get; init; }

    /// <summary>Turns the item between statements that follow the tempo,
    /// read as bars and beats, and statements that stay so many seconds
    /// in, read as seconds.</summary>
    public required Action Turn { get; init; }

    /// <summary>Called before a change, with its name, to keep what was.</summary>
    public required Action<string> Remember { get; init; }

    /// <summary>Called after a change: the engine works the sound out again.</summary>
    public required Action Changed { get; init; }

    /// <summary>Asks what the statements at a place are to be.</summary>
    public required Action<AudioAsk> Ask { get; init; }

    /// <summary>What is heard so many seconds heard into the audio;
    /// null where there is no engine to say.</summary>
    public required Func<double, AudioProbe?> Probe { get; init; }

    /// <summary>The whole of what is heard, as stretches of the file.</summary>
    public required Func<IReadOnlyList<AudioStretch>?> Outline { get; init; }

    /// <summary>Plays the audio alone from so many seconds heard into
    /// it: as its statements make it, or its file as it is from where
    /// that is being read there.</summary>
    public required Action<double, bool> Audition { get; init; }

    /// <summary>Stops that; whether anything was being heard.</summary>
    public required Func<bool> StopAudition { get; init; }

    /// <summary>Asks where to go, and goes: a bar and beat, or seconds
    /// into the audio where the item is kept in seconds.</summary>
    public required Action Jump { get; init; }
}

/// <summary>The audio editor (Rory, 11 December 2026): one audio item's
/// statements over the timeline, as an automation lane is its points.
/// Audio is edited by saying what is done to it, and where; the file is
/// never changed, and what is heard follows the statements as they are
/// made. Its cursor is the timeline's.
///
/// A place with statements is one stop, read as all of them in the
/// order they are done, "bar 2 beat 1, rate 0, linear, resync" (Rory,
/// 12 December 2026). Left and Right go to the place before and after;
/// Up and Down move the cursor a grid unit earlier and later. Enter
/// asks what the statements at the cursor's place are to be, those
/// there and any others, in one dialog; Shift with Enter is the same,
/// gone into at its list of kinds. Control with Up and Down nudge a
/// value, Shift with them turn a curve's shape, P and Shift+P move the
/// statements a grid unit later and earlier. Shift with Left and Right
/// selects, and Control+A all, each place read with "selected" after
/// it; Delete, Control+C, X and V do as they say, and the clipboard is
/// every audio item's. The digits set the grid and Backspace asks for
/// it. T turns the item between statements that follow the tempo, read
/// as bars and beats, and statements that stay so many seconds in,
/// read as seconds; in seconds the grid is one of seconds, which Equals
/// and Dash make longer and shorter. Control+J jumps, to a bar and beat
/// or to so many seconds into the audio, and Control+Shift+J says where
/// the cursor is.
///
/// I says what is heard at the cursor, since it cannot be seen: where
/// in the file it is read from, how fast, how loud, and which time
/// through a play. Shift+I reads the whole of what is heard, as the
/// stretches of the file it is made of. Space plays the piece, or for
/// a sampler's sample the sample alone; Shift+Space plays the audio
/// alone from the cursor as its statements make it, and Control+Space
/// its file as it is, from what is being read there.</summary>
public sealed class AudioView : Widget
{

    /// <summary>The grids of an item kept in seconds.</summary>
    private static readonly double[] Grids = { 0.001, 0.005, 0.01, 0.05, 0.1, 0.25, 0.5, 1, 5 };

    private readonly Session _session;
    private readonly TimelineView _timeline;
    private readonly AudioBinding _binding;
    private ListItem _item = new("");
    private int _grid = 4;

    /// <summary>Where a selection was begun, as time from the start of
    /// the timeline; it runs from there to the cursor.</summary>
    private Fraction? _anchor;

    /// <summary>Statements copied, each with how far after the first it is.</summary>
    private static List<(Fraction After, AudioStatement Statement)>? _clipboard;

    public AudioView(IWidgetContainer parent, Session session, TimelineView timeline, AudioBinding binding)
        // No name and no role: the list it was opened from has just said which
        // audio it is, and its dialog has little else in it, so it is read as
        // where it is and what is there (Rory, 12 December 2026).
        : base(parent, "", Role.None)
    {
        _session = session;
        _timeline = timeline;
        _binding = binding;
        Refresh();
    }

    protected override Srui.Element? CurrentItem => _item;

    private Score Score => _session.Score;

    private Fraction At(AudioStatement statement) => _binding.Place(statement.Seconds);

    private bool Synced => _binding.Audio()?.Synced != false;

    /// <summary>A statement's seconds as a place is said: a bar and a
    /// beat where the statements follow the tempo, else seconds.</summary>
    private string Place(double seconds) => Synced ? Where(Score.Locate(_binding.Place(seconds))) : SecondsText(seconds);

    public static string SecondsText(double seconds) =>
        $"{Math.Round(seconds, 3).ToString("0.###", CultureInfo.InvariantCulture)} s";

    private static string GridText(double seconds) => seconds < 1
        ? $"{Math.Round(seconds * 1000)} milliseconds" : seconds == 1 ? "1 second" : $"{seconds.ToString("0.#", CultureInfo.InvariantCulture)} seconds";

    private Fraction Cursor => Score.Absolute(_session.Pos);

    /// <summary>The cursor a grid unit later or earlier: the timeline's
    /// grid where the statements follow the tempo, else so many seconds.</summary>
    private Fraction Stepped(Fraction from, int direction) => Synced
        ? from + _timeline.CurrentDuration * direction
        : _binding.Place(_binding.Seconds(from) + Grids[_grid] * direction);

    /// <summary>The item's statements in the order they are done: by
    /// place, and at one place as they were put in. The list itself is
    /// put in that order, so a place in it is a statement. Every item
    /// says its file somewhere.</summary>
    private List<AudioStatement> Statements()
    {
        if (_binding.Audio() is not { } audio)
            return new List<AudioStatement>();
        audio.Ensure();
        var ordered = audio.Statements.OrderBy(At).ToList();
        if (!ordered.SequenceEqual(audio.Statements))
        {
            audio.Statements.Clear();
            audio.Statements.AddRange(ordered);
        }
        return audio.Statements;
    }

    /// <summary>The statements at the cursor's place, in their order.</summary>
    private List<AudioStatement> Here(List<AudioStatement> statements)
    {
        var cursor = Cursor;
        return statements.Where(s => At(s) == cursor).ToList();
    }

    public void Refresh()
    {
        var audio = _binding.Audio();
        Disabled = audio is null;
        var text = audio is null ? "" : Describe(audio);
        if (_item.Value != text)
            _item.Value = text;
    }

    private string Describe(AudioSetting audio)
    {
        var into = _binding.Seconds(Cursor);
        var where = audio.Synced ? Where(_session.Pos) : SecondsText(into);
        var here = Here(Statements());
        if (here.Count == 0)
            return $"{where}{(into < -1e-9 && audio.Synced ? ", before the audio" : "")}, no statement";
        return $"{where}, {AudioStatement.SaidAll(here, Place)}{(_anchor is not null ? " selected" : "")}";
    }

    private string Where(Pos pos) => $"bar {pos.Bar + 1} {Words.Beat(pos.Offset, Score.TimeAt(Math.Min(pos.Bar, Score.Bars.Count - 1)))}";

    private void Say(string text)
    {
        Announce(text);
        Suppress();
    }

    /// <summary>The statements a change acts on: those from where the
    /// selection began to the cursor, or with none those at the cursor.</summary>
    private List<AudioStatement> Selected(List<AudioStatement> statements)
    {
        if (_anchor is not { } anchor)
            return Here(statements);
        var cursor = Cursor;
        var (low, high) = anchor <= cursor ? (anchor, cursor) : (cursor, anchor);
        return statements.Where(s => At(s) >= low && At(s) <= high).ToList();
    }

    public override bool ReservesKey(KeyCombo combo)
    {
        if (combo.Alt)
            return base.ReservesKey(combo);
        if (combo.Key == Key.Left || combo.Key == Key.Right || combo.Key == Key.Up || combo.Key == Key.Down || combo.Key == Key.Space)
            return true;
        if (!combo.Ctrl && (combo.Key == Key.Home || combo.Key == Key.End || combo.Key == Key.Delete
                            || combo.Key == Key.Enter || combo.Key == Key.Backspace
                            || combo.Key == Key.Char('p') || combo.Key == Key.Char('i') || (combo.Key == Key.Char('t') && !combo.Shift)
                            || ((combo.Key == Key.Char('=') || combo.Key == Key.Char('-')) && !combo.Shift)
                            || (combo.Key.IsChar(out var c) && c >= '1' && c <= '9' && !combo.Shift)))
            return true;
        if (combo.Ctrl && !combo.Shift && (combo.Key == Key.Char('a') || combo.Key == Key.Char('c')
                                             || combo.Key == Key.Char('x') || combo.Key == Key.Char('v')))
            return true;
        if (combo.Ctrl && combo.Key == Key.Char('j'))
            return true;
        return base.ReservesKey(combo);
    }

    /// <summary>Where the cursor is, as Control+Shift+J says it in the
    /// timeline; for an item kept in seconds, how far into the audio,
    /// and the bar that is where it is in a timeline.</summary>
    private string WhereAmI()
    {
        if (Synced || (_binding.InTimeline && _timeline.Playhead?.Invoke() is not null))
            return _timeline.WhereAmI();
        var seconds = SecondsText(_binding.Seconds(Cursor));
        return _binding.InTimeline ? $"{seconds}, {Where(_session.Pos)}" : seconds;
    }

    protected override bool OnInput(in InputEvent input)
    {
        if (_binding.Audio() is null)
            return base.OnInput(input);
        if (input.Is(KeyCombo.CtrlShift(Key.Char('j'))))
        {
            Say(WhereAmI());
            return true;
        }
        if (input.Is(KeyCombo.WithCtrl(Key.Char('j'))))
        {
            // A jump is a move without Shift, and ends a selection.
            _anchor = null;
            _timeline.AfterJump = Refresh;
            Post(_binding.Jump);
            return true;
        }
        if (input.Is(KeyCombo.WithCtrl(Key.Up)) || input.Is(KeyCombo.WithCtrl(Key.Down)))
            Nudge(input.Is(KeyCombo.WithCtrl(Key.Up)) ? 1 : -1);
        else if (input.Is(KeyCombo.WithShift(Key.Up)) || input.Is(KeyCombo.WithShift(Key.Down)))
            Turn(input.Is(KeyCombo.WithShift(Key.Down)) ? 1 : -1);
        else if (input.Is(KeyCombo.WithShift(Key.Left)) || input.Is(KeyCombo.WithShift(Key.Right)))
            ToStatements(input.Is(KeyCombo.WithShift(Key.Right)) ? 1 : -1, selecting: true);
        else if (input.Is(Key.Left) || input.Is(Key.Right))
            ToStatements(input.Is(Key.Right) ? 1 : -1, selecting: false);
        else if (input.Is(Key.Up) || input.Is(Key.Down))
            Step(input.Is(Key.Down) ? 1 : -1);
        else if (input.Is(Key.Home) || input.Is(Key.End))
            ToEnd(last: input.Is(Key.End));
        else if (input.Is(KeyCombo.WithShift(Key.Enter)))
            Enter(toList: true);
        else if (input.Is(Key.Enter))
            Enter(toList: false);
        else if (input.Is(Key.Delete))
            Delete();
        else if (input.Is(KeyCombo.WithShift(Key.Char('p'))) || input.Is(Key.Char('p')))
            Move(input.Is(Key.Char('p')) ? 1 : -1);
        else if (input.Is(KeyCombo.WithShift(Key.Char('i'))))
            Say(WholeText());
        else if (input.Is(Key.Char('i')))
            Say(HereText());
        else if (input.Is(Key.Char('t')))
        {
            // What it now is, is said; the statements under the cursor are not read again for it.
            _binding.Turn();
            Refresh();
            Suppress();
        }
        else if ((input.Is(Key.Char('=')) || input.Is(Key.Char('-'))) && !Synced)
        {
            _grid = Math.Clamp(_grid + (input.Is(Key.Char('=')) ? 1 : -1), 0, Grids.Length - 1);
            Say(GridText(Grids[_grid]));
        }
        else if (input.Is(KeyCombo.WithCtrl(Key.Char('a'))))
            SelectAll();
        else if (input.Is(KeyCombo.WithCtrl(Key.Char('c'))) || input.Is(KeyCombo.WithCtrl(Key.Char('x'))))
            Copy(cut: input.Is(KeyCombo.WithCtrl(Key.Char('x'))));
        else if (input.Is(KeyCombo.WithCtrl(Key.Char('v'))))
            Paste();
        else if (input.Is(Key.Backspace))
            Post(() => _timeline.AskGrid?.Invoke());
        else if (input.Is(KeyCombo.WithShift(Key.Space)) || input.Is(KeyCombo.WithCtrl(Key.Space)))
            Audition(raw: input.Is(KeyCombo.WithCtrl(Key.Space)));
        else if (input.Is(Key.Space))
        {
            // Space stops whatever is heard; a sample is in no timeline to play.
            if (_binding.StopAudition())
                return true;
            if (_binding.InTimeline)
                _timeline.TogglePlay?.Invoke();
            else
                Audition(raw: false);
        }
        else if (input.Kind == InputKind.TypeChar && input.Ch <= 0x7F && _timeline.TakeGridDigit((char)input.Ch))
            Say(_timeline.GridName);
        else
            return base.OnInput(input);
        return true;
    }

    private double HeardAtCursor => _binding.Heard(_binding.Seconds(Cursor));

    private void Audition(bool raw)
    {
        if (!_binding.StopAudition())
            _binding.Audition(Math.Max(0, HeardAtCursor), raw);
    }

    /// <summary>What is heard at the cursor: "file 3.2 s, rate 0.5,
    /// backwards, minus 6 dB, play 2 of 3".</summary>
    private string HereText()
    {
        var heard = HeardAtCursor;
        if (_binding.Probe(heard) is not { } probe)
            return "Not known with no sound engine";
        if (heard < -1e-9)
            return "Before the audio";
        if (double.IsNaN(probe.File))
            return heard >= probe.Length - 1e-9 ? $"After the audio, which ends {Place(_binding.Unheard(probe.Length))}" : "Silence";
        var said = new List<string> { $"file {SecondsText(probe.File)}" };
        // How fast the place in the file is moving, by whatever plays it is come to; at a join that is not a rate.
        var rate = double.IsFinite(probe.Moving) && Math.Abs(probe.Moving) <= 16.5 ? Math.Abs(probe.Moving) : probe.Rate;
        if (Math.Abs(rate - 1) > 0.005)
            said.Add($"rate {AudioStatement.RateText(Math.Round(rate, 2))}");
        if (probe.Moving < -1e-6 && Math.Abs(probe.Moving) <= 16.5)
            said.Add("backwards");
        if (Math.Abs(probe.Gain - 1) > 0.002)
            said.Add(Mixer.Db(probe.Gain <= 0.00004 ? -90 : Math.Round(20 * Math.Log10(probe.Gain), 1)));
        if (probe.Times > 0)
            said.Add($"play {probe.Pass} of {probe.Times}");
        return string.Join(", ", said);
    }

    /// <summary>The whole of what is heard, a stretch of the file at a
    /// time: "bar 1 beat 1, file 0.5 s to 2.5 s. bar 2 beat 1, file 2 s
    /// to 2.5 s, 3 times. Ends bar 3 beat 1". A stretch heard again
    /// straight after itself is said once, with how many times.</summary>
    private string WholeText()
    {
        if (_binding.Outline() is not { } stretches)
            return "Not known with no sound engine";
        if (stretches.Count == 0)
            return "Nothing is heard";
        static bool Same(double a, double b) => (double.IsNaN(a) && double.IsNaN(b)) || Math.Abs(a - b) < 0.003;
        var said = new List<string>();
        for (var i = 0; i < stretches.Count && said.Count < 40;)
        {
            var stretch = stretches[i];
            var times = 1;
            while (i + times < stretches.Count && Same(stretches[i + times].From, stretch.From) && Same(stretches[i + times].To, stretch.To))
                times++;
            var text = $"{Place(_binding.Unheard(stretch.At))}, ";
            if (double.IsNaN(stretch.From))
                text += "silence";
            else
            {
                var rate = Math.Abs(stretch.To - stretch.From) / Math.Max(1e-9, stretch.Until - stretch.At);
                text += $"file {SecondsText(stretch.From)} {(stretch.To < stretch.From ? "back to" : "to")} {SecondsText(stretch.To)}"
                    + (Math.Abs(rate - 1) > 0.01 ? $", rate {AudioStatement.RateText(Math.Round(rate, 2))}" : "")
                    + (times > 1 ? $", {times} times" : "");
            }
            said.Add(text);
            i += times;
        }
        var ends = $"Ends {Place(_binding.Unheard(stretches[^1].Until))}";
        return string.Join(". ", said) + ". " + (said.Count >= 40 ? "And more. " : "") + ends;
    }

    private void GoTo(Fraction at)
    {
        _session.Pos = Score.Locate(at);
        _timeline.CursorMoved();
        Refresh();
    }

    /// <summary>To the place with statements before or after the cursor.</summary>
    private void ToStatements(int direction, bool selecting)
    {
        var statements = Statements();
        var cursor = Cursor;
        var places = statements.Select(At).Where(at => direction > 0 ? at > cursor : at < cursor).ToList();
        if (places.Count == 0)
        {
            _session.Moved();
            Say(statements.Count == 0 ? "No statements" : direction > 0 ? "Last statement" : "First statement");
            return;
        }
        var to = direction > 0 ? places.Min() : places.Max();
        // Back towards where the selection began, the place left is let go, and is what is said.
        var left = selecting && _anchor is { } began && (cursor - began) * direction < Fraction.Zero
            && _binding.Audio() is { } audio ? Describe(audio) : null;
        _anchor = selecting ? _anchor ?? cursor : null;
        GoTo(to);
        if (left is not null)
            Say(left.EndsWith(" selected") ? left[..^" selected".Length] + " unselected" : left + " unselected");
    }

    private void ToEnd(bool last)
    {
        var statements = Statements();
        if (statements.Count == 0)
        {
            Say("No statements");
            return;
        }
        _anchor = null;
        GoTo(At(statements[last ? ^1 : 0]));
    }

    /// <summary>The cursor a grid unit later or earlier, as far back
    /// as the start of the timeline. It goes on past the double barline,
    /// as the audio does, and no bar is made for it.</summary>
    private void Step(int direction)
    {
        var to = Stepped(Cursor, direction);
        if (to < Fraction.Zero)
        {
            _session.Moved();
            Say("Start of the piece");
            return;
        }
        _anchor = null;
        GoTo(to);
    }

    private void SelectAll()
    {
        var statements = Statements();
        if (statements.Count == 0)
        {
            Say("No statements");
            return;
        }
        _anchor = At(statements[0]);
        GoTo(At(statements[^1]));
        Say($"{statements.Count} {(statements.Count == 1 ? "statement" : "statements")} selected");
    }

    /// <summary>Asks what the statements at the cursor's place are to
    /// be, and makes them that. Where the file is said there, or no
    /// longer is, or from somewhere else in it, what follows as far as
    /// the next place it is said goes with the sound it was on.</summary>
    private void Enter(bool toList)
    {
        var statements = Statements();
        var cursor = Cursor;
        var at = _binding.Seconds(cursor);
        var here = Here(statements);
        // Where in the file is read here as things are: by the engine where it can say, else
        // straight on from where the file was last said.
        var before = statements.LastOrDefault(s => s.Kind == AudioStatement.File && At(s) < cursor);
        double? reading = before is null ? null : before.From + _binding.Heard(at) - _binding.Heard(before.Seconds);
        if (here.All(s => s.Kind != AudioStatement.File) && _binding.Probe(_binding.Heard(at)) is { } probe && double.IsFinite(probe.File))
            reading = probe.File;
        Post(() => _binding.Ask(new AudioAsk(here.Select(s => s.Clone()).ToList(), toList, reading ?? 0, made =>
        {
            if (_binding.Audio() is not { } audio || (made.Count == 0 && here.Count == 0))
                return null;
            foreach (var statement in made)
                statement.Seconds = at;
            if (AudioStatement.PlaysItself(audio.Statements.Where(s => At(s) != cursor).Concat(made).ToList()))
                return "That would play itself";
            _binding.Remember(made.Count + here.Count == 1 ? "audio statement" : "audio statements");
            if (_binding.Audio() is not { } now)
                return null;
            var list = Statements();
            var old = list.Where(s => At(s) == cursor).ToList();
            var first = old.Count > 0 ? list.IndexOf(old[0]) : list.FindLastIndex(s => At(s) < cursor) + 1;
            var was = old.FirstOrDefault(s => s.Kind == AudioStatement.File)?.From ?? reading;
            list.RemoveAll(old.Contains);
            list.InsertRange(first, made);
            var to = made.FirstOrDefault(s => s.Kind == AudioStatement.File)?.From ?? reading;
            if (was is { } earlier && to is { } later)
                now.Shift(first + made.Count, earlier - later, at, at, _binding.Heard, _binding.Unheard);
            now.Ensure();
            _binding.Changed();
            Refresh();
            return null;
        })));
    }

    /// <summary>Nudges the volumes among the statements acted on; with
    /// none, the rates; with none, how many times the plays are played.</summary>
    private void Nudge(int direction)
    {
        var selected = Selected(Statements());
        var kind = new[] { AudioStatement.Volume, AudioStatement.Rate, AudioStatement.Play }
            .Where(k => selected.Any(s => s.Kind == k)).DefaultIfEmpty(-1).First();
        if (kind < 0)
        {
            Say(selected.Count == 0 ? "No statement here" : "Nothing to change");
            return;
        }
        _binding.Remember("audio statement");
        var changed = Selected(Statements()).Where(s => s.Kind == kind).ToList();
        foreach (var statement in changed)
            statement.Value = kind switch
            {
                AudioStatement.Volume => Math.Clamp(statement.Value + direction, -90, 24),
                AudioStatement.Rate => Math.Clamp(Math.Round(statement.Value + direction * 0.05, 3), 0, 16),
                _ => Math.Clamp(statement.Value + direction, 1, 4096),
            };
        _binding.Changed();
        Refresh();
        if (changed.Count > 0)
            Say(changed[0].Said(Place));
    }

    private void Turn(int direction)
    {
        if (!Selected(Statements()).Any(s => s.Curved))
        {
            Say(Selected(Statements()).Count == 0 ? "No statement here" : "No curve here");
            return;
        }
        _binding.Remember("audio statement");
        var curved = Selected(Statements()).Where(s => s.Curved).ToList();
        foreach (var statement in curved)
            statement.Shape = ((statement.Shape + direction) % 4 + 4) % 4;
        _binding.Changed();
        Refresh();
        Say(EnvelopeView.Shapes[curved[0].Shape]);
    }

    /// <summary>Where in the file would be read where a file statement
    /// is, were it not there: straight on from where the file was said
    /// before it. Null where it was not.</summary>
    private double? Without(List<AudioStatement> statements, AudioStatement file, ICollection<AudioStatement> gone)
    {
        var before = statements.Take(statements.IndexOf(file)).LastOrDefault(s => s.Kind == AudioStatement.File && !gone.Contains(s));
        return before is null ? null : before.From + _binding.Heard(file.Seconds) - _binding.Heard(before.Seconds);
    }

    private void Delete()
    {
        var selected = Selected(Statements());
        if (selected.Count == 0)
        {
            Say("No statement here");
            return;
        }
        if (selected.Count == 1 && selected[0].Whole && Statements().Count(s => s.Kind == AudioStatement.File) == 1)
        {
            Say("The file statement stays");
            return;
        }
        _binding.Remember("delete audio statement");
        if (_binding.Audio() is not { } audio)
            return;
        var list = Statements();
        var going = Selected(list);
        // What followed a file statement that goes is on the sound the one before it brings.
        foreach (var file in going.Where(s => s.Kind == AudioStatement.File).Reverse())
            if (Without(list, file, going) is { } reading)
                audio.Shift(list.IndexOf(file) + 1, file.From - reading, file.Seconds, file.Seconds, _binding.Heard, _binding.Unheard, going);
        list.RemoveAll(going.Contains);
        audio.Ensure();
        _anchor = null;
        _binding.Changed();
        Refresh();
        Say(going.Count == 1 ? "Deleted" : $"{going.Count} statements deleted");
    }

    /// <summary>The statements a grid unit later or earlier, the cursor
    /// and the selection with them; and with a file statement, what
    /// follows it as far as the next.</summary>
    private void Move(int direction)
    {
        var moving = Selected(Statements());
        if (moving.Count == 0)
        {
            Say("No statement here");
            return;
        }
        if (moving.Any(s => Stepped(At(s), direction) < Fraction.Zero))
        {
            Say("Start of the piece");
            return;
        }
        var (cursor, anchor) = (Stepped(Cursor, direction), _anchor is { } a ? Stepped(a, direction) : (Fraction?)null);
        _binding.Remember("move audio statement");
        if (_binding.Audio() is not { } audio)
            return;
        var list = Statements();
        var again = Selected(list);
        var to = again.Select(s => _binding.Seconds(Stepped(At(s), direction))).ToList();
        for (var i = 0; i < again.Count; i++)
        {
            var was = again[i].Seconds;
            again[i].Seconds = to[i];
            if (again[i].Kind == AudioStatement.File)
                audio.Shift(list.IndexOf(again[i]) + 1, _binding.Heard(to[i]) - _binding.Heard(was), to[i], was, _binding.Heard, _binding.Unheard, again);
        }
        _anchor = anchor;
        _session.Pos = Score.Locate(cursor);
        _timeline.CursorMoved();
        _binding.Changed();
        Refresh();
        Say(Synced ? Where(_session.Pos) : SecondsText(_binding.Seconds(Cursor)));
    }

    private void Copy(bool cut)
    {
        var statements = Selected(Statements());
        if (statements.Count == 0)
        {
            Say("No statement here");
            return;
        }
        var first = At(statements[0]);
        _clipboard = statements.Select(s => (At(s) - first, s.Clone())).ToList();
        if (cut)
        {
            _binding.Remember("cut audio statement");
            if (_binding.Audio() is { } audio)
            {
                var going = Selected(Statements());
                audio.Statements.RemoveAll(going.Contains);
                audio.Ensure();
            }
            _anchor = null;
            _binding.Changed();
            Refresh();
        }
        var count = _clipboard.Count;
        Say($"{(cut ? "Cut" : "Copied")} {count} {(count == 1 ? "statement" : "statements")}");
    }

    /// <summary>What was copied, from the cursor on, after whatever is
    /// at each place already.</summary>
    private void Paste()
    {
        if (_clipboard is not { Count: > 0 } clip)
        {
            Say("Nothing to paste");
            return;
        }
        var cursor = Cursor;
        _binding.Remember("paste audio statement");
        if (_binding.Audio() is not { } audio)
            return;
        foreach (var (after, statement) in clip)
        {
            var pasted = statement.Clone();
            pasted.Seconds = _binding.Seconds(cursor + after);
            audio.Statements.Add(pasted);
        }
        _anchor = null;
        _binding.Changed();
        Refresh();
        Say($"Pasted {clip.Count} {(clip.Count == 1 ? "statement" : "statements")}");
    }
}
