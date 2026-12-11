using Lightspeed.MusicEditor;
using Srui;
using Xunit;

namespace MusicEditor.Tests;

/// <summary>The program as it is heard: every key is a step, and Expect
/// is exactly what that step spoke.</summary>
public sealed class MusicEditorTests
{
    private readonly RecordingEngine _midi = new();

    private ShellTestUi Start(string? argument = null)
    {
        var ui = new ShellTestUi(MusicEditorProgram.Create(_midi.For, asks: false));
        ui.Spawn(MusicEditorProgram.ProgramName, argument);
        return ui;
    }

    private static void Keys(ShellTestUi ui, params string[] combos)
    {
        foreach (var combo in combos)
            ui.Press(combo);
    }

    private static void HoldShift(ShellTestUi ui) => ui.Down(KeyCombo.Plain(Key.Shift));

    private static void ReleaseShift(ShellTestUi ui) => ui.Up(KeyCombo.Plain(Key.Shift));

    [Fact]
    public void ANewScoreOpensOnItsEmptyFirstMeasure()
    {
        using var ui = Start();
        ui.Expect("Untitled, Music Editor", "timeline bar 1, empty, 4 beats alt l");
    }

    [Fact]
    public void ALetterPutsTheNoteInSaysItAndMovesOn()
    {
        using var ui = Start();
        ui.Press("c");
        ui.Expect("C 4");
        ui.Press("d");
        ui.Expect("D 4");
        Assert.Equal(new[] { 60, 62 }, _midi.TakeNotesOn());
        ui.Press("left");
        ui.Expect("D 4 quarter");
        ui.Press("left");
        ui.Expect("C 4 quarter");
        ui.Press("left");
        ui.Expect("left, C 4 quarter");
        // The space after the last note is a stop: the piece carries on there.
        ui.Press("right");
        ui.Press("right");
        ui.Expect("empty, 2 beats");
        ui.Press("right");
        ui.Expect("double barline");
        ui.Press("left");
        ui.Expect("bar 1, empty, 2 beats");
        ui.Press("left");
        ui.Expect("D 4 quarter");
        // End is the way into the empty space after the last note.
        Keys(ui, "left");
        ui.Press("end");
        ui.Expect("empty, 2 beats");
    }

    [Fact]
    public void ALetterIsTheNearestOneToTheNoteBefore()
    {
        using var ui = Start();
        Keys(ui, "g", "c");
        // Up a fourth from G, not down a fifth.
        ui.Expect("C 5");
        ui.Press("b");
        ui.Expect("B 4");
    }

    [Fact]
    public void ShiftBuildsAChordAndANewHoldStartsTheNext()
    {
        using var ui = Start();
        HoldShift(ui);
        ui.Press("shift+e");
        ui.Expect("E 4");
        ui.Press("shift+g");
        ui.Expect("G 4");
        ReleaseShift(ui);
        // A new hold: past the first chord, then a chord of its own.
        HoldShift(ui);
        Keys(ui, "shift+b", "shift+d");
        ui.Expect("D 5");
        ReleaseShift(ui);
        ui.Press("left");
        ui.Expect("E 4, G 4 quarter");
        ui.Press("right");
        ui.Expect("B 4, D 5 quarter");
        // A plain letter goes past the chord it was on.
        ui.Press("left");
        HoldShift(ui);
        ui.Press("shift+c");
        ReleaseShift(ui);
        ui.Press("f");
        // It lands on the second chord, which is the same length: it joins.
        ui.Expect("F 5");
        ui.Press("left");
        ui.Expect("B 4, D 5, F 5 quarter");
        ui.Press("left");
        ui.Expect("E 4, G 4, C 5 quarter");
    }

    [Fact]
    public void ANumberWhileAChordIsPendingAppliesFromTheNextNote()
    {
        using var ui = Start();
        HoldShift(ui);
        Keys(ui, "shift+c", "2", "shift+e");
        ReleaseShift(ui);
        ui.Press("g");
        Keys(ui, "left", "left");
        ui.Expect("C 4, E 4 quarter");
        ui.Press("right");
        ui.Expect("G 4 half");
    }

