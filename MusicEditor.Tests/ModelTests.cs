using Lightspeed.MusicEditor;
using Xunit;

namespace MusicEditor.Tests;

/// <summary>The score's own rules, with no program round them: exact
/// time, what goes where, ties, spelling.</summary>
public sealed class ModelTests
{
    private static readonly Fraction Quarter = new(1, 4);
    private static readonly Fraction Half = new(1, 2);
    private static readonly Fraction Eighth = new(1, 8);

    private static Pitch P(string name)
    {
        var step = "CDEFGAB".IndexOf(name[0]);
        var alter = name.Contains('#') ? 1 : name.Contains('b') ? -1 : 0;
        return new Pitch(step, alter, name[^1] - '0');
    }

    private static string Lane(Score score, Track track) => string.Join(" | ", track.Measures.Select(m =>
        string.Join(" ", m.Select(e => $"{e.Offset}:{Words.Element(e, Names.American)}"))));

    [Fact]
    public void FractionsStayExact()
    {
        var third = new Fraction(1, 12) + new Fraction(1, 12) + new Fraction(1, 12);
        Assert.Equal(Quarter, third);
        Assert.Equal(new Fraction(-1, 2), new Fraction(2, -4));
        Assert.True(new Fraction(3, 8) < Half);
        Assert.Equal(1, new Fraction(7, 4).Floor);
    }

    [Theory]
    [InlineData(1, 4, "quarter")]
    [InlineData(3, 8, "dotted quarter")]
    [InlineData(7, 16, "double dotted quarter")]
    [InlineData(1, 1, "whole")]
    [InlineData(5, 16, "5 over 16")]
    public void DurationsAreNamed(int num, int den, string name) =>
        Assert.Equal(name, Words.Duration(new Fraction(num, den), Names.American));

    [Fact]
    public void BritishNamesAreTheOtherTable() =>
        Assert.Equal("dotted crotchet", Words.Duration(new Fraction(3, 8), Names.British));

    [Fact]
    public void RestsSplitWhereTheMetreDoes()
    {
        // From beat 2 of 4/4, two beats of silence are two quarter rests:
        // a half rest would hide beat 3.
        Assert.Equal(new[] { Quarter, Quarter }, Durations.SplitByMetre(Quarter, Half, new TimeSig(4, 4)));
        // From the start of the measure they are one half rest.
        Assert.Equal(new[] { Half }, Durations.SplitByMetre(Fraction.Zero, Half, new TimeSig(4, 4)));
        // In 6/8 a whole beat is a dotted quarter.
        Assert.Equal(new[] { new Fraction(3, 8) }, Durations.SplitByMetre(Fraction.Zero, new Fraction(3, 8), new TimeSig(6, 8)));
        // And what is left of a beat does not run into the next.
        Assert.Equal(new[] { Eighth, Eighth, new Fraction(3, 8) },
            Durations.SplitByMetre(Eighth, new Fraction(5, 8), new TimeSig(6, 8)));
    }

    [Fact]
    public void ANoteAcrossABarlineIsTiedPieces()
    {
        var score = Score.New();
        var track = score.Tracks[0];
        Assert.Null(score.Place(track, new Pos(0, new Fraction(3, 4)), Half, new[] { P("C4") }));
        Assert.Equal("3/4:C 4 quarter tied | 0:C 4 quarter", Lane(score, track));
        Assert.Equal(2, score.Bars.Count);
        var chain = score.Chain(track, 1, track.Measures[1][0]);
        Assert.Equal(2, chain.Count);
        Assert.Equal(Half, Score.Length(chain));
    }

