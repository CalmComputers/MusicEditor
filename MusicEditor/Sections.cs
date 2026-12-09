using System.Text;
using System.Text.Json.Nodes;

namespace Lightspeed.MusicEditor;

/// <summary>A section: a stretch of music with a name and a timeline of
/// its own, written once and used wherever it is put. Its body is a
/// score with the piece's tracks, kept in step with them, and bars of
/// its own. It has no tempo unless one is put in it.</summary>
public sealed class Section
{
    public int Id;
    public string Name = "";
    public Score Body = new();

    /// <summary>Whether it goes round when it is heard on its own, in its
    /// own timeline: over and over, to be played along with and
    /// recorded into. Not, it is played once and stops.</summary>
    public bool Loops = true;
}

/// <summary>One use of a section in a timeline, the piece's or another
/// section's: where it starts, how many bars it holds there, which are
/// the section's own played <see cref="Times"/> over, and whether it is
/// in every track (<see cref="Track"/> 0) or in one, by the track's id.
/// It is the section and not a copy: what is changed in the section is
/// changed here.</summary>
public sealed class Instance
{
    public int Section;
    public int Bar;
    public int Bars;
    public int Track;
    public int Times = 1;

    /// <summary>Whether the section's automation is played here, in
    /// place of the timeline's own for as long as the section lasts.</summary>
    public bool Automation = true;

    public bool Covers(Track track) => Track == 0 || Track == track.Id;

    public bool Holds(int bar) => bar >= Bar && bar < Bar + Bars;

    public Instance Clone() => new()
    {
        Section = Section,
        Bar = Bar,
        Bars = Bars,
        Track = Track,
        Times = Times,
        Automation = Automation,
    };
}

public sealed partial class Score
{
    /// <summary>The piece's sections. Only the piece has them: a
    /// section's body finds them through <see cref="Root"/>.</summary>
    public List<Section> Sections = new();

    /// <summary>The sections put in this timeline. The bars one holds
    /// are real bars with nothing in the tracks it covers: what is
    /// heard and written there is the section's (<see cref="Flatten"/>).</summary>
    public List<Instance> Instances = new();

    /// <summary>For a section's body, the piece it is a section of.</summary>
    public Score? Root;

    public Score Piece => Root ?? this;

    public Section? Find(int id) => Piece.Sections.FirstOrDefault(s => s.Id == id);

    /// <summary>The section this score is the body of; null for the piece.</summary>
    public Section? Own => Root?.Sections.FirstOrDefault(s => s.Body == this);

    private void CloneSectionsInto(Score copy)
    {
        copy.Instances = Instances.Select(i => i.Clone()).ToList();
        foreach (var section in Sections)
        {
            var body = section.Body.Clone();
            body.Root = copy;
            copy.Sections.Add(new Section { Id = section.Id, Name = section.Name, Body = body, Loops = section.Loops });
        }
    }

    /// <summary>The section in a track at a bar, if one holds it.</summary>
    public Instance? InstanceAt(Track track, int bar) =>
        Instances.FirstOrDefault(i => i.Holds(bar) && i.Covers(track));

    /// <summary>A new section of one empty bar, in a time and key.</summary>
    public Section AddSection(string name, TimeSig time, KeySig key)
    {
        var piece = Piece;
        var body = new Score { Root = piece, Names = piece.Names };
        body.Bars.Add(new Bar { Time = time, Key = key });
        var section = new Section
        {
            Id = piece.Sections.Count == 0 ? 1 : piece.Sections.Max(s => s.Id) + 1,
            Name = name,
            Body = body,
        };
        piece.Sections.Add(section);
        piece.Mirror(piece);
        return section;
    }

    /// <summary>Whether a section has another in it, however deep.</summary>
    public bool Uses(int section, int other)
    {
        var seen = new HashSet<int>();
        bool Look(int id)
        {
            if (!seen.Add(id) || Find(id) is not { } found)
                return false;
            return found.Body.Instances.Any(i => i.Section == other || Look(i.Section));
        }
        return Look(section);
    }

