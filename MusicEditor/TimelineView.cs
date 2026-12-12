using Lightspeed.Core;
using Srui;

namespace Lightspeed.MusicEditor;

/// <summary>One track's lane, read and written in one place. The widget
/// is named for its track; the item under its cursor is what is at the
/// cursor's time: a note or chord, a rest, empty space, or the middle of
/// one of them.
///
/// Moving. Left and Right go to the next place something starts - a
/// note, a rest, a stretch of empty space - and a barline is always one.
/// Up and Down pick one note of a chord. Page Up and Page Down go a
/// measure back and on, keeping the beat. Home and End are the measure's
/// first and last places, with Control the piece's. A jump lands exactly
/// where it was sent, which can be inside a note; the reading says so.
///
/// Writing. A letter puts that note in at the cursor, for the current
/// duration, and moves on; Shift with a letter puts it in and stays, so
/// more letters build a chord. A digit sets the grid, the length new
/// notes get: 1 a whole note, 2 a half, 4 a quarter, 8 an eighth, 6 a
/// 16th, 3 a 32nd, as REAPER has them, then 5 a 64th, 7 a 128th, 9 a
/// double whole. Dash and Equals step it shorter and longer within its
/// type; with Shift they change the type: plain, dotted, triplet. Period
/// dots it, Backspace asks for any length, 0 puts in a rest. A note goes
/// in beside what is there and never over it.
///
/// Changing. Control with Up and Down change the note just typed, or the
/// one under the cursor, by whatever the ring is set to (Control with
/// Left and Right turn the ring: semitone, diatonic step, duration);
/// Control Shift with Up and Down are octaves. The REAPER keys are here
/// too: N, L, and P with Shift for the other way. For the right hand
/// while the left types letters with Shift held: Shift with Comma and
/// Period are a semitone down and up, with Semicolon and Apostrophe an
/// octave down and up.
///
/// Marks. S, U, V, O, and H put staccato, tenuto, an accent, marcato,
/// and a fermata on the note or on every note selected, or take them
/// off. W goes to the start of the track.
///
/// Repeats. Control+R makes the bars selected a repeat, Q goes to the
/// start of the repeat the cursor is in, and Control+Shift+R writes it
/// out as bars of its own.</summary>
public sealed class TimelineView : Widget, ICommandOwner
{
    private static readonly Role TimelineRole = new("timeline");
    private static readonly string[] RingNames = { "semitone", "diatonic step", "duration" };

    private readonly Session _session;
    private ListItem _item = new("");
    private int _saidBar = -1;

    // The grid, the length new notes get: a note value and its type, or
    // a length typed that is neither.
    private enum GridType { Plain, Dotted, Triplet }
    private static readonly string[] GridTypeNames = { "plain", "dotted", "triplet" };
    private const string DigitValues = "912486357"; // by value, 1 down to -7
    private int _value = -2;
    private GridType _type;
    private Fraction? _custom;

    // A chord being built with Shift: where it is, how long, and which
    // hold of Shift made it.
    private bool _pending;
    private int _pendingHold;
    private Pos _pendingStart;
    private Fraction _pendingDuration;
    private int _hold;
    private bool _shiftDown;

    // The note just typed, which the nudges act on until the cursor moves.
    private (Pos Pos, Pitch Pitch)? _entered;
    private Pitch? _reference;
    private int _ring;

    public TimelineView(IWidgetContainer parent, Session session, CommandBindings? bindings = null)
        : base(parent, "", TimelineRole)
    {
        _session = session;
        Commands = new CommandSet(bindings, "Music");
        // A hold of Shift ends when Shift comes up: the next chord is new.
        // Shift going down comes from a real keyboard with Shift already among its
        // modifiers, and from a test's with none: until 12 December 2026 only the
        // second was bound, so a MIDI key never found Shift held.
        BindKey(KeyCombo.Plain(Key.Shift), KeyPhase.Press, () => ShiftHeld(true));
        BindKey(KeyCombo.WithShift(Key.Shift), KeyPhase.Press, () => ShiftHeld(true));
        BindKey(KeyCombo.Plain(Key.Shift), KeyPhase.Release, () => ShiftHeld(false));
        BuildCommands();
        Refresh(landing: true, force: true);
    }

    /// <summary>Shift went down, or came up, which ends a hold of it: the
    /// widget's own keys say so, and so does the Keyboard dialog's
    /// keyboard, whose keys are typed here in step entry.</summary>
    public void ShiftHeld(bool down)
    {
        if (_shiftDown && !down)
            _hold++;
        _shiftDown = down;
    }

    /// <summary>The grid of another timeline of the same session, taken
    /// as it is: nothing is written again, the other having done that.</summary>
    public void TakeGridOf(TimelineView other)
    {
        (_value, _type, _custom, _regridded) = (other._value, other._type, other._custom, other._regridded);
        SkipsSilence = other.SkipsSilence;
    }

    public CommandSet Commands { get; }

    /// <summary>Sounds pitches briefly: the program's, so the tests can listen.</summary>
    public Action<IReadOnlyList<Pitch>>? Sound { get; init; }

    /// <summary>Whether landing on a note sounds it.</summary>
    public Func<bool>? SoundsMoves { get; init; }

    public Action? TogglePlay { get; init; }
    public Action? Jump { get; init; }
    public Action? AskGrid { get; init; }

    /// <summary>Asks which of the ways a chord can be read it is: their
    /// names, which is chosen now, and what to do with the one chosen.</summary>
    public Action<IReadOnlyList<string>, int, Action<int>>? AskReading { get; init; }

    /// <summary>Opens the dialog that asks how much to humanize by.</summary>
    public Action? AskHumanize { get; init; }
    public Action? AskQuantize { get; init; }

    /// <summary>Sounds an element of the current track as it is played,
    /// or only some of its notes: the bar it is in, the element, and
    /// the notes, all of them with none.</summary>
    public Action<int, Element, IReadOnlyList<Note>?>? SoundElement { get; init; }

    /// <summary>Sounds a slide: its pitches in the order they are struck.</summary>
    public Action<IReadOnlyList<Pitch>>? SoundSlide { get; init; }

    /// <summary>Whether the track's instrument plays one note at a time.</summary>
    public Func<bool>? Mono { get; init; }

    /// <summary>Whether a part's instrument plays one note at a time.</summary>
    public Func<int, bool>? MonoOf { get; init; }

    /// <summary>What Humanize draws from; a test gives it a seed.</summary>
    internal Random Chance { get; set; } = new();

    /// <summary>Raised after the score changes, at drain time.</summary>
    public Action? ScoreChanged { get; init; }

    /// <summary>Asks which section to put in at the cursor: in this
    /// track, or with true in every track.</summary>
    public Action<bool>? AskSection { get; init; }

    protected override Srui.Element? CurrentItem => _item;

    /// <summary>The length new notes get, and what a grid unit is.</summary>
    public Fraction CurrentDuration => _custom ?? Durations.Value(_value) * _type switch
    {
        GridType.Dotted => new Fraction(3, 2),
        GridType.Triplet => new Fraction(2, 3),
        _ => Fraction.One,
    };

    /// <summary>The grid as it is typed: "1/8".</summary>
    /// <summary>A digit as the grid it sets, for this widget and any
    /// other that moves by the grid: 1 a whole note, 2 a half, 4 a
    /// quarter, and so on. False for anything that is not such a digit.</summary>
    public bool TakeGridDigit(char c)
    {
        if (c < '1' || c > '9')
            return false;
        _value = 1 - DigitValues.IndexOf(c);
        _type = GridType.Plain;
        _custom = null;
        Regrid();
        return true;
    }

    /// <summary>The grid the takes not yet quantized are written on.</summary>
    private Fraction _regridded = new(1, 4);

    /// <summary>The grid has changed: every note of a take that has not
    /// been quantized (<see cref="Note.Free"/>) is written again on the
    /// new grid, from where it was struck and for how long it was held,
    /// as the take would have been written had the grid been this one
    /// when it was played (Rory, 10 December 2026: "an unquantized take
    /// should automatically adjust itself to the grid size you are in
    /// ... it will shift itself around and in and out of chords"). The
    /// notes are made keys held again and go through
    /// <see cref="Recorder.Quantise"/> and <see cref="Recorder.Write"/>,
    /// so it is the same every time for the same grid, and nothing of
    /// how it sounds changes: each note is struck when it was and held
    /// for as long. Every track of the score is gone through, the voices
    /// of a staff together. It is one step of undo however many grids
    /// are gone through, and nothing is said of it: the grid is.</summary>
    private void Regrid()
    {
        var grid = CurrentDuration;
        if (grid == _regridded)
            return;
        _regridded = grid;
        var score = Score;
        // A section goes round: a note that falls on its end is its first, as it is for a take.
        var straight = Performance.Straight(score, again: score.Own is not null);
        var remembered = false;
        foreach (var lanes in score.Tracks.GroupBy(t => (t.Part, t.Staff)).Select(g => g.OrderBy(t => t.Voice).ToList()).ToList())
        {
            var keys = new List<(Recorder.Held Held, Recorder.Carried Kept)>();
            var taken = new List<(Track Track, int Bar, Element Element)>();
            Track? target = null;
            foreach (var track in lanes)
            {
                var seen = new HashSet<Element>();
                for (var bar = 0; bar < track.Measures.Count; bar++)
                    foreach (var element in track.Measures[bar])
                    {
                        if (element.IsRest || seen.Contains(element))
                            continue;
                        // The whole note, tied pieces and all, from where it begins.
                        var chain = score.Chain(track, bar, element);
                        foreach (var piece in chain)
                            seen.Add(piece.Element);
                        var (first, head) = chain[0];
                        if (!head.Notes.Any(n => n.Free))
                            continue;
                        target ??= track;
                        taken.AddRange(chain.Select(piece => (track, piece.Bar, piece.Element)));
                        var beats = Score.Length(chain).ToDouble() * 4;
                        var written = score.Absolute(new Pos(first, head.Offset)).ToDouble() * 4;
                        for (var i = 0; i < head.Notes.Count; i++)
                        {
                            var note = head.Notes[i];
                            var struck = written + note.Late;
                            var held = Playback.Sounding(score, track, chain[^1].Bar, chain[^1].Element, note, beats, note.Late) ?? beats;
                            // A slur is the playing's to say again: legato is slurred as a take's is.
                            keys.Add((new Recorder.Held(struck, struck + Math.Max(0, held), note.Pitch.Midi, note.Velocity / 127f),
                                new Recorder.Carried(note.Pitch, i == 0 ? head.Marks & ~Marks.Slur : Marks.None, note.Velocity)));
                        }
                    }
            }
            if (target is null)
                continue;
            if (!remembered)
                _session.RememberOnce("regrid");
            remembered = true;
            foreach (var (track, bar, element) in taken)
            {
                if (score.Preceding(track, bar, element) is { } before)
                    foreach (var note in before.Element.Notes)
                        if (element.Has(note.Pitch))
                            note.Tied = false;
                track.Measures[bar].Remove(element);
            }
            keys.Sort((a, b) => a.Held.On.CompareTo(b.Held.On));
            Recorder.Write(score, target, Recorder.Quantise(keys.Select(k => k.Held).ToList(), score, straight, grid,
                MonoOf?.Invoke(target.Part) == true, keys.Select(k => k.Kept).ToList()));
        }
        if (!remembered)
            return;
        _session.Anchor = null;
        Settle();
        Refresh();
        Edited();
    }

    public string GridText => $"{CurrentDuration.Num}/{CurrentDuration.Den}";

    /// <summary>Sets the grid to any length that can be written: one
    /// note, a tuplet's note, or notes tied. Returns null, or why not.</summary>
    public string? SetGrid(Fraction length)
    {
        var odd = length.Den;
        while (odd % 2 == 0)
            odd /= 2;
        if (length <= Fraction.Zero || length > new Fraction(4) || length.Den > 1024
            || (odd != 1 && !Durations.TryTuplet(length, out _, out _, out _)))
            return "That length can't be written";
        _custom = null;
        for (var value = 1; value >= Durations.Shortest; value--)
            foreach (var type in new[] { GridType.Plain, GridType.Dotted, GridType.Triplet })
            {
                (_value, _type) = (value, type);
                if (CurrentDuration == length)
                {
                    Regrid();
                    return null;
                }
            }
        (_value, _type) = (NearestValue(length), GridType.Plain);
        _custom = length;
        Regrid();
        return null;
    }