    [Fact]
    public void ANoteTakesEmptySpaceAndRestsButNeverNotes()
    {
        var score = Score.New();
        var track = score.Tracks[0];
        Assert.Null(score.Place(track, new Pos(0, Fraction.Zero), Half, Array.Empty<Pitch>()));
        Assert.Null(score.Place(track, new Pos(0, Half), Quarter, new[] { P("G4") }));
        // A quarter onto the half rest leaves a quarter rest after it.
        Assert.Null(score.Place(track, new Pos(0, Fraction.Zero), Quarter, new[] { P("C4") }));
        Assert.Equal("0:C 4 quarter 1/4:quarter rest 1/2:G 4 quarter", Lane(score, track));
        // A half from beat 2 would run into the G.
        var before = Lane(score, track);
        Assert.Equal("No room: G 4 quarter is in the way",
            score.Place(track, new Pos(0, Quarter), Half, new[] { P("D4") }));
        Assert.Equal(before, Lane(score, track));
    }

    [Fact]
    public void RetimingPutsEverythingBackWhenItIsRefused()
    {
        var score = Score.New();
        var track = score.Tracks[0];
        score.Place(track, new Pos(0, Fraction.Zero), Quarter, new[] { P("C4") });
        score.Place(track, new Pos(0, Quarter), Quarter, new[] { P("D4") });
        var before = Lane(score, track);
        var chain = score.Chain(track, 0, track.Measures[0][0]);
        Assert.NotNull(score.Retime(track, chain, new Pos(0, Fraction.Zero), Half));
        Assert.Equal(before, Lane(score, track));
        Assert.Single(score.Bars);
    }

    [Fact]
    public void LengtheningToAnOddLengthTies()
    {
        var score = Score.New();
        var track = score.Tracks[0];
        score.Place(track, new Pos(0, Fraction.Zero), Quarter, new[] { P("C4") });
        var chain = score.Chain(track, 0, track.Measures[0][0]);
        Assert.Null(score.Retime(track, chain, new Pos(0, Fraction.Zero), new Fraction(5, 16)));
        Assert.Equal("0:C 4 quarter tied 1/4:C 4 16th", Lane(score, track));
    }

    [Fact]
    public void LookupSaysWhatIsAtATime()
    {
        var score = Score.New();
        var track = score.Tracks[0];
        score.Place(track, new Pos(0, Quarter), Quarter, new[] { P("C4") });
        Assert.Equal(new At.Gap(Fraction.Zero, Quarter), score.Lookup(track, new Pos(0, Fraction.Zero)));
        Assert.IsType<At.On>(score.Lookup(track, new Pos(0, Quarter)));
        Assert.IsType<At.Inside>(score.Lookup(track, new Pos(0, new Fraction(3, 8))));
        Assert.Equal(new At.Gap(Half, Fraction.One), score.Lookup(track, new Pos(0, new Fraction(3, 4))));
        Assert.IsType<At.PastEnd>(score.Lookup(track, new Pos(1, Fraction.Zero)));
        Assert.Equal(new[] { Fraction.Zero, Quarter, Half }, score.Stops(track, 0));
    }

    [Theory]
    // In G major, F sharp is in the key going up from F natural... and up from it is G.
    [InlineData("F#4", 1, 1, "G4")]
    // In F major, up from A is B flat, the key's own name.
    [InlineData("A4", 1, -1, "Bb4")]
    // Out of the key: a sharp going up, a flat going down.
    [InlineData("C4", 1, 0, "C#4")]
    [InlineData("D4", -1, 0, "Db4")]
    // Across the octave.
    [InlineData("B3", 1, 0, "C4")]
    [InlineData("C4", -1, 0, "B3")]
    // A natural when the sound has one, even in a key that sharpens it.
    [InlineData("E4", 1, 1, "F4")]
    public void ASemitoneIsSpelledByTheKey(string from, int direction, int fifths, string to) =>
        Assert.Equal(P(to), Spelling.Semitone(P(from), direction, fifths));

    [Fact]
    public void ADiatonicStepStaysInTheKey()
    {
        Assert.Equal(P("F#4"), Spelling.Diatonic(P("E4"), 1, 1));
        Assert.Equal(P("C5"), Spelling.Diatonic(P("B4"), 1, 0));
        Assert.Equal(P("Bb3"), Spelling.Diatonic(P("C4"), -1, -1));
    }

    [Fact]
    public void RespellingGivesTheOtherName()
    {
        Assert.Equal(P("Db4"), Spelling.Respell(P("C#4")));
        Assert.Equal(P("C#4"), Spelling.Respell(P("Db4")));
    }