    /// <summary>Makes the tracks of the piece and of every section those
    /// of one of them, <paramref name="authority"/>: the timeline the
    /// user is in, where a track was just added, taken away, or renamed.
    /// A track is known by its id; one the others lack is made in them,
    /// empty, and one the authority no longer has is taken from them.</summary>
    public void Mirror(Score authority)
    {
        var piece = Piece;
        var next = piece.Sections.Select(s => s.Body).Append(piece).SelectMany(s => s.Tracks).Select(t => t.Id)
            .DefaultIfEmpty(0).Max() + 1;
        var ids = new HashSet<int>();
        foreach (var track in authority.Tracks)
            if (track.Id == 0 || !ids.Add(track.Id))
                ids.Add(track.Id = next++);
        foreach (var score in piece.Sections.Select(s => s.Body).Append(piece))
        {
            if (score == authority)
                continue;
            var had = score.Tracks.Where(t => t.Id != 0).GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
            score.Tracks = authority.Tracks.Select(model =>
            {
                var track = had.TryGetValue(model.Id, out var kept) ? kept : new Track { Id = model.Id };
                (track.Name, track.Staff, track.Voice, track.Clef) = (model.Name, model.Staff, model.Voice, model.Clef);
                // A part given another transposition in one of them is written again in each.
                if ((track.Diatonic, track.Chromatic) != (model.Diatonic, model.Chromatic))
                    foreach (var note in track.Measures.SelectMany(m => m).SelectMany(e => e.Notes))
                        note.Pitch = note.Pitch.Transposed(track.Diatonic - model.Diatonic, track.Chromatic - model.Chromatic);
                track.Share(model);
                return track;
            }).ToList();
            score.EnsureBars(Math.Max(1, score.Bars.Count));
            score.Instances.RemoveAll(i => i.Track != 0 && !ids.Contains(i.Track));
        }
    }

    /// <summary>Why a section cannot go in at a bar, or null: it would
    /// hold itself, the bar is inside a section, or, for one track, the
    /// time signatures are not the same or a section in every track
    /// comes later and would be moved through.</summary>
    public string? CannotInsert(Track? track, int bar, int section)
    {
        if (Find(section) is not { } found)
            return "No such section";
        if (Own is { } own && own.Id == section)
            return "Can't put a section inside itself";
        if (Own is { } holder && Uses(section, holder.Id))
            return $"Can't put {found.Name} here: it has {holder.Name} inside it";
        if (Instances.Any(i => bar > i.Bar && i.Holds(bar) && (track is null || i.Covers(track))))
            return "Can't put a section inside another here. Put it before or after.";
        if (track is null)
            return null;
        if (Instances.Any(i => i.Track == 0 && i.Bar + i.Bars > bar))
            return "Can't put a section in one track here: a section in every track comes later. Put this one in every track too.";
        var body = found.Body;
        var time = TimeAt(Math.Min(bar, Math.Max(0, Bars.Count - 1)));
        if (bar < Bars.Count && Bars.Skip(bar).Any(b => b.Length is not null || (b.Time is { } other && other != time))
            || Enumerable.Range(0, body.Bars.Count).Any(i => body.BarLength(i) != time.Length))
            return $"{found.Name} is not in {Words.Time(time)} throughout, as this is. Put it in every track";
        return null;
    }

    /// <summary>Puts a section in at a bar, in every track or in one,
    /// and moves what is there later. Returns why not, or null.</summary>
    public string? InsertInstance(Track? track, int bar, int section, bool automation)
    {
        if (CannotInsert(track, bar, section) is { } refusal)
            return refusal;
        bar = Math.Min(bar, Bars.Count);
        // The bar moved later keeps the time, key and tempo it had.
        if (track is null && bar < Bars.Count)
        {
            Bars[bar].Time ??= TimeAt(bar);
            Bars[bar].Key ??= KeyAt(bar);
            Bars[bar].Tempo ??= TempoAt(bar);
        }
        var instance = new Instance { Section = section, Bar = bar, Bars = 0, Track = track?.Id ?? 0, Automation = automation };
        // Before the others that start here, which it moves later.
        Instances.Insert(0, instance);
        Piece.Reflow();
        return null;
    }

    /// <summary>How long this timeline is, as it is typed and said: its
    /// bars, and where its last is cut short, the whole bars, a point,
    /// and the beats of the last: "4", "3.2".</summary>
    public string LengthText()
    {
        if (Bars.Count == 0 || Bars[^1].Length is not { } last || last >= TimeAt(Bars.Count - 1).Length)
            return Bars.Count.ToString();
        var beats = last / TimeAt(Bars.Count - 1).Beat;
        return $"{Bars.Count - 1}.{beats.ToDouble().ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)}";
    }

