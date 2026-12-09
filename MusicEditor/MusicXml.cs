using System.Globalization;
using System.IO.Compression;
using System.Xml;
using System.Xml.Linq;

namespace Lightspeed.MusicEditor;

/// <summary>A file that could not be read as a score, with why, in words
/// fit to be spoken.</summary>
public sealed class Unreadable : Exception
{
    public Unreadable(string message) : base(message)
    {
    }
}

/// <summary>MusicXML, the partwise form, in and out. It is the file
/// format and never the model: positions that the format leaves implicit
/// (a running cursor, backup and forward) are made exact on the way in
/// and worked out again on the way out.
///
/// Tracks that share a part are written as one part, each track after the
/// first reached by a backup to the start of the measure. Empty space is
/// a forward element, which is how the format says "nothing here", so a
/// saved file reads back exactly; for print (<c>fillGaps</c>) the first
/// voice of each staff has its empty space written as rests, split by the
/// metre, because print needs a measure to add up.
///
/// What this program does not model - dynamics, text, chord symbols,
/// barlines but for their repeat signs, layout - rides along as passengers: kept as XML by part,
/// measure, and offset, and written back where it was.</summary>
public static class MusicXml
{
    private static readonly string[] TypeNames =
        { "breve", "whole", "half", "quarter", "eighth", "16th", "32nd", "64th", "128th" };

    private static readonly string[] StepNames = { "C", "D", "E", "F", "G", "A", "B" };

    // -- Writing --