    [Fact]
    public void ALetterIsTheNearestOneAndTheKeys()
    {
        // After a G, C is the fourth above, not the fifth below.
        Assert.Equal(P("C5"), Spelling.FromLetter(0, 0, P("G4")));
        Assert.Equal(P("B3"), Spelling.FromLetter(6, 0, P("C4")));
        // In D major an F is F sharp.
        Assert.Equal(P("F#4"), Spelling.FromLetter(3, 2, P("E4")));
    }

    [Fact]
    public void SpeechSaysTheLetterAAsEigh()
    {
        Assert.Equal("eigh sharp 3", Words.PitchName(P("A#3")));
        Assert.Equal("eigh flat major", Words.Key(new KeySig(-4, false)));
        Assert.Equal("E minor", Words.Key(new KeySig(1, true)));
    }

    [Fact]
    public void BeatsAreSaidPlainly()
    {
        var common = new TimeSig(4, 4);
        Assert.Equal("2 beats", Words.Beats(Half, common));
        Assert.Equal("half a beat", Words.Beats(Eighth, common));
        Assert.Equal("1 and a half beats", Words.Beats(new Fraction(3, 8), common));
        Assert.Equal("a quarter of a beat", Words.Beats(new Fraction(1, 16), common));
        Assert.Equal("beat 2 50%", Words.Beat(new Fraction(3, 8), common));
        Assert.Equal("bar 3 beat 1 0%", Words.Position(2, Fraction.Zero, common));
        Assert.Equal("2 beats", Words.Beats(new Fraction(6, 8), new TimeSig(6, 8)));
    }

    [Fact]
    public void PlaybackMergesTiesAndFollowsTheTempo()
    {
        var score = Score.New();
        var track = score.Tracks[0];
        score.Place(track, new Pos(0, new Fraction(3, 4)), Half, new[] { P("C4") });
        score.Place(track, new Pos(1, Quarter), Quarter, new[] { P("E4") });
        var notes = Playback.Perform(score).Notes;
        // In quarter notes: the tied C starts on beat 3 and is one note;
        // the E starts on beat 5.
        Assert.Equal(new[] { (3.0, 60f), (5.0, 64f) }, notes.Select(n => (n.Start, n.Pitch)));
        // It stops a little short of the E: a half note less 20 ms, which at 120 is a 25th of a beat.
        Assert.Equal(1.96, notes[0].Length, 6);
    }

    private static Score WithBarlines(int bars, params (int Bar, string Xml)[] barlines)
    {
        var score = Score.New();
        score.EnsureBars(bars);
        foreach (var (bar, xml) in barlines)
        {
            if (!score.Passengers.TryGetValue((0, bar), out var kept))
                score.Passengers[(0, bar)] = kept = new List<(Fraction, string)>();
            kept.Add((Fraction.Zero, xml));
        }
        return score;
    }

    [Fact]
    public void PlaybackTakesRepeatsAndTheirEndings()
    {
        // Measures 2 to 4 repeat; measure 4 is the first ending and
        // measure 5 the second.
        var score = WithBarlines(6,
            (3, "<barline location=\"left\"><ending number=\"1\" type=\"start\" /></barline>"),
            (3, "<barline location=\"right\"><ending number=\"1\" type=\"stop\" /></barline>"),
            (4, "<barline location=\"left\"><ending number=\"2\" type=\"start\" /></barline>"),
            (4, "<barline location=\"right\"><ending number=\"2\" type=\"discontinue\" /></barline>"));
        score.Bars[1].RepeatStart = true;
        score.Bars[3].RepeatEnd = 2;
        Assert.Equal(new[] { 0, 1, 2, 3, 1, 2, 4, 5 }, Playback.Route(score));
    }

    [Fact]
    public void ARepeatWithNoStartGoesBackToTheBeginning()
    {
        var score = WithBarlines(3);
        score.Bars[1].RepeatEnd = 2;
        Assert.Equal(new[] { 0, 1, 0, 1, 2 }, Playback.Route(score));
    }