    /// <summary>Makes this timeline so many bars long, the last of them
    /// cut short where <paramref name="last"/> says how long it is: a
    /// section's length is its own to say (Rory, 10 December 2026), and
    /// a bar cut short at its end needs no time signature of its own.
    /// Empty bars and rests past the new end go; notes and sections
    /// there are not cut off. Returns why not, or null.</summary>
    public string? SetLength(int bars, Fraction? last)
    {
        if (bars < 1)
            return "Type a length of a bar or more";
        bool Past(Track track) =>
            track.Measures.Skip(bars).Any(m => m.Any(e => !e.IsRest))
            || (last is { } cut && bars - 1 < track.Measures.Count && track.Measures[bars - 1].Any(e => !e.IsRest && e.End > cut));
        if (Tracks.Any(Past) || Instances.Any(i => i.Bar + i.Bars > bars))
            return "Can't shorten it: notes would be cut off. Delete what is past its end first.";
        // The bar that was last and cut short is whole again, unless it still is.
        if (Bars.Count > 0)
            Bars[^1].Length = null;
        if (bars < Bars.Count)
        {
            Bars.RemoveRange(bars, Bars.Count - bars);
            foreach (var track in Tracks)
                if (track.Measures.Count > bars)
                    track.Measures.RemoveRange(bars, track.Measures.Count - bars);
            Passengers = Passengers.Where(p => p.Key.Bar < bars).ToDictionary(p => p.Key, p => p.Value);
        }
        EnsureBars(bars);
        if (last is { } length && length < TimeAt(bars - 1).Length)
        {
            Bars[bars - 1].Length = length;
            foreach (var track in Tracks)
                track.Measures[bars - 1].RemoveAll(e => e.End > length);
        }
        Piece.Reflow();
        return null;
    }

    /// <summary>Puts so many bars of emptiness in at a place, in every
    /// track, and moves what is there later (Rory, 10 December 2026):
    /// empty space, with no rests in it. At the start of a bar the bars
    /// go in before it; part way through one, what starts at the place
    /// or after it, and a note or rest that is sounding there, goes that
    /// many bars on, to the same beat. The bars that move keep their
    /// time, key, tempo and repeat signs; the new ones have those of
    /// the bar before them. Returns why not, or null.</summary>
    public string? InsertEmpty(Pos at, int bars)
    {
        if (bars <= 0)
            return null;
        if (at.Bar >= Bars.Count)
        {
            EnsureBars(at.Bar + bars);
            return null;
        }
        // A section is one thing: emptiness goes before it or after it.
        if (Instances.Any(i => i.Holds(at.Bar) && (at.Bar > i.Bar || !at.Offset.IsZero)))
            return "Can't insert emptiness inside a section";
        var whole = at.Offset.IsZero;
        var first = whole ? at.Bar : at.Bar + 1;
        if (first < Bars.Count)
        {
            // What moves later says for itself what it had from before.
            Bars[first].Time ??= TimeAt(first);
            Bars[first].Key ??= KeyAt(first);
            Bars[first].Tempo ??= TempoAt(first);
        }
        var made = Enumerable.Range(0, bars).Select(_ => new Bar()).ToList();
        if (first == 0)
        {
            // The piece still starts with its time, key and tempo, said once.
            (made[0].Time, made[0].Key, made[0].Tempo) = (Bars[0].Time, Bars[0].Key, Bars[0].Tempo);
            (Bars[0].Time, Bars[0].Key, Bars[0].Tempo) = (null, null, null);
        }
        Bars.InsertRange(first, made);
        foreach (var track in Tracks)
        {
            while (track.Measures.Count < first)
                track.Measures.Add(new List<Element>());
            track.Measures.InsertRange(first, Enumerable.Range(0, bars).Select(_ => new List<Element>()));
        }
        Passengers = Passengers.ToDictionary(p => (p.Key.Part, p.Key.Bar >= first ? p.Key.Bar + bars : p.Key.Bar), p => p.Value);
        foreach (var instance in Instances.Where(i => i.Bar >= first))
            instance.Bar += bars;
        if (!whole)
        {
            // The rest of the bar the place is in goes to the last of the new ones.
            var to = at.Bar + bars;
            foreach (var track in Tracks)
            {
                // What the place is inside goes too, whole: it is at the cursor.
                var moving = track.Measures[at.Bar].Where(e => e.End > at.Offset).ToList();
                track.Measures[at.Bar].RemoveAll(moving.Contains);
                track.Measures[to].AddRange(moving);
            }
            foreach (var part in Passengers.Keys.Where(k => k.Bar == at.Bar).Select(k => k.Part).ToList())
            {
                var moving = Passengers[(part, at.Bar)].Where(p => p.Offset >= at.Offset).ToList();
                if (moving.Count == 0)
                    continue;
                Passengers[(part, at.Bar)].RemoveAll(moving.Contains);
                Passengers[(part, to)] = moving;
            }
        }
        // A tie to a note that has gone on ahead holds nothing now.
        foreach (var track in Tracks)
            FixTies(track);
        Piece.Reflow();
        return null;
    }

