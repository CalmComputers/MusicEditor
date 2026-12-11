namespace Lightspeed.MusicEditor;

/// <summary>One open score and where the user is in it: the track, the
/// place (a time, not an element), and the note of a chord picked with Up
/// and Down, if one is. Also the undo history, which is whole copies of
/// the score: a score is small, and a copy cannot be wrong.</summary>
public sealed class Session
{
    private readonly List<(Score Score, int Track, Pos Pos, string What, object? With, bool Aside, int? Scope)> _undo = new();
    private readonly List<(Score Score, int Track, Pos Pos, string What, object? With, bool Aside, int? Scope)> _redo = new();

    /// <summary>Whether the step last undone or redone changed only what
    /// is kept beside the score, the mix, and nothing in the score: then
    /// nothing under the cursor is different, and nothing is read again.</summary>
    public bool LastAside { get; private set; }

    /// <summary>What is kept with each copy of the score and put back
    /// with it: the mix, which is not part of the score but is undone
    /// with it. <see cref="Keep"/> gives it as it is now, and
    /// <see cref="PutBack"/> is handed one that was kept, after the
    /// score it was kept with is the score again.</summary>
    public Func<object?>? Keep { get; set; }
    public Action<object?>? PutBack { get; set; }

    /// <summary>The whole piece, with its sections.</summary>
    public Score Root { get; private set; } = Score.New();

    /// <summary>The section whose timeline the user is in, by its id;
    /// null is the piece's own.</summary>
    public int? Scope { get; private set; }

    public Section? Section => Scope is { } id ? Root.Find(id) : null;

    /// <summary>The timeline the user is in: the piece's, or a
    /// section's. Every edit is to this one.</summary>
    public Score Score => Section?.Body ?? Root;

    // Where Enter on a section was pressed, to go back to with Escape,
    // and for each section the place it was last put or gone into.
    private readonly List<(int? Scope, int Track, Pos Pos)> _came = new();
    private readonly Dictionary<int, (int? Scope, int Bar)> _touched = new();

    /// <summary>The tracks of every timeline made those of this one,
    /// and every section's place as long as the section now is. Called
    /// after a change, and before the user goes to another timeline.</summary>
    public void Settle()
    {
        if (Scope is not null && Section is null)
            Scope = null;
        Root.Mirror(Score);
        Root.Reflow();
        TrackIndex = Math.Clamp(TrackIndex, 0, Score.Tracks.Count - 1);
        if (Pos.Bar > Score.Bars.Count && !Beyond)
            Pos = new Pos(Score.Bars.Count, Fraction.Zero);
    }

    /// <summary>Whether the cursor may be past the double barline, as it
    /// may in the audio editor: audio runs on past the last bar, and a
    /// place there is a place of the audio with no bars made for it.</summary>
    public bool Beyond { get; set; }

    /// <summary>A section was put in or gone into at a bar of the
    /// timeline the user is in: the place Escape goes back to from it.</summary>
    public void Touch(int section, int bar) => _touched[section] = (Scope, bar);

    private void GoTo(int? scope, int track, Pos pos)
    {
        Settle();
        Scope = scope is { } id && Root.Find(id) is not null ? scope : null;
        TrackIndex = Math.Clamp(track, 0, Score.Tracks.Count - 1);
        Pos = pos.Bar <= Score.Bars.Count ? pos : new Pos(0, Fraction.Zero);
        ChordNote = -1;
        Anchor = null;
        View++;
    }

    /// <summary>Moves when the user goes to another timeline: what is
    /// heard is then another, though nothing has changed to save.</summary>
    public long View { get; private set; }

    /// <summary>Into a section's timeline, at its start.
    /// <paramref name="from"/> is the bar of the section in this
    /// timeline that Enter was pressed on, which Escape comes back to;
    /// null where it was chosen from the list.</summary>
    public void EnterSection(int section, int? from)
    {
        if (from is { } bar)
        {
            _came.Add((Scope, TrackIndex, Pos));
            Touch(section, bar);
        }
        else
            _came.Clear();
        GoTo(section, TrackIndex, new Pos(0, Fraction.Zero));
    }

    /// <summary>The piece's own timeline, as chosen from the list.</summary>
    public void EnterPiece()
    {
        _came.Clear();
        GoTo(null, TrackIndex, new Pos(0, Fraction.Zero));
    }

