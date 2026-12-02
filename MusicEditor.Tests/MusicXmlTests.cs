using Lightspeed.MusicEditor;
using Xunit;

namespace MusicEditor.Tests;

/// <summary>MusicXML in and out: our own files read back exactly, and a
/// file from another program keeps what we do not model.</summary>
public sealed class MusicXmlTests
{
    private static readonly Fraction Quarter = new(1, 4);

    private static string Shape(Score score) => string.Join("\n", score.Tracks.Select(t =>
        $"{t.Name} [{t.Part}/{t.Staff}/{t.Voice} {t.Clef} {t.Program}]: " + string.Join(" | ", t.Measures.Select(m =>
            string.Join(" ", m.Select(e => $"{e.Offset}:{Words.Element(e, Names.American)}"))))))
        + "\n" + string.Join(" | ", score.Bars.Select(b => $"{Words.Events(b)} {b.Length}"));

    private static Score Sample()
    {
        var score = Score.New();
        score.Title = "Sample";
        var track = score.Tracks[0];
        track.Program = 40;
        score.Place(track, new Pos(0, Fraction.Zero), Quarter, new[] { new Pitch(0, 0, 4), new Pitch(2, 0, 4) });
        // A gap on beat 2, then a typed rest, then a note tied over the barline.
        score.Place(track, new Pos(0, new Fraction(1, 2)), Quarter, Array.Empty<Pitch>());
        score.Place(track, new Pos(0, new Fraction(3, 4)), new Fraction(1, 2), new[] { new Pitch(3, 1, 4) });
        score.Bars[1].Key = new KeySig(1, true);
        score.Bars[1].Tempo = 96;
        var voice = new Track { Name = "Track 1, voice 2", PartName = "Track 1", Part = 0, Voice = 2, Program = 40 };
        score.Tracks.Add(voice);
        score.EnsureBars(score.Bars.Count);
        score.Place(voice, new Pos(0, Fraction.Zero), new Fraction(3, 8), new[] { new Pitch(4, 0, 3) });
        var bass = new Track { Name = "Bass", PartName = "Bass", Part = 1, Clef = Clef.Bass, Program = 32 };
        score.Tracks.Add(bass);
        score.EnsureBars(score.Bars.Count);
        score.Place(bass, new Pos(1, Fraction.Zero), Fraction.One, new[] { new Pitch(0, 0, 2) });
        return score;
    }

    [Fact]
    public void OurOwnFileReadsBackExactly()
    {
        var score = Sample();
        var read = MusicXml.Read(MusicXml.Write(score));
        Assert.Equal(Shape(score), Shape(read));
        Assert.Equal("Sample", read.Title);
    }