    /// <summary>What the grid is, said.</summary>
    public string GridName => Durations.IsOneNote(CurrentDuration)
        ? Words.Duration(CurrentDuration, Names)
        : Words.Beats(CurrentDuration, Score.TimeAt(_session.Pos.Bar));

    private static int NearestValue(Fraction length)
    {
        for (var value = 1; value >= Durations.Shortest; value--)
            if (Durations.Value(value) <= length)
                return value;
        return Durations.Shortest;
    }

    private Score Score => _session.Score;
    private Track Track => _session.Track;
    private Names Names => _session.Names;

    // -- Reading --

    /// <summary>The item follows the cursor. A move is a new item, read
    /// in full as a landing; a change under a still cursor rewrites the
    /// same item, so only the difference is read.</summary>
    private void Refresh(bool landing = false, bool force = false)
    {
        var withMeasure = landing && (force || _session.Pos.Bar != _saidBar);
        var text = Text(withMeasure);
        if (landing)
        {
            _item = new ListItem(text);
            // The double barline is in no measure: the next landing says its own.
            _saidBar = _session.Pos.Bar < Score.Bars.Count ? _session.Pos.Bar : -1;
            Touch();
        }
        else
            _item.Value = text;
    }

    private string Text(bool withMeasure)
    {
        var pos = _session.Pos;
        var parts = new List<string>();
        if (withMeasure && pos.Bar < Score.Bars.Count)
        {
            parts.Add($"bar {pos.Bar + 1}");
            if (Words.Repeat(Score.Bars[pos.Bar]) is { Length: > 0 } repeat)
                parts.Add(repeat);
            if (pos.Bar > 0 && Words.Events(Score.Bars[pos.Bar]) is { Length: > 0 } events)
                parts.Add(events);
        }
        var time = Score.TimeAt(pos.Bar);
        // Come to by the grid, silence is said as where it is and not as how much of it
        // there is: the grid goes to places, and this one has nothing at it (Rory, 10
        // December 2026).
        if (_byGrid && _session.Here is At.Gap or At.On { Element.IsRest: true } or At.Inside { Element.IsRest: true })
        {
            if (!withMeasure)
                parts.Add($"bar {pos.Bar + 1}");
            parts.Add(Words.Beat(pos.Offset, time));
            return string.Join(" ", parts);
        }
        switch (_session.Here)
        {
            case At.PastEnd:
                // A section's end says how long the section is: its length is its
                // own, and is there whether or not this track has anything in it.
                parts.Add(Score.Own is null ? "double barline" : $"double barline, {SaidLength()}");
                break;
            case At.On { Element: var element }:
                if (_session.ChordNote >= 0 && _session.ChordNote < element.Notes.Count)
                {
                    var note = element.Notes[_session.ChordNote];
                    parts.Add((Nameless ? "note" : Words.PitchName(note.Pitch)) + (note.Tied ? " tied" : ""));
                }
                else
                    parts.Add(Named(element, pos.Bar));
                break;
            case At.Inside { Element: var element }:
                parts.Add($"inside {Named(element, pos.Bar)}, {Words.Beats(pos.Offset - element.Offset, time)} in");
                break;
            case At.Gap gap:
                {
                    // The empty bars after it are part of it: with nothing in them in this
                    // track they are passed over, and so would go unheard of.
                    var empty = 0;
                    if (gap.End >= Score.BarLength(pos.Bar))
                        for (var bar = pos.Bar + 1; bar < Score.Bars.Count && Track.Measures[bar].Count == 0
                             && Score.InstanceAt(Track, bar) is null; bar++)
                            empty++;
                    // A whole empty bar with more after it is counted with them: "empty, 4
                    // bars", and not "4 beats and 3 bars", which reads as a bar of some
                    // other length (Rory, 10 December 2026).
                    var whole = empty > 0 && pos.Offset.IsZero;
                    parts.Add(whole ? $"empty, {empty + 1} bars"
                        : $"empty, {Words.Beats(gap.End - pos.Offset, time)}"
                            + (empty == 0 ? "" : empty == 1 ? " and 1 bar" : $" and {empty} bars"));
                    break;
                }
            case At.InSection { Instance: var instance }:
                {
                    var name = Score.Find(instance.Section)?.Name ?? "";
                    if (pos.Bar == instance.Bar && pos.Offset.IsZero)
                    {
                        var said = $"section {name}, {(instance.Bars == 1 ? "1 bar" : $"{instance.Bars} bars")}";
                        if (instance.Times > 1)
                            said += $", {instance.Times} times";
                        parts.Add(said);
                    }
                    else
                        parts.Add($"in section {name}, bar {pos.Bar - instance.Bar + 1} of {instance.Bars}");
                    break;
                }
        }
        return string.Join(", ", parts);
    }

    /// <summary>How long the timeline is, said: "4 bars", "3 bars and 2 beats".</summary>
    private string SaidLength()
    {
        var bars = Score.Bars.Count;
        var time = Score.TimeAt(bars - 1);
        if (Score.Bars[^1].Length is not { } last || last >= time.Length)
            return bars == 1 ? "1 bar" : $"{bars} bars";
        var whole = bars - 1;
        return whole == 0 ? Words.Beats(last, time) : $"{(whole == 1 ? "1 bar" : $"{whole} bars")} and {Words.Beats(last, time)}";
    }

    /// <summary>Says an outcome in place of the reading: the key's own
    /// word is the news. From the palette, the timeline is under it.</summary>
    private void Say(string text)
    {
        if (IsFocused)
        {
            Announce(text);
            Suppress();
        }
        else
            App.Announce(text);
    }

    private void Edited() => Post(() => ScoreChanged?.Invoke());

    /// <summary>The cursor is moving: what hung on where it was is over,
    /// and so is the selection.</summary>
    private void Leave()
    {
        _session.Anchor = null;
        Settle();
    }

    /// <summary>As <see cref="Leave"/>, keeping the selection.</summary>
    private void Settle()
    {
        _pending = false;
        _entered = null;
        _reference = null;
        _session.ChordNote = -1;
    }

    /// <summary>The cursor went somewhere: read it, and sound it.</summary>
    private void Landed()
    {
        Refresh(landing: true);
        if (SoundsMoves?.Invoke() != true || _session.Here is not At.On { Element: { IsRest: false } element })
            return;
        if (_session.ChordNote >= 0 && _session.ChordNote < element.Notes.Count)
            Hear(_session.Pos.Bar, element, new[] { element.Notes[_session.ChordNote] });
        else
            Hear(_session.Pos.Bar, element);
    }

    /// <summary>Whether notes go unnamed here: a drum's, or with the
    /// setting that has only lengths said.</summary>
    private bool Nameless => Track.Unpitched || _session.Chords == ChordNaming.Off;

    /// <summary>An element as it is said: its notes by name, or with the
    /// setting for it the chord they make where they make one, or
    /// nothing but its length.</summary>
    private string Named(Element element, int bar) =>
        Words.Element(element, Names, Nameless,
            Nameless || element.IsRest ? null
                : Chords.Name(element.Notes.Select(n => n.Pitch).ToList(), _session.Chords, Score.KeyFor(Track, bar),
                    _session.Root.ChordNames));

    /// <summary>What is said of notes that have just been changed, moved
    /// up or down or given other names: as the setting has notes said
    /// (Rory, 10 December 2026), the chord they now make where chords
    /// are named and they make one, their names otherwise, and nothing
    /// where only lengths are said, the notes being heard.</summary>
    private string? Saying(IReadOnlyList<Pitch> pitches, int bar) =>
        Nameless ? null
        : Chords.Name(pitches, _session.Chords, Score.KeyFor(Track, bar), _session.Root.ChordNames)
            ?? string.Join(", ", pitches.OrderBy(p => p.Midi).Select(p => Words.PitchName(p)));

    /// <summary>Sounds an element as it is played: a chord together, a
    /// slide from its first note to its last.</summary>
    /// <param name="only">The notes of it to sound; all of them with none.</param>
    private void Hear(int bar, Element element, IReadOnlyList<Note>? only = null)
    {
        // As it is played: for as long as it lasts where that is short, as
        // hard as it is struck, with its marks (Rory, 10 December 2026).
        if (SoundElement is not null)
            SoundElement(bar, element, only);
        else if (only is not null)
            Sound?.Invoke(only.Select(n => n.Pitch).ToList());
        else if (element.Slid is { } slid && SoundSlide is not null)
            SoundSlide(slid.Select(n => n.Pitch).ToList());
        else
            Sound?.Invoke(element.Notes.Select(n => n.Pitch).ToList());
    }

    /// <summary>A chord of two notes or more, turned from a chord to a
    /// slide up, to a slide down, and back (I; Rory, 10 December 2026).
    /// Its notes are struck together from then, but for the slide's own
    /// gap: what a take had of when each was struck is given up for it.</summary>
    private void ToggleSlide()
    {
        if (Target(false) is not { } target)
        {
            Say("No note here");
            return;
        }
        var head = Score.Chain(Track, target.Bar, target.Element)[0].Element;
        if (head.Notes.Count < 2)
        {
            Say("No chord here");
            return;
        }
        _session.Remember("slide");
        var next = (head.Marks & Marks.SlideUp) != 0 ? Marks.SlideDown
            : (head.Marks & Marks.SlideDown) != 0 ? Marks.None : Marks.SlideUp;
        head.Marks = (head.Marks & ~Marks.Slides) | next;
        var late = head.Notes.Min(n => n.Late);
        foreach (var note in head.Notes)
            note.Late = late;
        Refresh();
        Say(head.Slid is { } slid ? string.Join(" slides to ", slid.Select(n => Words.PitchName(n.Pitch))) : "chord");
        Hear(target.Bar, head);
        Edited();
    }

    // -- For the program --

    /// <summary>The cursor was moved from elsewhere, as by an automation
    /// lane, which shares it: what is under it is found again, and said
    /// when the timeline is next come to.</summary>
    public void CursorMoved()
    {
        Leave();
        Refresh();
    }

    /// <summary>The cursor to the start of the track, asked for from
    /// elsewhere in the program: what is there is said, since the
    /// timeline is not where the user is to read it.</summary>
    public void ToStart()
    {
        GoTo(new Pos(0, Fraction.Zero));
        if (!IsFocused)
            App.Announce(_item.Value);
    }

    /// <summary>Undo and Redo, for where the timeline is not: the track
    /// list, while it is on a bus and the timeline is out of reach.</summary>
    public void Undo() => UndoRedo(undo: true);

    public void Redo() => UndoRedo(undo: false);

    /// <summary>The track, or the whole score, is another: read afresh.</summary>
    public void Reset()
    {
        Leave();
        _reference = null;
        _saidBar = -1;
        Refresh(landing: true, force: true);
    }

    /// <summary>The score changed from a dialog the timeline is about
    /// to be come back to: what is at the cursor is made afresh, to be
    /// read as the landing, with nothing forced into it.</summary>
    public void Landing()
    {
        Leave();
        _reference = null;
        Refresh(landing: true);
    }

    /// <summary>The score changed under the cursor from outside the
    /// timeline (a key signature, an undo of the program's).</summary>
    public void Reread()
    {
        Leave();
        Refresh(landing: true, force: true);
    }

    /// <summary>The furthest bar a jump makes bars up to.</summary>
    public const int FurthestBar = 10000;