    /// <summary>Out of the section the user is in: back to where Enter
    /// was pressed, or else to where the section was last put or gone
    /// into in the piece, or else to one of its places there, or else to
    /// the piece's start. False in the piece's own timeline.</summary>
    public bool LeaveSection()
    {
        if (Scope is not { } left)
            return false;
        if (_came.Count > 0)
        {
            var (scope, track, pos) = _came[^1];
            _came.RemoveAt(_came.Count - 1);
            GoTo(scope, track, pos);
            return true;
        }
        Settle();
        int? scopeTo = null;
        var bar = Root.Instances.FirstOrDefault(i => i.Section == left)?.Bar ?? 0;
        if (_touched.TryGetValue(left, out var touched) && (touched.Scope is null ? Root : Root.Find(touched.Scope.Value)?.Body)
            is { } host && host.Instances.Any(i => i.Section == left && i.Bar == touched.Bar))
            (scopeTo, bar) = touched;
        GoTo(scopeTo, TrackIndex, new Pos(bar, Fraction.Zero));
        return true;
    }
    public int TrackIndex;
    public Pos Pos
    {
        get => _pos;
        set
        {
            _pos = value;
            Moves++;
        }
    }
    private Pos _pos;

    /// <summary>How many times the cursor has been put somewhere, the
    /// place it was at already included: a move asked for that goes
    /// nowhere, as Home at the start of a bar, is still a move, and the
    /// playing goes there (Rory, 11 December 2026).</summary>
    public long Moves { get; private set; }

    /// <summary>The cursor was moved to where it is.</summary>
    public void Moved() => Moves++;

    /// <summary>The note picked in the chord under the cursor, counted
    /// from the lowest; -1 is the whole chord.</summary>
    public int ChordNote = -1;

    /// <summary>Where a selection was started; the selection is from here
    /// to the cursor, whichever way round. Null is no selection.</summary>
    public Pos? Anchor;

    public bool HasSelection => Anchor is { } anchor && anchor != Pos;

    /// <summary>The selection as times from the start of the piece.</summary>
    public (Fraction Start, Fraction End) Range
    {
        get
        {
            var a = Score.Absolute(Anchor ?? Pos);
            var b = Score.Absolute(Pos);
            return a <= b ? (a, b) : (b, a);
        }
    }

    /// <summary>What is selected: every element of the track that starts
    /// in the selection, in order, the one at each end of it too (Rory,
    /// 12 December 2026: what the cursor is on is selected, and a move
    /// with Shift takes in what it lands on).</summary>
    public List<(int Bar, Element Element)> Selected() =>
        HasSelection ? Spanning() : new List<(int, Element)>();

    /// <summary>The elements that start from where a selection was
    /// begun to the cursor, both ends taken in; with none begun, what
    /// starts at the cursor.</summary>
    public List<(int Bar, Element Element)> Spanning()
    {
        var found = new List<(int, Element)>();
        var (start, end) = Range;
        var barStart = Fraction.Zero;
        for (var bar = 0; bar < Score.Bars.Count && barStart <= end; bar++)
        {
            foreach (var element in Track.Measures[bar])
                if (barStart + element.Offset >= start && barStart + element.Offset <= end)
                    found.Add((bar, element));
            barStart += Score.BarLength(bar);
        }
        return found;
    }

    /// <summary>Puts the score back as the last <see cref="Remember"/>
    /// kept it: for a change that was refused part way through.</summary>
    public void Revert()
    {
        if (_undo.Count == 0)
            return;
        var entry = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        entry.Score.Names = Root.Names;
        Root = entry.Score;
        Scope = entry.Scope is { } id && Root.Find(id) is not null ? entry.Scope : null;
        TrackIndex = Math.Clamp(entry.Track, 0, Score.Tracks.Count - 1);
        Pos = entry.Pos;
        PutBack?.Invoke(entry.With);
    }

    /// <summary>Moves with every change, so "is it saved" is a comparison.</summary>
    public long Version { get; private set; }

    public Track Track => Score.Tracks[Math.Clamp(TrackIndex, 0, Score.Tracks.Count - 1)];

    /// <summary>What is said of the notes at a place: a setting.</summary>
    public ChordNaming Chords;

    public Names Names
    {
        get => Root.Names;
        set
        {
            Root.Names = value;
            foreach (var section in Root.Sections)
                section.Body.Names = value;
        }
    }

    public void Load(Score score)
    {
        score.Names = Root.Names;
        Root = score;
        Scope = null;
        _came.Clear();
        _touched.Clear();
        TrackIndex = 0;
        Pos = new Pos(0, Fraction.Zero);
        ChordNote = -1;
        Anchor = null;
        _undo.Clear();
        _redo.Clear();
        Version++;
    }

    /// <summary>Call before a change: keeps the score as it is, to go
    /// back to.</summary>
    /// <param name="aside">The change is to the mix alone.</param>
    public void Remember(string what, bool aside = false)
    {
        _undo.Add((Root.Clone(), TrackIndex, Pos, what, Keep?.Invoke(), aside, Scope));
        if (_undo.Count > 200)
            _undo.RemoveAt(0);
        _redo.Clear();
        Version++;
    }