    public static string Write(Score score, bool fillGaps = false)
    {
        var divisions = Divisions(score);
        long Units(Fraction length) => (length * 4 * divisions).Num;

        var parts = score.Tracks.GroupBy(t => t.Part).ToList();
        var root = new XElement("score-partwise", new XAttribute("version", "4.0"));
        if (score.Title.Length > 0)
            root.Add(new XElement("work", new XElement("work-title", score.Title)));
        var identification = new XElement("identification",
            new XElement("encoding", new XElement("software", "Lightspeed Music Editor")));
        // How the project reads its chords: the format's place for what is a program's own.
        if (score.ChordNames.Count > 0)
            identification.Add(new XElement("miscellaneous", new XElement("miscellaneous-field",
                new XAttribute("name", "chord-names"),
                string.Join(";", score.ChordNames.OrderBy(c => c.Key).Select(c => $"{c.Key}={c.Value}")))));
        root.Add(identification);
        var list = new XElement("part-list");
        root.Add(list);
        for (var p = 0; p < parts.Count; p++)
        {
            var first = parts[p].First();
            var id = $"P{p + 1}";
            var appearance = Appearances.Find(first.Instrument);
            var scorePart = new XElement("score-part", new XAttribute("id", id),
                new XElement("part-name", first.PartName.Length > 0 ? first.PartName : first.Name));
            if (appearance is not null)
                scorePart.Add(new XElement("part-abbreviation", appearance.Short));
            var instrument = new XElement("score-instrument", new XAttribute("id", id + "-I1"),
                new XElement("instrument-name", Appearances.NameOf(first)));
            // What it appears as, where the format has a place for a name of its kind.
            if (appearance is not null)
                instrument.Add(new XElement("instrument-sound", appearance.Id));
            scorePart.Add(instrument);
            list.Add(scorePart);
            scorePart.Add(
                new XElement("midi-instrument", new XAttribute("id", id + "-I1"),
                    new XElement("midi-channel", Playback.ChannelFor(p) + 1),
                    new XElement("midi-program", first.Program + 1)));
        }

        for (var p = 0; p < parts.Count; p++)
        {
            var tracks = parts[p].OrderBy(t => t.Staff).ThenBy(t => t.Voice).ToList();
            var staves = tracks.Max(t => t.Staff);
            var part = new XElement("part", new XAttribute("id", $"P{p + 1}"));
            root.Add(part);
            for (var b = 0; b < score.Bars.Count; b++)
            {
                var bar = score.Bars[b];
                var measure = new XElement("measure", new XAttribute("number", b + 1));
                if (b == 0 && bar.Length is { } pickup && pickup < score.TimeAt(0).Length)
                    measure.Add(new XAttribute("implicit", "yes"));
                part.Add(measure);

                if (b == 0 || bar.Key is not null || bar.Time is not null)
                {
                    var attributes = new XElement("attributes");
                    if (b == 0)
                        attributes.Add(new XElement("divisions", divisions));
                    if (b == 0 || bar.Key is not null)
                    {
                        // The key the part is written in: a transposing instrument's own.
                        var key = score.KeyFor(tracks[0], b);
                        var keyXml = new XElement("key", new XElement("fifths", key.Fifths));
                        // A key set as the pair it is has no mode to state.
                        if (!key.Paired)
                            keyXml.Add(new XElement("mode", key.Minor ? "minor" : "major"));
                        attributes.Add(keyXml);
                    }
                    if (b == 0 || bar.Time is not null)
                    {
                        var time = score.TimeAt(b);
                        attributes.Add(new XElement("time",
                            new XElement("beats", time.Beats),
                            new XElement("beat-type", time.Unit)));
                    }
                    if (b == 0)
                    {
                        if (staves > 1)
                            attributes.Add(new XElement("staves", staves));
                        for (var staff = 1; staff <= staves; staff++)
                        {
                            var clef = tracks.FirstOrDefault(t => t.Staff == staff)?.Clef ?? Clef.Treble;
                            var (sign, line) = clef switch
                            {
                                Clef.Percussion => ("percussion", 2),
                                Clef.Bass => ("F", 4),
                                Clef.Alto => ("C", 3),
                                Clef.Tenor => ("C", 4),
                                _ => ("G", 2),
                            };
                            var element = new XElement("clef", new XElement("sign", sign), new XElement("line", line));
                            if (staves > 1)
                                element.Add(new XAttribute("number", staff));
                            attributes.Add(element);
                        }
                        // The notes are as they are written; this is how far from that they sound.
                        if ((tracks[0].Diatonic, tracks[0].Chromatic) != (0, 0))
                            attributes.Add(new XElement("transpose",
                                new XElement("diatonic", tracks[0].Diatonic),
                                new XElement("chromatic", tracks[0].Chromatic)));
                    }
                    measure.Add(attributes);
                }
                if (p == 0 && bar.Tempo is { } tempo)
                    measure.Add(new XElement("direction", new XAttribute("placement", "above"),
                        new XElement("direction-type", new XElement("metronome",
                            new XElement("beat-unit", "quarter"),
                            new XElement("per-minute", tempo.ToString("0.##", CultureInfo.InvariantCulture)))),
                        new XElement("sound", new XAttribute("tempo", tempo.ToString("0.##", CultureInfo.InvariantCulture)))));

                var passengers = score.Passengers.TryGetValue((parts[p].Key, b), out var kept)
                    ? kept.OrderBy(k => k.Offset).ToList()
                    : new List<(Fraction Offset, string Xml)>();
                var nextPassenger = 0;
                void Flush(Fraction upTo, bool all = false)
                {
                    while (nextPassenger < passengers.Count && (all || passengers[nextPassenger].Offset <= upTo))
                        measure.Add(XElement.Parse(passengers[nextPassenger++].Xml));
                }

                var length = score.BarLength(b);
                var time2 = score.TimeAt(b);
                var filledStaves = new HashSet<int>();
                for (var t = 0; t < tracks.Count; t++)
                {
                    var track = tracks[t];
                    var fill = fillGaps && filledStaves.Add(track.Staff);
                    var at = Fraction.Zero;
                    void Space(Fraction until)
                    {
                        if (until <= at)
                            return;
                        if (!fill)
                            measure.Add(new XElement("forward", new XElement("duration", Units(until - at))));
                        else if (at.IsZero && until == length)
                            measure.Add(RestNote(null, Units(length), track, staves, wholeMeasure: true));
                        at = until;
                    }

                    // For print the gaps are rests like any other, so a
                    // tuplet left unfinished is filled out and bracketed.
                    var elements = fill ? Filled(track.Measures[b], length, time2) : track.Measures[b];
                    var brackets = TupletBrackets(elements);
                    foreach (var element in elements)
                    {
                        brackets.TryGetValue(element, out var bracket);
                        if (t == 0)
                            Flush(Fraction.Min(at, element.Offset));
                        Space(element.Offset);
                        if (t == 0)
                            Flush(element.Offset);
                        if (element.IsRest)
                        {
                            var whole = element.Offset.IsZero && element.Duration == length;
                            var rest = RestNote(element.Written, Units(element.Duration), track, staves, whole);
                            AddTuplet(rest, element);
                            if (bracket.Start || bracket.Stop || element.Marks != Marks.None)
                            {
                                var notations = new XElement("notations");
                                AddBrackets(notations, bracket);
                                AddMarks(notations, element.Marks);
                                rest.Add(notations);
                            }
                            measure.Add(rest);
                        }
                        else
                        {
                            var previous = score.Preceding(track, b, element);
                            for (var n = 0; n < element.Notes.Count; n++)
                            {
                                var note = element.Notes[n];
                                var stops = previous is { } before
                                    && before.Element.Notes.Any(x => x.Tied && x.Pitch == note.Pitch);
                                var xml = new XElement("note");
                                // How hard it was struck, as the format has it:
                                // a percentage of forte, which is 90.
                                if (note.Velocity > 0)
                                    xml.Add(new XAttribute("dynamics",
                                        (note.Velocity / 0.9).ToString("0.##", CultureInfo.InvariantCulture)));
                                // How much later than written it is played, in divisions.
                                if (note.Late != 0)
                                    xml.Add(new XAttribute("attack",
                                        (note.Late * divisions).ToString("0.####", CultureInfo.InvariantCulture)));
                                // And how much longer than written it is held: on a
                                // note of tied pieces, than all of them together.
                                if (note.Release is { } release)
                                    xml.Add(new XAttribute("release",
                                        (release * divisions).ToString("0.####", CultureInfo.InvariantCulture)));
                                if (n > 0)
                                    xml.Add(new XElement("chord"));
                                var pitch = new XElement("pitch", new XElement("step", StepNames[note.Pitch.Step]));
                                if (note.Pitch.Alter != 0)
                                    pitch.Add(new XElement("alter", note.Pitch.Alter));
                                pitch.Add(new XElement("octave", note.Pitch.Octave));
                                xml.Add(pitch, new XElement("duration", Units(element.Duration)));
                                if (stops)
                                    xml.Add(new XElement("tie", new XAttribute("type", "stop")));
                                if (note.Tied)
                                    xml.Add(new XElement("tie", new XAttribute("type", "start")));
                                xml.Add(new XElement("voice", track.Voice));
                                AddType(xml, element.Written);
                                AddTuplet(xml, element);
                                if (staves > 1)
                                    xml.Add(new XElement("staff", track.Staff));
                                var bracketed = n == 0 && (bracket.Start || bracket.Stop);
                                var marked = n == 0 && (element.Marks & ~Marks.Slides & ~Marks.Slur) != Marks.None;
                                var slur = n == 0 ? SlurAt(score, track, b, element) : default;
                                if (stops || note.Tied || bracketed || marked || slur.Start || slur.Stop)
                                {
                                    var notations = new XElement("notations");
                                    if (stops)
                                        notations.Add(new XElement("tied", new XAttribute("type", "stop")));
                                    if (note.Tied)
                                        notations.Add(new XElement("tied", new XAttribute("type", "start")));
                                    if (slur.Stop)
                                        notations.Add(new XElement("slur", new XAttribute("type", "stop"), new XAttribute("number", 1)));
                                    if (slur.Start)
                                        notations.Add(new XElement("slur", new XAttribute("type", "start"), new XAttribute("number", 1)));
                                    if (bracketed)
                                        AddBrackets(notations, bracket);
                                    if (marked)
                                        AddMarks(notations, element.Marks);
                                    xml.Add(notations);
                                }
                                // Of a take not yet quantized (Note.Free): the format's
                                // place for what a program has to say of how a note is played.
                                // A slide is the element's, said on its first note.
                                var slides = n == 0 && element.Slid is not null;
                                if (note.Free || slides)
                                {
                                    var play = new XElement("play");
                                    if (note.Free)
                                        play.Add(new XElement("other-play", new XAttribute("type", "take"), "free"));
                                    if (slides)
                                        play.Add(new XElement("other-play", new XAttribute("type", "slide"),
                                            (element.Marks & Marks.SlideUp) != 0 ? "up" : "down"));
                                    xml.Add(play);
                                }
                                measure.Add(xml);
                            }
                        }
                        at = element.End;
                    }
                    // What is left of the measure: rests for print, and for
                    // a file only as much as a later track needs skipped.
                    if (fill)
                        Space(length);
                    if (t == 0)
                        Flush(at, all: true);
                    if (t < tracks.Count - 1 && at > Fraction.Zero)
                        measure.Add(new XElement("backup", new XElement("duration", Units(at))));
                }
                // The repeat signs go on the barline a file carried there
                // (it may hold an ending), or on one of their own.
                if (bar.RepeatStart)
                {
                    var left = measure.Elements("barline").FirstOrDefault(x => x.Attribute("location")?.Value == "left");
                    if (left is null)
                        measure.AddFirst(left = new XElement("barline", new XAttribute("location", "left"),
                            new XElement("bar-style", "heavy-light")));
                    left.Add(new XElement("repeat", new XAttribute("direction", "forward")));
                }
                if (bar.RepeatEnd > 0)
                {
                    var right = measure.Elements("barline")
                        .LastOrDefault(x => x.Attribute("location")?.Value is null or "right");
                    if (right is null)
                        measure.Add(right = new XElement("barline", new XAttribute("location", "right"),
                            new XElement("bar-style", "light-heavy")));
                    var repeat = new XElement("repeat", new XAttribute("direction", "backward"));
                    if (bar.RepeatEnd > 2)
                        repeat.Add(new XAttribute("times", bar.RepeatEnd));
                    right.Add(repeat);
                }
                // The piece ends on a double barline, unless the file it
                // came from ended it some other way.
                if (b == score.Bars.Count - 1 && bar.RepeatEnd == 0
                    && !passengers.Any(k => k.Xml.StartsWith("<barline", StringComparison.Ordinal)))
                    measure.Add(new XElement("barline", new XAttribute("location", "right"),
                        new XElement("bar-style", "light-heavy")));
            }
        }

        var document = new XDocument(
            new XDeclaration("1.0", "UTF-8", null),
            new XDocumentType("score-partwise", "-//Recordare//DTD MusicXML 4.0 Partwise//EN",
                "http://www.musicxml.org/dtds/partwise.dtd", null),
            root);
        using var writer = new Utf8StringWriter();
        document.Save(writer);
        return writer.ToString();
    }