    /// <summary>Goes exactly to a place. False when there is no such
    /// place. A place past the double barline is one (Rory, 12 December
    /// 2026): the empty bars up to it are made, in every track, as one
    /// step of undo, the piece being that long once the cursor is put
    /// there; <paramref name="beyond"/>, the cursor only goes there and
    /// nothing is made, as in the audio editor, whose audio runs on past
    /// the last bar. A section is as long as it is said to be, and has
    /// no place past its end.</summary>
    public bool JumpTo(int bar, Fraction offset, bool beyond = false)
    {
        if (bar < 0 || bar > FurthestBar || offset < Fraction.Zero || offset >= Score.BarLength(bar))
            return false;
        var needed = offset.IsZero ? bar : bar + 1;
        var grows = needed > Score.Bars.Count && !beyond;
        if (grows && _session.Scope is not null)
            return false;
        Leave();
        if (grows)
        {
            _session.Remember("jump");
            Score.EnsureBars(needed);
        }
        _session.Pos = new Pos(bar, offset);
        if (grows)
        {
            _session.Settle();
            Edited();
        }
        Refresh(landing: true, force: true);
        // Another widget that asked for the jump shows where it now is
        // before it is come back to and read.
        var after = AfterJump;
        AfterJump = null;
        after?.Invoke();
        return true;
    }

    /// <summary>Called once, after the next jump: set by a widget that
    /// shares the timeline's cursor as it asks for one.</summary>
    public Action? AfterJump { get; set; }

    /// <summary>Where playback has got to, while something is playing.</summary>
    public Func<(int Bar, int Beat, int Percent)?>? Playhead { get; init; }

    /// <summary>Where the cursor is; while something is playing, where
    /// the playhead is, which is what the user is hearing.</summary>
    public string WhereAmI()
    {
        if (Playhead?.Invoke() is { } playing)
            return $"bar {playing.Bar + 1} {Words.Beat(playing.Beat, playing.Percent, always: true)}, playing";
        var pos = _session.Pos;
        var time = Score.TimeAt(pos.Bar);
        // The place after the last bar is said as a place like any other:
        // the bar it would be, were it written.
        var where = Words.Position(pos.Bar, pos.Offset, time);
        return $"{where}. {Words.Key(Score.KeyFor(Track, pos.Bar))}, {Words.Time(time)}, {Words.Tempo(Score.TempoAt(pos.Bar))}";
    }

    // -- Commands --

    private void BuildCommands()
    {
        void Add(string name, string category, KeyCombo? binding, Action execute, string? description = null,
            params KeyCombo[] more) =>
            Commands.Add(new Command
            {
                Name = name,
                Category = category,
                Description = description,
                Binding = binding,
                DefaultBindings = more,
                Execute = execute,
            });

        Add("Next Bar", "Move", KeyCombo.Plain(Key.PageDown), () => MoveMeasure(1),
            "A bar on, at the same beat");
        Add("Previous Bar", "Move", KeyCombo.Plain(Key.PageUp), () => MoveMeasure(-1),
            "A bar back, at the same beat");
        Add("Jump", "Move", KeyCombo.WithCtrl(Key.Char('j')), () => Post(() => Jump?.Invoke()),
            "Goes to a bar and beat, exactly");
        Add("Grid Later", "Move", KeyCombo.WithAlt(Key.Right), () => MoveByGrid(1),
            "The cursor a grid unit later, wherever that is: in a note, or in empty space");
        Add("Grid Earlier", "Move", KeyCombo.WithAlt(Key.Left), () => MoveByGrid(-1),
            "The cursor a grid unit earlier");
        Add("Go To Start", "Move", KeyCombo.Plain(Key.Char('w')), () => GoTo(new Pos(0, Fraction.Zero)),
            "The start of the track");
        Add("Where Am I", "Move", KeyCombo.CtrlShift(Key.Char('j')), () => Say(WhereAmI()));
        Add("Go To Repeat Start", "Move", KeyCombo.WithShift(Key.Char('q')), GoToRepeatStart,
            "The first bar of the repeat the cursor is in");

        Add("Repeat", "Repeat", KeyCombo.WithCtrl(Key.Char('r')), AddRepeat,
            "Makes the bars selected, or the bar the cursor is in, a repeat, in every track");
        Add("Expand Repeat", "Repeat", KeyCombo.CtrlShift(Key.Char('r')), ExpandRepeat,
            "Writes the repeat out as bars of its own, and takes the signs off; on a section, writes it out as its notes");
        Add("Insert Section", "Sections", KeyCombo.WithShift(Key.Enter), () => AskSection?.Invoke(false),
            "Puts a section in this track at the cursor, and moves what is there later");
        Add("Insert Section In Every Track", "Sections", KeyCombo.CtrlShift(Key.Enter), () => AskSection?.Invoke(true));
        Add("Go Into Section", "Sections", KeyCombo.Plain(Key.Enter), EnterSection,
            "The timeline of the section the cursor is on");
        Add("Leave Section", "Sections", KeyCombo.Plain(Key.Escape), LeaveSection,
            "Back to where the section was gone into, or to where it is in the piece");
        Add("Make Section Unique", "Sections", null, MakeUnique,
            "A copy of the section for this place alone, to change without changing the others");
        Add("Section Times", "Sections", null, () => AskTimes?.Invoke(),
            "How many times over the section the cursor is on is played here");
        Add("Remove Repeat", "Repeat", null, RemoveRepeat,
            "Takes the repeat signs off; the music is played once");

        Add("Ring Up", "Change", KeyCombo.WithCtrl(Key.Up), () => Ring(1),
            "Raises the note by what the ring is set to: a semitone, a diatonic step, or a longer duration");
        Add("Ring Down", "Change", KeyCombo.WithCtrl(Key.Down), () => Ring(-1),
            "Lowers the note by what the ring is set to");
        Add("Next Ring Setting", "Change", KeyCombo.WithCtrl(Key.Right), () => TurnRing(1),
            "What Ring Up and Ring Down change: semitone, diatonic step, duration");
        Add("Previous Ring Setting", "Change", KeyCombo.WithCtrl(Key.Left), () => TurnRing(-1));
        Add("Octave Up", "Change", KeyCombo.CtrlShift(Key.Up),
            () => ChangePitch(p => p with { Octave = p.Octave + 1 }, "octave"), null, KeyCombo.WithAlt(Key.Char('n')),
            KeyCombo.WithShift(Key.Char('\'')));
        Add("Octave Down", "Change", KeyCombo.CtrlShift(Key.Down),
            () => ChangePitch(p => p with { Octave = p.Octave - 1 }, "octave"), null, KeyCombo.AltShift(Key.Char('n')),
            KeyCombo.WithShift(Key.Char(';')));
        Add("Semitone Up", "Change", KeyCombo.Plain(Key.Char('n')), () => Semitone(1), null,
            KeyCombo.WithShift(Key.Char('.')));
        Add("Semitone Down", "Change", KeyCombo.WithShift(Key.Char('n')), () => Semitone(-1), null,
            KeyCombo.WithShift(Key.Char(',')));
        Add("Respell", "Change", KeyCombo.Plain(Key.Char('r')), Respell,
            "The other name for the same sound: C sharp for D flat");
        Add("Lengthen", "Change", KeyCombo.Plain(Key.Char('l')), () => Resize(1),
            "Longer by the current duration");
        Add("Shorten", "Change", KeyCombo.WithShift(Key.Char('l')), () => Resize(-1),
            "Shorter by the current duration");
        Add("Nudge Later", "Change", KeyCombo.Plain(Key.Char('p')), () => NudgeTime(1),
            "Later by the current duration; nothing else moves");
        Add("Nudge Earlier", "Change", KeyCombo.WithShift(Key.Char('p')), () => NudgeTime(-1),
            "Earlier by the current duration; nothing else moves");
        Add("Tie", "Change", KeyCombo.Plain(Key.Char('t')), Tie,
            "Ties the note to the same note straight after it, or unties it; where another note comes after, or with a selection, slurs it into the next, or takes the slur off");
        Add("Slide", "Marks", KeyCombo.Plain(Key.Char('i')), ToggleSlide,
            "Turns a chord into a slide up from its lowest note, then a slide down from its highest, then a chord again");
        Add("Skip Silence", "Move", KeyCombo.WithCtrl(Key.Char('k')), TurnSilence,
            "Whether Left and Right pass over rests and empty space, or stop on them");
        Add("Staccato", "Marks", KeyCombo.Plain(Key.Char('s')), () => ToggleMark(Marks.Staccato),
            "Short and detached: played for half its length");
        Add("Tenuto", "Marks", KeyCombo.Plain(Key.Char('u')), () => ToggleMark(Marks.Tenuto),
            "Held for its full length");
        Add("Accent", "Marks", KeyCombo.Plain(Key.Char('x')), () => ToggleMark(Marks.Accent),
            "Louder than the notes around it");
        Add("Velocity Up", "Change", KeyCombo.Plain(Key.Char('v')), () => ChangeVelocity(1),
            "Strikes the note a little harder: its velocity, from 1 to 127");
        Add("Velocity Down", "Change", KeyCombo.WithShift(Key.Char('v')), () => ChangeVelocity(-1));
        Add("Velocity Up 10", "Change", KeyCombo.WithAlt(Key.Char('v')), () => ChangeVelocity(10));
        Add("Velocity Down 10", "Change", KeyCombo.AltShift(Key.Char('v')), () => ChangeVelocity(-10));
        Add("Marcato", "Marks", KeyCombo.Plain(Key.Char('o')), () => ToggleMark(Marks.Marcato),
            "A strong accent");
        Add("Fermata", "Marks", KeyCombo.WithShift(Key.Char('h')), () => ToggleMark(Marks.Fermata),
            "A pause: held longer than written, as long as the player likes");
        Add("Quantize", "Change", KeyCombo.Plain(Key.Char('q')), () => Post(() => AskQuantize?.Invoke()),
            "Brings the notes selected, or with none the whole track, to the grid: where each starts, or that and how long it is");
        Add("Humanize", "Change", KeyCombo.Plain(Key.Char('h')), () => Post(() => AskHumanize?.Invoke()),
            "Plays the notes selected, or with none the whole track, a little off the beat and unevenly struck");
        Add("Rest", "Insert", KeyCombo.Plain(Key.Char('0')), InsertRest);
        Add("Dotted", "Insert", KeyCombo.Plain(Key.Char('.')), ToggleDot,
            "Whether new notes are dotted");
        Add("Longer Grid", "Insert", KeyCombo.Plain(Key.Char('=')), () => StepGrid(1),
            "The next note value up, of the same type: dotted eighth to dotted quarter");
        Add("Shorter Grid", "Insert", KeyCombo.Plain(Key.Char('-')), () => StepGrid(-1),
            "The next note value down, of the same type");
        Add("Next Grid Type", "Insert", KeyCombo.WithShift(Key.Char('=')), () => TurnGridType(1),
            "Plain, dotted, triplet");
        Add("Previous Grid Type", "Insert", KeyCombo.WithShift(Key.Char('-')), () => TurnGridType(-1));
        Add("Grid Length", "Insert", KeyCombo.Plain(Key.Backspace), () => Post(() => AskGrid?.Invoke()),
            "Any length, typed as a fraction of a whole note: 1/8, or 1/12 for a triplet eighth");
        Add("Play Or Stop", "Play", KeyCombo.Plain(Key.Space), () => Post(() => TogglePlay?.Invoke()),
            "Plays from the cursor");
    }

    public override bool ReservesKey(KeyCombo combo)
    {
        if (Commands.Reserves(combo))
            return true;
        if (!combo.Ctrl && !combo.Alt)
        {
            if (combo.Key.IsChar(out var c) && ((c >= 'a' && c <= 'g') || (c >= '1' && c <= '9')))
                return true;
            if (!combo.Shift && (combo.Key == Key.Up || combo.Key == Key.Down || combo.Key == Key.Left
                || combo.Key == Key.Right || combo.Key == Key.Home || combo.Key == Key.End
                || combo.Key == Key.Delete))
                return true;
        }
        if (combo.Ctrl && !combo.Alt && !combo.Shift && (combo.Key == Key.Home || combo.Key == Key.End
            || combo.Key == Key.Char('z') || combo.Key == Key.Char('y') || combo.Key == Key.Char('c')
            || combo.Key == Key.Char('x') || combo.Key == Key.Char('v') || combo.Key == Key.Char('a')))
            return true;
        // Shift with a move selects.
        if (combo.Shift && !combo.Alt && (combo.Key == Key.Left || combo.Key == Key.Right || combo.Key == Key.Home
            || combo.Key == Key.End || combo.Key == Key.PageUp || combo.Key == Key.PageDown))
            return true;
        return base.ReservesKey(combo);
    }