    /// <summary>Takes a section out of the timeline, with its bars:
    /// what follows moves earlier.</summary>
    public void RemoveInstance(Instance instance)
    {
        Resize(instance, 0);
        Instances.Remove(instance);
        TrimEnd();
    }

    /// <summary>Gives a section's place as many bars as it now needs,
    /// moving what follows.</summary>
    private void Resize(Instance instance, int want)
    {
        var by = want - instance.Bars;
        if (by == 0)
            return;
        var at = instance.Bar + Math.Min(instance.Bars, want);
        var tracks = Tracks.Where(instance.Covers).ToList();
        foreach (var track in tracks)
        {
            if (by > 0)
                track.Measures.InsertRange(Math.Min(at, track.Measures.Count),
                    Enumerable.Range(0, by).Select(_ => new List<Element>()));
            else
                track.Measures.RemoveRange(at, Math.Min(-by, Math.Max(0, track.Measures.Count - at)));
        }
        if (instance.Track == 0)
        {
            if (by > 0)
                Bars.InsertRange(Math.Min(at, Bars.Count), Enumerable.Range(0, by).Select(_ => new Bar()));
            else
                Bars.RemoveRange(at, Math.Min(-by, Math.Max(0, Bars.Count - at)));
            Passengers = Passengers.Where(p => by > 0 || p.Key.Bar < at || p.Key.Bar >= at - by).ToDictionary(
                p => (p.Key.Part, p.Key.Bar >= at ? p.Key.Bar + by : p.Key.Bar), p => p.Value);
        }
        foreach (var other in Instances)
            if (other != instance && other.Bar >= instance.Bar && Instances.IndexOf(other) > Instances.IndexOf(instance)
                && (instance.Track == 0 || other.Track == instance.Track))
                other.Bar += by;
        instance.Bars = want;
        if (Bars.Count == 0)
            Bars.Add(new Bar { Time = new TimeSig(4, 4) });
        EnsureBars(Math.Max(Bars.Count, Tracks.Count == 0 ? 0 : Tracks.Max(t => t.Measures.Count)));
    }

    /// <summary>Makes every place a section is put as long as the section
    /// now is, and its bars the section's, in the piece and in every
    /// section, innermost first. Called on the piece after any change.</summary>
    public void Reflow()
    {
        var piece = Piece;
        for (var pass = 0; pass < 16; pass++)
        {
            var moved = false;
            foreach (var host in piece.Sections.Select(s => s.Body).Append(piece))
            {
                // In the order they come, so each moves only what is after it.
                host.Instances.RemoveAll(i => piece.Find(i.Section) is null);
                host.Instances = host.Instances.Select((instance, index) => (instance, index))
                    .OrderBy(i => i.instance.Bar).ThenBy(i => i.index).Select(i => i.instance).ToList();
                foreach (var instance in host.Instances)
                {
                    var body = piece.Find(instance.Section)!.Body;
                    var want = body.Bars.Count * Math.Max(1, instance.Times);
                    if (want != instance.Bars)
                    {
                        host.Resize(instance, want);
                        moved = true;
                    }
                    foreach (var track in host.Tracks.Where(instance.Covers))
                        for (var bar = instance.Bar; bar < instance.Bar + instance.Bars; bar++)
                            track.Measures[bar].Clear();
                    if (instance.Track == 0)
                        host.Stamp(instance, body);
                }
            }
            if (!moved)
                return;
        }
    }

