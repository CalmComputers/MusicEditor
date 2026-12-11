using Srui;

namespace Lightspeed.MusicEditor;

/// <summary>What an <see cref="EnvelopeView"/> edits: one automation lane,
/// with how its values are said and typed, and how a change to it is
/// kept and told. The lane is asked for each time, since a step of undo
/// puts another mix in the place of the one it was in.</summary>
public sealed class LaneBinding
{
    /// <summary>What is automated: "filter cutoff", "Volume".</summary>
    public required string Name { get; init; }

    /// <summary>The lane as the mix has it now; null where there is
    /// none, unless it is asked to make one.</summary>
    public required Func<bool, LaneSetting?> Lane { get; init; }

    /// <summary>A value in words: "1000 Hz", "minus 6 dB".</summary>
    public required Func<double, string> Say { get; init; }

    /// <summary>The value for words typed, or null.</summary>
    public required Func<string, double?> Parse { get; init; }

    /// <summary>What the thing is at now, for a lane's first point.</summary>
    public required Func<double> Current { get; init; }
    public required double Min { get; init; }
    public required double Max { get; init; }

    /// <summary>How far Control with Up or Down moves a value.</summary>
    public required double Step { get; init; }

    /// <summary>Called before a change, with its name, to keep what was.</summary>
    public required Action<string> Remember { get; init; }

    /// <summary>Called after a change.</summary>
    public required Action Changed { get; init; }

    /// <summary>Asks for a value in a box holding the words given;
    /// what it is handed returns null, or what is wrong.</summary>
    public required Action<string, Func<string, string?>> Ask { get; init; }
}

/// <summary>An automation lane as a widget: the points of one parameter
/// over the piece. Its cursor is the timeline's, a place in the score.
///
/// Left and Right go to the point before and after; Up and Down move
/// the cursor a grid unit earlier and later, with or without a point
/// there. Enter puts a point where the cursor is, or changes the one
/// that is there, asking for its value. Control with Up and Down nudge
/// a point's value, and Shift with them turn its shape, which is how
/// the lane gets from that point to the next: holding, straight, slow
/// at first, slow at the end. P and Shift+P move a point a grid unit
/// later and earlier. Shift with Left and Right selects points, and
/// Control+A all of them; the changes then act on every one. Delete,
/// Control+C, X and V do as they say. The digits set the grid and
/// Backspace asks for it, as in the timeline; Space plays. Control+J
/// jumps to a bar and beat and Control+Shift+J says where the cursor
/// is, as in the timeline.</summary>
public sealed class EnvelopeView : Widget
{
    public static readonly Role EnvelopeRole = new("automation");
    public static readonly string[] Shapes = { "hold", "linear", "slow start", "slow end" };

    private readonly Session _session;
    private readonly TimelineView _timeline;
    private readonly Func<LaneBinding?> _binding;
    private ListItem _item = new("");

    /// <summary>Where a selection was begun, as time from the start of
    /// the piece; it runs from there to the cursor.</summary>
    private Fraction? _anchor;

    /// <summary>Points copied, each with how far after the first it is:
    /// shared by every lane, as the timeline's clipboard is by every score.</summary>
    private static List<(Fraction After, double Value, int Shape)>? _clipboard;

    public EnvelopeView(IWidgetContainer parent, Session session, TimelineView timeline, Func<LaneBinding?> binding)
        : base(parent, "", EnvelopeRole)
    {
        _session = session;
        _timeline = timeline;
        _binding = binding;
        Refresh();
    }

    protected override Srui.Element? CurrentItem => _item;

    private Score Score => _session.Score;

    private Fraction At(LanePoint point) => Score.Absolute(new Pos(point.Bar, point.Offset));

    private Fraction Cursor => Score.Absolute(_session.Pos);

    private static List<LanePoint> Sorted(LaneSetting lane, Func<LanePoint, Fraction> at)
    {
        lane.Points.Sort((a, b) => at(a).CompareTo(at(b)));
        return lane.Points;
    }

    private List<LanePoint> Points(LaneBinding binding) =>
        binding.Lane(false) is { } lane ? Sorted(lane, At) : new List<LanePoint>();