    protected override bool OnInput(in InputEvent input)
    {
        if (Commands.TryHandle(input))
            return true;
        // Shift with a digit: the duration of the note that is there.
        for (var digit = 1; digit <= 9; digit++)
            if (input.Is(KeyCombo.WithShift(Key.Char((char)('0' + digit)))))
            {
                SetWritten(1 - DigitValues.IndexOf((char)('0' + digit)));
                return true;
            }
        if (input.Is(KeyCombo.WithShift(Key.PageDown)))
        {
            Extend(MeasureAway(1), 1);
            return true;
        }
        if (input.Is(KeyCombo.WithShift(Key.PageUp)))
        {
            Extend(MeasureAway(-1), -1);
            return true;
        }
        switch (input.Kind)
        {
            case InputKind.SelectRight:
                Extend(CursorStop(1), 1);
                return true;
            case InputKind.SelectLeft:
                Extend(CursorStop(-1), -1);
                return true;
            case InputKind.SelectToLineStart:
                Extend(new Pos(_session.Pos.Bar, Fraction.Zero), -1);
                return true;
            case InputKind.SelectToLineEnd:
                // To the bar's last place, as End goes, which is taken in.
                Extend(_session.Pos.Bar >= Score.Bars.Count ? _session.Pos
                    : new Pos(_session.Pos.Bar, Score.Stops(Track, _session.Pos.Bar)[^1]), 1);
                return true;
            case InputKind.SelectToDocStart:
                Extend(new Pos(0, Fraction.Zero), -1);
                return true;
            case InputKind.SelectToDocEnd:
                Extend(new Pos(Score.Bars.Count, Fraction.Zero), 1);
                return true;
            case InputKind.SelectAll:
                Leave();
                _session.Pos = new Pos(0, Fraction.Zero);
                Extend(new Pos(Score.Bars.Count, Fraction.Zero), 1, all: true);
                return true;
            case InputKind.Copy:
                Copy(cut: false);
                return true;
            case InputKind.Cut:
                Copy(cut: true);
                return true;
            case InputKind.Paste:
                Paste();
                return true;
            case InputKind.TypeChar when input.Ch <= 0x7F:
                {
                    var c = (char)input.Ch;
                    var lower = char.ToLowerInvariant(c);
                    if (lower >= 'a' && lower <= 'g')
                    {
                        var shifted = input.Key != 0 ? (input.Mods & Mods.Shift) != 0 : char.IsUpper(c);
                        // Letters to steps: C is 0, so A and B wrap round.
                        TypeNote((lower - 'a' + 5) % 7, shifted);
                        return true;
                    }
                    if (TakeGridDigit(c))
                    {
                        Say(GridName);
                        return true;
                    }
                    return false;
                }
            case InputKind.MoveLeft:
                MoveStop(-1);
                return true;
            case InputKind.MoveRight:
                MoveStop(1);
                return true;
            case InputKind.MoveUp:
                MoveInChord(1);
                return true;
            case InputKind.MoveDown:
                MoveInChord(-1);
                return true;
            case InputKind.MoveToLineStart:
                GoTo(new Pos(_session.Pos.Bar, Fraction.Zero));
                return true;
            case InputKind.MoveToLineEnd:
                GoTo(new Pos(_session.Pos.Bar, Score.Stops(Track, _session.Pos.Bar)[^1]));
                return true;
            case InputKind.MoveToDocStart:
                GoTo(new Pos(0, Fraction.Zero));
                return true;
            case InputKind.MoveToDocEnd:
                GoTo(EndOfTrack());
                return true;
            case InputKind.DeleteForward:
                Delete();
                return true;
            case InputKind.Undo:
                UndoRedo(undo: true);
                return true;
            case InputKind.Redo:
                UndoRedo(undo: false);
                return true;
            default:
                return false;
        }
    }

    // -- Moving --

    private void GoTo(Pos pos)
    {
        if (pos == _session.Pos && _session.ChordNote < 0)
        {
            Leave();
            _session.Moved();
            RereadItem();
            return;
        }
        Leave();
        _session.Pos = pos;
        Landed();
    }

    /// <summary>The next or previous place something starts; null at
    /// either end of the piece.</summary>
    private Pos? StopAway(int direction) => StopAway(direction, _session.Pos);

    /// <summary>Whether the cursor passes over silence: rests, and the
    /// empty space between and around notes. Control+K turns it (Rory,
    /// 10 December 2026).</summary>
    public bool SkipsSilence { get; set; }

    /// <summary>Told when <see cref="SkipsSilence"/> is turned, for the
    /// program to keep.</summary>
    public Action<bool>? SilenceTurned { get; init; }

    private void TurnSilence()
    {
        SkipsSilence = !SkipsSilence;
        SilenceTurned?.Invoke(SkipsSilence);
        Say(SkipsSilence ? "Skip silence" : "Show silence");
    }

    /// <summary>The next or previous place the cursor stops: every stop,
    /// or where it skips silence only a note, a section, the place after
    /// the last thing, which is where the piece is carried on, and the
    /// double barline. With nothing more that way but silence, it is
    /// the last of the silence: the start of the piece.</summary>
    private Pos? CursorStop(int direction)
    {
        var stop = StopAway(direction);
        if (!SkipsSilence)
            return stop;
        var end = EndOfTrack();
        while (stop is { } at && at != end && Score.Lookup(Track, at) is At.Gap or At.On { Element.IsRest: true }
               && StopAway(direction, at) is { } further)
            stop = further;
        return stop;
    }

    private Pos? StopAway(int direction, Pos pos)
    {
        // Notes and rests are stops, and so is each stretch of empty space
        // in a bar that has something in it: a gap between two notes, or
        // before the first or after the last, is somewhere to put a note,
        // however short it is. A bar with nothing in it is passed over,
        // as far as the next thing or the double barline; Home, End, the
        // page keys, and Jump are the ways into one. The space after the
        // last thing in the track is a stop even at the start of an empty
        // bar: that is where the piece carries on.
        List<Fraction> StopsIn(int bar) =>
            Track.Measures[bar].Count == 0 && Score.InstanceAt(Track, bar) is null
                ? new List<Fraction>() : Score.Stops(Track, bar);
        var bars = Score.Bars.Count;
        var end = EndOfTrack();
        var before = pos.Bar < end.Bar || (pos.Bar == end.Bar && pos.Offset < end.Offset);
        var after = pos.Bar > end.Bar || (pos.Bar == end.Bar && pos.Offset > end.Offset);
        if (direction > 0)
        {
            for (var bar = pos.Bar; bar < bars; bar++)
            {
                var stops = StopsIn(bar).Where(o => bar > pos.Bar || o > pos.Offset).ToList();
                if (stops.Count > 0)
                    return new Pos(bar, stops[0]);
            }
            if (before && end.Bar < bars)
                return end;
            return pos.Bar >= bars ? null : new Pos(bars, Fraction.Zero);
        }
        if (after && end.Bar < bars)
            return end;
        for (var bar = Math.Min(pos.Bar, bars - 1); bar >= 0; bar--)
        {
            var stops = StopsIn(bar).Where(o => bar < pos.Bar || o < pos.Offset).ToList();
            if (stops.Count > 0)
                return new Pos(bar, stops[^1]);
        }
        // Nothing before but empty bars: the start of the timeline is a
        // stop, as the place after the last thing is, so the space
        // before the first thing can be gone into and written in.
        return pos.Bar == 0 && pos.Offset.IsZero ? null : new Pos(0, Fraction.Zero);
    }

    /// <summary>The same beat a measure on or back; null past either end.</summary>
    private Pos? MeasureAway(int direction)
    {
        var pos = _session.Pos;
        var bar = pos.Bar + direction;
        if (bar < 0 || bar > Score.Bars.Count)
            return null;
        return new Pos(bar, bar < Score.Bars.Count && pos.Offset < Score.BarLength(bar) ? pos.Offset : Fraction.Zero);
    }

    private void MoveStop(int direction)
    {
        if (CursorStop(direction) is { } pos)
            GoTo(pos);
        else
        {
            Leave();
            _session.Moved();
            AnnounceBoundary(direction > 0 ? Boundary.Right : Boundary.Left);
        }
    }

    /// <summary>The cursor a grid unit later or earlier, to exactly that
    /// place, whatever is there, as Jump goes to one: as far as the start
    /// of the piece and the double barline.</summary>
    private void MoveByGrid(int direction)
    {
        var to = Score.Absolute(_session.Pos) + CurrentDuration * direction;
        if (to < Fraction.Zero || to > Score.Absolute(new Pos(Score.Bars.Count, Fraction.Zero)))
        {
            Leave();
            _session.Moved();
            AnnounceBoundary(direction > 0 ? Boundary.Right : Boundary.Left);
            return;
        }
        _byGrid = true;
        GoTo(Score.Locate(to));
        _byGrid = false;
    }

    /// <summary>The cursor is being moved by the grid, which is read differently.</summary>
    private bool _byGrid;

    private void MoveMeasure(int direction)
    {
        if (MeasureAway(direction) is { } pos)
        {
            Leave();
            _session.Pos = pos;
            Landed();
        }
        else
        {
            Leave();
            _session.Moved();
            if (IsFocused)
                AnnounceBoundary(direction < 0 ? Boundary.Left : Boundary.Right);
        }
    }

    // -- Repeats --

    private static string BarRange(int start, int end) =>
        start == end ? $"bar {start + 1}" : $"bars {start + 1} to {end + 1}";

    /// <summary>The bars the selection touches, or with none the bar the
    /// cursor is in, become a repeat. It is the bars', so every track's.</summary>
    private void AddRepeat()
    {
        var bars = Score.Bars.Count;
        var (first, last) = (_session.Pos.Bar, _session.Pos.Bar);
        if (_session.HasSelection)
        {
            var (low, high) = _session.Range;
            first = Score.Locate(low).Bar;
            var to = Score.Locate(high);
            // A selection that ends on a barline does not take in the bar after,
            // unless it took in what starts there.
            var onBarline = to.Offset.IsZero && to.Bar > first
                && _session.Selected().All(t => t.Bar != to.Bar);
            last = onBarline ? to.Bar - 1 : to.Bar;
        }
        last = Math.Min(last, bars - 1);
        if (first >= bars)
        {
            Say("No bar here to repeat");
            return;
        }
        _session.Remember("repeat");
        Score.AddRepeat(first, last);
        Say($"Repeat, {BarRange(first, last)}");
        Edited();
    }

    private void GoToRepeatStart()
    {
        if (Score.RepeatAt(_session.Pos.Bar) is not { } repeat)
        {
            Say("Not in a repeat");
            return;
        }
        GoTo(new Pos(repeat.Start, Fraction.Zero));
    }

    private void RemoveRepeat()
    {
        if (Score.RepeatAt(_session.Pos.Bar) is not { } repeat)
        {
            Say("Not in a repeat");
            return;
        }
        _session.Remember("remove repeat");
        Score.RemoveRepeat(repeat.Start, repeat.End);
        Say($"Repeat removed, {BarRange(repeat.Start, repeat.End)}");
        Edited();
    }

    /// <summary>The repeat the cursor is in is written out, and is a
    /// repeat no longer. The cursor stays where it is: what is added is
    /// after it.</summary>
    /// <summary>Asks how many times the section under the cursor is played.</summary>
    public Action? AskTimes { get; init; }

    /// <summary>The section the cursor is on or in, in this track.</summary>
    public Instance? SectionHere => _session.Here is At.InSection { Instance: var instance } ? instance : null;

    private void EnterSection()
    {
        if (SectionHere is not { } instance || Score.Find(instance.Section) is not { } section)
        {
            Say("No section here");
            return;
        }
        Leave();
        _session.EnterSection(section.Id, instance.Bar);
        // Its name, then where the cursor is in it.
        Announce(section.Name);
        _saidBar = -1;
        Refresh(landing: true, force: true);
        Edited();
    }

    private void LeaveSection()
    {
        Leave();
        if (!_session.LeaveSection())
            return;
        _saidBar = -1;
        Refresh(landing: true, force: true);
        Edited();
    }