    /// <summary>The bars of a section in every track are the section's:
    /// its time signatures and keys, and its tempos where it has any.</summary>
    private void Stamp(Instance instance, Score body)
    {
        var after = instance.Bar + instance.Bars < Bars.Count ? TempoAt(instance.Bar + instance.Bars) : (double?)null;
        for (var i = 0; i < instance.Bars; i++)
        {
            var from = i % body.Bars.Count;
            var source = body.Bars[from];
            Bars[instance.Bar + i] = new Bar
            {
                Time = from == 0 ? body.TimeAt(0) : source.Time,
                Key = from == 0 ? body.KeyAt(0) : source.Key,
                Tempo = source.Tempo,
                Length = source.Length,
            };
        }
        // The piece's first bar says its tempo, whatever is in it.
        if (instance.Bar == 0 && Root is null)
            Bars[0].Tempo ??= after ?? 120;
    }

    /// <summary>A copy of this timeline with every section in it written
    /// out as the notes it is, sections within sections too: what is
    /// played, saved as the score, and printed. Bar for bar it is this
    /// one, so a place in either is a place in the other.</summary>
    public Score Flatten()
    {
        var piece = Piece.Clone();
        piece.Reflow();
        var done = new Dictionary<Score, Score>();
        Score Fill(Score host, int depth)
        {
            if (done.TryGetValue(host, out var filled) || depth > 32)
                return filled ?? host;
            done[host] = host;
            foreach (var instance in host.Instances)
            {
                if (piece.Find(instance.Section) is not { } section)
                    continue;
                var body = Fill(section.Body, depth + 1);
                foreach (var track in host.Tracks.Where(instance.Covers))
                {
                    if (body.Tracks.FirstOrDefault(t => t.Id == track.Id) is not { } source)
                        continue;
                    for (var i = 0; i < instance.Bars && instance.Bar + i < track.Measures.Count; i++)
                        track.Measures[instance.Bar + i] =
                            source.Measures[i % body.Bars.Count].Select(e => e.Clone()).ToList();
                }
            }
            host.Instances.Clear();
            return host;
        }
        var own = Own;
        return Fill(own is null ? piece : piece.Find(own.Id)!.Body, 0);
    }

    /// <summary>Writes a section out where it is: its bars hold the notes
    /// it was, and it is no longer the section.</summary>
    public void Expand(Instance instance)
    {
        var flat = Flatten();
        foreach (var track in Tracks.Where(instance.Covers))
        {
            var source = flat.Tracks.First(t => t.Id == track.Id);
            for (var bar = instance.Bar; bar < instance.Bar + instance.Bars; bar++)
                track.Measures[bar] = source.Measures[bar].Select(e => e.Clone()).ToList();
        }
        Instances.Remove(instance);
    }
}

/// <summary>The sections in a file: beside the mix in the compressed
/// form's own folder, a list of them and of where each is put, and each
/// section's body as a score of its own. The score the file holds for
/// other programs has every section written out as its notes; reading
/// takes those notes out again, since the sections are what they are.</summary>
public static class SectionFiles
{
    public const string ListFile = "sections.json";

    private static string BodyFile(int id) => $"section-{id}.musicxml";