    [Fact]
    public void UpAndDownWalkTheNotesOfAChord()
    {
        using var ui = Start();
        HoldShift(ui);
        Keys(ui, "shift+c", "shift+e", "shift+g");
        ReleaseShift(ui);
        ui.Press("up");
        ui.Expect("C 4");
        ui.Press("up");
        ui.Expect("E 4");
        Keys(ui, "up", "up");
        ui.Expect("top, G 4");
        // A nudge with one note picked moves that note alone.
        ui.Press("ctrl+shift+up");
        ui.Expect("G 5");
        Keys(ui, "right", "left");
        ui.Expect("C 4, E 4, G 5 quarter");
        // Delete takes the picked note; with none picked, the chord.
        Keys(ui, "down", "delete");
        ui.Expect("E 4");
        Keys(ui, "right", "left");
        ui.Expect("C 4, E 4 quarter");
        ui.Press("delete");
        ui.Expect("empty, 4 beats");
    }

    [Fact]
    public void TheNudgeActsOnTheNoteJustTyped()
    {
        using var ui = Start();
        ui.Press("c");
        ui.Press("ctrl+up");
        ui.Expect("C sharp 4");
        ui.Press("ctrl+shift+up");
        ui.Expect("C sharp 5");
        ui.Press("n");
        ui.Expect("D 5");
        ui.Press("shift+n");
        ui.Expect("D flat 5");
        ui.Press("r");
        ui.Expect("C sharp 5");
        ui.Press("alt+shift+n");
        ui.Expect("C sharp 4");
        // The cursor is still after the note: the next letter goes on.
        ui.Press("d");
        ui.Expect("D 4");
        Keys(ui, "left", "left");
        ui.Expect("C sharp 4 quarter");
    }

    [Fact]
    public void TheRingChoosesWhatControlUpAndDownChange()
    {
        using var ui = Start();
        ui.Press("e");
        ui.Press("ctrl+right");
        ui.Expect("diatonic step");
        ui.Press("ctrl+up");
        ui.Expect("F 4");
        ui.Press("ctrl+right");
        ui.Expect("duration");
        ui.Press("ctrl+up");
        ui.Expect("half");
        // Typing carries on after the longer note.
        ui.Press("g");
        ui.Press("left");
        ui.Expect("G 4 quarter");
        ui.Press("ctrl+left");
        ui.Expect("diatonic step");
        Keys(ui, "ctrl+left", "ctrl+left");
        ui.Expect("duration");
    }

    [Fact]
    public void ANoteGoesInBesideWhatIsThereAndNeverOverIt()
    {
        using var ui = Start();
        Keys(ui, "c", "left", "e");
        // The same length joins the chord.
        ui.Expect("E 4");
        Keys(ui, "left", "2");
        ui.Expect("half");
        ui.Press("g");
        ui.Expect("Can't put a half note on a quarter note. Delete it first, or add a voice for it.");
        ui.Press("left");
        ui.Expect("left, C 4, E 4 quarter");
        // A half before a quarter that is in its way.
        Keys(ui, "delete", "4", "right");
        ui.Press("left");
        Keys(ui, "ctrl+z");
        ui.Expect("Undid delete", "bar 1, C 4, E 4 quarter");
    }

    [Fact]
    public void RestsAreRealAndEmptySpaceIsNot()
    {
        using var ui = Start();
        ui.Press("0");
        ui.Expect("rest");
        ui.Press("c");
        Keys(ui, "left", "left");
        ui.Expect("quarter rest");
        // Deleting leaves empty space, not a rest.
        ui.Press("delete");
        ui.Expect("empty, 1 beat");
        // A note onto part of a rest leaves the rest shorter.
        Keys(ui, "ctrl+end", "2", "0", "left", "4", "d", "left");
        ui.Press("right");
        ui.Expect("quarter rest");
    }