    private void MakeUnique()
    {
        if (SectionHere is not { } instance || Score.Find(instance.Section) is not { } section)
        {
            Say("No section here");
            return;
        }
        _session.Remember("make section unique");
        var piece = Score.Piece;
        var copy = section.Body.Clone();
        copy.Root = piece;
        var names = piece.Sections.Select(s => s.Name).ToHashSet();
        var number = 2;
        while (names.Contains($"{section.Name} {number}"))
            number++;
        var made = new Section { Id = piece.Sections.Max(s => s.Id) + 1, Name = $"{section.Name} {number}", Body = copy };
        piece.Sections.Add(made);
        instance.Section = made.Id;
        Refresh();
        Say(made.Name);
        Edited();
    }

    private void ExpandRepeat()
    {
        if (SectionHere is { } here)
        {
            _session.Remember("expand section");
            Score.Expand(here);
            Leave();
            _session.Pos = new Pos(here.Bar, Fraction.Zero);
            Refresh();
            Say($"Expanded, {(here.Bars == 1 ? "1 bar" : $"{here.Bars} bars")}");
            Edited();
            return;
        }
        if (Score.RepeatAt(_session.Pos.Bar) is not { } repeat)
        {
            Say("Not in a repeat");
            return;
        }
        _session.Remember("expand repeat");
        if (Score.ExpandRepeat(repeat.Start, repeat.End, out var added) is { } refusal)
        {
            _session.Forget();
            Say(refusal);
            return;
        }
        Leave();
        Refresh();
        Say($"Expanded, {(added == 1 ? "1 bar" : $"{added} bars")} added");
        Edited();
    }

    // -- Selecting --

    /// <summary>Shift with a move (Rory, 12 December 2026): what the
    /// cursor is on is selected, without its being said, and the move
    /// takes in what it lands on and whatever is passed on the way,
    /// which is what is said, "D 4 quarter selected"; a move back
    /// towards where the selection began lets go what it leaves, "D 4
    /// quarter unselected". Either way round.</summary>
    private void Extend(Pos? to, int direction, bool all = false)
    {
        if (to is not { } target)
        {
            _session.Moved();
            AnnounceBoundary(direction < 0 ? Boundary.Left : Boundary.Right);
            return;
        }
        var from = _session.Pos;
        if (target == from)
        {
            _session.Moved();
            return;
        }
        Settle();
        var before = _session.Spanning();
        _session.Anchor ??= from;
        var anchor = Score.Absolute(_session.Anchor.Value);
        var a = Score.Absolute(from);
        var b = Score.Absolute(target);
        _session.Pos = target;
        var after = _session.Spanning();
        var taken = after.Where(t => before.All(o => !ReferenceEquals(o.Element, t.Element))).ToList();
        var let = before.Where(t => after.All(o => !ReferenceEquals(o.Element, t.Element))).ToList();
        var growing = taken.Count > 0 || (let.Count == 0 && Distance(b, anchor) > Distance(a, anchor));
        // Everything, asked for, is counted whole.
        var changed = all ? after : taken.Count > 0 ? taken : let;
        string what;
        if (changed.Count == 1)
            what = Named(changed[0].Element, changed[0].Bar);
        else if (changed.Count == 0)
            what = "empty, " + Words.Beats(Distance(a, b), Score.TimeAt(Math.Min(Math.Min(from.Bar, target.Bar), Score.Bars.Count - 1)));
        else
            what = Count(changed.Select(c => c.Element));
        Refresh();
        Say($"{what} {(growing ? "selected" : "unselected")}");
        // What is said of is heard, as it is when it is landed on: the one note
        // or chord at a place, and not a stretch of them, each of which is short.
        if (changed.Count == 1 && !changed[0].Element.IsRest && SoundsMoves?.Invoke() == true)
            Hear(changed[0].Bar, changed[0].Element);
    }

    private static Fraction Distance(Fraction a, Fraction b) => a >= b ? a - b : b - a;

    private static string Count(IEnumerable<Element> elements)
    {
        // Every note is counted, and where some share a stem, the chords
        // they are in: "12 notes in 4 chords".
        var list = elements.ToList();
        var chords = list.Count(e => !e.IsRest);
        var notes = list.Sum(e => e.Notes.Count);
        var rests = list.Count - chords;
        var parts = new List<string>();
        if (notes > chords)
            parts.Add($"{notes} notes in {(chords == 1 ? "1 chord" : $"{chords} chords")}");
        else if (notes > 0)
            parts.Add(notes == 1 ? "1 note" : $"{notes} notes");
        if (rests > 0)
            parts.Add(rests == 1 ? "1 rest" : $"{rests} rests");
        return parts.Count == 0 ? "nothing" : string.Join(", ", parts);
    }

    // -- The clipboard --

    /// <summary>One note as it is copied: where it starts from the start
    /// of what was copied, how long it lasts with its ties joined up, and
    /// its pitches (none is a rest).</summary>
    private sealed record ClipNote(Fraction Start, Fraction Length, Pitch[] Pitches, Marks Marks, int[] Velocities,
        double[] Lates, double?[] Releases);

    private sealed record Clip(Fraction Span, List<ClipNote> Notes);

    /// <summary>Shared by every score open in the program, so a passage
    /// can be copied from one to another.</summary>
    private static Clip? _clipboard;

    /// <summary>The selection, or with none the element under the cursor,
    /// as whole notes: tied pieces that are all taken are one note.</summary>
    private Clip? Gather(out List<(int Bar, Element Element)> taken, out Pos start)
    {
        start = _session.Pos;
        Fraction span;
        if (_session.HasSelection)
        {
            taken = _session.Selected();
            var (low, high) = _session.Range;
            start = Score.Locate(low);
            // As far as the end of what starts at its end, which is taken in.
            span = high - low;
            if (taken.Count > 0 && taken[^1] is var (lastBar, lastElement))
                span = Fraction.Max(span, Score.Absolute(new Pos(lastBar, lastElement.Offset)) + lastElement.Duration - low);
        }
        else
        {
            var element = _session.Here switch
            {
                At.On on => on.Element,
                At.Inside inside => inside.Element,
                _ => null,
            };
            taken = new List<(int, Element)>();
            if (element is null)
                return null;
            taken.Add((_session.Pos.Bar, element));
            start = new Pos(_session.Pos.Bar, element.Offset);
            span = element.Duration;
        }
        var origin = Score.Absolute(start);
        var notes = new List<ClipNote>();
        var used = new HashSet<Element>();
        foreach (var (bar, element) in taken)
        {
            if (!used.Add(element))
                continue;
            var length = element.Duration;
            var (b, e) = (bar, element);
            while (!e.IsRest && e.Notes.All(n => n.Tied) && Score.Following(Track, b, e) is { } next
                && taken.Any(t => t.Element == next.Element) && next.Element.SamePitches(e))
            {
                used.Add(next.Element);
                length += next.Element.Duration;
                (b, e) = next;
            }
            notes.Add(new ClipNote(Score.Absolute(new Pos(bar, element.Offset)) - origin, length,
                element.Notes.Select(n => n.Pitch).ToArray(), element.Marks,
                element.Notes.Select(n => n.Velocity).ToArray(), element.Notes.Select(n => n.Late).ToArray(),
                element.Notes.Select(n => n.Release).ToArray()));
        }
        return new Clip(span, notes);
    }

    private void Copy(bool cut)
    {
        var clip = Gather(out var taken, out var start);
        if (clip is null || taken.Count == 0)
        {
            Say(taken.Count == 0 ? "Nothing to copy" : "Tuplets can't be copied yet");
            return;
        }
        _clipboard = clip;
        var what = Count(taken.Select(t => t.Element));
        if (!cut)
        {
            Say($"Copied {what}");
            return;
        }
        _session.Remember("cut");
        foreach (var (bar, element) in taken)
            _session.RemoveElement(bar, element);
        Leave();
        _session.Pos = start;
        Refresh();
        Say($"Cut {what}");
        Edited();
    }

    /// <summary>Puts the clipboard in at the cursor, beside what is
    /// there: all of it, or none of it.</summary>
    private void Paste()
    {
        if (_clipboard is not { } clip)
        {
            Say("Nothing to paste");
            return;
        }
        var at = Score.Absolute(_session.Pos);
        _session.Remember("paste");
        foreach (var note in clip.Notes)
        {
            var pos = Score.Locate(at + note.Start);
            if (note.Pitches.Length == 0)
            {
                // A rest goes where there is room for it and is otherwise
                // dropped: it is silence, and what is there already is not.
                Score.Place(Track, pos, note.Length, note.Pitches);
                continue;
            }
            if (Score.PlaceOrJoin(Track, pos, note.Length, note.Pitches) is { } refusal)
            {
                _session.Revert();
                Say(refusal);
                return;
            }
            Remark(pos, note);
        }
        var landed = Score.Locate(at + clip.Span);
        Leave();
        _session.Pos = landed;
        Refresh();
        Say($"Pasted {Count(clip.Notes.Select(n => new Element { Notes = n.Pitches.Select(p => new Note { Pitch = p }).ToList() }))}");
        Edited();
    }

    /// <summary>Up and Down walk the notes of the chord under the cursor,
    /// coming into it from the side the key is going away from.</summary>
    private void MoveInChord(int direction)
    {
        if (_session.Here is not (At.On { Element: { IsRest: false } } or At.Inside { Element: { IsRest: false } }))
        {
            Announce("No notes here");
            return;
        }
        var element = _session.Here is At.On on ? on.Element : ((At.Inside)_session.Here).Element;
        if (_session.Here is At.Inside)
        {
            Announce("Move to the start of the note first");
            return;
        }
        var count = element.Notes.Count;
        var index = _session.ChordNote;
        var next = index < 0 ? (direction > 0 ? 0 : count - 1) : index + direction;
        _pending = false;
        _entered = null;
        if (next < 0 || next >= count)
        {
            AnnounceBoundary(direction > 0 ? Boundary.Top : Boundary.Bottom);
            return;
        }
        _session.ChordNote = next;
        Landed();
    }

    /// <summary>Where typing would carry on: straight after the last
    /// thing in the track.</summary>
    private Pos EndOfTrack()
    {
        for (var bar = Score.Bars.Count - 1; bar >= 0; bar--)
        {
            // A section is something in the track, to its last bar.
            if (Score.InstanceAt(Track, bar) is not null)
                return new Pos(bar + 1, Fraction.Zero);
            if (Track.Measures[bar].Count > 0)
                return _session.After(new Pos(bar, Fraction.Zero), Track.Measures[bar][^1].End);
        }
        return new Pos(0, Fraction.Zero);
    }

    // -- Writing --

    private Pitch Reference()
    {
        if (_reference is { } known)
            return known;
        // The chord the cursor is on; else the nearest note before the
        // cursor; failing that, the middle of the staff the clef gives.
        if (_session.Here is At.On { Element: { IsRest: false } here })
            return here.Notes[^1].Pitch;
        for (var bar = Math.Min(_session.Pos.Bar, Score.Bars.Count - 1); bar >= 0; bar--)
        {
            var before = Track.Measures[bar].LastOrDefault(e =>
                !e.IsRest && (bar < _session.Pos.Bar || e.Offset < _session.Pos.Offset));
            if (before is not null)
                return before.Notes[^1].Pitch;
        }
        return Track.Clef switch
        {
            Clef.Bass => new Pitch(3, 0, 3),
            Clef.Tenor => new Pitch(3, 0, 3),
            _ => new Pitch(3, 0, 4),
        };
    }

    /// <summary>A letter the chord already has goes in at another
    /// octave: the nearer of the two beside it, the upper when both are
    /// free, then on up until one is free. With none free it is left as
    /// it is, to be refused.</summary>
    private Pitch FreeOctave(Pitch pitch, Element chord)
    {
        if (!chord.Has(pitch))
            return pitch;
        var reference = Reference();
        var above = pitch with { Octave = pitch.Octave + 1 };
        var below = pitch with { Octave = pitch.Octave - 1 };
        var first = Math.Abs(below.Diatonic - reference.Diatonic) < Math.Abs(above.Diatonic - reference.Diatonic)
            ? below
            : above;
        if (!chord.Has(first) && first.Midi is >= 0 and <= 127)
            return first;
        for (var candidate = above; candidate.Midi <= 127; candidate = candidate with { Octave = candidate.Octave + 1 })
            if (!chord.Has(candidate))
                return candidate;
        return pitch;
    }