    [Fact]
    public void TupletsAreBracketedAndFilledOutInPrint()
    {
        var score = Score.New();
        var track = score.Tracks[0];
        var twelfth = new Fraction(1, 12);
        // A whole triplet on beat 1; on beat 2, only its first note.
        for (var i = 0; i < 4; i++)
            score.Place(track, new Pos(0, twelfth * i), twelfth, new[] { new Pitch(i, 0, 4) });
        // A quintuplet 16th on beat 4.
        score.Place(track, new Pos(0, new Fraction(3, 4)), new Fraction(1, 20), new[] { new Pitch(4, 0, 4) });
        var file = MusicXml.Write(score);
        Assert.Equal(Shape(score), Shape(MusicXml.Read(file)));
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(file, "<tuplet type=\"start\"").Count);
        var print = MusicXml.Read(MusicXml.Write(score, fillGaps: true));
        Assert.Equal("0:C 4 eighth triplet 1/12:D 4 eighth triplet 1/6:E 4 eighth triplet 1/4:F 4 eighth triplet "
            + "1/3:quarter triplet rest 1/2:quarter rest 3/4:G 4 16th, 5 in 4 4/5:quarter, 5 in 4 rest",
            string.Join(" ", print.Tracks[0].Measures[0].Select(e => $"{e.Offset}:{Words.Element(e, Names.American)}")));
    }

    [Fact]
    public void MarksAreWrittenAndReadBackAndPlayed()
    {
        var score = Score.New();
        var track = score.Tracks[0];
        for (var i = 0; i < 4; i++)
            score.Place(track, new Pos(0, Quarter * i), Quarter, new[] { new Pitch(i, 0, 4) });
        track.Measures[0][0].Marks = Marks.Staccato | Marks.Accent;
        track.Measures[0][1].Marks = Marks.Marcato | Marks.Fermata;
        track.Measures[0][2].Marks = Marks.Tenuto;
        var file = MusicXml.Write(score);
        Assert.Contains("<strong-accent />", file);
        Assert.Equal(Shape(score), Shape(MusicXml.Read(file)));
        Assert.Contains("0:C 4 quarter, staccato, accent 1/4:D 4 quarter, marcato, fermata", Shape(score));
        var events = Playback.Perform(score, new Pos(0, Fraction.Zero));
        var on = events.Where(e => (e.Status & 0xF0) == 0x90).ToList();
        var off = events.Where(e => (e.Status & 0xF0) == 0x80).ToList();
        Assert.Equal(new[] { 104, 118, 80, 80 }, on.Select(e => e.Data2));
        // At 120 a quarter is 500 ms: the staccato one stops at 250.
        Assert.Equal(250, off.First(e => e.Data1 == 60).Time, 3);
    }

    [Fact]
    public void EmptySpaceIsAForwardInAFileAndRestsInPrint()
    {
        var score = Sample();
        var file = MusicXml.Write(score);
        Assert.Contains("<forward>", file);
        var print = MusicXml.Write(score, fillGaps: true);
        // Read back, the first voice's measure adds up: the gap on beat
        // 2 is a quarter rest.
        var read = MusicXml.Read(print);
        var first = read.Tracks[0].Measures[0];
        Assert.Equal("0:C 4, E 4 quarter 1/4:quarter rest 1/2:quarter rest 3/4:F sharp 4 quarter tied",
            string.Join(" ", first.Select(e => $"{e.Offset}:{Words.Element(e, Names.American)}")));
        // The second voice's empty space stays empty.
        Assert.Single(read.Tracks[1].Measures[0]);
        // An empty measure of the first voice is a whole-measure rest.
        Assert.Contains("measure=\"yes\"", print);
    }

    private const string Foreign = """
        <?xml version="1.0" encoding="UTF-8"?>
        <score-partwise version="3.1">
          <part-list>
            <score-part id="P1"><part-name>Piano</part-name>
              <midi-instrument id="P1-I1"><midi-program>1</midi-program></midi-instrument></score-part>
          </part-list>
          <part id="P1">
            <measure number="0" implicit="yes">
              <attributes>
                <divisions>6</divisions>
                <key><fifths>-1</fifths></key>
                <time><beats>3</beats><beat-type>4</beat-type></time>
                <staves>2</staves>
                <clef number="1"><sign>G</sign><line>2</line></clef>
                <clef number="2"><sign>F</sign><line>4</line></clef>
                <transpose><chromatic>0</chromatic></transpose>
              </attributes>
              <direction><direction-type><dynamics><mf/></dynamics></direction-type></direction>
              <note><pitch><step>C</step><octave>5</octave></pitch><duration>6</duration><voice>1</voice><type>quarter</type><staff>1</staff></note>
            </measure>
            <measure number="1">
              <note><pitch><step>B</step><alter>-1</alter><octave>4</octave></pitch><duration>2</duration><voice>1</voice><type>eighth</type>
                <time-modification><actual-notes>3</actual-notes><normal-notes>2</normal-notes></time-modification><staff>1</staff></note>
              <note><pitch><step>A</step><octave>4</octave></pitch><duration>2</duration><voice>1</voice><type>eighth</type>
                <time-modification><actual-notes>3</actual-notes><normal-notes>2</normal-notes></time-modification><staff>1</staff></note>
              <note><pitch><step>G</step><octave>4</octave></pitch><duration>2</duration><voice>1</voice><type>eighth</type>
                <time-modification><actual-notes>3</actual-notes><normal-notes>2</normal-notes></time-modification><staff>1</staff></note>
              <note print-object="no"><rest/><duration>6</duration><voice>1</voice><staff>1</staff></note>
              <harmony><root><root-step>F</root-step></root><kind>major</kind></harmony>
              <note><rest/><duration>6</duration><voice>1</voice><type>quarter</type><staff>1</staff></note>
              <backup><duration>18</duration></backup>
              <note><pitch><step>F</step><octave>2</octave></pitch><duration>18</duration><voice>5</voice><type>half</type><dot/><staff>2</staff></note>
              <note><chord/><pitch><step>C</step><octave>3</octave></pitch><duration>18</duration><voice>5</voice><type>half</type><dot/><staff>2</staff></note>
              <barline location="right"><bar-style>light-heavy</bar-style></barline>
            </measure>
          </part>
        </score-partwise>
        """;

    [Fact]
    public void AForeignFileIsReadIntoLanes()
    {
        var score = MusicXml.Read(Foreign);
        Assert.Equal(
            "Piano, staff 1 [0/1/1 Treble 0]: 0:C 5 quarter | 0:B flat 4 eighth triplet 1/12:eigh 4 eighth triplet "
            + "1/6:G 4 eighth triplet 1/2:quarter rest\n"
            + "Piano, staff 2 [0/2/5 Bass 0]:  | 0:F 2, C 3 dotted half\n"
            + "F major, D minor, 3 4 time, tempo 120 1/4 |  ",
            Shape(score));
    }

    [Fact]
    public void WhatIsNotModelledRidesAlong()
    {
        var score = MusicXml.Read(Foreign);
        var written = MusicXml.Write(score);
        Assert.Contains("<dynamics><mf /></dynamics>", written.Replace("\r", "").Replace("\n", "").Replace("  ", ""));
        Assert.Contains("<root-step>F</root-step>", written);
        Assert.Contains("light-heavy", written);
        Assert.Contains("<transpose>", written);
        Assert.Contains("implicit=\"yes\"", written);
        // And it reads back as it was.
        Assert.Equal(Shape(score), Shape(MusicXml.Read(written)));
    }

    [Fact]
    public void ThePieceEndsOnADoubleBarlineThatIsNotKeptAsAPassenger()
    {
        var written = MusicXml.Write(Sample());
        Assert.Equal(2, written.Split("light-heavy").Length - 1);
        var read = MusicXml.Read(written);
        Assert.Empty(read.Passengers);
        Assert.Equal(written, MusicXml.Write(read));
    }

    [Fact]
    public void WhatIsNotAScoreSaysSo()
    {
        Assert.Throws<Unreadable>(() => MusicXml.Read("not xml at all"));
        Assert.Throws<Unreadable>(() => MusicXml.Read("<html/>"));
    }

    /// <summary>The whole way to print, on a machine with MuseScore: our
    /// file in, a PDF out. Returns at once on a machine without it.</summary>
    [Fact]
    public void MuseScorePrintsOurFile()
    {
        if (!File.Exists(MuseScore.UsualPlace))
            return;
        var output = Environment.GetEnvironmentVariable("MUSICEDITOR_PDF")
            ?? Path.Combine(Path.GetTempPath(), $"musiceditor-test-{Guid.NewGuid():N}.pdf");
        try
        {
            Assert.Null(MuseScore.Render("", MusicXml.Write(Sample(), fillGaps: true), output));
            Assert.True(new FileInfo(output).Length > 1000);
        }
        finally
        {
            if (Environment.GetEnvironmentVariable("MUSICEDITOR_PDF") is null)
                File.Delete(output);
        }
    }

    [Fact]
    public void RepeatsAreWrittenOnTheirBarlinesAndReadBack()
    {
        var score = Sample();
        score.EnsureBars(4);
        score.AddRepeat(1, 2);
        score.Bars[2].RepeatEnd = 3;
        var file = MusicXml.Write(score);
        Assert.Contains("<repeat direction=\"forward\" />", file);
        Assert.Contains("<repeat direction=\"backward\" times=\"3\" />", file);
        var read = MusicXml.Read(file);
        Assert.Equal(score.Bars.Select(b => (b.RepeatStart, b.RepeatEnd)), read.Bars.Select(b => (b.RepeatStart, b.RepeatEnd)));
        // The signs are the bars' now: no barline rides along for them.
        Assert.DoesNotContain(read.Passengers.Values.SelectMany(v => v), v => v.Xml.Contains("barline"));
        Assert.Equal(file, MusicXml.Write(read));
    }

    [Fact]
    public void AnEndingKeepsItsBarlineAndTheRepeatGoesBackOnIt()
    {
        var score = Score.New();
        score.EnsureBars(3);
        score.Passengers[(0, 1)] = new List<(Fraction, string)>
        {
            (Fraction.Zero, "<barline location=\"left\"><ending number=\"1\" type=\"start\" /></barline>"),
            (Fraction.One, "<barline location=\"right\"><bar-style>light-heavy</bar-style><ending number=\"1\" type=\"stop\" /></barline>"),
        };
        score.Bars[1].RepeatEnd = 2;
        var file = MusicXml.Write(score);
        Assert.Contains("<ending number=\"1\" type=\"stop\" /><repeat direction=\"backward\" /></barline>",
            file.Replace("\r", "").Replace("\n", "").Replace("  ", ""));
        var read = MusicXml.Read(file);
        Assert.Equal(2, read.Bars[1].RepeatEnd);
        Assert.Equal(file, MusicXml.Write(read));
        Assert.Equal(new[] { 0, 1, 0, 2 }, Playback.Route(read));
    }
}
