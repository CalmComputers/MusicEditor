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
        var notes = Playback.Perform(score, new Pos(0, Fraction.Zero)).Where(e => (e.Status & 0xF0) == 0x90).ToList();
        // At 120 a quarter is half a second: the tied C starts at 1.5 s
        // and is one note; the E starts at 2.5 s.
        Assert.Equal(new[] { (1500.0, 60), (2500.0, 64) }, notes.Select(n => (n.Time, n.Data1)));
        var off = Playback.Perform(score, new Pos(0, Fraction.Zero)).First(e => (e.Status & 0xF0) == 0x80);
        Assert.InRange(off.Time, 2400, 2500);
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
        var notes = Playback.Perform(score, new Pos(0, Fraction.Zero)).Where(e => (e.Status & 0xF0) == 0x90).ToList();
        Assert.Equal(new[] { (0.0, 60), (2000.0, 60), (4000.0, 64) }, notes.Select(n => (n.Time, n.Data1)));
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
        var before = Playback.Perform(score, new Pos(0, Fraction.Zero));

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
        Assert.Equal(before, Playback.Perform(score, new Pos(0, Fraction.Zero)));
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
}