    [Fact]
    public void TheGridStepsWithinItsTypeAndChangesType()
    {
        using var ui = Start();
        ui.Press("8");
        ui.Expect("eighth");
        ui.Press(".");
        ui.Expect("dotted eighth");
        ui.Press("=");
        ui.Expect("dotted quarter");
        ui.Press("-");
        ui.Expect("dotted eighth");
        ui.Press("shift+=");
        ui.Expect("eighth triplet");
        ui.Press("=");
        ui.Expect("quarter triplet");
        ui.Press("shift+=");
        ui.Expect("plain, quarter");
        ui.Press("shift+-");
        ui.Expect("quarter triplet");
        Keys(ui, "6");
        ui.Expect("16th");
        Keys(ui, "3");
        ui.Expect("32nd");
        Keys(ui, "9", "=");
        ui.Expect("Longest");
    }

    [Fact]
    public void TripletsAreTypedAndTheBeatComesOutWhole()
    {
        using var ui = Start();
        Keys(ui, "8", "shift+-", "c", "d", "e");
        ui.Press("4");
        ui.Expect("quarter");
        ui.Press("f");
        ui.Expect("F 4");
        ui.Press("ctrl+shift+j");
        ui.Expect("bar 1 beat 3 0%. C major, eigh minor, 4 4 time, tempo 120");
        Keys(ui, "ctrl+home");
        ui.Press("right");
        ui.Expect("D 4 eighth triplet");
        // A triplet moves and resizes as any note does.
        ui.Press("shift+4");
        ui.Expect("No room: E 4 eighth triplet is in the way");
    }

    [Fact]
    public void BackspaceAsksForAnyGridLength()
    {
        using var ui = Start();
        ui.Press("backspace");
        ui.Expect("edit selected 1/4");
        ui.Type("1 12");
        ui.Press("enter");
        ui.Expect("timeline bar 1, empty, 4 beats alt l");
        ui.Press("backspace");
        ui.Expect("edit selected 1/12");
        ui.Type("3/16");
        ui.Press("enter");
        ui.Expect("timeline bar 1, empty, 4 beats alt l");
        ui.Press("backspace");
        ui.Type("1/9");
        ui.Press("enter");
        ui.Expect("That length can't be written");
    }

    [Fact]
    public void TheRightHandShapesAChordWhileTheLeftBuildsIt()
    {
        using var ui = Start();
        HoldShift(ui);
        Keys(ui, "shift+c", "shift+e");
        ui.Press("shift+,");
        ui.Expect("E flat 4");
        ui.Press("shift+g");
        ui.Expect("G 4");
        ui.Press("shift+'");
        ui.Expect("G 5");
        ui.Press("shift+;");
        ui.Expect("G 4");
        ui.Press("shift+.");
        ui.Expect("G sharp 4");
        ReleaseShift(ui);
        Keys(ui, "right", "left");
        ui.Expect("C 4, E flat 4, G sharp 4 quarter");
    }

    [Fact]
    public void ALetterTheChordHasGoesInAtAnotherOctave()
    {
        using var ui = Start();
        HoldShift(ui);
        ui.Press("shift+c");
        ui.Expect("C 4");
        ui.Press("shift+c");
        ui.Expect("C 5");
        // The nearest C to the C just typed is itself; then up again.
        ui.Press("shift+c");
        ui.Expect("C 6");
        ReleaseShift(ui);
        Keys(ui, "right", "left");
        ui.Expect("C 4, C 5, C 6 quarter");
    }

    [Fact]
    public void ASelectionCountsEveryNoteOfItsChords()
    {
        using var ui = Start();
        HoldShift(ui);
        Keys(ui, "shift+c", "shift+e", "shift+g");
        ReleaseShift(ui);
        Keys(ui, "d", "0");
        ui.Press("ctrl+a");
        ui.Expect("4 notes in 2 chords, 1 rest selected");
        ui.Press("ctrl+c");
        ui.Expect("Copied 4 notes in 2 chords, 1 rest");
    }