    /// <summary>A key of a MIDI keyboard as a typed note: it goes in for
    /// the current duration as a letter does, and with Shift held joins
    /// the chord. The key says its own octave, and is named as the key
    /// signature names it. It is not sounded here: the keyboard has.</summary>
    public void EnterKey(int midi) => TypeNote(0, _shiftDown, Math.Clamp(midi - Track.Chromatic, 0, 127));

    private void TypeNote(int step, bool shifted, int? midi = null)
    {
        var duration = CurrentDuration;
        var pos = _session.Pos;
        if (_pending)
        {
            if (shifted && _pendingHold == _hold)
                duration = _pendingDuration;
            else
            {
                // Past the chord first: a plain letter, or a new hold of Shift.
                pos = _session.After(_pendingStart, _pendingDuration);
                _pending = false;
            }
        }
        var fifths = Score.KeyFor(Track, pos.Bar).Fifths;
        var pitch = midi is { } key ? Spelling.FromKey(key, fifths) : Spelling.FromLetter(step, fifths, Reference());
        // A drum that plays one sound at a time has one note at a place, whatever is
        // typed: all are written on the one line, and a second there is refused.
        if (Track.Unpitched && Mono?.Invoke() == true)
            pitch = Track.DrumLine;
        else if (midi is null && Score.Lookup(Track, pos) is At.On { Element: { IsRest: false } chord })
            pitch = FreeOctave(pitch, chord);
        _session.Remember("note");
        if (_session.InsertNote(pos, duration, pitch) is { } refusal)
        {
            _session.Forget();
            Say(refusal);
            return;
        }
        _reference = pitch;
        _entered = (pos, pitch);
        _session.ChordNote = -1;
        if (shifted)
        {
            _pending = true;
            _pendingHold = _hold;
            _pendingStart = pos;
            _pendingDuration = duration;
            _session.Pos = pos;
        }
        else
            _session.Pos = _session.After(pos, duration);
        Refresh();
        // A drum's note has no name to say: it is heard, and where the cursor
        // has gone on to is not read in its place.
        if (Nameless)
            App.Quiet();
        else
            Say(Words.PitchName(pitch));
        if (midi is null)
        {
            // The note as it will be played: for its own length where that is short.
            if (Score.Lookup(Track, pos) is At.On { Element: var typed } && typed.Notes.FirstOrDefault(n => n.Pitch == pitch) is { } made)
                Hear(pos.Bar, typed, new[] { made });
            else
                Sound?.Invoke(new[] { pitch });
        }
        Edited();
    }

    private void InsertRest()
    {
        var pos = _pending ? _session.After(_pendingStart, _pendingDuration) : _session.Pos;
        var duration = CurrentDuration;
        _session.Remember("rest");
        if (Score.Place(Track, pos, duration, Array.Empty<Pitch>()) is { } refusal)
        {
            _session.Forget();
            Say(refusal);
            return;
        }
        Leave();
        _session.Pos = _session.After(pos, duration);
        Refresh();
        Say("rest");
        Edited();
    }

    private void ToggleDot()
    {
        _custom = null;
        _type = _type == GridType.Dotted ? GridType.Plain : GridType.Dotted;
        Regrid();
        Say(GridName);
    }

    /// <summary>The grid a note value up or down, keeping its type. A
    /// typed length that has no type doubles or halves.</summary>
    public void StepGrid(int direction)
    {
        if (_custom is { } custom)
        {
            var stepped = direction > 0 ? custom * 2 : custom * new Fraction(1, 2);
            if (SetGrid(stepped) is not null)
            {
                Say(direction > 0 ? "Longest" : "Shortest");
                return;
            }
        }
        else
        {
            var value = _value + direction;
            if (value > 1 || value < Durations.Shortest)
            {
                Say(direction > 0 ? "Longest" : "Shortest");
                return;
            }
            _value = value;
        }
        Regrid();
        Say(GridName);
    }

    public void TurnGridType(int direction)
    {
        _custom = null;
        _type = (GridType)(((int)_type + direction + 3) % 3);
        Regrid();
        Say(_type == GridType.Plain ? $"plain, {GridName}" : GridName);
    }

    private void Delete()
    {
        var element = _session.Here switch
        {
            At.On on => on.Element,
            At.Inside inside => inside.Element,
            _ => null,
        };
        if (!_session.HasSelection && SectionHere is { } section)
        {
            // The section goes from here, with its bars; it is still a section.
            _session.Remember("delete section");
            Score.RemoveInstance(section);
            Leave();
            _session.Pos = new Pos(Math.Min(section.Bar, Score.Bars.Count), Fraction.Zero);
            Refresh(landing: true, force: true);
            Edited();
            return;
        }
        if (_session.HasSelection)
        {
            var selected = _session.Selected();
            if (selected.Count == 0)
            {
                Announce("Nothing to delete");
                return;
            }
            var start = Score.Locate(_session.Range.Start);
            _session.Remember("delete");
            foreach (var (bar, gone) in selected)
                _session.RemoveElement(bar, gone);
            Leave();
            _session.Pos = start;
            Refresh(landing: true);
            Edited();
            return;
        }
        if (element is null)
        {
            Announce("Nothing to delete");
            return;
        }
        _session.Remember("delete");
        if (_session.ChordNote >= 0 && _session.ChordNote < element.Notes.Count && element.Notes.Count > 1)
        {
            var gone = element.Notes[_session.ChordNote].Pitch;
            if (Score.Preceding(Track, _session.Pos.Bar, element) is { } before)
                foreach (var note in before.Element.Notes.Where(n => n.Pitch == gone))
                    note.Tied = false;
            element.Notes.RemoveAt(_session.ChordNote);
            _session.ChordNote = Math.Min(_session.ChordNote, element.Notes.Count - 1);
        }
        else
        {
            _session.RemoveElement(_session.Pos.Bar, element);
            _session.ChordNote = -1;
        }
        _pending = false;
        _entered = null;
        Refresh();
        Edited();
    }

    private void UndoRedo(bool undo)
    {
        var what = undo ? _session.Undo() : _session.Redo();
        if (what is null)
        {
            Say(undo ? "Nothing to undo" : "Nothing to redo");
            return;
        }
        Leave();
        _reference = null;
        if (_session.LastAside)
        {
            // Only the mix changed: what is under the cursor is as it was.
            Refresh();
            Say($"{(undo ? "Undid" : "Redid")} {what}");
        }
        else if (IsFocused)
        {
            Announce($"{(undo ? "Undid" : "Redid")} {what}");
            Refresh(landing: true, force: true);
        }
        else
        {
            // Asked for from elsewhere in the program: what was undone is
            // said, and the timeline is read when it is next come to.
            Refresh();
            App.Announce($"{(undo ? "Undid" : "Redid")} {what}");
        }
        Edited();
    }

    // -- Changing what is there --

    /// <summary>What a change acts on: the note just typed, while the
    /// cursor has not moved since; otherwise what the cursor is on or
    /// inside. Only is one pitch of it, when one note is meant.</summary>
    private (int Bar, Element Element, Pitch? Only)? Target(bool rests = false)
    {
        if (_entered is { } entered && Score.Lookup(Track, entered.Pos) is At.On { Element: var typed }
            && typed.Has(entered.Pitch))
            return (entered.Pos.Bar, typed, entered.Pitch);
        var element = _session.Here switch
        {
            At.On on => on.Element,
            At.Inside inside => inside.Element,
            _ => null,
        };
        if (element is null || (element.IsRest && !rests))
            return null;
        Pitch? only = _session.ChordNote >= 0 && _session.ChordNote < element.Notes.Count
            ? element.Notes[_session.ChordNote].Pitch
            : null;
        return (_session.Pos.Bar, element, only);
    }

    /// <summary>A pitch change over a selection: every note in it.</summary>
    private void ChangeSelectedPitches(Func<Pitch, Pitch> map, string what)
    {
        var chords = _session.Selected().Where(s => !s.Element.IsRest).ToList();
        if (chords.Count == 0)
        {
            Say("No notes selected");
            return;
        }
        var changed = chords.Select(c => c.Element.Notes.Select(n => map(n.Pitch)).ToList()).ToList();
        if (changed.SelectMany(c => c).Any(p => p.Midi < 0 || p.Midi > 127))
        {
            Say("Out of range");
            return;
        }
        if (changed.Any(c => c.Distinct().Count() != c.Count))
        {
            Say("Two notes of a chord would land on the same note");
            return;
        }
        _session.Remember(what);
        for (var i = 0; i < chords.Count; i++)
        {
            var element = chords[i].Element;
            for (var n = 0; n < element.Notes.Count; n++)
                element.Notes[n].Pitch = changed[i][n];
            element.Sort();
        }
        // A tie to a note outside the selection has nothing to hold now.
        Score.FixTies(Track);
        Refresh();
        if (Saying(chords[0].Element.Notes.Select(n => n.Pitch).ToList(), chords[0].Bar) is { } first)
            Say(chords.Count == 1 ? first : $"{first}, and {chords.Count - 1} more");
        else
            App.Quiet();
        Sound?.Invoke(chords[0].Element.Notes.Select(n => n.Pitch).ToList());
        Edited();
    }

    private void ChangePitch(Func<Pitch, Pitch> map, string what)
    {
        if (_session.HasSelection)
        {
            ChangeSelectedPitches(map, what);
            return;
        }
        if (Target() is not { } target)
        {
            Say("No note here");
            return;
        }
        var (bar, element, only) = target;
        var from = only is { } one ? new List<Pitch> { one } : element.Notes.Select(n => n.Pitch).ToList();
        var to = from.Select(map).ToList();
        if (to.SequenceEqual(from))
        {
            Say("No change");
            return;
        }
        if (to.Any(p => p.Midi < 0 || p.Midi > 127))
        {
            Say("Out of range");
            return;
        }
        var staying = element.Notes.Select(n => n.Pitch).Except(from).ToList();
        if (to.Distinct().Count() != to.Count || to.Any(staying.Contains))
        {
            Say("That note is already in the chord");
            return;
        }
        _session.Remember(what);
        var runs = from.Select(p => _session.TiedRun(bar, element, p)).ToList();
        for (var i = 0; i < runs.Count; i++)
            foreach (var (_, note) in runs[i])
                note.Pitch = to[i];
        foreach (var (piece, _) in runs.SelectMany(r => r))
            piece.Sort();
        if (only is not null)
        {
            if (_entered is { } entered)
                _entered = (entered.Pos, to[0]);
            else
                _session.ChordNote = element.Notes.FindIndex(n => n.Pitch == to[0]);
        }
        _reference = to[^1];
        Refresh();
        if (Saying(to, bar) is { } said)
            Say(said);
        else
            App.Quiet();
        Sound?.Invoke(to);
        Edited();
    }

    private void Semitone(int direction)
    {
        var fifths = Score.KeyFor(Track, _session.Pos.Bar).Fifths;
        ChangePitch(p => Spelling.Semitone(p, direction, fifths), "semitone");
    }