    /// <summary>As <see cref="Remember"/>, but a change of the same name
    /// as the last one kept is part of it: a fader moved ten steps is
    /// one thing to undo, back to where it was before the first.</summary>
    public void RememberOnce(string what, bool aside = false)
    {
        if (_undo.Count > 0 && _undo[^1].What == what)
        {
            _redo.Clear();
            Version++;
            return;
        }
        Remember(what, aside);
    }

    /// <summary>Takes back the last <see cref="Remember"/>: for a change
    /// that was refused after all.</summary>
    public void Forget()
    {
        if (_undo.Count > 0)
            _undo.RemoveAt(_undo.Count - 1);
    }

    public string? Undo() => Swap(_undo, _redo);

    public string? Redo() => Swap(_redo, _undo);

    private string? Swap(List<(Score Score, int Track, Pos Pos, string What, object? With, bool Aside, int? Scope)> from,
        List<(Score Score, int Track, Pos Pos, string What, object? With, bool Aside, int? Scope)> to)
    {
        if (from.Count == 0)
            return null;
        var entry = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add((Root, TrackIndex, Pos, entry.What, Keep?.Invoke(), entry.Aside, Scope));
        LastAside = entry.Aside;
        entry.Score.Names = Root.Names;
        Root = entry.Score;
        Scope = entry.Scope is { } id && Root.Find(id) is not null ? entry.Scope : null;
        TrackIndex = Math.Clamp(entry.Track, 0, Score.Tracks.Count - 1);
        Pos = entry.Pos;
        ChordNote = -1;
        Anchor = null;
        Version++;
        PutBack?.Invoke(entry.With);
        return entry.What;
    }

    public At Here => Score.Lookup(Track, Pos);

    /// <summary>The place a length after another, in whatever measure
    /// that falls.</summary>
    public Pos After(Pos pos, Fraction length) => Score.Locate(Score.Absolute(pos) + length);

    /// <summary>Puts a note in beside what is there. Onto a chord of the
    /// same length it joins the chord; onto anything else that is notes
    /// it is refused, with what to do instead.</summary>
    public string? InsertNote(Pos pos, Fraction duration, Pitch pitch)
    {
        var track = Track;
        switch (Score.Lookup(track, pos))
        {
            case At.On { Element: { IsRest: false } element }:
                {
                    var chain = Score.Chain(track, pos.Bar, element);
                    var length = Score.Length(chain);
                    if (chain[0].Element != element || length != duration)
                        return $"Can't put a {Words.Duration(duration, Names)} note on a "
                            + $"{Words.Duration(element.Written, Names)} note. Delete it first, or add a voice for it.";
                    if (element.Has(pitch))
                        return track.Unpitched ? "A note is already there" : $"{Words.PitchName(pitch)} is already there";
                    foreach (var (_, piece) in chain)
                    {
                        piece.Notes.Add(new Note { Pitch = pitch, Tied = piece.Notes.All(n => n.Tied) });
                        piece.Sort();
                    }
                    return null;
                }
            case At.Inside { Element: { IsRest: false } inside }:
                return $"Can't write inside {Words.Element(inside, Names, track.Unpitched)}. Delete it first, or add a voice for it.";
            default:
                {
                    var refusal = Score.Place(track, pos, duration, new[] { pitch });
                    return refusal is null ? null : refusal + ". Delete it first, or add a voice for it.";
                }
        }
    }

    /// <summary>Takes an element out, leaving empty space, and unties
    /// what was tied to it.</summary>
    public void RemoveElement(int bar, Element element)
    {
        var track = Track;
        if (Score.Preceding(track, bar, element) is { } before)
            foreach (var note in before.Element.Notes)
                if (element.Has(note.Pitch))
                    note.Tied = false;
        track.Measures[bar].Remove(element);
    }

    /// <summary>The notes that are one written pitch held across ties:
    /// this one, what is tied into it, and what it is tied on to.</summary>
    public List<(Element Element, Note Note)> TiedRun(int bar, Element element, Pitch pitch)
    {
        var track = Track;
        var run = new List<(Element, Note)>();
        var note = element.Notes.FirstOrDefault(n => n.Pitch == pitch);
        if (note is null)
            return run;
        run.Add((element, note));
        var (b, e) = (bar, element);
        while (Score.Preceding(track, b, e) is { } previous
            && previous.Element.Notes.FirstOrDefault(n => n.Pitch == pitch && n.Tied) is { } into)
        {
            run.Insert(0, (previous.Element, into));
            (b, e) = previous;
        }
        (b, e) = (bar, element);
        var current = note;
        while (current.Tied && Score.Following(track, b, e) is { } next
            && next.Element.Notes.FirstOrDefault(n => n.Pitch == pitch) is { } onto)
        {
            run.Add((next.Element, onto));
            current = onto;
            (b, e) = next;
        }
        return run;
    }
}