    [Fact]
    public void MarksGoOnANoteAreReadAndTravelWithIt()
    {
        using var ui = Start();
        Keys(ui, "c", "d", "e");
        ui.Press("s");
        ui.Expect("staccato");
        ui.Press("w");
        ui.Expect("C 4 quarter");
        ui.Press("x");
        ui.Expect("accent");
        Keys(ui, "right", "left");
        ui.Expect("C 4 quarter, accent");
        Keys(ui, "right", "right");
        ui.Expect("E 4 quarter, staccato");
        // Moved and resized, the note keeps its mark.
        Keys(ui, "p", "shift+2", "left", "right");
        ui.Expect("E 4 quarter tied, staccato");
        ui.Press("ctrl+a");
        ui.Press("s");
        ui.Expect("staccato, 3 notes");
        ui.Press("s");
        ui.Expect("staccato off, 3 notes");
        // A rest takes a fermata and nothing else.
        Keys(ui, "ctrl+end", "0", "left");
        ui.Press("s");
        ui.Expect("No note here");
        ui.Press("shift+h");
        ui.Expect("fermata");
    }

    [Fact]
    public void LeftGoesIntoTheEmptySpaceBeforeTheFirstThing()
    {
        using var ui = Start();
        // A note in the second bar, with an empty bar before it.
        Keys(ui, "pagedown", "c", "left");
        ui.Spoken();
        ui.Press("left");
        ui.Expect("bar 1, empty, 4 beats");
        ui.Press("left");
        ui.Expect("left, bar 1, empty, 4 beats");
        ui.Press("right");
        ui.Expect("bar 2, C 4 quarter");
    }

    [Fact]
    public void AJumpLandsExactlyWhereItWasSent()
    {
        using var ui = Start();
        Keys(ui, "c", "2", "g");
        ui.Press("ctrl+j");
        ui.Expect("edit selected 1.4");
        ui.Type("1 2.5");
        ui.Press("enter");
        ui.Expect("timeline bar 1, inside G 3 half, half a beat in alt l");
        ui.Press("ctrl+shift+j");
        ui.Expect("bar 1 beat 2 50%. C major, eigh minor, 4 4 time, tempo 120");
        ui.Press("d");
        ui.Expect("Can\'t write inside G 3 half. Delete it first, or add a voice for it.");
        // Left from inside goes to its start.
        ui.Press("left");
        ui.Expect("G 3 half");
        // Into empty space: a note starts exactly there.
        Keys(ui, "ctrl+j");
        ui.Type("2 3");
        ui.Press("enter");
        ui.Expect("timeline bar 2, empty, 2 beats alt l");
        // Past the end of the piece, the empty bars up to the place are made.
        Keys(ui, "ctrl+j");
        ui.Type("6");
        ui.Press("enter");
        ui.Expect("timeline double barline alt l");
        ui.Press("ctrl+shift+j");
        ui.Expect("bar 6 beat 1 0%. C major, eigh minor, 4 4 time, tempo 120");
        ui.Press("left");
        ui.Expect("bar 1, empty, 1 beat and 4 bars");
        ui.Press("ctrl+z");
        // One step of undo takes the bars away again.
        ui.Expect("Undid jump", "bar 2, empty, 2 beats");
        Keys(ui, "ctrl+j");
        ui.Type("3 9");
        ui.Press("enter");
        // A beat the bar has not is still no place.
        ui.Expect("No such bar or beat");
    }

    [Fact]
    public void WhereAmISaysTheBarAndBeatAtTheEndOfThePieceToo()
    {
        using var ui = Start();
        // A whole note fills the one bar: the cursor is past it, at the double barline.
        Keys(ui, "1", "c");
        ui.Press("ctrl+shift+j");
        ui.Expect("bar 2 beat 1 0%. C major, eigh minor, 4 4 time, tempo 120");
        // Coming to it is still said as what it is.
        Keys(ui, "left");
        ui.Press("right");
        ui.Expect("double barline");
    }