    private sealed class Utf8StringWriter : StringWriter
    {
        public override System.Text.Encoding Encoding => System.Text.Encoding.UTF8;
    }

    private static XElement RestNote(Fraction? written, long units, Track track, int staves, bool wholeMeasure)
    {
        var rest = new XElement("rest");
        if (wholeMeasure)
            rest.Add(new XAttribute("measure", "yes"));
        var note = new XElement("note", rest, new XElement("duration", units), new XElement("voice", track.Voice));
        if (!wholeMeasure && written is { } value)
            AddType(note, value);
        if (staves > 1)
            note.Add(new XElement("staff", track.Staff));
        return note;
    }

    private static void AddType(XElement note, Fraction written)
    {
        if (!Durations.TryWritten(written, out var value, out var dots))
            return;
        note.Add(new XElement("type", TypeNames[1 - value]));
        for (var i = 0; i < dots; i++)
            note.Add(new XElement("dot"));
    }

    /// <summary>A measure with its empty space as rests, split as the
    /// metre splits them. An empty measure stays empty: it is one rest.</summary>
    private static List<Element> Filled(List<Element> elements, Fraction length, TimeSig time)
    {
        if (elements.Count == 0)
            return elements;
        var filled = new List<Element>();
        var at = Fraction.Zero;
        void Rest(Fraction until)
        {
            if (until <= at)
                return;
            var start = at;
            foreach (var piece in Durations.SplitByMetre(at, until - at, time))
            {
                var rest = new Element { Offset = start, Duration = piece };
                if (Durations.TryTuplet(piece, out _, out var actual, out var normal))
                {
                    rest.TupletActual = actual;
                    rest.TupletNormal = normal;
                }
                filled.Add(rest);
                start += piece;
            }
        }
        foreach (var element in elements)
        {
            Rest(element.Offset);
            filled.Add(element);
            at = Fraction.Max(at, element.End);
        }
        Rest(length);
        return filled;
    }