    [Fact]
    public void TwoRepeatedSectionsInARowEachPlayTwice()
    {
        var score = WithBarlines(4);
        score.Bars[1].RepeatEnd = 2;
        score.Bars[2].RepeatStart = true;
        score.Bars[3].RepeatEnd = 2;
        Assert.Equal(new[] { 0, 1, 0, 1, 2, 3, 2, 3 }, Playback.Route(score));
    }

    [Fact]
    public void ARepeatedNoteIsPlayedEachTimeThrough()
    {
        var score = WithBarlines(2);
        score.Bars[0].RepeatEnd = 2;
        score.Place(score.Tracks[0], new Pos(0, Fraction.Zero), Quarter, new[] { P("C4") });
        score.Place(score.Tracks[0], new Pos(1, Fraction.Zero), Quarter, new[] { P("E4") });
        var notes = Playback.Perform(score).Notes;
        Assert.Equal(new[] { (0.0, 60f), (4.0, 60f), (8.0, 64f) }, notes.Select(n => (n.Start, n.Pitch)));
    }

    [Fact]
    public void ARepeatIsFoundFromAnyMeasureInIt()
    {
        var score = WithBarlines(6);
        score.AddRepeat(2, 4);
        Assert.Null(score.RepeatAt(1));
        Assert.Equal((2, 4), score.RepeatAt(2));
        Assert.Equal((2, 4), score.RepeatAt(4));
        Assert.Null(score.RepeatAt(5));
        // One with no start sign starts after the repeat before it.
        score.Bars[5].RepeatEnd = 2;
        Assert.Equal((5, 5), score.RepeatAt(5));
    }