    [Fact]
    public void AGapInABarThatHasNotesIsAStopHoweverShort()
    {
        using var ui = Start();
        // Three quarters and a sixteenth, then the second quarter and the sixteenth's neighbour go.
        Keys(ui, "c", "d", "e", "6", "f", "g", "ctrl+home", "right");
        ui.Expect("D 4 quarter");
        ui.Press("delete");
        Keys(ui, "ctrl+home");
        ui.Press("right");
        ui.Expect("empty, 1 beat");
        ui.Press("right");
        ui.Expect("E 4 quarter");
        ui.Press("right");
        ui.Expect("F 4 16th");
        ui.Press("delete");
        ui.Press("right");
        ui.Expect("G 4 16th");
        ui.Press("left");
        ui.Expect("empty, a quarter of a beat");
        ui.Press("left");
        ui.Expect("E 4 quarter");
        ui.Press("left");
        ui.Expect("empty, 1 beat");
        ui.Press("left");
        ui.Expect("C 4 quarter");
        // A note typed in the gap goes there.
        ui.Press("right");
        Keys(ui, "4");
        ui.Press("a");
        ui.Expect("eigh 3");
    }

    [Fact]
    public void AltWithLeftAndRightMoveTheCursorByTheGrid()
    {
        using var ui = Start();
        // A half note, then a sixteenth grid: the cursor goes into the note a sixteenth at a time.
        Keys(ui, "2", "c", "6", "ctrl+home");
        ui.Press("alt+right");
        ui.Expect("inside C 4 half, a quarter of a beat in");
        ui.Press("alt+right");
        ui.Expect("inside C 4 half, half a beat in");
        ui.Press("alt+left");
        ui.Expect("inside C 4 half, a quarter of a beat in");
        Keys(ui, "alt+left");
        ui.Press("alt+left");
        ui.Expect("left, C 4 half");
        // By a whole note it is a bar at a time, as far as the double barline.
        Keys(ui, "1");
        ui.Press("alt+right");
        ui.Expect("double barline");
        ui.Press("alt+right");
        ui.Expect("right, double barline");
    }

    [Fact]
    public void ABarWithNothingInItIsPassedOver()
    {
        using var ui = Start();
        Keys(ui, "1", "c", "c", "c", "ctrl+home", "right");
        ui.Press("delete");
        Keys(ui, "ctrl+home");
        ui.Press("right");
        ui.Expect("bar 3, C 4 whole");
        ui.Press("left");
        ui.Expect("bar 1, C 4 whole");
    }

    [Fact]
    public void PageKeysMoveAMeasureAndKeepTheBeat()
    {
        using var ui = Start();
        Keys(ui, "1", "c", "4", "d", "e");
        Keys(ui, "ctrl+home", "right");
        ui.Expect("bar 2, D 4 quarter");
        ui.Press("right");
        ui.Expect("E 4 quarter");
        ui.Press("pageup");
        ui.Expect("bar 1, inside C 4 whole, 1 beat in");
        ui.Press("pagedown");
        ui.Expect("bar 2, E 4 quarter");
        ui.Press("pagedown");
        ui.Expect("double barline");
        ui.Press("pagedown");
        ui.Expect("right, double barline");
    }

    [Fact]
    public void LengthenShortenAndNudgeMoveTheWholeNote()
    {
        using var ui = Start();
        Keys(ui, "c", "left");
        ui.Press("l");
        ui.Expect("half");
        ui.Press("shift+l");
        ui.Expect("quarter");
        ui.Press("p");
        ui.Expect("beat 2");
        ui.Press("shift+2");
        ui.Expect("half");
        // To the last beat, a half note crosses the barline, tied.
        Keys(ui, "p", "p");
        ui.Expect("beat 4");
        Keys(ui, "home", "right");
        ui.Expect("C 4 quarter tied");
        ui.Press("right");
        ui.Expect("bar 2, C 4 quarter");
        // Shortening the second piece shortens the note: one quarter.
        ui.Press("shift+l");
        ui.Expect("quarter");
        Keys(ui, "home", "right");
        ui.Expect("C 4 quarter");
        Keys(ui, "shift+p", "shift+p", "shift+p", "shift+p");
        ui.Expect("Start of the piece");
    }

