using Srui;

namespace Lightspeed.MusicEditor;

/// <summary>What an <see cref="AudioView"/> edits: one audio item of a
/// track, and how a change to it is kept and told. The item is asked
/// for each time, since a step of undo puts another mix in the place of
/// the one it was in.</summary>
public sealed class AudioBinding
{
    /// <summary>The item as the mix has it now; null once it is gone.</summary>
    public required Func<AudioSetting?> Audio { get; init; }

    /// <summary>Called before a change, with its name, to keep what was.</summary>
    public required Action<string> Remember { get; init; }

    /// <summary>Called after a change: the engine works the sound out again.</summary>
    public required Action Changed { get; init; }

    /// <summary>Asks what a statement is to be: one that is there, to
    /// change it, or null for a new one. What it is handed takes the
    /// kind, the value and the shape.</summary>
    public required Action<AudioStatement?, Action<int, double, int>> Ask { get; init; }
}

/// <summary>The audio editor (Rory, 11 December 2026): one audio item's
/// statements over the timeline, as an automation lane is its points.
/// Audio is edited by saying what is done to it, and where; the file is
/// never changed, and what is heard follows the statements as they are
/// made. Its cursor is the timeline's.
///
/// Left and Right go to the statement before and after; Up and Down
/// move the cursor a grid unit earlier and later. Enter changes the
/// statement the cursor is on, or with none there puts one in; Shift
/// with Enter puts another in at the same place, after those there,
/// since statements at one place are done in their order. Control with
/// Up and Down nudge a value, Shift with them turn a curve's shape, P
/// and Shift+P move a statement a grid unit later and earlier. Shift
/// with Left and Right selects, and Control+A all; Delete, Control+C, X
/// and V do as they say, and the clipboard is every audio item's. The
/// digits set the grid and Backspace asks for it; Space plays.</summary>
public sealed class AudioView : Widget
{
    public static readonly Role AudioRole = new("audio");

    private readonly Session _session;
    private readonly TimelineView _timeline;
    private readonly AudioBinding _binding;
    private ListItem _item = new("");

    /// <summary>Which of the statements at the cursor's place the cursor
    /// is on, counted from the first.</summary>
    private int _among;

    /// <summary>Where a selection was begun, as time from the start of
    /// the timeline; it runs from there to the cursor.</summary>
    private Fraction? _anchor;

    /// <summary>Statements copied, each with how far after the first it is.</summary>
    private static List<(Fraction After, int Kind, double Value, int Shape)>? _clipboard;

    public AudioView(IWidgetContainer parent, Session session, TimelineView timeline, AudioBinding binding)
        : base(parent, binding.Audio()?.Name ?? "", AudioRole)
    {
        _session = session;
        _timeline = timeline;
        _binding = binding;
        Refresh();
    }

    protected override Srui.Element? CurrentItem => _item;

    private Score Score => _session.Score;

    private Fraction At(AudioStatement statement) => Score.Absolute(new Pos(statement.Bar, statement.Offset));

    private Fraction Cursor => Score.Absolute(_session.Pos);

    /// <summary>The item's statements in the order they are done: by
    /// place, and at one place as they were put in. The list itself is
    /// put in that order, so a place in it is a statement.</summary>
    private List<AudioStatement> Statements()
    {
        if (_binding.Audio() is not { } audio)
            return new List<AudioStatement>();
        var ordered = audio.Statements.OrderBy(At).ToList();
        if (!ordered.SequenceEqual(audio.Statements))
        {
            audio.Statements.Clear();
            audio.Statements.AddRange(ordered);
        }
        return audio.Statements;
    }