    /// <summary>R. A note is given its other name. A chord of three
    /// notes or more that can be read as one is asked about instead
    /// (Rory, 10 December 2026): the ways it can be read, the likeliest
    /// first, and the one chosen is how its notes are then spelled,
    /// each for what it is in that chord, and how the project reads
    /// such notes from then on, wherever they are
    /// (<see cref="Score.ChordNames"/>).</summary>
    private void Respell()
    {
        if (!_session.HasSelection && AskReading is not null && !Track.Unpitched
            && Target() is var (bar, element, only) && only is null && element.Notes.Count >= 3)
        {
            var notes = element.Notes.Select(n => n.Pitch).ToList();
            var style = _session.Chords is ChordNaming.Notes or ChordNaming.Off ? ChordNaming.Jazz : _session.Chords;
            var readings = Chords.Readings(notes, style, Score.KeyFor(Track, bar)).Take(10).ToList();
            if (readings.Count > 0)
            {
                var kept = _session.Root.ChordNames.TryGetValue(Chords.Signature(notes), out var id)
                    ? Math.Max(0, readings.FindIndex(r => r.Id == id)) : 0;
                Post(() => AskReading(readings.Select(r => r.Name).ToList(), kept, chosen =>
                {
                    var reading = readings[chosen];
                    var spelled = Chords.Spelled(notes, reading);
                    _session.Remember("respell");
                    // Every tied piece of the chord, each note by the name it had.
                    foreach (var (_, piece) in Score.Chain(Track, bar, element))
                    {
                        foreach (var note in piece.Notes)
                            if (notes.IndexOf(note.Pitch) is var at and >= 0)
                                note.Pitch = spelled[at];
                        piece.Sort();
                    }
                    _session.Root.ChordNames[Chords.Signature(notes)] = reading.Id;
                    Refresh();
                    Edited();
                }));
                return;
            }
        }
        ChangePitch(Spelling.Respell, "respell");
    }

    private void TurnRing(int direction)
    {
        _ring = (_ring + direction + RingNames.Length) % RingNames.Length;
        Say(RingNames[_ring]);
    }

    private void Ring(int direction)
    {
        var fifths = Score.KeyFor(Track, _session.Pos.Bar).Fifths;
        switch (_ring)
        {
            case 0:
                ChangePitch(p => Spelling.Semitone(p, direction, fifths), "semitone");
                break;
            case 1:
                ChangePitch(p => Spelling.Diatonic(p, direction, fifths), "step");
                break;
            default:
                StepValue(direction);
                break;
        }
    }

    /// <summary>The duration setting on the ring: the next note value up
    /// or down, for the note there, or with none there for new notes.</summary>
    private void StepValue(int direction)
    {
        if (Target(rests: true) is not { } target)
        {
            StepGrid(direction);
            return;
        }
        var chain = Score.Chain(Track, target.Bar, target.Element);
        var length = Score.Length(chain);
        // The plain value it is, or the largest it holds, then one step.
        var value = NearestValue(length);
        var stepped = Math.Clamp(value + direction, Durations.Shortest, 1);
        if (Durations.Value(stepped) == length)
        {
            Say(direction > 0 ? "Longest" : "Shortest");
            return;
        }
        SetLength(chain, Durations.Value(stepped), "duration");
    }

    private void SetWritten(int value)
    {
        if (Target(rests: true) is not { } target)
        {
            Say("Nothing here to change");
            return;
        }
        SetLength(Score.Chain(Track, target.Bar, target.Element), Durations.Value(value), "duration");
    }

    private void Resize(int direction)
    {
        if (Target(rests: true) is not { } target)
        {
            Say("Nothing here to change");
            return;
        }
        var chain = Score.Chain(Track, target.Bar, target.Element);
        SetLength(chain, Score.Length(chain) + CurrentDuration * direction, direction > 0 ? "lengthen" : "shorten");
    }

    private void SetLength(List<(int Bar, Element Element)> chain, Fraction length, string what)
    {
        var start = new Pos(chain[0].Bar, chain[0].Element.Offset);
        var oldEnd = _session.After(start, Score.Length(chain));
        _session.Remember(what);
        if (Score.Retime(Track, chain, start, length) is { } refusal)
        {
            _session.Forget();
            Say(refusal);
            return;
        }
        // Typing carries on after the note; otherwise the cursor is on it.
        if (_entered is not null && _session.Pos == oldEnd)
            _session.Pos = _session.After(start, length);
        else if (_entered is null)
            _session.Pos = start;
        _pending = false;
        Refresh();
        Say(Durations.IsOneNote(length)
            ? Words.Duration(length, Names)
            : Words.Beats(length, Score.TimeAt(start.Bar)));
        Edited();
    }

    /// <summary>A nudge in time over a selection: everything in it moves
    /// together, onto empty space or onto chords of the same length, or
    /// nothing moves.</summary>
    private void NudgeSelection(int direction)
    {
        var clip = Gather(out var taken, out var from);
        if (clip is null || taken.Count == 0)
        {
            Say(taken.Count == 0 ? "Nothing selected to move" : "Tuplets can't be moved yet");
            return;
        }
        var shift = CurrentDuration * direction;
        var origin = Score.Absolute(from) + shift;
        if (origin < Fraction.Zero)
        {
            Say("Start of the piece");
            return;
        }
        var anchor = Score.Absolute(_session.Anchor!.Value) + shift;
        var cursor = Score.Absolute(_session.Pos) + shift;
        _session.Remember("nudge");
        foreach (var (bar, element) in taken)
            _session.RemoveElement(bar, element);
        foreach (var note in clip.Notes)
        {
            var pos = Score.Locate(origin + note.Start);
            var refusal = note.Pitches.Length == 0
                ? Score.Place(Track, pos, note.Length, note.Pitches)
                : Score.PlaceOrJoin(Track, pos, note.Length, note.Pitches);
            if (refusal is not null)
            {
                _session.Revert();
                Say(refusal);
                return;
            }
            Remark(pos, note);
        }
        Settle();
        _session.Anchor = Score.Locate(anchor);
        _session.Pos = Score.Locate(cursor);
        Refresh();
        var moved = Score.Locate(origin);
        var beat = Words.Beat(moved.Offset, Score.TimeAt(moved.Bar));
        Say(moved.Bar != from.Bar ? $"bar {moved.Bar + 1} {beat}" : beat);
        Edited();
    }

    private void NudgeTime(int direction)
    {
        if (_session.HasSelection)
        {
            NudgeSelection(direction);
            return;
        }
        if (Target(rests: true) is not { } target)
        {
            Say("Nothing here to move");
            return;
        }
        var chain = Score.Chain(Track, target.Bar, target.Element);
        var start = new Pos(chain[0].Bar, chain[0].Element.Offset);
        var length = Score.Length(chain);
        var absolute = Score.Absolute(start) + CurrentDuration * direction;
        if (absolute < Fraction.Zero)
        {
            Say("Start of the piece");
            return;
        }
        var moved = Score.Locate(absolute);
        _session.Remember("nudge");
        if (Score.Retime(Track, chain, moved, length) is { } refusal)
        {
            _session.Forget();
            Say(refusal);
            return;
        }
        if (_entered is { } entered)
        {
            _entered = (moved, entered.Pitch);
            _session.Pos = _session.After(moved, length);
        }
        else
            _session.Pos = moved;
        _pending = false;
        Refresh();
        var beat = Words.Beat(moved.Offset, Score.TimeAt(moved.Bar));
        Say(moved.Bar != start.Bar ? $"bar {moved.Bar + 1} {beat}" : beat);
        Edited();
    }

    /// <summary>Puts a copied note's marks on it where it has landed.</summary>
    /// <summary>Gives a note that was moved or pasted what it had where
    /// it came from: its marks, and for each pitch how hard it is struck
    /// and how late it is played.</summary>
    /// <summary>The notes a change to many acts on: those selected, or
    /// with no selection every note of the track, each with its bar.</summary>
    private List<(int Bar, Element Element)> Many()
    {
        if (_session.HasSelection)
            return _session.Selected().Where(t => !t.Element.IsRest).ToList();
        var all = new List<(int, Element)>();
        for (var bar = 0; bar < Track.Measures.Count; bar++)
            all.AddRange(Track.Measures[bar].Where(e => !e.IsRest).Select(e => (bar, e)));
        return all;
    }

    /// <summary>What Quantize brings to the grid: where each note starts,
    /// or that and how long it is.</summary>
    public enum QuantizeWhat { Position, PositionAndLength }

    /// <summary>What Quantize does about notes that run into the next:
    /// nothing; keeps those that did running into it and those that did
    /// not short of it; runs every note into the next; or parts every
    /// note from the next, where it is written no further than it.</summary>
    public enum QuantizeSlurs { Keep, Overlapping, All, None }