    /// <summary>The value of the lane at a time: as the engine works it
    /// out, between points by the shape of the one before.</summary>
    private double? ValueAt(List<LanePoint> points, Fraction at)
    {
        if (points.Count == 0)
            return null;
        var next = points.FindIndex(p => At(p) > at);
        if (next == 0)
            return points[0].Value;
        if (next < 0)
            return points[^1].Value;
        var (from, to) = (points[next - 1], points[next]);
        var t = ((at - At(from)) / (At(to) - At(from))).ToDouble();
        var along = from.Shape switch { 0 => 0, 2 => t * t, 3 => 1 - (1 - t) * (1 - t), _ => t };
        return from.Value + (to.Value - from.Value) * along;
    }

    /// <summary>What the widget is and what is under its cursor, as they
    /// are now: called by the program's ticker too, since what it is
    /// bound to changes while the player is elsewhere.</summary>
    public void Refresh()
    {
        var binding = _binding();
        Name = binding?.Name ?? "";
        Disabled = binding is null;
        var text = binding is null ? "" : Describe(binding);
        if (_item.Value != text)
            _item.Value = text;
    }

    private string Describe(LaneBinding binding)
    {
        var points = Points(binding);
        var pos = _session.Pos;
        var where = Where(pos);
        if (points.Count == 0)
            return $"{where}, no points";
        var cursor = Cursor;
        if (points.FirstOrDefault(p => At(p) == cursor) is { } point)
            return $"{where}, {binding.Say(point.Value)}, {Shapes[Math.Clamp(point.Shape, 0, 3)]}"
                + (_anchor is not null ? " selected" : "");
        return $"{where}, {binding.Say(ValueAt(points, cursor) ?? 0)}, no point";
    }

    /// <summary>A place as it is said here: "bar 3 beat 2", with how
    /// far through the beat only where it is not on it.</summary>
    private string Where(Pos pos) => $"bar {pos.Bar + 1} {Words.Beat(pos.Offset, Score.TimeAt(pos.Bar))}";

    private void Say(string text)
    {
        Announce(text);
        Suppress();
    }

    /// <summary>The points a change acts on: those from where the
    /// selection began to the cursor, or with none the point under the
    /// cursor, if there is one.</summary>
    private List<LanePoint> Selected(List<LanePoint> points)
    {
        var cursor = Cursor;
        if (_anchor is not { } anchor)
            return points.Where(p => At(p) == cursor).ToList();
        var (low, high) = anchor <= cursor ? (anchor, cursor) : (cursor, anchor);
        return points.Where(p => At(p) >= low && At(p) <= high).ToList();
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
        if (combo.Ctrl && combo.Key == Key.Char('j'))
            return true;
        return base.ReservesKey(combo);
    }