    /// <summary>Where in the list the statement the cursor is on is; -1
    /// with none at the cursor's place.</summary>
    private int Here(List<AudioStatement> statements)
    {
        var cursor = Cursor;
        var first = statements.FindIndex(s => At(s) == cursor);
        if (first < 0)
            return -1;
        var count = statements.Count(s => At(s) == cursor);
        _among = Math.Clamp(_among, 0, count - 1);
        return first + _among;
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
        var statements = Statements();
        var where = Where(_session.Pos);
        var before = Cursor < Score.Absolute(new Pos(audio.Bar, audio.Offset)) ? ", before the audio" : "";
        if (statements.Count == 0)
            return $"{where}{before}, no statements";
        if (Here(statements) is >= 0 and var at)
            return $"{where}, {statements[at].Said()}"
                + (_anchor is not null && Selected(statements).Count > 1 ? ", selected" : "");
        return $"{where}{before}, no statement";
    }

    private string Where(Pos pos) => $"bar {pos.Bar + 1} {Words.Beat(pos.Offset, Score.TimeAt(Math.Min(pos.Bar, Score.Bars.Count - 1)))}";

    private void Say(string text)
    {
        Announce(text);
        Suppress();
    }

    /// <summary>The statements a change acts on: those from where the
    /// selection began to the cursor, or with none the one the cursor is on.</summary>
    private List<AudioStatement> Selected(List<AudioStatement> statements)
    {
        if (_anchor is not { } anchor)
            return Here(statements) is >= 0 and var at ? new List<AudioStatement> { statements[at] } : new List<AudioStatement>();
        var cursor = Cursor;
        var (low, high) = anchor <= cursor ? (anchor, cursor) : (cursor, anchor);
        return statements.Where(s => At(s) >= low && At(s) <= high).ToList();
    }

    public override bool ReservesKey(KeyCombo combo)
    {
        if (combo.Alt)
            return base.ReservesKey(combo);
        if (combo.Key == Key.Left || combo.Key == Key.Right || combo.Key == Key.Up || combo.Key == Key.Down)
            return true;
        if (!combo.Ctrl && (combo.Key == Key.Home || combo.Key == Key.End || combo.Key == Key.Delete
                            || combo.Key == Key.Enter || combo.Key == Key.Backspace || combo.Key == Key.Space
                            || combo.Key == Key.Char('p')
                            || (combo.Key.IsChar(out var c) && c >= '1' && c <= '9' && !combo.Shift)))
            return true;
        if (combo.Ctrl && !combo.Shift && (combo.Key == Key.Char('a') || combo.Key == Key.Char('c')
                                             || combo.Key == Key.Char('x') || combo.Key == Key.Char('v')))
            return true;
        return base.ReservesKey(combo);
    }

    protected override bool OnInput(in InputEvent input)
    {
        if (_binding.Audio() is null)
            return base.OnInput(input);
        if (input.Is(KeyCombo.WithCtrl(Key.Up)) || input.Is(KeyCombo.WithCtrl(Key.Down)))
            Nudge(input.Is(KeyCombo.WithCtrl(Key.Up)) ? 1 : -1);
        else if (input.Is(KeyCombo.WithShift(Key.Up)) || input.Is(KeyCombo.WithShift(Key.Down)))
            Turn(input.Is(KeyCombo.WithShift(Key.Down)) ? 1 : -1);
        else if (input.Is(KeyCombo.WithShift(Key.Left)) || input.Is(KeyCombo.WithShift(Key.Right)))
            ToStatement(input.Is(KeyCombo.WithShift(Key.Right)) ? 1 : -1, selecting: true);
        else if (input.Is(Key.Left) || input.Is(Key.Right))
            ToStatement(input.Is(Key.Right) ? 1 : -1, selecting: false);
        else if (input.Is(Key.Up) || input.Is(Key.Down))
            Step(input.Is(Key.Down) ? 1 : -1);
        else if (input.Is(Key.Home) || input.Is(Key.End))
            ToEnd(last: input.Is(Key.End));
        else if (input.Is(KeyCombo.WithShift(Key.Enter)))
            Enter(another: true);
        else if (input.Is(Key.Enter))
            Enter(another: false);
        else if (input.Is(Key.Delete))
            Delete();
        else if (input.Is(KeyCombo.WithShift(Key.Char('p'))) || input.Is(Key.Char('p')))
            Move(input.Is(Key.Char('p')) ? 1 : -1);
        else if (input.Is(KeyCombo.WithCtrl(Key.Char('a'))))
            SelectAll();
        else if (input.Is(KeyCombo.WithCtrl(Key.Char('c'))) || input.Is(KeyCombo.WithCtrl(Key.Char('x'))))
            Copy(cut: input.Is(KeyCombo.WithCtrl(Key.Char('x'))));
        else if (input.Is(KeyCombo.WithCtrl(Key.Char('v'))))
            Paste();
        else if (input.Is(Key.Backspace))
            Post(() => _timeline.AskGrid?.Invoke());
        else if (input.Is(Key.Space))
            _timeline.TogglePlay?.Invoke();
        else if (input.Kind == InputKind.TypeChar && input.Ch <= 0x7F && _timeline.TakeGridDigit((char)input.Ch))
            Say(_timeline.GridName);
        else
            return base.OnInput(input);
        return true;
    }