    /// <summary>Where each tuplet in a measure starts and stops: a run
    /// of tuplet notes, one straight after another, is over when it is
    /// back on the plain grid, or when something else follows.</summary>
    private static Dictionary<Element, (bool Start, bool Stop)> TupletBrackets(List<Element> elements)
    {
        var marks = new Dictionary<Element, (bool Start, bool Stop)>();
        Element? last = null;
        var begun = Fraction.Zero;
        void Close()
        {
            if (last is not null)
                marks[last] = (marks[last].Start, true);
            last = null;
        }
        foreach (var element in elements)
        {
            if (!element.IsTuplet)
            {
                Close();
                continue;
            }
            if (last is not null && (last.End != element.Offset || last.TupletActual != element.TupletActual
                || last.TupletNormal != element.TupletNormal))
                Close();
            if (last is null)
            {
                begun = element.Offset;
                marks[element] = (true, false);
            }
            else
                marks[element] = (false, false);
            last = element;
            var span = element.End - begun;
            var den = span.Den;
            while (den % 2 == 0)
                den /= 2;
            if (den == 1)
                Close();
        }
        Close();
        return marks;
    }

    private static void AddBrackets(XElement notations, (bool Start, bool Stop) bracket)
    {
        if (bracket.Start)
            notations.Add(new XElement("tuplet", new XAttribute("type", "start")));
        if (bracket.Stop)
            notations.Add(new XElement("tuplet", new XAttribute("type", "stop")));
    }

    /// <summary>Whether a slur begins or ends on a note. Notes slurred
    /// one into the next are one slur, from the first of them to the
    /// note after the last; it is on the first piece of a tied note.</summary>
    private static (bool Start, bool Stop) SlurAt(Score score, Track track, int bar, Element element)
    {
        if (element.IsRest || !track.Measures[bar].Contains(element))
            return default;
        var chain = score.Chain(track, bar, element);
        if (chain[0].Element != element)
            return default;
        var into = score.Preceding(track, bar, element) is { } before && !before.Element.IsRest
            && (score.Chain(track, before.Bar, before.Element)[0].Element.Marks & Marks.Slur) != 0;
        var on = (element.Marks & Marks.Slur) != 0
            && score.Following(track, chain[^1].Bar, chain[^1].Element) is { } after && !after.Element.IsRest;
        return (on && !into, into && !on);
    }

    private static readonly (Marks Mark, string Name)[] Articulations =
    {
        (Marks.Accent, "accent"), (Marks.Marcato, "strong-accent"),
        (Marks.Staccato, "staccato"), (Marks.Tenuto, "tenuto"),
    };

    private static void AddMarks(XElement notations, Marks marks)
    {
        var articulations = new XElement("articulations");
        foreach (var (mark, name) in Articulations)
            if ((marks & mark) != 0)
                articulations.Add(new XElement(name));
        if (articulations.HasElements)
            notations.Add(articulations);
        if ((marks & Marks.Fermata) != 0)
            notations.Add(new XElement("fermata"));
    }

    private static Marks ReadMarks(XElement note)
    {
        var marks = Marks.None;
        foreach (var notations in note.Elements("notations"))
        {
            foreach (var (mark, name) in Articulations)
                if (notations.Elements("articulations").Any(a => a.Element(name) is not null))
                    marks |= mark;
            if (notations.Element("fermata") is not null)
                marks |= Marks.Fermata;
        }
        return marks;
    }