    protected override bool OnInput(in InputEvent input)
    {
        if (_binding() is not { } binding)
            return base.OnInput(input);
        // Jump and Where Am I, as the timeline has them, whose cursor this is.
        if (input.Is(KeyCombo.CtrlShift(Key.Char('j'))))
        {
            Say(_timeline.WhereAmI());
            return true;
        }
        if (input.Is(KeyCombo.WithCtrl(Key.Char('j'))))
        {
            _anchor = null;
            _timeline.AfterJump = Refresh;
            Post(() => _timeline.Jump?.Invoke());
            return true;
        }
        if (input.Is(KeyCombo.WithCtrl(Key.Up)) || input.Is(KeyCombo.WithCtrl(Key.Down)))
            Nudge(binding, input.Is(KeyCombo.WithCtrl(Key.Up)) ? 1 : -1);
        else if (input.Is(KeyCombo.WithShift(Key.Up)) || input.Is(KeyCombo.WithShift(Key.Down)))
            Turn(binding, input.Is(KeyCombo.WithShift(Key.Down)) ? 1 : -1);
        else if (input.Is(KeyCombo.WithShift(Key.Left)) || input.Is(KeyCombo.WithShift(Key.Right)))
            ToPoint(binding, input.Is(KeyCombo.WithShift(Key.Right)) ? 1 : -1, selecting: true);
        else if (input.Is(Key.Left) || input.Is(Key.Right))
            ToPoint(binding, input.Is(Key.Right) ? 1 : -1, selecting: false);
        else if (input.Is(Key.Up) || input.Is(Key.Down))
            Step(input.Is(Key.Down) ? 1 : -1);
        else if (input.Is(Key.Home) || input.Is(Key.End))
            ToEnd(binding, last: input.Is(Key.End));
        else if (input.Is(Key.Enter))
            Enter(binding);
        else if (input.Is(Key.Delete))
            Delete(binding);
        else if (input.Is(KeyCombo.WithShift(Key.Char('p'))) || input.Is(Key.Char('p')))
            Move(binding, input.Is(Key.Char('p')) ? 1 : -1);
        else if (input.Is(KeyCombo.WithCtrl(Key.Char('a'))))
            SelectAll(binding);
        else if (input.Is(KeyCombo.WithCtrl(Key.Char('c'))) || input.Is(KeyCombo.WithCtrl(Key.Char('x'))))
            Copy(binding, cut: input.Is(KeyCombo.WithCtrl(Key.Char('x'))));
        else if (input.Is(KeyCombo.WithCtrl(Key.Char('v'))))
            Paste(binding);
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

    private void GoTo(Fraction at)
    {
        _session.Pos = Score.Locate(at);
        _timeline.CursorMoved();
        Refresh();
    }

    private void ToPoint(LaneBinding binding, int direction, bool selecting)
    {
        var points = Points(binding);
        var cursor = Cursor;
        var to = direction > 0 ? points.FirstOrDefault(p => At(p) > cursor) : points.LastOrDefault(p => At(p) < cursor);
        if (to is null)
        {
            _session.Moved();
            Say(points.Count == 0 ? "No points" : direction > 0 ? "Last point" : "First point");
            return;
        }
        // Back towards where the selection began, the point left is let go, and is what is said.
        var left = selecting && _anchor is { } began && (cursor - began) * direction < Fraction.Zero ? Describe(binding) : null;
        _anchor = selecting ? _anchor ?? cursor : null;
        GoTo(At(to));
        if (left is not null)
            Say(left.EndsWith(" selected") ? left[..^" selected".Length] + " unselected" : left + " unselected");
    }

    private void ToEnd(LaneBinding binding, bool last)
    {
        var points = Points(binding);
        if (points.Count == 0)
        {
            Say("No points");
            return;
        }
        _anchor = null;
        GoTo(At(last ? points[^1] : points[0]));
    }

    /// <summary>The cursor a grid unit later or earlier, as far as the
    /// start of the piece and the double barline.</summary>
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
        GoTo(to);
    }

    private void SelectAll(LaneBinding binding)
    {
        var points = Points(binding);
        if (points.Count == 0)
        {
            Say("No points");
            return;
        }
        _anchor = At(points[0]);
        _session.Pos = Score.Locate(At(points[^1]));
        _timeline.CursorMoved();
        Refresh();
        Say($"{points.Count} {(points.Count == 1 ? "point" : "points")} selected");
    }

    /// <summary>A point where the cursor is, or the one there changed:
    /// its value is asked for, in the parameter's own words.</summary>
    private void Enter(LaneBinding binding)
    {
        var points = Points(binding);
        var cursor = Cursor;
        var here = points.FirstOrDefault(p => At(p) == cursor);
        var now = here?.Value ?? ValueAt(points, cursor) ?? binding.Current();
        Post(() => binding.Ask(binding.Say(now), text =>
        {
            if (binding.Parse(text) is not { } value)
                return "Type a value as it is said";
            value = Math.Clamp(value, binding.Min, binding.Max);
            binding.Remember("automation");
            var lane = binding.Lane(true)!;
            var pos = _session.Pos;
            if (lane.Points.FirstOrDefault(p => At(p) == cursor) is { } point)
                point.Value = value;
            else
                lane.Points.Add(new LanePoint { Bar = pos.Bar, Num = pos.Offset.Num, Den = pos.Offset.Den, Value = value });
            binding.Changed();
            Refresh();
            return null;
        }));
    }

    private void Nudge(LaneBinding binding, int direction)
    {
        var points = Selected(Points(binding));
        if (points.Count == 0)
        {
            Say("No point here");
            return;
        }
        binding.Remember("automation");
        // The same objects, in the lane as it is after the keeping.
        foreach (var point in Selected(Points(binding)))
            point.Value = Math.Clamp(point.Value + direction * binding.Step, binding.Min, binding.Max);
        binding.Changed();
        Refresh();
        if (Points(binding).FirstOrDefault(p => At(p) == Cursor) is { } here)
            Say(binding.Say(here.Value));
    }