    private void GoTo(Fraction at, int among)
    {
        _session.Pos = Score.Locate(at);
        _among = among;
        _timeline.CursorMoved();
        Refresh();
    }

    /// <summary>Puts the cursor on a statement of the list.</summary>
    private void GoTo(List<AudioStatement> statements, int index)
    {
        var at = At(statements[index]);
        GoTo(at, index - statements.FindIndex(s => At(s) == at));
    }

    private void ToStatement(int direction, bool selecting)
    {
        var statements = Statements();
        var cursor = Cursor;
        var here = Here(statements);
        var to = here >= 0 ? here + direction
            : direction > 0 ? statements.FindIndex(s => At(s) > cursor) : statements.FindLastIndex(s => At(s) < cursor);
        if (to < 0 || to >= statements.Count)
        {
            _session.Moved();
            Say(statements.Count == 0 ? "No statements" : direction > 0 ? "Last statement" : "First statement");
            return;
        }
        _anchor = selecting ? _anchor ?? cursor : null;
        GoTo(statements, to);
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
        GoTo(statements, last ? statements.Count - 1 : 0);
    }

    /// <summary>The cursor a grid unit later or earlier, as far as the
    /// start of the timeline and the double barline.</summary>
    private void Step(int direction)
    {
        var to = Cursor + _timeline.CurrentDuration * direction;
        var end = Score.Absolute(new Pos(Score.Bars.Count, Fraction.Zero));
        if (to < Fraction.Zero || to > end)
        {
            _session.Moved();
            Say(direction < 0 ? "Start of the piece" : "End of the piece");
            return;
        }
        _anchor = null;
        GoTo(to, 0);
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
        GoTo(statements, statements.Count - 1);
        Say($"{statements.Count} {(statements.Count == 1 ? "statement" : "statements")} selected");
    }

    /// <summary>Changes the statement the cursor is on, or puts one in
    /// where there is none; with <paramref name="another"/>, puts one in
    /// after those that are there.</summary>
    private void Enter(bool another)
    {
        var statements = Statements();
        var here = another ? -1 : Here(statements);
        var existing = here >= 0 ? statements[here] : null;
        var (cursor, pos) = (Cursor, _session.Pos);
        Post(() => _binding.Ask(existing, (kind, value, shape) =>
        {
            _binding.Remember(existing is null ? "audio statement" : "change audio statement");
            // The item and its statements as they are after the keeping.
            if (_binding.Audio() is not { } audio)
                return;
            var now = Statements();
            if (existing is not null && here < now.Count)
                (now[here].Kind, now[here].Value, now[here].Shape) = (kind, value, shape);
            else
            {
                var after = now.FindLastIndex(s => At(s) <= cursor) + 1;
                audio.Statements.Insert(after, new AudioStatement
                {
                    Kind = kind, Value = value, Shape = shape, Bar = pos.Bar, Num = pos.Offset.Num, Den = pos.Offset.Den,
                });
                _among = audio.Statements.Count(s => At(s) == cursor) - 1;
            }
            _binding.Changed();
            Refresh();
        }));
    }