    private static void AddTuplet(XElement note, Element element)
    {
        if (!element.IsTuplet)
            return;
        var modification = new XElement("time-modification",
            new XElement("actual-notes", element.TupletActual),
            new XElement("normal-notes", element.TupletNormal));
        // After type and dots, before staff: the order the format requires.
        var staff = note.Element("staff");
        if (staff is not null)
            staff.AddBeforeSelf(modification);
        else
            note.Add(modification);
    }

    /// <summary>Divisions of a quarter note fine enough that every offset
    /// and duration in the score is a whole number of them.</summary>
    private static long Divisions(Score score)
    {
        long divisions = 1;
        void Take(Fraction f) => divisions = Fraction.Lcm(divisions, (f * 4).Den);
        for (var b = 0; b < score.Bars.Count; b++)
            Take(score.BarLength(b));
        foreach (var track in score.Tracks)
            foreach (var measure in track.Measures)
                foreach (var element in measure)
                {
                    Take(element.Offset);
                    Take(element.Duration);
                }
        return divisions;
    }

    // -- Reading --

    /// <summary>Reads a .musicxml or .xml file, or a compressed .mxl.</summary>
    public static Score ReadFile(string path) => ReadFile(path, out _);

    /// <summary>The folder of a compressed file that holds what this
    /// program keeps beside the score: the mix and the plugins' states.
    /// Another program passes it over.</summary>
    public const string ExtrasFolder = "calmdaw/";

    /// <summary>As <see cref="ReadFile(string)"/>, also giving the files
    /// a compressed file carries under <see cref="ExtrasFolder"/>, by
    /// their names within it; none for a plain file.</summary>
    public static Score ReadFile(string path, out Dictionary<string, byte[]> extras)
    {
        extras = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (Path.GetExtension(path).Equals(".mxl", StringComparison.OrdinalIgnoreCase))
        {
            using var zip = ZipFile.OpenRead(path);
            string? rootFile = null;
            if (zip.GetEntry("META-INF/container.xml") is { } container)
            {
                using var stream = container.Open();
                rootFile = Load(new StreamReader(stream).ReadToEnd()).Descendants()
                    .FirstOrDefault(e => e.Name.LocalName == "rootfile")?.Attribute("full-path")?.Value;
            }
            var entry = (rootFile is null ? null : zip.GetEntry(rootFile))
                ?? zip.Entries.FirstOrDefault(e => !e.FullName.StartsWith("META-INF", StringComparison.OrdinalIgnoreCase)
                    && !e.FullName.StartsWith(ExtrasFolder, StringComparison.OrdinalIgnoreCase)
                    && (e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
                        || e.FullName.EndsWith(".musicxml", StringComparison.OrdinalIgnoreCase)))
                ?? throw new Unreadable("That compressed file has no score in it.");
            foreach (var extra in zip.Entries.Where(e => e.FullName.StartsWith(ExtrasFolder, StringComparison.Ordinal)
                         && e.Length is > 0 and < 256 * 1024 * 1024))
            {
                using var from = extra.Open();
                using var bytes = new MemoryStream();
                from.CopyTo(bytes);
                extras[extra.FullName[ExtrasFolder.Length..]] = bytes.ToArray();
            }
            using var score = entry.Open();
            return Read(new StreamReader(score).ReadToEnd());
        }
        return Read(File.ReadAllText(path));
    }

    /// <summary>Writes a compressed .mxl: the score, the container that
    /// names it, and the extras under <see cref="ExtrasFolder"/>. It is
    /// written beside the file and moved over it, so a failure leaves
    /// what was there.</summary>
    public static void WriteCompressed(string path, string xml, IReadOnlyDictionary<string, byte[]> extras)
    {
        var temporary = path + ".saving";
        using (var file = File.Create(temporary))
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
        {
            void Put(string name, byte[] bytes, CompressionLevel level)
            {
                using var to = zip.CreateEntry(name, level).Open();
                to.Write(bytes);
            }
            const string container = """
                <?xml version="1.0" encoding="UTF-8"?>
                <container>
                  <rootfiles>
                    <rootfile full-path="score.musicxml" media-type="application/vnd.recordare.musicxml+xml"/>
                  </rootfiles>
                </container>
                """;
            Put("META-INF/container.xml", System.Text.Encoding.UTF8.GetBytes(container), CompressionLevel.Optimal);
            Put("score.musicxml", System.Text.Encoding.UTF8.GetBytes(xml), CompressionLevel.Optimal);
            // A plugin's state is compressed already, as CalmSynth's is; fastest costs little either way.
            foreach (var (name, bytes) in extras)
                Put(ExtrasFolder + name, bytes, CompressionLevel.Fastest);
        }
        File.Move(temporary, path, overwrite: true);
    }