    [Fact]
    public void SpacePlaysFromTheCursorInTime()
    {
        using var ui = Start();
        Keys(ui, "c", "d", "e", "ctrl+home");
        _midi.TakeNotesOn();
        ui.Press("space");
        ui.ExpectNoSpeech();
        Assert.Equal(new[] { 60 }, _midi.TakeNotesOn());
        ui.Wait(510);
        Assert.Equal(new[] { 62 }, _midi.TakeNotesOn());
        ui.Wait(500);
        Assert.Equal(new[] { 64 }, _midi.TakeNotesOn());
        // The cursor moved while it plays takes the playing with it: to the last beat, which
        // has nothing in it, and on to the end, where it stops. With nothing ahead Space says so.
        Keys(ui, "ctrl+end");
        ui.Wait(10);
        Assert.Contains("jump 3", _midi.Asked);
        ui.Wait(1000);
        ui.Press("space");
        ui.Expect("Nothing to play from here");
    }

    /// <summary>Playing from part way through a note strikes it there,
    /// and a move of the cursor while the piece plays is a jump of the
    /// playing: what is sounding and is still being played there sounds
    /// on, and what the new place is part way through is struck (Rory,
    /// 11 December 2026).</summary>
    [Fact]
    public void PlayingStartsPartWayThroughANoteAndFollowsTheCursor()
    {
        using var ui = Start();
        // A whole note, then four quarters in the second bar.
        Keys(ui, "1", "c", "4", "d", "e", "f", "g", "ctrl+home", "alt+right");
        ui.Wait(10);
        ui.Spoken();
        _midi.TakeNotesOn();
        ui.Press("space");
        Assert.Equal(new[] { 60 }, _midi.TakeNotesOn());
        // Further into the same note: it sounds on, and is not struck again.
        ui.Press("alt+right");
        ui.Wait(10);
        Assert.Contains("jump 2", _midi.Asked);
        Assert.Empty(_midi.TakeNotesOn());
        // To the same beat of the next bar: the note that starts there is struck. Then to the
        // bar's start, and the playing goes on from there.
        ui.Press("pagedown");
        ui.Wait(10);
        Assert.Contains("jump 6", _midi.Asked);
        Assert.Equal(new[] { 65 }, _midi.TakeNotesOn());
        ui.Press("home");
        ui.Wait(10);
        Assert.Equal(new[] { 62 }, _midi.TakeNotesOn());
        ui.Wait(510);
        Assert.Equal(new[] { 64 }, _midi.TakeNotesOn());
        // Back into the whole note: it is struck where the cursor is.
        ui.Press("pageup");
        ui.Wait(10);
        Assert.Equal(new[] { 60 }, _midi.TakeNotesOn());
        // A move to where the cursor is already is a jump too: the playing has gone on, and
        // comes back.
        ui.Wait(510);
        var before = _midi.Asked.Count(a => a == "jump 0");
        ui.Press("home");
        ui.Wait(10);
        Assert.Equal(before + 1, _midi.Asked.Count(a => a == "jump 0"));
        Assert.Equal(new[] { 60 }, _midi.TakeNotesOn());
        ui.Press("left");
        ui.Wait(10);
        Assert.Equal(before + 2, _midi.Asked.Count(a => a == "jump 0"));
        // The double barline is past the last bar, and nowhere to play from. A note typed there
        // moves the cursor and is no jump either: the playing stays where it is.
        var jumps = _midi.Asked.Count(a => a.StartsWith("jump"));
        ui.Press("ctrl+end");
        ui.Wait(10);
        ui.Press("a");
        ui.Wait(10);
        Assert.Equal(jumps, _midi.Asked.Count(a => a.StartsWith("jump")));
        Assert.True(_midi.Playing);
        ui.Press("space");
        Assert.False(_midi.Playing);
    }

