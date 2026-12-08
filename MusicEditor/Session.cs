namespace Lightspeed.MusicEditor;

/// <summary>One open score and where the user is in it: the track, the
/// place (a time, not an element), and the note of a chord picked with Up
/// and Down, if one is. Also the undo history, which is whole copies of
/// the score: a score is small, and a copy cannot be wrong.</summary>
public sealed class Session
{
    private readonly List<(Score Score, int Track, Pos Pos, string What, object? With, bool Aside)> _undo = new();
    private readonly List<(Score Score, int Track, Pos Pos, string What, object? With, bool Aside)> _redo = new();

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

    public Score Score { get; private set; } = Score.New();
    public int TrackIndex;
    public Pos Pos;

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
    /// in the selection, in order.</summary>
    public List<(int Bar, Element Element)> Selected()
    {
        var found = new List<(int, Element)>();
        if (!HasSelection)
            return found;
        var (start, end) = Range;
        var barStart = Fraction.Zero;
        for (var bar = 0; bar < Score.Bars.Count && barStart < end; bar++)
        {
            foreach (var element in Track.Measures[bar])
                if (barStart + element.Offset >= start && barStart + element.Offset < end)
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
        entry.Score.Names = Score.Names;
        Score = entry.Score;
        TrackIndex = Math.Clamp(entry.Track, 0, Score.Tracks.Count - 1);
        Pos = entry.Pos;
        PutBack?.Invoke(entry.With);
    }

    /// <summary>Moves with every change, so "is it saved" is a comparison.</summary>
    public long Version { get; private set; }

    public Track Track => Score.Tracks[Math.Clamp(TrackIndex, 0, Score.Tracks.Count - 1)];

    public Names Names
    {
        get => Score.Names;
        set => Score.Names = value;
    }

    public void Load(Score score)
    {
        score.Names = Score.Names;
        Score = score;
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
        _undo.Add((Score.Clone(), TrackIndex, Pos, what, Keep?.Invoke(), aside));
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

    private string? Swap(List<(Score Score, int Track, Pos Pos, string What, object? With, bool Aside)> from,
        List<(Score Score, int Track, Pos Pos, string What, object? With, bool Aside)> to)
    {
        if (from.Count == 0)
            return null;
        var entry = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add((Score, TrackIndex, Pos, entry.What, Keep?.Invoke(), entry.Aside));
        LastAside = entry.Aside;
        entry.Score.Names = Score.Names;
        Score = entry.Score;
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
                        return $"{Words.PitchName(pitch)} is already there";
                    foreach (var (_, piece) in chain)
                    {
                        piece.Notes.Add(new Note { Pitch = pitch, Tied = piece.Notes.All(n => n.Tied) });
                        piece.Sort();
                    }
                    return null;
                }
            case At.Inside { Element: { IsRest: false } inside }:
                return $"Inside {Words.Element(inside, Names)}. Delete it first, or add a voice for it.";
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