    [Fact]
    public void ANewRepeatReplacesTheOnesItOverlaps()
    {
        var score = WithBarlines(6);
        score.AddRepeat(1, 2);
        score.AddRepeat(2, 4);
        Assert.Null(score.RepeatAt(1));
        Assert.Equal((2, 4), score.RepeatAt(3));
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 2, 3, 4, 5 }, Playback.Route(score));
    }

    [Fact]
    public void ExpandingARepeatWritesItOutInEveryTrack()
    {
        var score = WithBarlines(4);
        var second = new Track { Name = "Track 2", PartName = "Track 2", Part = 1 };
        score.Tracks.Add(second);
        score.EnsureBars(4);
        var track = score.Tracks[0];
        score.Place(track, new Pos(0, Fraction.Zero), Quarter, new[] { P("C4") });
        score.Place(track, new Pos(1, Fraction.Zero), Quarter, new[] { P("D4") });
        score.Place(track, new Pos(2, Fraction.Zero), Quarter, new[] { P("E4") });
        score.Place(track, new Pos(3, Fraction.Zero), Quarter, new[] { P("F4") });
        score.Place(second, new Pos(2, Half), Half, new[] { P("G3") });
        score.Bars[2].Tempo = 90;
        score.Bars[3].Key = new KeySig(2, false);
        score.AddRepeat(1, 2);
        var route = Playback.Route(score);
        var before = Playback.Perform(score);

        Assert.Null(score.ExpandRepeat(1, 2, out var added));
        Assert.Equal(2, added);
        Assert.Equal("0:C 4 quarter | 0:D 4 quarter | 0:E 4 quarter | 0:D 4 quarter | 0:E 4 quarter | 0:F 4 quarter",
            Lane(score, track));
        Assert.Equal(" |  | 1/2:G 3 half |  | 1/2:G 3 half | ", Lane(score, second));
        Assert.Null(score.RepeatAt(1));
        // The tempo goes back as the repeat did, and the key change is
        // still on the measure after.
        Assert.Equal(new double?[] { 120, null, 90, 120, 90, null }, score.Bars.Select(b => b.Tempo));
        Assert.Equal(new KeySig(2, false), score.Bars[5].Key);
        // It sounds exactly as it did.
        Assert.Equal(route.Count, score.Bars.Count);
        var after = Playback.Perform(score);
        Assert.Equal(before.Notes, after.Notes);
        Assert.Equal(before.Tempo, after.Tempo);
    }

    [Fact]
    public void ARepeatWithEndingsIsNotExpanded()
    {
        var score = WithBarlines(4, (2, "<barline location=\"left\"><ending number=\"1\" type=\"start\" /></barline>"));
        score.AddRepeat(1, 2);
        Assert.NotNull(score.ExpandRepeat(1, 2, out _));
        Assert.Equal((1, 2), score.RepeatAt(1));
        Assert.Equal(4, score.Bars.Count);
    }

    /// <summary>A transposing instrument's part is an interval from how
    /// it sounds, in letter names and semitones both, and is written in
    /// the key that sounds as the piece's (Rory, 10 December 2026).</summary>
    [Fact]
    public void APartIsTransposedByAnIntervalAndItsKeyWithIt()
    {
        // A major second up: D from C, G sharp from F sharp, C from B flat.
        Assert.Equal(new Pitch(1, 0, 4), new Pitch(0, 0, 4).Transposed(1, 2));
        Assert.Equal(new Pitch(4, 1, 4), new Pitch(3, 1, 4).Transposed(1, 2));
        Assert.Equal(new Pitch(0, 0, 5), new Pitch(6, -1, 4).Transposed(1, 2));
        // A major sixth down, over the octave; and back.
        Assert.Equal(new Pitch(2, -1, 3), new Pitch(0, 0, 4).Transposed(-5, -9));
        Assert.Equal(new Pitch(0, 0, 4), new Pitch(2, -1, 3).Transposed(5, 9));
        // What would be a triple sharp takes a plain name.
        Assert.Equal(new Pitch(6, 0, 4).Midi + 2, new Pitch(6, 2, 4).Transposed(1, 2).Midi - 2);
        Assert.InRange(new Pitch(6, 2, 4).Transposed(0, 1).Alter, -2, 2);

        var score = Score.New();
        score.Bars[0].Key = new KeySig(-1, false);
        var track = score.Tracks[0];
        score.Place(track, new Pos(0, Fraction.Zero), new Fraction(1, 4), new[] { new Pitch(3, 0, 4), new Pitch(6, -1, 4) });
        // F major for flute is G major for a clarinet in B flat, D major for an alto, C major for a horn in F.
        foreach (var (id, fifths) in new[] { ("wind.reed.clarinet.bflat", 1), ("wind.reed.saxophone.alto", 2), ("brass.french-horn", 0), ("pluck.guitar", -1) })
        {
            Appearances.Apply(score, 0, Appearances.Find(id)!);
            Assert.Equal(fifths, score.KeyFor(track, 0).Fifths);
            // Written where it must be to sound the F and B flat it did.
            Assert.Equal(new[] { 65, 70 }, track.Measures[0].Single(e => !e.IsRest).Notes.Select(n => n.Pitch.Midi + track.Chromatic));
        }
        // A guitar reads an octave above where it sounds, in the same key and by the same names.
        Assert.Equal(new[] { new Pitch(3, 0, 5), new Pitch(6, -1, 5) }, track.Measures[0].Single(e => !e.IsRest).Notes.Select(n => n.Pitch));
        // Past seven sharps the key takes its other name: F sharp major for a clarinet in B flat is A flat.
        score.Bars[0].Key = new KeySig(6, false);
        Appearances.Apply(score, 0, Appearances.Find("wind.reed.clarinet.bflat")!);
        Assert.Equal(-4, score.KeyFor(track, 0).Fifths);
        // Every appearance is found by its own name, and each transposition is one interval.
        Assert.Equal(Appearances.All.Count, Appearances.All.Select(a => a.Id).Distinct().Count());
        Assert.Equal(Appearances.All.Count, Appearances.All.Select(a => a.Name).Distinct().Count());
        Assert.All(Appearances.All, a => Assert.InRange(12 * a.Diatonic - 7 * a.Chromatic, -7, 7));
    }

    [Fact]
    public void AnEighthOfABeatTakesAn()
    {
        var time = new TimeSig(4, 4);
        Assert.Equal("an eighth of a beat", Words.Beats(new Fraction(1, 32), time));
        Assert.Equal("1 and an eighth beats", Words.Beats(new Fraction(9, 32), time));
        Assert.Equal("a quarter of a beat", Words.Beats(new Fraction(1, 16), time));
        Assert.Equal("3 eighths of a beat", Words.Beats(new Fraction(3, 32), time));
    }

    /// <summary>A chord is named from its notes: its root as it is
    /// spelled, its inversion from its bass, and a bass that is no note
    /// of it as a slash chord; a jazz player's words or a classical
    /// one's (Rory, 10 December 2026).</summary>
    [Fact]
    public void AChordIsNamedFromItsNotes()
    {
        static Pitch P(string name)
        {
            var step = "CDEFGAB".IndexOf(name[0]);
            var alter = name.Contains('#') ? 1 : name.Contains('b') ? -1 : 0;
            return new Pitch(step, alter, name[^1] - '0');
        }
        static string? Jazz(string notes, int fifths = 0) =>
            Chords.Name(notes.Split(' ').Select(P).ToList(), ChordNaming.Jazz, new KeySig(fifths, false, Paired: true));
        static string? Classical(string notes, int fifths = 0) =>
            Chords.Name(notes.Split(' ').Select(P).ToList(), ChordNaming.Classical, new KeySig(fifths, false, Paired: true));

        Assert.Equal("C major", Jazz("C4 E4 G4"));
        Assert.Equal("C major, inversion 1", Jazz("E3 G3 C4"));
        Assert.Equal("C major 7, inversion 2", Jazz("G3 B3 C4 E4"));
        Assert.Equal("C major 7, inversion 3", Jazz("B2 C4 E4 G4"));
        Assert.Equal("D minor 7", Jazz("D3 F3 A3 C4"));
        Assert.Equal("G 7", Jazz("G3 B3 D4 F4"));
        Assert.Equal("B minor 7 flat 5", Jazz("B3 D4 F4 A4"));
        Assert.Equal("F sharp diminished 7", Jazz("F#3 A3 C4 Eb4"));
        Assert.Equal("B flat major 7", Jazz("Bb2 D3 F3 A3"));
        // Spelled as it is written: the same keys, another name.
        Assert.Equal("C sharp major", Jazz("C#4 F4 G#4"));
        Assert.Equal("D flat major", Jazz("Db4 F4 Ab4"));
        // The same four notes are a sixth chord over one bass and a seventh over another.
        Assert.Equal("C 6", Jazz("C3 E3 G3 A3"));
        Assert.Equal("eigh minor 7", Jazz("A2 C3 E3 G3"));
        Assert.Equal("D minor 6", Jazz("D3 F3 A3 B3"));
        Assert.Equal("C sus 4", Jazz("C3 F3 G3"));
        Assert.Equal("F sus 2", Jazz("F3 G3 C4"));
        // A player's voicing, the fifth left out; and what is stacked above the seventh.
        Assert.Equal("C 7", Jazz("C3 E3 Bb3"));
        Assert.Equal("C 9", Jazz("C3 E3 Bb3 D4"));
        Assert.Equal("E 7 sharp 9", Jazz("E2 G#3 D4 G4"));
        Assert.Equal("C 6 9", Jazz("C3 E3 G3 A3 D4"));
        Assert.Equal("C 13", Jazz("C3 Bb3 E4 A4"));
        // A slash chord: the bass is no note of the chord above it.
        Assert.Equal("C major over D", Jazz("D2 C4 E4 G4"));
        Assert.Equal("G major over eigh", Jazz("A2 G3 B3 D4"));
        // The bass doubled higher up is still the bass.
        Assert.Equal("C major over D", Jazz("D2 C4 D4 E4 G4"));
        Assert.Equal("F major 7 over G", Jazz("G2 F3 A3 C4 E4"));
        // No chord that is known, and two notes are no chord.
        Assert.Null(Jazz("C4 C#4 D4"));
        Assert.Null(Jazz("C4 G4"));
        Assert.Null(Jazz("C3 C4 C5"));
        Assert.Null(Chords.Name(new[] { P("C4"), P("E4"), P("G4") }, ChordNaming.Notes, new KeySig(0, false)));

        Assert.Equal("C major, first inversion", Classical("E3 G3 C4"));
        Assert.Equal("G dominant seventh, third inversion", Classical("F3 G3 B3 D4"));
        Assert.Equal("B half diminished seventh", Classical("B3 D4 F4 A4"));
        // A classical player has no sixth chord: it is a seventh in inversion.
        Assert.Equal("eigh minor seventh, first inversion", Classical("C3 E3 G3 A3"));
        // Short: fewer syllables, the same chords.
        static string? Short(string notes, ChordNaming style) =>
            Chords.Name(notes.Split(' ').Select(P).ToList(), style, new KeySig(0, false, Paired: true));
        Assert.Equal("C maj 7 inv 2", Short("G3 B3 C4 E4", ChordNaming.JazzShort));
        Assert.Equal("B min 7 flat 5", Short("B3 D4 F4 A4", ChordNaming.JazzShort));
        Assert.Equal("F sharp dim 7", Short("F#3 A3 C4 Eb4", ChordNaming.JazzShort));
        Assert.Equal("C maj over D", Short("D2 C4 E4 G4", ChordNaming.JazzShort));
        Assert.Equal("G dom 7th inv 3", Short("F3 G3 B3 D4", ChordNaming.ClassicalShort));
        Assert.Equal("B half dim 7th", Short("B3 D4 F4 A4", ChordNaming.ClassicalShort));
        Assert.Equal("C maj inv 1", Short("E3 G3 C4", ChordNaming.ClassicalShort));
        Assert.Equal("C sus 4th", Short("C3 F3 G3", ChordNaming.ClassicalShort));
        // Rory's chord, in A minor: an E of some kind, altered, and not something on G sharp over E.
        var rorys = "E1 G#3 C4 D4 G4".Split(' ').Select(P).ToList();
        Assert.Equal("E 7 sharp 5 sharp 9", Chords.Name(rorys, ChordNaming.Jazz, new KeySig(0, true)));
        Assert.Equal("E 7 sharp 5 sharp 9", Chords.Name(rorys, ChordNaming.Jazz, new KeySig(0, false, Paired: true)));
        // The other ways of hearing it follow, for Respell's list; and the project's choice is the one said.
        var readings = Chords.Readings(rorys, ChordNaming.Jazz, new KeySig(0, true));
        Assert.Equal("E 7 sharp 5 sharp 9", readings[0].Name);
        var slash = readings.First(r => r.Name.EndsWith(" over E"));
        Assert.Equal(slash.Name, Chords.Name(rorys, ChordNaming.Jazz, new KeySig(0, true),
            new Dictionary<string, string> { [Chords.Signature(rorys)] = slash.Id }));
        // The key has its say: a dominant chord on the key's dominant, and the tonic, are likelier.
        Assert.True(Chords.Readings(rorys, ChordNaming.Jazz, new KeySig(0, true))[0].Score
            < Chords.Readings(rorys, ChordNaming.Jazz, new KeySig(-4, false))[0].Score);
        // And so has the spelling: G sharp, C, D sharp is a G sharp chord badly spelled before it is A flat.
        var black = "G#3 C4 D#4".Split(' ').Select(P).ToList();
        var ways = Chords.Readings(black, ChordNaming.Jazz, new KeySig(0, false));
        Assert.Equal(new[] { "G sharp major", "eigh flat major" }, ways.Take(2).Select(r => r.Name));
        // Read as A flat major it is spelled as one.
        Assert.Equal(new[] { P("Ab3"), P("C4"), P("Eb4") }, Chords.Spelled(black, ways[1]));
        Assert.Equal(new[] { P("G#3"), P("B#3"), P("D#4") }, Chords.Spelled(black, ways[0]));
        // The key breaks a tie between roots: an augmented triad over neither's bass.
        Assert.Equal("C augmented", Jazz("C4 E4 G#4"));
    }
}