    [Fact]
    public void TracksAreAListBesideTheTimeline()
    {
        using var ui = Start();
        Keys(ui, "c", "d");
        // A new track is named as it is made; Escape makes none.
        ui.Press("ctrl+t");
        Assert.StartsWith("Instrument list Keyboard, ", ui.Spoken().Single());
        ui.Press("escape");
        ui.Spoken();
        Keys(ui, "ctrl+t", "tab");
        ui.Type("Bass");
        ui.Spoken();
        ui.Press("enter");
        ui.Expect("timeline empty, 2 beats alt l");
        ui.Press("e");
        ui.Expect("E 4");
        ui.Press("tab");
        ui.Expect("Tracks list Bass alt t");
        ui.Press("up");
        ui.Expect("Track 1");
        // Back on the first track at the same time, which there is empty.
        ui.Press("tab");
        ui.Expect("timeline bar 1, empty, 1 beat alt l");
        // A voice is another lane of the same instrument.
        ui.Press("ctrl+shift+t");
        ui.Expect("edit selected Track 1, voice 2");
        ui.Press("enter");
        ui.Expect("timeline empty, 1 beat alt l");
    }

    [Fact]
    public void UndoPutsTheScoreAndTheCursorBack()
    {
        using var ui = Start();
        Keys(ui, "c", "d");
        ui.Press("ctrl+z");
        ui.Expect("Undid note", "bar 1, empty, 3 beats");
        ui.Press("ctrl+y");
        ui.Expect("Redid note", "bar 1, empty, 2 beats");
        Keys(ui, "ctrl+z", "ctrl+z");
        ui.Press("ctrl+z");
        ui.Expect("Nothing to undo");
    }