    private void Nudge(int direction)
    {
        var valued = Selected(Statements()).Where(s => s.Valued).ToList();
        if (valued.Count == 0)
        {
            Say(Selected(Statements()).Count == 0 ? "No statement here" : "Nothing to change");
            return;
        }
        _binding.Remember("audio statement");
        foreach (var statement in Selected(Statements()).Where(s => s.Valued))
            statement.Value = statement.Kind switch
            {
                AudioStatement.Volume => Math.Clamp(statement.Value + direction, -90, 24),
                AudioStatement.Rate => Math.Clamp(Math.Round(statement.Value + direction * 0.05, 3), 0, 16),
                _ => Math.Clamp(statement.Value + direction, 1, 4096),
            };
        _binding.Changed();
        Refresh();
        var statements = Statements();
        if (Here(statements) is >= 0 and var at)
            Say(statements[at].Said());
    }

    private void Turn(int direction)
    {
        if (!Selected(Statements()).Any(s => s.Curved))
        {
            Say(Selected(Statements()).Count == 0 ? "No statement here" : "No curve here");
            return;
        }
        _binding.Remember("audio statement");
        foreach (var statement in Selected(Statements()).Where(s => s.Curved))
            statement.Shape = ((statement.Shape + direction) % 4 + 4) % 4;
        _binding.Changed();
        Refresh();
        var statements = Statements();
        if (Here(statements) is >= 0 and var at && statements[at].Curved)
            Say(EnvelopeView.Shapes[statements[at].Shape]);
    }

    private void Delete()
    {
        var count = Selected(Statements()).Count;
        if (count == 0)
        {
            Say("No statement here");
            return;
        }
        _binding.Remember("delete audio statement");
        if (_binding.Audio() is not { } audio)
            return;
        foreach (var statement in Selected(Statements()))
            audio.Statements.Remove(statement);
        _anchor = null;
        _binding.Changed();
        Refresh();
        Say(count == 1 ? "Deleted" : $"{count} statements deleted");
    }

    /// <summary>The statements a grid unit later or earlier, the cursor
    /// and the selection with them.</summary>
    private void Move(int direction)
    {
        var moving = Selected(Statements());
        if (moving.Count == 0)
        {
            Say("No statement here");
            return;
        }
        var shift = _timeline.CurrentDuration * direction;
        if (moving.Any(s => At(s) + shift < Fraction.Zero))
        {
            Say("Start of the piece");
            return;
        }
        var (cursor, anchor) = (Cursor + shift, _anchor is { } a ? a + shift : (Fraction?)null);
        _binding.Remember("move audio statement");
        var again = Selected(Statements());
        var times = again.Select(s => At(s) + shift).ToList();
        for (var i = 0; i < again.Count; i++)
        {
            var pos = Score.Locate(times[i]);
            (again[i].Bar, again[i].Num, again[i].Den) = (pos.Bar, pos.Offset.Num, pos.Offset.Den);
        }
        var on = again.Count == 1 ? again[0] : null;
        _anchor = anchor;
        _session.Pos = Score.Locate(cursor);
        // It may now be among others at its new place.
        if (on is not null)
            _among = Statements().Where(s => At(s) == cursor).ToList().IndexOf(on);
        _timeline.CursorMoved();
        _binding.Changed();
        Refresh();
        Say(Where(_session.Pos));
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
        _clipboard = statements.Select(s => (At(s) - first, s.Kind, s.Value, s.Shape)).ToList();
        if (cut)
        {
            _binding.Remember("cut audio statement");
            if (_binding.Audio() is { } audio)
                foreach (var statement in Selected(Statements()))
                    audio.Statements.Remove(statement);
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
        foreach (var (after, kind, value, shape) in clip)
        {
            var pos = Score.Locate(cursor + after);
            audio.Statements.Add(new AudioStatement
            {
                Kind = kind, Value = value, Shape = shape, Bar = pos.Bar, Num = pos.Offset.Num, Den = pos.Offset.Den,
            });
        }
        _anchor = null;
        _binding.Changed();
        Refresh();
        Say($"Pasted {clip.Count} {(clip.Count == 1 ? "statement" : "statements")}");
    }
}