    private static XDocument Load(string text)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
        try
        {
            using var reader = XmlReader.Create(new StringReader(text), settings);
            return XDocument.Load(reader);
        }
        catch (XmlException e)
        {
            throw new Unreadable($"That is not a MusicXML file: {e.Message}");
        }
    }

    public static Score Read(string text)
    {
        var (slurStarts, slurStops) = (new List<Element>(), new List<Element>());
        var root = Load(text).Root;
        if (root is null || root.Name.LocalName != "score-partwise")
            throw new Unreadable(root?.Name.LocalName == "score-timewise"
                ? "That file is MusicXML in its timewise form, which is not read yet."
                : "That is not a MusicXML score.");

        var score = new Score
        {
            Title = root.Element("work")?.Element("work-title")?.Value
                ?? root.Element("movement-title")?.Value ?? "",
        };
        foreach (var kept in (root.Element("identification")?.Element("miscellaneous")?.Elements("miscellaneous-field")
                     .FirstOrDefault(f => f.Attribute("name")?.Value == "chord-names")?.Value ?? "")
                 .Split(';', StringSplitOptions.RemoveEmptyEntries))
            if (kept.Split('=', 2) is { Length: 2 } pair)
                score.ChordNames[pair[0]] = pair[1];
        var partInfo = root.Element("part-list")?.Elements("score-part")
            .ToDictionary(p => p.Attribute("id")?.Value ?? "", p => p) ?? new Dictionary<string, XElement>();
        var extents = new Dictionary<int, Fraction>();
        var implicitBars = new HashSet<int>();

        var partIndex = 0;
        foreach (var part in root.Elements("part"))
        {
            var id = part.Attribute("id")?.Value ?? "";
            partInfo.TryGetValue(id, out var info);
            var partName = info?.Element("part-name")?.Value.Trim() ?? "";
            if (partName.Length == 0)
                partName = $"Part {partIndex + 1}";
            var program = Math.Clamp((ParseInt(info?.Descendants("midi-program").FirstOrDefault()?.Value) ?? 1) - 1, 0, 127);
            var instrument = info?.Descendants("instrument-sound").FirstOrDefault()?.Value.Trim() ?? "";
            // How far from written the part sounds: said with its first attributes.
            var transpose = part.Elements("measure").FirstOrDefault()?.Elements("attributes").Elements("transpose").FirstOrDefault();
            var octaves = ParseInt(transpose?.Element("octave-change")?.Value) ?? 0;
            var diatonic = (ParseInt(transpose?.Element("diatonic")?.Value) ?? 0) + 7 * octaves;
            var chromatic = (ParseInt(transpose?.Element("chromatic")?.Value) ?? 0) + 12 * octaves;
            var keyShift = 12 * diatonic - 7 * chromatic;

            var lanes = new SortedDictionary<(int Staff, int Voice), Track>();
            var clefs = new Dictionary<int, Clef>();
            long divisions = 1;
            Fraction Length(XElement? duration) =>
                new(ParseInt(duration?.Value) ?? 0, 4 * divisions);

            Track Lane(int staff, int voice)
            {
                if (!lanes.TryGetValue((staff, voice), out var track))
                {
                    track = new Track
                    {
                        PartName = partName, Part = partIndex, Staff = staff, Voice = voice, Program = program,
                        Instrument = instrument, Diatonic = diatonic, Chromatic = chromatic,
                    };
                    lanes[(staff, voice)] = track;
                }
                while (track.Measures.Count < score.Bars.Count)
                    track.Measures.Add(new List<Element>());
                return track;
            }

            var barIndex = 0;
            var lastMeasure = part.Elements("measure").LastOrDefault();
            foreach (var measure in part.Elements("measure"))
            {
                score.EnsureBars(barIndex + 1);
                var bar = score.Bars[barIndex];
                if (partIndex == 0 && measure.Attribute("implicit")?.Value == "yes")
                    implicitBars.Add(barIndex);
                var cursor = Fraction.Zero;
                var chordStart = Fraction.Zero;
                var extent = Fraction.Zero;
                void Keep(XElement element)
                {
                    if (!score.Passengers.TryGetValue((partIndex, barIndex), out var kept))
                        score.Passengers[(partIndex, barIndex)] = kept = new List<(Fraction, string)>();
                    kept.Add((cursor, element.ToString(SaveOptions.DisableFormatting)));
                }

                foreach (var child in measure.Elements())
                {
                    switch (child.Name.LocalName)
                    {
                        case "attributes":
                            {
                                if (ParseInt(child.Element("divisions")?.Value) is { } d && d > 0)
                                    divisions = d;
                                if (partIndex == 0 && child.Element("key") is { } key
                                    && ParseInt(key.Element("fifths")?.Value) is { } fifths)
                                {
                                    // The piece's key is the one that sounds: a first part that
                                    // transposes is written in another.
                                    fifths -= keyShift;
                                    while (fifths > 7)
                                        fifths -= 12;
                                    while (fifths < -7)
                                        fifths += 12;
                                    var sig = new KeySig(Math.Clamp(fifths, -7, 7), key.Element("mode")?.Value == "minor",
                                        Paired: key.Element("mode") is null);
                                    if (barIndex == 0 || score.KeyAt(barIndex) != sig)
                                        bar.Key = sig;
                                }
                                if (partIndex == 0 && child.Element("time") is { } time
                                    && ParseInt(time.Element("beats")?.Value) is { } beats
                                    && ParseInt(time.Element("beat-type")?.Value) is { } unit && beats > 0 && unit > 0)
                                {
                                    var sig = new TimeSig(beats, unit);
                                    if (barIndex == 0 || score.TimeAt(barIndex) != sig)
                                        bar.Time = sig;
                                }
                                foreach (var clef in child.Elements("clef"))
                                {
                                    var staff = ParseInt(clef.Attribute("number")?.Value) ?? 1;
                                    if (clefs.ContainsKey(staff))
                                        continue;
                                    var line = ParseInt(clef.Element("line")?.Value);
                                    clefs[staff] = clef.Element("sign")?.Value switch
                                    {
                                        "percussion" => Clef.Percussion,
                                        "F" => Clef.Bass,
                                        "C" => line == 4 ? Clef.Tenor : Clef.Alto,
                                        _ => Clef.Treble,
                                    };
                                }
                                // What is in it that is not modelled rides along.
                                var rest = new XElement("attributes", child.Elements().Where(e =>
                                    e.Name.LocalName is not ("divisions" or "key" or "time" or "clef" or "staves" or "transpose")));
                                if (rest.HasElements)
                                    Keep(rest);
                                break;
                            }
                        case "backup":
                            cursor -= Length(child.Element("duration"));
                            if (cursor < Fraction.Zero)
                                cursor = Fraction.Zero;
                            break;
                        case "forward":
                            cursor += Length(child.Element("duration"));
                            extent = Fraction.Max(extent, cursor);
                            break;
                        case "direction" or "sound":
                            {
                                var sound = child.Name.LocalName == "sound" ? child : child.Element("sound");
                                var tempo = ParseDouble(sound?.Attribute("tempo")?.Value)
                                    ?? ParseDouble(child.Descendants("per-minute").FirstOrDefault()?.Value);
                                if (tempo is { } t && t > 0 && partIndex == 0 && bar.Tempo is null
                                    && (barIndex == 0 || Math.Abs(score.TempoAt(barIndex) - t) > 0.001))
                                    bar.Tempo = t;
                                if (child.Name.LocalName == "direction")
                                {
                                    var copy = new XElement(child);
                                    copy.Elements("direction-type").Where(d => d.Element("metronome") is not null).Remove();
                                    copy.Elements("sound").Where(s => s.Attribute("tempo") is not null).Remove();
                                    if (copy.Elements("direction-type").Any())
                                        Keep(copy);
                                }
                                break;
                            }
                        case "note":
                            {
                                if (child.Element("grace") is not null || child.Element("cue") is not null)
                                {
                                    Keep(child);
                                    break;
                                }
                                var duration = Length(child.Element("duration"));
                                var isChord = child.Element("chord") is not null;
                                var start = isChord ? chordStart : cursor;
                                if (!isChord)
                                {
                                    chordStart = cursor;
                                    cursor += duration;
                                }
                                extent = Fraction.Max(extent, start + duration);
                                if (duration <= Fraction.Zero)
                                    break;
                                var isRest = child.Element("rest") is not null;
                                // An invisible rest is the format's way of
                                // writing empty space.
                                if (isRest && child.Attribute("print-object")?.Value == "no")
                                    break;
                                var staff = ParseInt(child.Element("staff")?.Value) ?? 1;
                                var voice = ParseInt(child.Element("voice")?.Value) ?? 1;
                                var lane = Lane(staff, voice);
                                var measureElements = lane.Measures[barIndex];
                                var element = measureElements.FirstOrDefault(e => e.Offset == start);
                                if (element is null)
                                {
                                    element = new Element { Offset = start, Duration = duration };
                                    if (child.Element("time-modification") is { } modification
                                        && ParseInt(modification.Element("actual-notes")?.Value) is { } actual
                                        && ParseInt(modification.Element("normal-notes")?.Value) is { } normal
                                        && actual > 0 && normal > 0)
                                    {
                                        element.TupletActual = actual;
                                        element.TupletNormal = normal;
                                    }
                                    measureElements.Add(element);
                                }
                                element.Marks |= ReadMarks(child);
                                foreach (var slur in child.Elements("notations").Elements("slur"))
                                    (slur.Attribute("type")?.Value switch
                                    {
                                        "start" => slurStarts, "stop" => slurStops, _ => null,
                                    })?.Add(element);
                                if (!isRest && child.Element("pitch") is { } pitch)
                                {
                                    var step = Array.IndexOf(StepNames, pitch.Element("step")?.Value ?? "C");
                                    var alter = (int)Math.Round(ParseDouble(pitch.Element("alter")?.Value) ?? 0);
                                    var octave = ParseInt(pitch.Element("octave")?.Value) ?? 4;
                                    var spelled = new Pitch(Math.Max(step, 0), Math.Clamp(alter, -2, 2), octave);
                                    if (!element.Has(spelled))
                                        element.Notes.Add(new Note
                                        {
                                            Pitch = spelled,
                                            Tied = child.Elements("tie").Any(t => t.Attribute("type")?.Value == "start"),
                                            Velocity = ParseDouble(child.Attribute("dynamics")?.Value) is { } dynamics
                                                ? Math.Clamp((int)Math.Round(dynamics * 0.9), 1, 127) : 0,
                                            Late = (ParseDouble(child.Attribute("attack")?.Value) ?? 0) / divisions,
                                            Release = ParseDouble(child.Attribute("release")?.Value) is { } release
                                                ? release / divisions : null,
                                            Free = child.Element("play")?.Elements("other-play")
                                                .Any(p => p.Attribute("type")?.Value == "take") == true,
                                        });
                                    element.Sort();
                                    if (child.Element("play")?.Elements("other-play")
                                            .FirstOrDefault(p => p.Attribute("type")?.Value == "slide")?.Value is { } slide)
                                        element.Marks |= slide == "down" ? Marks.SlideDown : Marks.SlideUp;
                                }
                                break;
                            }
                        case "barline" when measure == lastMeasure
                            && child.Attribute("location")?.Value is null or "right"
                            && child.Element("bar-style")?.Value == "light-heavy"
                            && child.Elements().Count() == 1:
                            // The plain final barline: the end of the
                            // piece has one wherever it is, so it is not kept.
                            break;
                        case "barline" when child.Element("repeat") is { } repeat:
                            {
                                // A repeat sign is the bar's own; what else the
                                // barline holds (an ending) rides along.
                                if (repeat.Attribute("direction")?.Value == "forward")
                                    bar.RepeatStart = true;
                                else
                                    bar.RepeatEnd = Math.Max(bar.RepeatEnd,
                                        Math.Max(ParseInt(repeat.Attribute("times")?.Value) ?? 2, 2));
                                var rest = new XElement(child);
                                rest.Elements("repeat").Remove();
                                if (rest.Elements().Any(e => e.Name.LocalName != "bar-style"))
                                    Keep(rest);
                                break;
                            }
                        default:
                            Keep(child);
                            break;
                    }
                }
                if (!extents.TryGetValue(barIndex, out var known) || extent > known)
                    extents[barIndex] = extent;
                barIndex++;
            }

            // Name the lanes: the part, and which staff and voice only
            // where there is more than one.
            var staves = lanes.Keys.Select(k => k.Staff).Distinct().Count();
            foreach (var ((staff, voice), track) in lanes)
            {
                var voices = lanes.Keys.Where(k => k.Staff == staff).Select(k => k.Voice).OrderBy(v => v).ToList();
                var name = partName;
                if (staves > 1)
                    name += $", staff {staff}";
                // The first voice of a staff is the staff; the rest say which.
                if (voices.IndexOf(voice) > 0)
                    name += $", voice {voices.IndexOf(voice) + 1}";
                track.Name = name;
                track.Clef = clefs.TryGetValue(staff, out var clef) ? clef : Clef.Treble;
                score.Tracks.Add(track);
            }
            if (lanes.Count == 0)
                score.Tracks.Add(new Track
                {
                    Name = partName, PartName = partName, Part = partIndex, Program = program,
                    Instrument = instrument, Diatonic = diatonic, Chromatic = chromatic,
                });
            partIndex++;
        }

        if (score.Tracks.Count == 0)
            throw new Unreadable("That score has no parts in it.");
        if (score.Bars.Count == 0)
            score.Bars.Add(new Bar());
        score.Bars[0].Time ??= new TimeSig(4, 4);
        score.Bars[0].Key ??= new KeySig(0, false, Paired: true);
        score.Bars[0].Tempo ??= 120;
        score.EnsureBars(score.Bars.Count);
        foreach (var track in score.Tracks)
            foreach (var measure in track.Measures)
                measure.Sort((a, b) => a.Offset.CompareTo(b.Offset));

        // A measure that is not its time signature's length: a pickup
        // bar, or one that holds more than it should.
        for (var b = 0; b < score.Bars.Count; b++)
        {
            var extent = extents.TryGetValue(b, out var e) ? e : Fraction.Zero;
            var nominal = score.TimeAt(b).Length;
            if (extent > nominal || (implicitBars.Contains(b) && extent > Fraction.Zero && extent < nominal))
                score.Bars[b].Length = extent;
        }
        // A slur is a mark on each note under it but the last: slurred into the next.
        foreach (var track in score.Tracks)
        {
            var open = 0;
            for (var b = 0; b < track.Measures.Count; b++)
                foreach (var element in track.Measures[b].OrderBy(e => e.Offset).ToList())
                {
                    open = Math.Max(0, open - slurStops.Count(e => e == element)) + slurStarts.Count(e => e == element);
                    if (open > 0 && !element.IsRest && score.Chain(track, b, element)[0].Element == element)
                        element.Marks |= Marks.Slur;
                }
        }
        return score;
    }

    private static int? ParseInt(string? text) =>
        int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static double? ParseDouble(string? text) =>
        double.TryParse(text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;
}