    /// <summary>Brings notes to the grid: each one's start is rounded to
    /// it within its bar, from where it is struck (for a note played in,
    /// <see cref="Note.Late"/> after where it is written), and it is
    /// then played exactly where it is written.
    /// A note written up to the one after it in its voice still is.
    /// Otherwise its length is left alone, or is rounded to grid units,
    /// as <paramref name="what"/> says. With the lengths left alone a
    /// note that was played is let go as far from the strike of the
    /// note after it as it was, or where none comes straight after
    /// sounds for as long as it did; with the lengths on the grid it is
    /// played as written. Then <paramref name="slurs"/> has its say on
    /// each note with one after it. They are taken out and written
    /// again as a take from the keyboard is, so a note that then
    /// overlaps another of a different length goes to another voice.</summary>
    public void Quantize(QuantizeWhat what, QuantizeSlurs slurs)
    {
        var grid = CurrentDuration;
        var lengths = what == QuantizeWhat.PositionAndLength;
        var notes = new List<Quantized>();
        var taken = new List<(int Bar, Element Element)>();
        var seen = new HashSet<Element>();
        foreach (var (bar, element) in Many())
        {
            if (seen.Contains(element))
                continue;
            // The whole note, tied pieces and all, from where it begins.
            var chain = Score.Chain(Track, bar, element);
            foreach (var piece in chain)
                if (seen.Add(piece.Element))
                    taken.Add(piece);
            var (first, head) = chain[0];
            var length = Score.Length(chain);
            var was = Score.Absolute(new Pos(first, head.Offset));
            // The note that starts as this ends, and where it is struck.
            var after = Score.Following(Track, chain[^1].Bar, chain[^1].Element) is { } next && !next.Element.IsRest
                ? next : ((int Bar, Element Element)?)null;
            var beats = length.ToDouble() * 4;
            for (var i = 0; i < head.Notes.Count; i++)
            {
                var note = head.Notes[i];
                // From where it was struck: the notes of a chord a coarser
                // grid made of notes played one after another come apart.
                var (start, snapped) = Recorder.Snap(Score, new Pos(first, head.Offset), length, grid, note.Late);
                var sounded = Playback.Sounding(Score, Track, chain[^1].Bar, chain[^1].Element, note, beats, note.Late);
                notes.Add(new Quantized
                {
                    At = new Pos(first, head.Offset),
                    Note = note, Marks = i == 0 ? head.Marks : Marks.None, WasSlurred = (head.Marks & Marks.Slur) != 0,
                    Slurred = (head.Marks & Marks.Slur) != 0,
                    Was = was, WasLength = length, WasSounded = sounded, Late = note.Late,
                    Next = after is { } follows ? Score.Absolute(new Pos(follows.Bar, follows.Element.Offset)) : null,
                    // How far past the strike of the note after it this one sounded.
                    Over = sounded is { } held && after is { } struck
                        ? note.Late + held - beats - struck.Element.Notes.Min(n => n.Late) : null,
                    Start = start,
                    Length = lengths ? snapped : length,
                    Sounds = lengths ? null : sounded,
                });
            }
        }
        if (notes.Count == 0)
        {
            Say("Nothing to quantize");
            return;
        }
        // Notes of one pitch brought to the same place would be one note, and the
        // others lost: those, and only those, go to a finer grid, the coarsest
        // that has a place for each, from where each was struck.
        foreach (var same in notes.GroupBy(n => (n.Start, n.Note.Pitch.Midi)).Where(g => g.Count() > 1).Select(g => g.ToList()).ToList())
            foreach (var finer in Recorder.Finer(grid))
            {
                var placed = same.Select(n => Recorder.Snap(Score, n.At, n.WasLength, finer, n.Late)).ToList();
                if (placed.Select(p => p.Start).Distinct().Count() < placed.Count)
                    continue;
                for (var i = 0; i < same.Count; i++)
                {
                    same[i].Start = placed[i].Start;
                    if (lengths)
                        same[i].Length = placed[i].Length;
                }
                break;
            }
        // Within a fiftieth of a beat of the next is into it.
        const double Touching = 0.02;
        var moved = notes.GroupBy(n => n.Was).ToDictionary(g => g.Key, g => g.Min(n => n.Start));
        var unit = grid.ToDouble() * 4;
        foreach (var note in notes)
        {
            // A chord that has come apart, its notes having been played one
            // after another and written together by a coarser grid: the
            // length they shared is that grid's and no note's own. Each is
            // written as a take writes it: up to the next note struck, of
            // its own chord or after it, where its key came up within a
            // grid unit of that, and otherwise for as long as it was held.
            // It sounds for as long as it did.
            if (note.WasSounded is { } held && notes.Any(n => n.Was == note.Was && n.Start != note.Start))
            {
                var after = notes.Where(n => (n.Was == note.Was || n.Was == note.Next) && n.Start > note.Start)
                    .Select(n => (Fraction?)n.Start).Min();
                var end = note.Was.ToDouble() * 4 + note.Late + held;
                note.Length = after is { } struck && Math.Abs(struck.ToDouble() * 4 - end) <= unit
                    ? struck - note.Start
                    : grid * Math.Max(1, (long)Math.Round(held / unit, MidpointRounding.AwayFromZero));
                if (!lengths)
                    note.Sounds = held;
            }
            // Written up to the note after it, it still is, where that now
            // falls, and is let go as far from its strike as it was.
            else if (note.Next is { } follows && moved.TryGetValue(follows, out var next) && next > note.Start)
            {
                var reach = next - note.Start;
                var beats = reach.ToDouble() * 4;
                note.Length = reach;
                if (note.Over is { } over)
                {
                    if (!lengths)
                        note.Sounds = beats + over > 0 ? beats + over : beats / 2;
                    // Into the next is a slur, which is how it is played
                    // whatever is done to either note afterwards; short of
                    // it is none. A note that was typed, and never played,
                    // overlaps nothing: it is as it is marked.
                    if (slurs == QuantizeSlurs.Overlapping)
                        note.Slurred = note.WasSlurred || over >= -Touching;
                }
            }
            if (slurs == QuantizeSlurs.All
                && notes.Where(n => n.Start > note.Start).OrderBy(n => n.Start).FirstOrDefault() is { } later)
            {
                note.Slurred = true;
                if (lengths && note.Length < later.Start - note.Start)
                    note.Length = later.Start - note.Start;
            }
            // No slurs (Rory, 10 December 2026: "put the notes just close enough
            // together that they wouldn't"): no note is slurred, and one that was
            // played into the next, or all but, is let go just short of where
            // that is struck. Where it is written past the next, in a voice of
            // its own, it is meant to sound over it, and does.
            if (slurs == QuantizeSlurs.None)
            {
                note.Slurred = false;
                if (note.Sounds is { } sounds
                    && notes.Where(n => n.Start > note.Start).Select(n => (Fraction?)n.Start).Min() is { } struck
                    && note.Length <= struck - note.Start
                    && (struck - note.Start).ToDouble() * 4 - Playback.Parted is var apart && sounds > apart)
                    note.Sounds = apart;
            }
        }
        if (notes.All(n => n.Start == n.Was && n.Length == n.WasLength && n.Late == 0 && n.Slurred == n.WasSlurred
            && (n.Sounds is { } now ? n.WasSounded is { } before && Math.Abs(now - before) < 1e-9 : n.WasSounded is null)))
        {
            Say("Already on the grid");
            return;
        }
        _session.Remember("quantize");
        foreach (var (bar, element) in taken)
            _session.RemoveElement(bar, element);
        // The slur is the chord's: on if any note of it is slurred.
        var slurred = notes.Where(n => n.Slurred).Select(n => n.Was).ToHashSet();
        var loose = notes.Select(n => new Recorder.Loose(n.Start, n.Length, n.Note.Pitch.Midi, n.Note.Velocity,
            n.Note.Pitch, slurred.Contains(n.Was) ? n.Marks | Marks.Slur : n.Marks & ~Marks.Slur, Played: n.Sounds)).ToList();
        // An instrument of one note at a time has one line: nothing runs past the next,
        // and notes brought to the same place are a slide, in the order they were struck.
        Recorder.Unstack(loose);
        if (Mono?.Invoke() == true)
        {
            Recorder.MarkSlides(loose, notes.Select(n => n.Was.ToDouble() * 4 + n.Late).ToList());
            Recorder.Cut(loose);
        }
        var outcome = Recorder.Write(Score, Track, Recorder.Tidy(loose, Score, grid));
        _session.Anchor = null;
        Settle();
        // Asked for in a dialog, which the timeline is read after: only
        // what the user did not ask for is said.
        Refresh();
        if (outcome.Voices > 0 || outcome.Dropped > 0)
        {
            var said = $"Quantized {outcome.Notes} {(outcome.Notes == 1 ? "note" : "notes")}";
            if (outcome.Voices > 0)
                said += $", {outcome.Voices} {(outcome.Voices == 1 ? "voice" : "voices")} added";
            if (outcome.Dropped > 0)
                said += $", {outcome.Dropped} left out";
            Say(said);
        }
        Edited();
    }

    /// <summary>A note on its way through Quantize: what it was, and
    /// what it is to be.</summary>
    private sealed class Quantized
    {
        public required Note Note;
        public Marks Marks;
        public Fraction Was, WasLength, Start, Length;
        public Pos At;
        public Fraction? Next;
        public double? WasSounded, Sounds, Over;
        public bool WasSlurred, Slurred;
        public double Late;
    }

    /// <summary>Plays notes a little off where they are written and
    /// unevenly struck: each is moved, in how it is played and not in
    /// how it is written, by up to so many milliseconds either way, and
    /// its velocity by up to so much either way, from what it was or from
    /// mezzo forte where nothing said. Doing it again draws afresh from
    /// where the notes are written, so it does not wander.</summary>
    public void Humanize(double milliseconds, int velocity)
    {
        var notes = new List<(int Bar, Note Note)>();
        foreach (var (bar, element) in Many())
        {
            var before = Score.Preceding(Track, bar, element);
            foreach (var note in element.Notes)
                // The second piece of a tie is not struck.
                if (before is not { } previous || !previous.Element.Notes.Any(n => n.Tied && n.Pitch == note.Pitch))
                    notes.Add((bar, note));
        }
        if (notes.Count == 0)
        {
            Say("Nothing to humanize");
            return;
        }
        _session.Remember("humanize");
        foreach (var (bar, note) in notes)
        {
            var beats = milliseconds / 1000 * Score.TempoAt(bar) / 60;
            note.Late = milliseconds <= 0 ? 0 : (Chance.NextDouble() * 2 - 1) * beats;
            if (velocity > 0)
                note.Velocity = Math.Clamp((note.Velocity > 0 ? note.Velocity : 80) + Chance.Next(-velocity, velocity + 1), 1, 127);
        }
        // Asked for in a dialog, which the timeline is read after: nothing more is said.
        Refresh();
        Edited();
    }

    /// <summary>How hard a note is struck where nothing has said: by its
    /// marks, as it is played.</summary>
    private static int VelocityOf(Element element, Note note) =>
        note.Velocity > 0 ? note.Velocity
        : (element.Marks & Marks.Marcato) != 0 ? 118 : (element.Marks & Marks.Accent) != 0 ? 104 : 80;

    /// <summary>Strikes notes harder or softer: the note just typed or
    /// under the cursor, the one note picked in a chord, or every note
    /// selected. A note that had no velocity of its own starts from what
    /// its marks give it. Several presses running are one step of undo.</summary>
    private void ChangeVelocity(int by)
    {
        var notes = new List<(Element Element, Note Note)>();
        if (_session.HasSelection)
        {
            foreach (var (bar, element) in _session.Selected().Where(s => !s.Element.IsRest))
                foreach (var note in element.Notes)
                    // A tied note is struck once, where it begins.
                    if (_session.TiedRun(bar, element, note.Pitch) is { Count: > 0 } run && run[0].Note == note)
                        notes.Add((element, note));
        }
        else if (Target() is var (bar, element, only))
        {
            foreach (var pitch in only is { } one ? new List<Pitch> { one } : element.Notes.Select(n => n.Pitch).ToList())
                if (_session.TiedRun(bar, element, pitch) is { Count: > 0 } run)
                    notes.Add(run[0]);
        }
        if (notes.Count == 0)
        {
            Say("No note here");
            return;
        }
        _session.RememberOnce("velocity");
        foreach (var (element, note) in notes)
            note.Velocity = Math.Clamp(VelocityOf(element, note) + by, 1, 127);
        Say($"velocity {notes[0].Note.Velocity}");
        Edited();
    }

    private void Remark(Pos pos, ClipNote note)
    {
        Remark(pos, note.Marks);
        if (Score.Lookup(Track, pos) is not At.On { Element: var landed })
            return;
        for (var i = 0; i < note.Pitches.Length; i++)
            if (landed.Notes.FirstOrDefault(n => n.Pitch == note.Pitches[i]) is { } kept)
                (kept.Velocity, kept.Late, kept.Release) = (note.Velocities[i], note.Lates[i], note.Releases[i]);
    }

    private void Remark(Pos pos, Marks marks)
    {
        if (marks != Marks.None && Score.Lookup(Track, pos) is At.On { Element: var landed })
            landed.Marks |= marks;
    }

    /// <summary>Puts a mark on the note, or takes it off: on a selection,
    /// on every note in it, off only when they all have it. A fermata
    /// goes on a rest too.</summary>
    private void ToggleMark(Marks mark)
    {
        var name = mark.ToString().ToLowerInvariant();
        var rests = mark == Marks.Fermata;
        List<Element> elements;
        var bars = new Dictionary<Element, int>();
        if (_session.HasSelection)
        {
            // The start of each note: a tied piece carries no mark of its own.
            var heads = _session.Selected()
                .Where(s => (rests || !s.Element.IsRest) && Score.Chain(Track, s.Bar, s.Element)[0].Element == s.Element)
                .ToList();
            elements = heads.Select(s => s.Element).ToList();
            foreach (var (bar, element) in heads)
                bars[element] = bar;
            if (elements.Count == 0)
            {
                Say("No notes selected");
                return;
            }
        }
        else
        {
            if (Target(rests) is not { } target)
            {
                Say("No note here");
                return;
            }
            var head = Score.Chain(Track, target.Bar, target.Element)[0];
            elements = new List<Element> { head.Element };
            bars[head.Element] = head.Bar;
        }
        var off = elements.All(e => (e.Marks & mark) != 0);
        _session.Remember(name);
        foreach (var element in elements)
        {
            element.Marks = off ? element.Marks & ~mark : element.Marks | mark;
            // A slur taken off a note that was played into the next: it
            // is let go as its marks have it, and no longer as it was played.
            if (off && mark == Marks.Slur)
                foreach (var note in element.Notes)
                {
                    var (endBar, end, _) = Score.Whole(Track, bars[element], element, note);
                    if (Score.Following(Track, endBar, end) is { } after && !after.Element.IsRest && note.Release >= 0)
                        note.Release = null;
                }
        }
        Refresh();
        var said = off ? $"{name} off" : name;
        Say(elements.Count == 1 ? said : $"{said}, {Count(elements)}");
        Edited();
    }

    /// <summary>Ties a note to the same note straight after it, or
    /// unties it. Where what comes after is another note, and with a
    /// selection, it is a slur: the note is held into the next.</summary>
    private void Tie()
    {
        if (_session.HasSelection)
        {
            ToggleMark(Marks.Slur);
            return;
        }
        if (Target() is not { } target)
        {
            Say("No note here");
            return;
        }
        var (bar, element, only) = target;
        var next = Score.Following(Track, bar, element);
        var shared = next is null
            ? new List<Note>()
            : element.Notes.Where(n => next.Value.Element.Has(n.Pitch) && (only is null || n.Pitch == only)).ToList();
        if (shared.Count == 0)
        {
            var end = Score.Chain(Track, bar, element)[^1];
            if (Score.Following(Track, end.Bar, end.Element) is { } after && !after.Element.IsRest)
                ToggleMark(Marks.Slur);
            else
                Say("No note after this one to tie or slur to");
            return;
        }
        _session.Remember("tie");
        var tie = !shared.All(n => n.Tied);
        foreach (var note in shared)
            note.Tied = tie;
        Refresh();
        Say(tie ? "tied" : "untied");
        Edited();
    }
}