    public static Dictionary<string, byte[]> Save(Score piece)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (piece.Sections.Count == 0)
            return files;
        JsonArray Instances(Score host)
        {
            var list = new JsonArray();
            foreach (var instance in host.Instances)
            {
                var entry = new JsonObject
                {
                    ["section"] = instance.Section,
                    ["bar"] = instance.Bar,
                    ["bars"] = instance.Bars,
                    ["times"] = instance.Times,
                    ["automation"] = instance.Automation,
                };
                if (host.Tracks.FirstOrDefault(t => t.Id == instance.Track) is { } track)
                    entry["track"] = new JsonObject { ["part"] = track.Part, ["staff"] = track.Staff, ["voice"] = track.Voice };
                list.Add(entry);
            }
            return list;
        }
        var sections = new JsonArray();
        foreach (var section in piece.Sections)
        {
            var body = section.Body;
            sections.Add(new JsonObject
            {
                ["id"] = section.Id,
                ["name"] = section.Name,
                ["bars"] = body.Bars.Count,
                ["loops"] = section.Loops,
                // A last bar cut short, as a fraction of a whole note.
                ["last"] = body.Bars[^1].Length is { } last && body.Bars.Count > 1
                    ? new JsonArray(last.Num, last.Den) : null,
                ["tempos"] = new JsonArray(Enumerable.Range(0, body.Bars.Count).Where(b => body.Bars[b].Tempo is not null)
                    .Select(b => (JsonNode)JsonValue.Create(b)).ToArray()),
                ["instances"] = Instances(body),
            });
            files[BodyFile(section.Id)] = Encoding.UTF8.GetBytes(MusicXml.Write(body));
        }
        var list = new JsonObject { ["sections"] = sections, ["instances"] = Instances(piece) };
        files[ListFile] = Encoding.UTF8.GetBytes(list.ToJsonString());
        return files;
    }

    /// <summary>Gives a score just read its sections back. A file with
    /// none, or one whose list cannot be read, is left as it is.</summary>
    public static void Load(Score piece, IReadOnlyDictionary<string, byte[]> files)
    {
        if (!files.TryGetValue(ListFile, out var json))
            return;
        JsonNode? list;
        try
        {
            list = JsonNode.Parse(json);
        }
        catch (System.Text.Json.JsonException)
        {
            return;
        }
        if (list?["sections"] is not JsonArray sections)
            return;
        var next = 1;
        foreach (var track in piece.Tracks)
            track.Id = next++;
        void Instances(Score host, JsonNode? from)
        {
            if (from is not JsonArray entries)
                return;
            foreach (var entry in entries)
            {
                if (entry is null)
                    continue;
                var track = 0;
                if (entry["track"] is { } which)
                {
                    var found = host.Tracks.FirstOrDefault(t => t.Part == (int?)which["part"] && t.Staff == (int?)which["staff"]
                        && t.Voice == (int?)which["voice"]);
                    if (found is null)
                        continue;
                    track = found.Id;
                }
                host.Instances.Add(new Instance
                {
                    Section = (int?)entry["section"] ?? 0,
                    Bar = (int?)entry["bar"] ?? 0,
                    Bars = (int?)entry["bars"] ?? 0,
                    Times = Math.Max(1, (int?)entry["times"] ?? 1),
                    Automation = (bool?)entry["automation"] ?? true,
                    Track = track,
                });
            }
        }
        var read = new List<(Section Section, JsonNode Entry)>();
        foreach (var entry in sections)
        {
            if (entry is null || (int?)entry["id"] is not { } id || !files.TryGetValue(BodyFile(id), out var xml))
                continue;
            Score body;
            try
            {
                body = MusicXml.Read(Encoding.UTF8.GetString(xml));
            }
            catch (Exception e) when (e is Unreadable or System.Xml.XmlException or InvalidDataException)
            {
                continue;
            }
            body.Root = piece;
            body.Names = piece.Names;
            // As many bars as it had, and a tempo only where one was put.
            var bars = Math.Max(1, (int?)entry["bars"] ?? body.Bars.Count);
            body.EnsureBars(bars);
            if (entry["last"] is JsonArray { Count: 2 } cut && (long?)cut[0] is { } num && (long?)cut[1] is { } den && den > 0)
                body.Bars[^1].Length = new Fraction(num, den);
            var tempos = (entry["tempos"] as JsonArray)?.Select(t => (int?)t ?? -1).ToHashSet() ?? new HashSet<int>();
            for (var bar = 0; bar < body.Bars.Count; bar++)
                if (!tempos.Contains(bar))
                    body.Bars[bar].Tempo = null;
            // Its tracks are the piece's: one the piece's score lost, having
            // nothing in it there, is the piece's again.
            foreach (var track in body.Tracks)
            {
                var same = piece.Tracks.FirstOrDefault(t => t.Part == track.Part && t.Staff == track.Staff && t.Voice == track.Voice);
                if (same is null)
                {
                    same = new Track
                    {
                        Id = next++, Name = track.Name, PartName = track.PartName, Part = track.Part, Staff = track.Staff,
                        Voice = track.Voice, Clef = track.Clef, Program = track.Program,
                        Instrument = track.Instrument, Chromatic = track.Chromatic, Diatonic = track.Diatonic,
                    };
                    var after = piece.Tracks.FindLastIndex(t => t.Part == track.Part);
                    piece.Tracks.Insert(after < 0 ? piece.Tracks.Count : after + 1, same);
                }
                track.Id = same.Id;
            }
            var section = new Section
            {
                Id = id, Name = (string?)entry["name"] ?? $"Section {id}", Body = body, Loops = (bool?)entry["loops"] ?? true,
            };
            piece.Sections.Add(section);
            read.Add((section, entry));
        }
        piece.EnsureBars(piece.Bars.Count);
        piece.Mirror(piece);
        foreach (var (section, entry) in read)
            Instances(section.Body, entry["instances"]);
        Instances(piece, list["instances"]);
        piece.Reflow();
    }
}