    [Fact]
    public void AFileOpensOnItsFirstNote()
    {
        var score = Score.New();
        score.Place(score.Tracks[0], new Pos(0, Fraction.Zero), new Fraction(1, 4),
            new[] { new Pitch(0, 0, 4), new Pitch(2, 0, 4) });
        var folder = Directory.CreateTempSubdirectory("musiceditor");
        try
        {
            var path = Path.Combine(folder.FullName, "tune.musicxml");
            File.WriteAllText(path, MusicXml.Write(score));
            using var ui = Start(path);
            ui.Expect("tune.musicxml, Music Editor", "timeline bar 1, C 4, E 4 quarter alt l");
            // A change stars the task; saving takes the star off.
            ui.Press("right");
            ui.Press("g");
            ui.Press("ctrl+s");
            ui.Expect("Saved tune.musicxml");
            Assert.Contains("<step>G</step>", File.ReadAllText(path));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void ShiftWithAMoveSelectsAndSaysWhatItTookIn()
    {
        using var ui = Start();
        Keys(ui, "c", "d", "e", "f", "ctrl+home");
        // What the cursor is on is selected, unsaid; a move takes in what it lands on.
        ui.Press("shift+right");
        ui.Expect("D 4 quarter selected");
        ui.Press("shift+right");
        ui.Expect("E 4 quarter selected");
        ui.Press("shift+left");
        ui.Expect("E 4 quarter unselected");
        ui.Press("shift+end");
        ui.Expect("2 notes selected");
        ui.Press("ctrl+a");
        ui.Expect("4 notes selected");
        // The other way round is the same.
        Keys(ui, "ctrl+home", "right", "right");
        ui.Press("shift+left");
        ui.Expect("D 4 quarter selected");
        ui.Press("shift+left");
        ui.Expect("C 4 quarter selected");
        ui.Press("ctrl+c");
        ui.Expect("Copied 3 notes");
        ui.Press("shift+right");
        ui.Expect("C 4 quarter unselected");
        ui.Press("ctrl+c");
        ui.Expect("Copied 2 notes");
    }

    [Fact]
    public void CopyCutAndPasteCarryNotesAsTheyAre()
    {
        using var ui = Start();
        Keys(ui, "c", "d", "e", "f", "ctrl+home", "shift+right");
        ui.Press("ctrl+c");
        ui.Expect("Copied 2 notes");
        Keys(ui, "ctrl+end");
        ui.Press("ctrl+v");
        ui.Expect("Pasted 2 notes");
        ui.Press("left");
        ui.Expect("bar 2, D 4 quarter");
        ui.Press("left");
        ui.Expect("C 4 quarter");
        // Cut leaves empty space where the notes were.
        Keys(ui, "ctrl+home");
        ui.Press("ctrl+x");
        ui.Expect("Cut 1 note");
        ui.Press("home");
        ui.Expect("empty, 1 beat");
        // Pasted onto a note of the same length, it joins the chord.
        Keys(ui, "right");
        ui.Press("ctrl+v");
        ui.Expect("Pasted 1 note");
        ui.Press("left");
        ui.Expect("C 4, D 4 quarter");
        // Onto a note of another length it does not go, and nothing changes.
        Keys(ui, "ctrl+end", "2", "g", "left");
        ui.Press("ctrl+v");
        ui.Expect("No room: G 4 half is in the way");
    }

    [Fact]
    public void ANoteMovedOntoAnotherOfItsLengthJoinsIt()
    {
        using var ui = Start();
        Keys(ui, "c", "d", "left");
        ui.Press("shift+p");
        ui.Expect("beat 1");
        ui.Press("left");
        ui.Expect("left, C 4, D 4 quarter");
        // A half note cannot share a start with them.
        Keys(ui, "end", "2", "e", "left", "4");
        ui.Press("shift+p");
        ui.Expect("No room: C 4, D 4 quarter is in the way");
    }

    [Fact]
    public void ASelectionIsTransposedMovedAndDeletedAsOne()
    {
        using var ui = Start();
        Keys(ui, "c", "d", "ctrl+home", "shift+right", "shift+right");
        ui.Press("ctrl+shift+up");
        ui.Expect("C 5, and 1 more");
        ui.Press("p");
        ui.Expect("beat 2");
        ui.Press("delete");
        ui.Expect("empty, 3 beats");
        Keys(ui, "ctrl+home");
        ui.Press("ctrl+shift+j");
        ui.Expect("bar 1 beat 1 0%. C major, eigh minor, 4 4 time, tempo 120");
        // With the measure empty, the next stop is the end of the piece.
        ui.Press("right");
        ui.Expect("double barline");
    }

    [Fact]
    public void WhereAmISaysThePlayheadWhileSomethingPlays()
    {
        using var ui = Start();
        Keys(ui, "c", "d", "e", "f", "g", "ctrl+home", "space");
        ui.Wait(1100);
        ui.Press("ctrl+shift+j");
        ui.Expect("bar 1 beat 3 20%, playing");
        ui.Wait(1000);
        ui.Press("ctrl+shift+j");
        ui.Expect("bar 2 beat 1 20%, playing");
        // Stopped, it is the cursor again, which has not moved.
        ui.Press("space");
        ui.Press("ctrl+shift+j");
        ui.Expect("bar 1 beat 1 0%. C major, eigh minor, 4 4 time, tempo 120");
    }

    [Fact]
    public void TheBarsSelectedBecomeARepeatWhichCanBeGoneBackThroughAndExpanded()
    {
        using var ui = Start();
        Keys(ui, "1", "c", "d", "e", "ctrl+home", "right");
        Keys(ui, "shift+pagedown", "shift+pagedown");
        ui.Press("ctrl+r");
        ui.Expect("Repeat, bars 2 to 3");
        ui.Press("left");
        ui.Expect("bar 3, repeat end, E 4 whole");
        ui.Press("shift+q");
        ui.Expect("bar 2, repeat start, D 4 whole");
        ui.Press("left");
        ui.Press("shift+q");
        ui.Expect("Not in a repeat");
        // It is heard twice.
        _midi.TakeNotesOn();
        Keys(ui, "ctrl+space");
        ui.Wait(12000);
        Assert.Equal(new[] { 60, 62, 64, 62, 64 }, _midi.TakeNotesOn());
        // Expanded, it is bars of its own and no repeat.
        Keys(ui, "right");
        ui.Press("ctrl+shift+r");
        ui.Expect("Expanded, 2 bars added");
        Keys(ui, "right");
        ui.Press("right");
        ui.Expect("bar 4, D 4 whole");
        ui.Press("shift+q");
        ui.Expect("Not in a repeat");
        ui.Press("ctrl+z");
        ui.Expect("Undid expand repeat", "bar 2, repeat start, D 4 whole");
    }
}