    private void Turn(LaneBinding binding, int direction)
    {
        if (Selected(Points(binding)).Count == 0)
        {
            Say("No point here");
            return;
        }
        binding.Remember("automation");
        foreach (var point in Selected(Points(binding)))
            point.Shape = ((point.Shape + direction) % 4 + 4) % 4;
        binding.Changed();
        Refresh();
        if (Points(binding).FirstOrDefault(p => At(p) == Cursor) is { } here)
            Say(Shapes[here.Shape]);
    }

    private void Delete(LaneBinding binding)
    {
        var count = Selected(Points(binding)).Count;
        if (count == 0)
        {
            Say("No point here");
            return;
        }
        binding.Remember("automation");
        var lane = binding.Lane(true)!;
        foreach (var point in Selected(Sorted(lane, At)))
            lane.Points.Remove(point);
        _anchor = null;
        binding.Changed();
        Refresh();
        Say(count == 1 ? "Deleted" : $"{count} points deleted");
    }

    /// <summary>The points a grid unit later or earlier, the cursor and
    /// the selection with them. A point that would land on one that is
    /// staying is refused.</summary>
    private void Move(LaneBinding binding, int direction)
    {
        var all = Points(binding);
        var moving = Selected(all);
        if (moving.Count == 0)
        {
            Say("No point here");
            return;
        }
        var shift = _timeline.CurrentDuration * direction;
        if (moving.Any(p => At(p) + shift < Fraction.Zero))
        {
            Say("Start of the piece");
            return;
        }
        if (moving.Any(p => all.Any(o => !moving.Contains(o) && At(o) == At(p) + shift)))
        {
            Say("A point is in the way");
            return;
        }
        var times = moving.Select(p => At(p) + shift).ToList();
        var (cursor, anchor) = (Cursor + shift, _anchor is { } a ? a + shift : (Fraction?)null);
        binding.Remember("automation");
        var again = Selected(Points(binding));
        for (var i = 0; i < again.Count; i++)
        {
            var pos = Score.Locate(times[i]);
            (again[i].Bar, again[i].Num, again[i].Den) = (pos.Bar, pos.Offset.Num, pos.Offset.Den);
        }
        _anchor = anchor;
        _session.Pos = Score.Locate(cursor);
        _timeline.CursorMoved();
        binding.Changed();
        Refresh();
        var moved = _session.Pos;
        Say(Where(moved));
    }

    private void Copy(LaneBinding binding, bool cut)
    {
        var points = Selected(Points(binding));
        if (points.Count == 0)
        {
            Say("No point here");
            return;
        }
        var first = At(points[0]);
        _clipboard = points.Select(p => (At(p) - first, p.Value, p.Shape)).ToList();
        if (cut)
        {
            binding.Remember("automation");
            var lane = binding.Lane(true)!;
            foreach (var point in Selected(Sorted(lane, At)))
                lane.Points.Remove(point);
            _anchor = null;
            binding.Changed();
            Refresh();
        }
        var count = _clipboard.Count;
        Say($"{(cut ? "Cut" : "Copied")} {count} {(count == 1 ? "point" : "points")}");
    }

    /// <summary>What was copied, from the cursor on: a point that is
    /// where one is pasted gives way to it.</summary>
    private void Paste(LaneBinding binding)
    {
        if (_clipboard is not { Count: > 0 } clip)
        {
            Say("Nothing to paste");
            return;
        }
        var cursor = Cursor;
        binding.Remember("automation");
        var lane = binding.Lane(true)!;
        foreach (var (after, value, shape) in clip)
        {
            var at = cursor + after;
            var pos = Score.Locate(at);
            lane.Points.RemoveAll(p => At(p) == at);
            lane.Points.Add(new LanePoint
            {
                Bar = pos.Bar, Num = pos.Offset.Num, Den = pos.Offset.Den,
                Value = Math.Clamp(value, binding.Min, binding.Max), Shape = shape,
            });
        }
        _anchor = null;
        binding.Changed();
        Refresh();
        Say($"Pasted {clip.Count} {(clip.Count == 1 ? "point" : "points")}");
    }
}
