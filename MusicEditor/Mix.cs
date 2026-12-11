using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lightspeed.MusicEditor;

/// <summary>A plugin on a strip: which one, and its state as it was
/// last read from the plugin. The state is kept in a file of its own
/// beside the mix, named here.</summary>
public sealed class PluginSetting
{
    public string Id { get; set; } = "";
    public string StateFile { get; set; } = "";

    [JsonIgnore]
    public byte[]? State { get; set; }

    /// <summary>Whether this is the instrument every track starts with,
    /// written down because its patch was changed: a step of undo from
    /// before it was written down means this one, and not none.</summary>
    [JsonIgnore]
    public bool FromDefault { get; set; }
}

/// <summary>A send: to which bus, to which of its inputs (0 the main
/// one, 1 to 3 the sidechains), and how loud in dB.</summary>
public sealed class SendSetting
{
    public int Bus { get; set; }
    public int Port { get; set; }
    public double Db { get; set; }
}

/// <summary>A point of an automation lane: the bar it is in and how far
/// into it, as a fraction of a whole note, as a note's place is; its
/// value; and how the lane gets from it to the next point: 0 holding,
/// 1 in a straight line, 2 slowly at first, 3 slowly at the end.</summary>
public sealed class LanePoint
{
    public int Bar { get; set; }
    public long Num { get; set; }
    public long Den { get; set; } = 1;
    public double Value { get; set; }
    public int Shape { get; set; } = 1;

    [JsonIgnore]
    public Fraction Offset => new(Num, Den);

    public LanePoint Clone() => new() { Bar = Bar, Num = Num, Den = Den, Value = Value, Shape = Shape };
}

/// <summary>An automation lane of a strip. Its target is 0 the fader,
/// whose values are dB; 1 the pan, from -1 to 1; 2 a parameter of the
/// strip's instrument, and 3 one of its effect's, found by the name the
/// plugin gives it, with values as the plugin has them. A point belongs
/// to its bar, so a bar played twice plays its points twice.</summary>
public sealed class LaneSetting
{
    public const int Gain = 0, Pan = 1, Instrument = 2, Effect = 3;

    public int Target { get; set; }

    /// <summary>The parameter's name, as its plugin names it; empty
    /// for the fader and the pan.</summary>
    public string Name { get; set; } = "";

    /// <summary>The section whose timeline the lane is in, by its id; 0
    /// is the piece's own. A section's lane is played wherever the
    /// section is put with its automation followed.</summary>
    public int Section { get; set; }
    public List<LanePoint> Points { get; set; } = new();

    public LaneSetting Clone() =>
        new() { Target = Target, Name = Name, Section = Section, Points = Points.Select(p => p.Clone()).ToList() };

    public bool SameAs(LaneSetting other) =>
        Target == other.Target && Name == other.Name && Section == other.Section && Points.Count == other.Points.Count
        && Points.Zip(other.Points).All(p => p.First.Bar == p.Second.Bar && p.First.Offset == p.Second.Offset
                                               && p.First.Value == p.Second.Value && p.First.Shape == p.Second.Shape);
}

/// <summary>A statement of a track's audio (Rory, 11 December 2026):
/// audio is edited by saying what is done to it and where, and never by
/// changing its samples. A statement is at a place in the timeline, as
/// a lane's point is, and is heard there. A volume, in dB, and a rate,
/// 1 being the sound as it is, are points of curves, each getting to
/// the next of its kind by its shape. A play plays a stretch from
/// somewhere else, so many times: what is heard between two places, or
/// the file as it is there. A reverse lasts until the end that follows
/// it. The file (Rory, 12 December 2026) says where in the file the
/// sound is read from, to its end or to a place in it, past which is
/// silence: it is what trims and cuts, and every item has one. A resync
/// puts the sound where it would have been had nothing been done since
/// the file was last said. CalmDAW's engine\src\audio.rs says exactly
/// what each does.</summary>
public sealed class AudioStatement
{
    public const int Volume = 0, Rate = 1, Reverse = 2, Play = 3, End = 4, Resync = 5, File = 6;
    public static readonly string[] Kinds = { "Volume", "Rate", "Reverse", "Play", "End", "Resync", "File" };

    public int Kind { get; set; }

    /// <summary>Where it is, in seconds from where its audio starts
    /// (Rory, 11 December 2026). Where the audio's statements follow
    /// the tempo (<see cref="AudioSetting.Synced"/>) they are seconds
    /// at 120 quarter notes a minute, so half a beat each, and are
    /// heard 120 / tempo times as far in; otherwise they are seconds
    /// as heard, whatever the tempo.</summary>
    public double Seconds { get; set; }

    /// <summary>A volume's dB, a rate, or how many times a play is played.</summary>
    public double Value { get; set; }
    public int Shape { get; set; } = 1;

    /// <summary>A play's stretch: where it starts and where it ends,
    /// in seconds as the statement's own place is. The file's are
    /// seconds of the file itself, whatever the tempo.</summary>
    public double From { get; set; }
    public double To { get; set; }

    /// <summary>The file with no end: it is read to its own.</summary>
    public bool Open { get; set; }

    /// <summary>What was heard does not give way to what this brings
    /// over CalmDAW's 4 milliseconds: it is cut, there (Rory, 12
    /// December 2026). A play's, a resync's, the file's.</summary>
    public bool Sudden { get; set; }
    public bool Backwards { get; set; }

    /// <summary>A play of the file as it is, and not as it is heard.</summary>
    public bool Original { get; set; }

    /// <summary>Whether it is a point of a curve, and so has a shape.</summary>
    [JsonIgnore]
    public bool Curved => Kind is Volume or Rate;

    /// <summary>Whether there is anything of it to ask: an end, a
    /// reverse and a resync are only where they are.</summary>
    [JsonIgnore]
    public bool Valued => Kind is Volume or Rate or Play;

    /// <summary>Whether it changes what is read, and so can cut.</summary>
    [JsonIgnore]
    public bool Joins => Kind is Play or Resync or File;

    /// <summary>The file from its start, to its end, said where the
    /// audio starts: what every item has until something is done to it.</summary>
    [JsonIgnore]
    public bool Whole => Kind == File && Seconds == 0 && From == 0 && Open && !Sudden;

    public static AudioStatement TheFile() => new() { Kind = File, Open = true };

    /// <summary>How the engine is told of a play backwards, of the file
    /// as it is, and of a cut.</summary>
    [JsonIgnore]
    public int Flags => (Backwards ? 1 : 0) | (Original || Open ? 2 : 0) | (Sudden && Joins ? 4 : 0);

    public AudioStatement Clone() => (AudioStatement)MemberwiseClone();

    /// <summary>Takes what another statement is, and stays where it is.</summary>
    public void Take(AudioStatement other)
    {
        (Kind, Value, Shape, Open, Backwards, Original) = (other.Kind, other.Value, other.Shape, other.Open, other.Backwards, other.Original);
        (From, To, Sudden) = (other.From, other.To, other.Sudden);
    }

    public bool SameAs(AudioStatement other) =>
        Kind == other.Kind && Seconds == other.Seconds && Value == other.Value && Shape == other.Shape
        && From == other.From && To == other.To && Open == other.Open && Backwards == other.Backwards && Original == other.Original
        && Sudden == other.Sudden;

    /// <summary>A rate as it is said and typed: "1", "0.5".</summary>
    public static string RateText(double rate) => rate.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>The statement in words: "volume minus 6 dB, linear",
    /// "rate 0.5, hold", "play bar 1 beat 1 to bar 1 beat 2, 3 times",
    /// "resync", "file from 0.5 s to 3 s"; one that cuts says so after,
    /// "resync, no crossfade".</summary>
    /// <param name="where">A place, as seconds from the audio's start, in words.</param>
    public string Said(Func<double, string> where) => Words(where) + (Sudden && Joins ? ", no crossfade" : "");

    /// <summary>Statements read one after another, those alike that
    /// follow one another said once with how many (Rory, 12 December
    /// 2026): "3 ends", "2 of play bar 1 beat 1 to bar 1 beat 2".</summary>
    public static string SaidAll(IReadOnlyList<AudioStatement> statements, Func<double, string> where)
    {
        var said = new List<string>();
        for (var i = 0; i < statements.Count;)
        {
            var text = statements[i].Said(where);
            var count = 1;
            while (i + count < statements.Count && statements[i + count].Said(where) == text)
                count++;
            said.Add(count == 1 ? text : statements[i].Kind == End && text == "end" ? $"{count} ends" : $"{count} of {text}");
            i += count;
        }
        return string.Join(", ", said);
    }

    private string Words(Func<double, string> where) => Kind switch
    {
        File => $"file from {AudioView.SecondsText(From)}" + (Open ? "" : $" to {AudioView.SecondsText(To)}"),
        Volume => $"volume {Mixer.Db(Value)}, {EnvelopeView.Shapes[Math.Clamp(Shape, 0, 3)]}",
        Rate => $"rate {RateText(Value)}, {EnvelopeView.Shapes[Math.Clamp(Shape, 0, 3)]}",
        Play when Open => $"play the file from {where(From)}",
        Play => $"play {(Original ? "the file from " : "")}{where(From)} to {where(To)}"
            + (Value > 1 ? $", {Value.ToString("0", CultureInfo.InvariantCulture)} times" : "") + (Backwards ? ", backwards" : ""),
        _ => Kinds[Math.Clamp(Kind, 0, Kinds.Length - 1)].ToLowerInvariant(),
    };

    /// <summary>A value typed for a kind of statement, or null. A volume
    /// is dB, "minus 6", "-6 dB", "off"; a rate is "0.5", "50%", or a
    /// pitch in semitones, "-12 st"; a play's is how many times.</summary>
    public static double? Parse(int kind, string text)
    {
        text = text.Trim().ToLowerInvariant();
        double? Number(string from)
        {
            var end = 0;
            while (end < from.Length && (char.IsAsciiDigit(from[end]) || from[end] is '-' or '.' or '+'))
                end++;
            return double.TryParse(from[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;
        }
        switch (kind)
        {
            case Volume:
                if (text.StartsWith("off"))
                    return -90;
                var db = text.StartsWith("minus") ? -Number(text[5..].Trim()) : text.StartsWith("plus") ? Number(text[4..].Trim()) : Number(text);
                return db is { } level ? Math.Clamp(level, -90, 24) : null;
            case Rate:
                if (text.StartsWith("rate"))
                    text = text[4..].Trim();
                if (Number(text) is not { } rate)
                    return null;
                if (text.Contains("st") || text.Contains("semi"))
                    rate = Math.Pow(2, rate / 12);
                else if (text.Contains('%'))
                    rate /= 100;
                return rate is >= 0 and <= 16 ? rate : null;
            case Play:
                return Number(text) is { } times && times >= 1 && times <= 4096 ? Math.Round(times) : null;
            default:
                return 0;
        }
    }

    /// <summary>Whether, among these statements, a stretch would play
    /// itself, by whatever way round: a play of what is heard, whose
    /// stretch takes in where it is itself heard, or where a play is
    /// heard that plays it. Worked out as though every rate were 1, so
    /// it may say so of statements the engine would manage; what the
    /// engine cannot manage it plays as silence.</summary>
    public static bool PlaysItself(IReadOnlyList<AudioStatement> statements)
    {
        var plays = statements.Where(s => s.Kind == Play && !s.Original && !s.Open && s.To > s.From)
            .Select(s => (s.From, s.To, Heard: s.Seconds, Until: s.Seconds + (s.To - s.From) * Math.Max(1, s.Value))).ToList();
        // 1 on the way, 2 done. Stretches that only touch do not play each other.
        var seen = new int[plays.Count];
        bool Round(int at)
        {
            if (seen[at] != 0)
                return seen[at] == 1;
            seen[at] = 1;
            for (var other = 0; other < plays.Count; other++)
                if (plays[at].From < plays[other].Until - 1e-9 && plays[other].Heard < plays[at].To - 1e-9 && Round(other))
                    return true;
            seen[at] = 2;
            return false;
        }
        return Enumerable.Range(0, plays.Count).Any(Round);
    }
}

/// <summary>The time of a timeline, for audio: how many seconds in a
/// place is, by the tempo of each bar, taking no repeat; and where an
/// audio item's statements are, which are kept in seconds.</summary>
public sealed class AudioClock
{
    /// <summary>The finest a place worked out from seconds is: a
    /// 5040th of a quarter note, which every tuplet to a septuplet and
    /// every note value to a 64th divides.</summary>
    public const long Finest = 20160;

    private readonly List<(Fraction At, double Bpm)> _tempo = new();

    public AudioClock(Score score)
    {
        _tempo.Add((Fraction.Zero, score.TempoAt(0)));
        for (var bar = 1; bar < score.Bars.Count; bar++)
            if (score.Bars[bar].Tempo is { } tempo)
                _tempo.Add((score.Absolute(new Pos(bar, Fraction.Zero)), tempo));
    }

    public static Fraction Rounded(double whole) => new((long)Math.Round(whole * Finest), Finest);

    /// <summary>How many seconds from the start a place is, as time in whole notes.</summary>
    public double SecondsAt(Fraction at)
    {
        var seconds = 0.0;
        for (var i = 0; i < _tempo.Count; i++)
        {
            var until = i + 1 < _tempo.Count && _tempo[i + 1].At < at ? _tempo[i + 1].At : at;
            seconds += (until - _tempo[i].At).ToDouble() * 240 / _tempo[i].Bpm;
            if (until == at)
                break;
        }
        return seconds;
    }

    /// <summary>The place so many seconds from the start.</summary>
    public Fraction At(double seconds)
    {
        var from = 0;
        while (from + 1 < _tempo.Count && SecondsAt(_tempo[from + 1].At) <= seconds)
            from++;
        return _tempo[from].At + Rounded((seconds - SecondsAt(_tempo[from].At)) * _tempo[from].Bpm / 240);
    }

    /// <summary>Where in the timeline a statement of an audio item is
    /// heard, the item starting at <paramref name="start"/>: with the
    /// tempo, a whole note for every 2 of its seconds, as at 120; otherwise so
    /// many seconds after the start as the tempo has them.</summary>
    public Fraction Place(bool synced, Fraction start, double seconds) =>
        synced ? start + Rounded(seconds / 2) : At(SecondsAt(start) + seconds);

    /// <summary>A place of the timeline as a statement's seconds.</summary>
    public double Seconds(bool synced, Fraction start, Fraction at) =>
        synced ? (at - start).ToDouble() * 2 : SecondsAt(at) - SecondsAt(start);
}

/// <summary>Audio on a track: a sound file, where it starts in the
/// timeline, and its statements. The file is never changed: what is
/// heard is the file read through the statements, which CalmDAW works
/// out again whenever they change. It belongs to a part's strip, and so
/// is heard through the track's effect, fader and sends, beside its
/// instrument.</summary>
public sealed class AudioSetting
{
    public int Id { get; set; }
    public string Name { get; set; } = "";

    /// <summary>The sound file, by its whole path.</summary>
    public string File { get; set; } = "";

    /// <summary>The name the sound file is kept by inside the project's
    /// own file, beside the mix: a project carries its audio, so that it
    /// opens on a machine that has not the file where it was.</summary>
    public string Kept { get; set; } = "";
    public int Bar { get; set; }
    public long Num { get; set; }
    public long Den { get; set; } = 1;

    /// <summary>The section whose timeline it is in, by its id; 0 is the piece's own.</summary>
    public int Section { get; set; }

    /// <summary>For the sample of a sampler of the track's instrument
    /// (Rory, 11 December 2026), the sampler's module, as CalmSynth
    /// numbers it; null for audio on the track's timeline. A sample is
    /// in no timeline: it is played by the track's notes, and its
    /// statements are from its own start. What they make is given to
    /// the sampler in place of what it plays, and its file is left.</summary>
    public int? Module { get; set; }

    /// <summary>Whether its statements follow the tempo, as notes do,
    /// or stay so many seconds in whatever the tempo (Rory, 11 December
    /// 2026). The audio itself runs at its own speed either way.</summary>
    public bool Synced { get; set; } = true;
    public List<AudioStatement> Statements { get; set; } = new();

    [JsonIgnore]
    public Fraction Offset => new(Num, Den);

    /// <summary>Whether nothing is done to the sound: it is its file.</summary>
    [JsonIgnore]
    public bool Plain => Statements.All(s => s.Whole);

    /// <summary>Every item says its file somewhere (Rory, 12 December
    /// 2026): one that does not is given the whole of it, where it
    /// starts. A play of the file with no end, as the file was first
    /// said, is the file.</summary>
    public void Ensure()
    {
        foreach (var statement in Statements.Where(s => s.Kind == AudioStatement.Play && s.Open))
            (statement.Kind, statement.Value) = (AudioStatement.File, 0);
        if (!Statements.Any(s => s.Kind == AudioStatement.File))
            Statements.Insert(0, AudioStatement.TheFile());
    }

    /// <summary>Moves the statements from one of the list on, as far as
    /// the next that says the file, by so many seconds heard: what
    /// follows the file being said goes with the sound it was put on
    /// when that sound is heard earlier or later (Rory, 12 December
    /// 2026), a trim or a cut being a change to where everything after
    /// it is. None goes before <paramref name="floor"/>, where the file
    /// is said: what was on sound now cut away is left there. A play
    /// of what is heard from there on goes too.</summary>
    /// <param name="heard">A statement's seconds as seconds heard from
    /// where the audio starts, and <paramref name="unheard"/> back.</param>
    /// <param name="was">Where the file was said before, as a statement's seconds.</param>
    public void Shift(int first, double by, double floor, double was, Func<double, double> heard, Func<double, double> unheard,
        ICollection<AudioStatement>? leave = null)
    {
        if (by == 0)
            return;
        double Moved(double seconds) => unheard(Math.Max(heard(floor), heard(seconds) + by));
        for (var i = Math.Max(first, 0); i < Statements.Count && Statements[i].Kind != AudioStatement.File; i++)
        {
            var statement = Statements[i];
            if (leave?.Contains(statement) == true)
                continue;
            if (statement.Kind == AudioStatement.Play && !statement.Original && statement.From >= was)
                (statement.From, statement.To) = (Moved(statement.From), Moved(statement.To));
            statement.Seconds = Moved(statement.Seconds);
        }
    }

    public AudioSetting Clone() => new()
    {
        Id = Id, Name = Name, File = File, Kept = Kept, Bar = Bar, Num = Num, Den = Den, Section = Section, Synced = Synced, Module = Module,
        Statements = Statements.Select(s => s.Clone()).ToList(),
    };

    public bool SameAs(AudioSetting other) =>
        Id == other.Id && Name == other.Name && File == other.File && Bar == other.Bar && Offset == other.Offset
        && Section == other.Section && Synced == other.Synced && Module == other.Module && Statements.Count == other.Statements.Count
        && Statements.Zip(other.Statements).All(s => s.First.SameAs(s.Second));
}

/// <summary>One strip of the mixer as it is set: a part's, a bus's, or
/// the master's.</summary>
public class StripSetting
{
    public double Db { get; set; }

    /// <summary>-1 is left, 1 right.</summary>
    public double Pan { get; set; }
    public bool Mute { get; set; }
    public bool Solo { get; set; }

    /// <summary>Whether the strip's effect is passed over.</summary>
    public bool Bypass { get; set; }

    /// <summary>The strip's instrument, where its patch is its own. A
    /// part with none here has the one every track starts with, a
    /// CalmSynth playing a filtered saw, which is not written down
    /// until its patch is changed.</summary>
    public PluginSetting? Instrument { get; set; }
    public PluginSetting? Effect { get; set; }

    /// <summary>The part whose instrument this part's is the same as
    /// (Rory, 11 December 2026), by its number: the two have one patch
    /// between them, each in a CalmSynth of its own, and a change to
    /// either is a change to both for as long as this says so. In a
    /// file it is the part's place among the score's parts.</summary>
    public int? Follows { get; set; }

    /// <summary>The bus the strip's output goes to; -1 is the master,
    /// and -2 nowhere but its sends.</summary>
    public int Output { get; set; } = -1;

    /// <summary>Which input of the bus its output goes to: 0 the bus's
    /// own, 1 to 3 the sidechains of its effect (Rory, 10 December
    /// 2026). To the master, or to nothing, there is only the one.</summary>
    public int OutputPort { get; set; }
    public List<SendSetting> Sends { get; set; } = new();
    public List<LaneSetting> Lanes { get; set; } = new();

    /// <summary>The audio on the track, a part's alone.</summary>
    public List<AudioSetting> Audio { get; set; } = new();

    /// <summary>Copies the settings into another strip's. The plugins
    /// are not copied but shared: a <see cref="PluginSetting"/> is one
    /// plugin as it was once put on a strip, and wherever it is kept, as
    /// in a step of undo, it is that plugin, with its state as last read.</summary>
    public void CopyTo(StripSetting other)
    {
        (other.Db, other.Pan, other.Mute, other.Solo, other.Output, other.Bypass) = (Db, Pan, Mute, Solo, Output, Bypass);
        other.OutputPort = OutputPort;
        (other.Instrument, other.Effect, other.Follows) = (Instrument, Effect, Follows);
        other.Sends = Sends.Select(s => new SendSetting { Bus = s.Bus, Port = s.Port, Db = s.Db }).ToList();
        other.Lanes = Lanes.Select(l => l.Clone()).ToList();
        other.Audio = Audio.Select(a => a.Clone()).ToList();
    }

    public bool SameAs(StripSetting other) =>
        Db == other.Db && Pan == other.Pan && Mute == other.Mute && Solo == other.Solo && Output == other.Output
        && OutputPort == other.OutputPort && Bypass == other.Bypass && ReferenceEquals(Instrument, other.Instrument) && ReferenceEquals(Effect, other.Effect)
        && Follows == other.Follows
        && Sends.Count == other.Sends.Count
        && Sends.All(s => other.Sends.Any(o => o.Bus == s.Bus && o.Port == s.Port && o.Db == s.Db))
        && Lanes.Count == other.Lanes.Count && Lanes.Zip(other.Lanes).All(l => l.First.SameAs(l.Second))
        && Audio.Count == other.Audio.Count && Audio.Zip(other.Audio).All(a => a.First.SameAs(a.Second));
}

public sealed class BusSetting : StripSetting
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

/// <summary>The mix: what each part's strip, each bus, and the master
/// are set to. It is kept apart from the score, so that undo, which
/// copies the score, carries none of it; a part taken out of the score
/// keeps its strip here for when it comes back.</summary>
public sealed class Mix
{
    public Dictionary<int, StripSetting> Parts { get; set; } = new();
    public List<BusSetting> Buses { get; set; } = new();
    public StripSetting Master { get; set; } = new();

    /// <summary>The mix as it is, to keep with a step of undo.</summary>
    public Mix Clone()
    {
        var copy = new Mix();
        foreach (var (part, setting) in Parts)
            setting.CopyTo(copy.Parts[part] = new StripSetting());
        foreach (var bus in Buses)
        {
            var kept = new BusSetting { Id = bus.Id, Name = bus.Name };
            bus.CopyTo(kept);
            copy.Buses.Add(kept);
        }
        Master.CopyTo(copy.Master);
        return copy;
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(Mix))]
public sealed partial class MixJsonContext : JsonSerializerContext
{
}

/// <summary>What the mixer acts on: a part of the score, a bus, or the
/// master.</summary>
public readonly record struct StripRef(char Kind, int Id)
{
    public static StripRef Part(int part) => new('p', part);
    public static StripRef Bus(int id) => new('b', id);
    public static readonly StripRef Master = new('m', 0);
    public bool IsPart => Kind == 'p';
    public bool IsBus => Kind == 'b';
    public bool IsMaster => Kind == 'm';
}

/// <summary>The mix as the engine has it: a strip for every part of the
/// score and every bus, set as <see cref="Mix"/> says, and kept so as
/// the score and the mix change.</summary>
public sealed class Mixer
{
    public const string InstrumentId = "com.calmcomputers.calmsynth";
    public const string EffectId = "com.calmcomputers.calmsynth.effect";
    public const string MixFile = "mix.json";

    private readonly IEngine _engine;
    private readonly Func<string> _pluginPath;
    private readonly Dictionary<int, int> _partStrips = new();
    private readonly Dictionary<int, int> _busStrips = new();
    private readonly Dictionary<int, bool> _bypassed = new();

    /// <summary>What an instrument no one has touched saves as, read
    /// from the first one made: a part whose instrument still saves as
    /// this has nothing of its own to keep.</summary>
    private string? _untouched;

    private static byte[]? _defaultState;

    /// <summary>The state of the instrument every track starts with: the
    /// patch built into this assembly, saw.calmsynth, a saw through a
    /// low pass that opens with each note, as a plugin's saved state has
    /// a patch: eight bytes of length, then JSON holding the patch
    /// file's text (CalmSynth's docs/plugin/clap.md, section 11).</summary>
    public static byte[] DefaultState => _defaultState ??= StateOf("saw.calmsynth");

    /// <summary>The state of an instrument that starts as CalmSynth
    /// itself starts: the player's own init patch. No state at all,
    /// which a plugin given none makes of itself.</summary>
    public static readonly byte[] OwnStart = Array.Empty<byte>();

    /// <summary>A patch built into this assembly as a plugin's saved
    /// state has one.</summary>
    public static byte[] StateOf(string resource)
    {
        {
            using var stream = typeof(Mixer).Assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidOperationException($"{resource} is not built in");
            var patch = new StreamReader(stream).ReadToEnd();
            var json = new System.Text.Json.Nodes.JsonObject
            {
                ["version"] = "0.1.0",
                ["params"] = new System.Text.Json.Nodes.JsonObject(),
                ["fields"] = new System.Text.Json.Nodes.JsonObject { ["patch"] = patch },
                ["slots"] = new System.Text.Json.Nodes.JsonArray(),
            };
            var text = System.Text.Encoding.UTF8.GetBytes(json.ToJsonString());
            return BitConverter.GetBytes((ulong)text.Length).Concat(text).ToArray();
        }
    }

    /// <summary>Whether a part's instrument plays one note at a time: its
    /// CalmSynth's patch says so, in its note's polyphony.</summary>
    public bool Mono(int part) =>
        StripOfPart(part) is { } strip && MonoState(_engine.PluginState(strip, effect: false));

    /// <summary>Whether the patch in a CalmSynth's saved state is mono:
    /// its polyphony is "mono with glide" or "mono retriggering", and
    /// otherwise a number of voices.</summary>
    public static bool MonoState(byte[]? state)
    {
        if (state is null || state.Length < 8)
            return false;
        try
        {
            var root = System.Text.Json.Nodes.JsonNode.Parse(state.AsSpan(8));
            var patch = System.Text.Json.Nodes.JsonNode.Parse(root!["fields"]!["patch"]!.GetValue<string>());
            string? Polyphony(System.Text.Json.Nodes.JsonNode? node) => node switch
            {
                System.Text.Json.Nodes.JsonObject o => o.TryGetPropertyValue("polyphony", out var said)
                    && said is System.Text.Json.Nodes.JsonValue value && value.TryGetValue<string>(out var text)
                        ? text
                        : o.Select(p => Polyphony(p.Value)).FirstOrDefault(t => t is not null),
                System.Text.Json.Nodes.JsonArray a => a.Select(Polyphony).FirstOrDefault(t => t is not null),
                _ => null,
            };
            return Polyphony(patch)?.StartsWith("mono", StringComparison.OrdinalIgnoreCase) == true;
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException
                                      or NullReferenceException or FormatException)
        {
            return false;
        }
    }

    /// <summary>A saved state's patch with its name taken out, which the
    /// track gives it: two states with the same patch come out the same.
    /// A state that cannot be read so comes out as itself.</summary>
    internal static string Patch(byte[]? state)
    {
        if (state is null)
            return "";
        try
        {
            var root = System.Text.Json.Nodes.JsonNode.Parse(state.AsSpan(8));
            var patch = System.Text.Json.Nodes.JsonNode.Parse(root!["fields"]!["patch"]!.GetValue<string>())!.AsObject();
            patch.Remove("name");
            return patch.ToJsonString();
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException
                                      or NullReferenceException or FormatException)
        {
            return Convert.ToBase64String(state);
        }
    }

    public Mixer(IEngine engine, Func<string> pluginPath)
    {
        _engine = engine;
        _pluginPath = pluginPath;
    }

    public Mix Mix { get; private set; } = new();

    /// <summary>Called just before a plugin is made for a strip, as its
    /// instrument or (true) its effect: the program tells the instance
    /// which controller is its own.</summary>
    public Action<StripRef, bool>? BeforeLoad { get; set; }

    /// <summary>Counts every change to the mix, so the program knows
    /// there is something to save.</summary>
    public long Version { get; private set; }

    public void Touch() => Version++;

    /// <summary>Where CalmSynth's plugin is: the setting, or the folder
    /// the CLAP standard names, where CalmSynth's own program puts it.</summary>
    public static string UsualPluginPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Programs", "Common", "CLAP", "CalmSynth", "CalmSynth.clap");

    public int? StripOf(StripRef strip) => strip.Kind switch
    {
        'p' => _partStrips.TryGetValue(strip.Id, out var s) ? s : null,
        'b' => _busStrips.TryGetValue(strip.Id, out var s) ? s : null,
        _ => 0,
    };

    public int? StripOfPart(int part) => StripOf(StripRef.Part(part));

    public StripSetting Setting(StripRef strip) => strip.Kind switch
    {
        'p' => Mix.Parts.TryGetValue(strip.Id, out var s) ? s : Mix.Parts[strip.Id] = new StripSetting(),
        'b' => Mix.Buses.First(b => b.Id == strip.Id),
        _ => Mix.Master,
    };

    public static float Gain(double db) => db <= -90 ? 0 : (float)Math.Pow(10, db / 20);

    /// <summary>What a strip's plugins could not be loaded for, said
    /// once by the program and then forgotten.</summary>
    public List<string> Problems { get; } = new();

    /// <summary>Replaces the mix, as when a file is opened: every strip
    /// the engine has goes, and <see cref="Reconcile"/> makes them anew.</summary>
    public void Load(Mix mix)
    {
        foreach (var strip in _partStrips.Values.Concat(_busStrips.Values))
            _engine.RemoveStrip(strip);
        _partStrips.Clear();
        _busStrips.Clear();
        _bypassed.Clear();
        _seen.Clear();
        _again.Clear();
        _fresh.Clear();
        _joined.Clear();
        _clipsSent.Clear();
        _engine.ClearPlugin(0, effect: true);
        Mix = mix;
        Links++;
        Apply(StripRef.Master, 0, fresh: true);
    }

    /// <summary>Makes the engine's strips those of the score's parts and
    /// the mix's buses: a strip for each that has none, and none for a
    /// part or bus that is gone. A part that goes keeps its settings,
    /// with its plugins' states as they were, for an undo to bring back.</summary>
    public void Reconcile(Score score)
    {
        var parts = score.Tracks.Select(t => t.Part).Distinct().ToList();
        foreach (var gone in _partStrips.Keys.Where(p => !parts.Contains(p)).ToList())
        {
            Capture(StripRef.Part(gone));
            // Its sounds go with its strip.
            foreach (var clip in _clipsSent.Keys.Where(c => c.Strip == _partStrips[gone]).ToList())
                _clipsSent.Remove(clip);
            _engine.RemoveStrip(_partStrips[gone]);
            _partStrips.Remove(gone);
        }
        foreach (var gone in _busStrips.Keys.Where(b => Mix.Buses.All(bus => bus.Id != b)).ToList())
        {
            // Its effect's state was read as the bus was taken out of the mix.
            _engine.RemoveStrip(_busStrips[gone]);
            _busStrips.Remove(gone);
        }
        var made = new List<StripRef>();
        foreach (var bus in Mix.Buses.Where(b => !_busStrips.ContainsKey(b.Id)))
        {
            _busStrips[bus.Id] = _engine.AddStrip(bus: true);
            made.Add(StripRef.Bus(bus.Id));
        }
        foreach (var part in parts.Where(p => !_partStrips.ContainsKey(p)))
        {
            _partStrips[part] = _engine.AddStrip(bus: false);
            made.Add(StripRef.Part(part));
        }
        // Their plugins are made one by one and started together, each on a thread of its
        // own: a patch is built as its plugin starts, and a file of many opens as fast as
        // the machine's processors allow, and not one patch after another.
        foreach (var strip in made)
            Apply(strip, StripOf(strip)!.Value, fresh: true, together: true);
        if (made.Count > 0)
        {
            foreach (var problem in _engine.StartPlugins())
                Trouble(problem);
            foreach (var strip in _unread)
                _untouched ??= _engine.PluginState(strip, effect: false) is { } state ? Patch(state) : null;
            _unread.Clear();
        }
        Links++;
        // Routing last, once every strip a send might name is there.
        foreach (var strip in made)
            Route(strip);
        foreach (var part in parts)
            _engine.SetStripName(_partStrips[part], score.Tracks.First(t => t.Part == part) is var t && t.PartName.Length > 0 ? t.PartName : t.Name);
        foreach (var bus in Mix.Buses)
            _engine.SetStripName(_busStrips[bus.Id], bus.Name);
        ApplyMutes();
    }

    /// <summary>Sets a strip's fader, pan, and, on a strip just made,
    /// its plugins.</summary>
    private void Apply(StripRef which, int strip, bool fresh, bool together = false)
    {
        var setting = Setting(which);
        _engine.SetGain(strip, Gain(setting.Db));
        _engine.SetPan(strip, (float)setting.Pan);
        // Only when it changes: the engine works its delays out again for it.
        if (_bypassed.GetValueOrDefault(strip) != setting.Bypass)
            _engine.SetBypass(strip, _bypassed[strip] = setting.Bypass);
        if (!fresh)
            return;
        if (which.IsPart)
            LoadInstrument(which, strip, setting.Instrument, together);
        if (setting.Effect is { } effect)
        {
            BeforeLoad?.Invoke(which, true);
            if ((together ? _engine.PreparePlugin(strip, true, _pluginPath(), effect.Id, effect.State)
                    : _engine.LoadPlugin(strip, true, _pluginPath(), effect.Id, effect.State)) is { } problem)
                Trouble(problem);
        }
    }

    /// <summary>Strips whose instrument is the one every track starts
    /// with and is being started with others: what such a one saves as
    /// is read once they have started.</summary>
    private readonly List<int> _unread = new();

    /// <summary>Gives a part its instrument: its own, or with none the
    /// one every track starts with. Where CalmSynth cannot be had the
    /// strip keeps the engine's own saw, and why is said once.</summary>
    private void LoadInstrument(StripRef which, int strip, PluginSetting? own, bool together = false)
    {
        BeforeLoad?.Invoke(which, false);
        // One of several that are the same instrument is made the same again.
        _again.Add(which.Id);
        _fresh.Add(which.Id);
        var state = own?.State ?? DefaultState;
        if (together)
        {
            if (_engine.PreparePlugin(strip, false, _pluginPath(), own?.Id ?? InstrumentId, state.Length == 0 ? null : state) is { } trouble)
                Trouble(trouble);
            else if (own is null)
                _unread.Add(strip);
            return;
        }
        if (_engine.LoadPlugin(strip, false, _pluginPath(), own?.Id ?? InstrumentId, state.Length == 0 ? null : state) is { } problem)
            Trouble(problem);
        else if (own is null)
            _untouched ??= Patch(_engine.PluginState(strip, effect: false));
    }

    private void Trouble(string problem)
    {
        if (!Problems.Contains(problem))
            Problems.Add(problem);
    }

    /// <summary>Sets where a strip's output and sends go.</summary>
    private void Route(StripRef which)
    {
        if (which.IsMaster || StripOf(which) is not { } strip)
            return;
        var setting = Setting(which);
        if (setting.Output < 0 || !_busStrips.ContainsKey(setting.Output))
            setting.OutputPort = 0;
        // An output to a bus's sidechain is, to the engine, no output and a send of all of
        // it there: a send is after the fader, so it is the same sound.
        var sidechained = setting.OutputPort is > 0 and < 4;
        var to = setting.Output switch
        {
            -1 => 0,
            -2 => -1,
            _ when sidechained => -1,
            var bus => _busStrips.TryGetValue(bus, out var s) ? s : 0,
        };
        void ToMaster()
        {
            // What would make a strip hear itself goes to the master instead.
            (setting.Output, setting.OutputPort, sidechained) = (-1, 0, false);
            _engine.SetOutput(strip, 0);
        }
        if (_engine.SetOutput(strip, to) is not null)
            ToMaster();
        foreach (var bus in _busStrips)
            for (var port = 0; port < 4; port++)
            {
                var send = setting.Sends.FirstOrDefault(s => s.Bus == bus.Key && s.Port == port);
                if (bus.Value == strip)
                    continue;
                var whole = sidechained && bus.Key == setting.Output && port == setting.OutputPort;
                var gain = (send is null ? 0 : Gain(send.Db)) + (whole ? 1 : 0);
                if (_engine.SetSend(strip, bus.Value, port, gain) is not null && whole)
                {
                    ToMaster();
                    _engine.SetSend(strip, bus.Value, port, send is null ? 0 : Gain(send.Db));
                }
            }
    }

    /// <summary>A strip is silent where it is muted, or where another
    /// part is soloed and it is not. Buses and the master play on.</summary>
    private void ApplyMutes()
    {
        var soloing = _partStrips.Keys.Any(p => Setting(StripRef.Part(p)).Solo);
        foreach (var (part, strip) in _partStrips)
        {
            var setting = Setting(StripRef.Part(part));
            _engine.SetMute(strip, setting.Mute || (soloing && !setting.Solo));
        }
        foreach (var (bus, strip) in _busStrips)
            _engine.SetMute(strip, Setting(StripRef.Bus(bus)).Mute);
        _engine.SetMute(0, Mix.Master.Mute);
    }

    /// <summary>A strip's settings changed: the engine is told, and the
    /// mix is something to save. Where it sends and where it goes are
    /// told only when <paramref name="routing"/> says they changed,
    /// since the engine works its delays out again for each.</summary>
    public void Changed(StripRef which, bool routing = false)
    {
        if (StripOf(which) is { } strip)
        {
            Apply(which, strip, fresh: false);
            if (routing)
                Route(which);
        }
        ApplyMutes();
        Touch();
    }

    private readonly HashSet<(int Strip, int Target, uint Param)> _lanesSent = new();

    /// <summary>Gives the engine every lane as it is played: a point is
    /// in a bar, and is played each time that bar is, at the beat the
    /// performance has the bar on. The fader's are sent as gains. A
    /// plugin's parameter is found afresh by its name each time, since
    /// the plugin may know it by another number after its patch is
    /// loaded; one the plugin no longer shows is left unplayed and kept.
    /// A point past the last bar, as one put at the double barline for
    /// where a lane is to end up, is in no bar that is played: it is
    /// played once, as far after the end as it is written.</summary>
    /// <summary>A lane's points in a timeline, with those of the
    /// sections put in it that have the lane and are followed there, in
    /// place of the timeline's own for as long as each section lasts.</summary>
    private static List<LanePoint> Along(List<LaneSetting> lanes, int target, string name, Score host, int? part, int depth = 0)
    {
        var own = host.Own?.Id ?? 0;
        var points = lanes.FirstOrDefault(l => l.Target == target && l.Name == name && l.Section == own)?.Points
            .Select(p => p.Clone()).ToList() ?? new List<LanePoint>();
        if (depth > 32)
            return points;
        foreach (var instance in host.Instances.Where(i => i.Automation))
        {
            // One in a single track is that track's instrument's alone.
            if (instance.Track != 0 && host.Tracks.FirstOrDefault(t => t.Id == instance.Track)?.Part != part)
                continue;
            if (host.Find(instance.Section) is not { } section)
                continue;
            var inner = Along(lanes, target, name, section.Body, part, depth + 1);
            if (inner.Count == 0)
                continue;
            var length = section.Body.Bars.Count;
            points.RemoveAll(p => instance.Holds(p.Bar));
            for (var time = 0; time < Math.Max(1, instance.Times); time++)
                foreach (var point in inner.Where(p => p.Bar < length))
                {
                    var copy = point.Clone();
                    copy.Bar = instance.Bar + time * length + point.Bar;
                    points.Add(copy);
                }
        }
        return points;
    }

    /// <param name="score">The timeline being heard, its sections written out.</param>
    /// <param name="host">The same timeline as it is, with its sections in it.</param>
    public void SyncLanes(Performance performance, Score score, Score? host = null)
    {
        host ??= score;
        var end = score.Absolute(new Pos(score.Bars.Count, Fraction.Zero));
        var sent = new HashSet<(int, int, uint)>();
        foreach (var which in _partStrips.Keys.Select(StripRef.Part).Concat(_busStrips.Keys.Select(StripRef.Bus))
                     .Append(StripRef.Master))
        {
            var strip = StripOf(which)!.Value;
            var all = Setting(which).Lanes;
            foreach (var kind in all.Where(l => l.Points.Count > 0).GroupBy(l => (l.Target, l.Name)))
            {
                var lane = new LaneSetting
                {
                    Target = kind.Key.Target,
                    Name = kind.Key.Name,
                    Points = Along(all, kind.Key.Target, kind.Key.Name, host, which.IsPart ? which.Id : null),
                };
                if (lane.Points.Count == 0)
                    continue;
                uint param = 0;
                if (lane.Target is LaneSetting.Instrument or LaneSetting.Effect)
                {
                    if (_engine.FindParam(strip, lane.Target == LaneSetting.Effect, lane.Name) is not { } found)
                        continue;
                    param = found.Id;
                }
                var points = new List<(double, double, int)>();
                double Played(LanePoint point) => lane.Target == LaneSetting.Gain ? Gain(point.Value) : point.Value;
                foreach (var bar in performance.Bars)
                    foreach (var point in lane.Points.Where(p => p.Bar == bar.Bar))
                        points.Add((bar.Start + point.Offset.ToDouble() * 4, Played(point), point.Shape));
                foreach (var point in lane.Points.Where(p => p.Bar >= score.Bars.Count))
                    points.Add((performance.Length + (score.Absolute(new Pos(point.Bar, point.Offset)) - end).ToDouble() * 4,
                        Played(point), point.Shape));
                if (points.Count == 0)
                    continue;
                points.Sort((a, b) => a.Item1.CompareTo(b.Item1));
                _engine.SetLane(strip, lane.Target, param, points);
                sent.Add((strip, lane.Target, param));
            }
        }
        foreach (var (strip, target, param) in _lanesSent.Where(l => !sent.Contains(l)))
            _engine.SetLane(strip, target, param, Array.Empty<(double, double, int)>());
        _lanesSent.Clear();
        _lanesSent.UnionWith(sent);
    }

    // -- Audio on the tracks --

    /// <summary>The sound files read, each by its path: the number the
    /// engine knows the sound by and how long it lasts, or why it could
    /// not be read.</summary>
    private readonly Dictionary<string, ((int Sound, double Seconds)? Read, string? Problem)> _sounds =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What each sound on each strip was last asked for as, so
    /// that only one that has changed is worked out again.</summary>
    private readonly Dictionary<(int Strip, int Clip), string> _clipsSent = new();

    /// <summary>Reads a sound file the engine does not, which reads
    /// only WAV: its samples, channels in turn, how many channels, and
    /// its rate; null where it cannot. SRUI's decoder in the program.</summary>
    public Func<string, (float[] Samples, int Channels, double Rate)?>? Decode { get; set; }

    private (int Sound, double Seconds)? Sound(string path)
    {
        if (!_sounds.TryGetValue(path, out var known))
        {
            var read = _engine.LoadSound(path, out var problem);
            if (read is null && File.Exists(path) && Decode?.Invoke(path) is { Channels: > 0, Rate: > 0 } decoded
                && _engine.NewSound(decoded.Samples, decoded.Channels, decoded.Rate) is { } sound)
                read = (sound, decoded.Samples.Length / decoded.Channels / decoded.Rate);
            _sounds[path] = known = (read, problem);
            if (read is null)
                Trouble($"Couldn't read {Path.GetFileName(path)}: {problem}");
        }
        return known.Read;
    }

    /// <summary>The sound an audio file is to the engine, read once.</summary>
    public int? SoundOf(string path) => Sound(path)?.Sound;

    /// <summary>How many seconds an audio file lasts, as it is in its
    /// file; null where it cannot be read.</summary>
    public double? Seconds(AudioSetting audio) => Sound(audio.File)?.Seconds;

    /// <summary>How many seconds a track's audio lasts as it is heard,
    /// its statements taken; null until the engine has worked it out.</summary>
    public double? Heard(int part, AudioSetting audio) =>
        StripOfPart(part) is { } strip ? _engine.ClipSeconds(strip, audio.Id) : null;

    /// <summary>Every audio item of the mix with the part it is on, in
    /// the order of the parts.</summary>
    public IEnumerable<(int Part, AudioSetting Audio)> Audio() =>
        Mix.Parts.OrderBy(p => p.Key).SelectMany(p => p.Value.Audio.Select(a => (p.Key, a)));

    /// <summary>A number no audio of the mix has.</summary>
    public int NextAudio() => Audio().Select(a => a.Audio.Id).DefaultIfEmpty(0).Max() + 1;

    /// <summary>Gives the engine the audio of the timeline being heard:
    /// each item on its part's strip, starting where the performance
    /// first has its bar, with its statements as seconds from there by
    /// the performance's tempo. Audio runs at its own speed whatever the
    /// tempo, so a statement at a bar is at the second that bar is heard.
    /// An item whose bar is not played, or whose file cannot be read, is
    /// not heard and is kept.</summary>
    /// <param name="host">The timeline being heard, as it is.</param>
    public void SyncAudio(Performance performance, Score host)
    {
        var section = host.Own?.Id ?? 0;
        var end = host.Absolute(new Pos(host.Bars.Count, Fraction.Zero));
        // The seconds a beat of the performance is at.
        double SecondsAt(double beat)
        {
            var (seconds, from, bpm) = (0.0, 0.0, 120.0);
            foreach (var (at, tempo) in performance.Tempo.OrderBy(t => t.Beat))
            {
                if (at >= beat)
                    break;
                seconds += (Math.Max(at, 0) - from) * 60 / bpm;
                (from, bpm) = (Math.Max(at, 0), tempo);
            }
            return seconds + (beat - from) * 60 / bpm;
        }
        // And the beat a second is at: after the last change of tempo, at that tempo.
        double BeatAt(double seconds)
        {
            var (from, bpm) = (0.0, 120.0);
            foreach (var (at, tempo) in performance.Tempo.OrderBy(t => t.Beat))
            {
                if (SecondsAt(Math.Max(at, 0)) >= seconds)
                    break;
                (from, bpm) = (Math.Max(at, 0), tempo);
            }
            return from + (seconds - SecondsAt(from)) * bpm / 60;
        }
        _placed.Clear();
        _beatAt = BeatAt;
        var wanted = new HashSet<(int, int)>();
        foreach (var (part, strip) in _partStrips)
            foreach (var audio in Setting(StripRef.Part(part)).Audio.Where(a => a.Section == section && a.Module is null))
            {
                var first = performance.Bars.FindIndex(b => b.Bar == audio.Bar);
                // Audio put past the last bar, as at the double barline, starts that far after the end.
                if ((first < 0 && audio.Bar < host.Bars.Count) || Sound(audio.File) is not { } sound)
                    continue;
                var start = first >= 0 ? performance.Bars[first].Start + audio.Offset.ToDouble() * 4
                    : performance.Length + (host.Absolute(new Pos(audio.Bar, audio.Offset)) - end).ToDouble() * 4;
                // A statement's seconds as seconds heard from where the audio starts: with
                // the tempo, half a beat each from there, by the tempo as it is played.
                double After(double seconds) => !audio.Synced ? Math.Max(0, seconds)
                    : Math.Max(0, SecondsAt(Math.Max(0, start + seconds * 2)) - SecondsAt(start));
                var statements = Asked(audio, After);
                wanted.Add((strip, audio.Id));
                _placed.Add((strip, audio.Id, SecondsAt(start), sound.Seconds));
                var asked = string.Join('|', statements.Select(s => FormattableString.Invariant($"{s.At:R} {s.Kind} {s.Value:R} {s.Shape} {s.From:R} {s.To:R} {s.Flags}"))
                    .Prepend(FormattableString.Invariant($"{sound.Sound} {start:R}")));
                if (_clipsSent.TryGetValue((strip, audio.Id), out var sent) && sent == asked)
                    continue;
                _clipsSent[(strip, audio.Id)] = asked;
                _engine.SetClip(strip, audio.Id, sound.Sound, start, statements);
            }
        foreach (var gone in _clipsSent.Keys.Where(c => !wanted.Contains(c)).ToList())
        {
            _engine.RemoveClip(gone.Strip, gone.Clip);
            _clipsSent.Remove(gone);
        }
    }

    /// <summary>An item's statements as the engine is given them: each
    /// when it is, in seconds heard from where the audio starts, which
    /// <paramref name="after"/> makes of a statement's own seconds; a
    /// volume as a gain; a play's stretch in seconds heard too, and the
    /// file's in the file's own.</summary>
    public static List<(double At, int Kind, double Value, int Shape, double From, double To, int Flags)> Asked(
        AudioSetting audio, Func<double, double> after) =>
        audio.Statements
            .Select(s => (At: after(s.Seconds), s.Kind,
                Value: s.Kind == AudioStatement.Volume ? (double)Gain(s.Value) : s.Value, s.Shape,
                From: s.Kind == AudioStatement.File ? Math.Max(0, s.From) : after(s.From),
                To: s.Open ? double.NaN : s.Kind == AudioStatement.File ? s.To : after(s.To), s.Flags))
            .OrderBy(s => s.At).ToList();

    /// <summary>The audio the engine was last given: its strip, its
    /// number, the second it starts on and how long its file lasts; and
    /// the beat of the performance a second is at.</summary>
    private readonly List<(int Strip, int Clip, double Start, double Seconds)> _placed = new();
    private Func<double, double>? _beatAt;

    /// <summary>The beat the last of the audio ends on, as it is heard,
    /// its statements taken: playing goes on to there where it is past
    /// the last bar. Nothing with no audio.</summary>
    public double AudioEnd() => _beatAt is null || _placed.Count == 0 ? 0
        : _placed.Max(p => _beatAt(p.Start + (_engine.ClipSeconds(p.Strip, p.Clip) ?? p.Seconds)));

    /// <summary>Puts the mix back as it was kept with a step of undo,
    /// the score being that step's already. A plugin that was on a strip
    /// then and is not now is made again from its state as it was when
    /// it was taken off; one that is on now and was not then has its
    /// state read, for the step that brings it back, and is taken off.
    /// A plugin that is on a strip both then and now is left as it is:
    /// what was done to its patch is CalmSynth's own to undo.</summary>
    public void Restore(Mix kept, Score score)
    {
        var target = kept.Clone();
        StripSetting Then(StripRef which) => which.Kind switch
        {
            'p' => target.Parts.TryGetValue(which.Id, out var s) ? s : target.Parts[which.Id] = new StripSetting(),
            'b' => target.Buses.FirstOrDefault(b => b.Id == which.Id) ?? new StripSetting(),
            _ => target.Master,
        };
        var strips = _partStrips.Keys.Select(StripRef.Part).Concat(_busStrips.Keys.Select(StripRef.Bus))
            .Append(StripRef.Master).ToList();
        var changed = new List<StripRef>();
        foreach (var which in strips)
        {
            var (now, then, strip) = (Setting(which), Then(which), StripOf(which)!.Value);
            if (!now.SameAs(then))
                changed.Add(which);
            if (now.Follows != then.Follows)
            {
                _again.Add(which.Id);
                _joined.Add(which.Id);
            }
            foreach (var effect in new[] { false, true })
            {
                var (here, there) = effect ? (now.Effect, then.Effect) : (now.Instrument, then.Instrument);
                // The step is from before the track's first instrument was
                // written down: it is that instrument still.
                if (!effect && there is null && here is { FromDefault: true })
                {
                    then.Instrument = here;
                    continue;
                }
                if (ReferenceEquals(here, there))
                    continue;
                if (here is not null)
                {
                    here.State = _engine.PluginState(strip, effect) ?? here.State;
                    _engine.ClearPlugin(strip, effect);
                }
                if (!effect && which.IsPart)
                    LoadInstrument(which, strip, there);
                else if (there is not null)
                {
                    BeforeLoad?.Invoke(which, effect);
                    if (_engine.LoadPlugin(strip, effect, _pluginPath(), there.Id, there.State) is { } problem)
                        Trouble(problem);
                }
            }
        }
        Mix = target;
        Links++;
        // Buses come and go, and a strip made anew is set as it is made.
        Reconcile(score);
        foreach (var which in changed.Where(w => StripOf(w) is not null))
        {
            Apply(which, StripOf(which)!.Value, fresh: false);
            Route(which);
        }
        ApplyMutes();
        Touch();
    }

    /// <summary>Puts a plugin on a strip, or takes it off with null.
    /// Null, or why it could not be put there.</summary>
    public string? SetPlugin(StripRef which, bool effect, string? id)
    {
        var setting = Setting(which);
        if (StripOf(which) is not { } strip)
            return "No such strip";
        if (id is null)
        {
            _engine.ClearPlugin(strip, effect);
            if (effect)
                setting.Effect = null;
            else
                setting.Instrument = null;
            Touch();
            return null;
        }
        var path = _pluginPath();
        if (!File.Exists(path))
            return "CalmSynth's plugin was not found. Install CalmSynth, or say where the plugin is in Settings.";
        BeforeLoad?.Invoke(which, effect);
        if (_engine.LoadPlugin(strip, effect, path, id, null) is { } problem)
            return problem;
        var plugin = new PluginSetting { Id = id };
        if (effect)
            setting.Effect = plugin;
        else
            setting.Instrument = plugin;
        Touch();
        return null;
    }

    /// <summary>Gives a part an instrument that starts from a state:
    /// a patch built in (<see cref="StateOf"/>), or
    /// <see cref="OwnStart"/>. A part that has its strip already has the
    /// instrument put on it now, in place of the one it had.</summary>
    public void SetInstrument(StripRef which, byte[]? state)
    {
        var setting = Setting(which);
        // An instrument of its own is no longer another part's.
        setting.Follows = null;
        Links++;
        // With none, the instrument every track starts with, which is no setting.
        setting.Instrument = state is null ? null : new PluginSetting { Id = InstrumentId, State = state };
        if (StripOf(which) is { } strip)
            LoadInstrument(which, strip, setting.Instrument);
        Touch();
    }

    // -- Parts that are the same instrument --

    /// <summary>Counts every change to which parts are the same
    /// instrument and which have strips, for the program to tell
    /// CalmSynth's controller whose requests go where.</summary>
    public long Links { get; private set; }

    /// <summary>Each part's patch as it was when the parts it is the same
    /// as were last looked at, so that the one that changed is known.</summary>
    private readonly Dictionary<int, string> _seen = new();

    /// <summary>Parts to be made the same as their fellows again from a
    /// saved state: one whose instrument was just made, or which has just
    /// become another's.</summary>
    private readonly HashSet<int> _again = new();

    /// <summary>Of those, the parts whose instrument was just made from
    /// a saved state, and the parts that have just become another's or
    /// stopped being. Where every part of a group is newly made and none
    /// has just joined, as when a file is opened, and their patches are
    /// the same, their modules are numbered the same already, and none
    /// is given a state a second time: a patch is built once as a file
    /// opens, which for a heavy one is most of the time opening takes.</summary>
    private readonly HashSet<int> _fresh = new(), _joined = new();

    /// <summary>The part a part's instrument is in the end the same as:
    /// itself, where it is no other's.</summary>
    public int Root(int part)
    {
        for (var steps = 0; steps < 64 && Mix.Parts.TryGetValue(part, out var setting) && setting.Follows is { } leader
                            && leader != part; steps++)
            part = leader;
        return part;
    }

    /// <summary>The parts that are the same instrument as a part, itself
    /// among them where there are any others: those with strips. A part
    /// whose leader has left the score is by itself until it comes back.</summary>
    public List<int> Same(int part)
    {
        var root = Root(part);
        if (!_partStrips.ContainsKey(root) || !_partStrips.ContainsKey(part))
            return new List<int>();
        var same = _partStrips.Keys.Where(p => Root(p) == root).OrderBy(p => p == root ? 0 : 1).ThenBy(p => p).ToList();
        return same.Count > 1 ? same : new List<int>();
    }

    /// <summary>Makes a part's instrument the same as another's (Rory, 11
    /// December 2026): a CalmSynth of its own, with that part's patch as
    /// it is now, and from then on what is done to either patch is done
    /// to both. CalmSynth's controller sends each change made in a tree
    /// to the others as it is made (the program's doing, from
    /// <see cref="Same"/>); <see cref="Follow"/> gives every one the
    /// same saved state to begin with, and again should they come apart.</summary>
    public void SetSame(StripRef which, int leader)
    {
        var root = Root(leader);
        if (!which.IsPart || root == which.Id)
            return;
        var state = (StripOfPart(root) is { } strip ? _engine.PluginState(strip, effect: false) : null)
            ?? Setting(StripRef.Part(root)).Instrument?.State;
        SetInstrument(which, state);
        Setting(which).Follows = root;
        _again.Add(which.Id);
        _joined.Add(which.Id);
        Links++;
    }

    /// <summary>Gives a part its instrument to itself, as it is: no longer
    /// the same as any other's. Where others were the same as it, they
    /// stay the same as each other.</summary>
    public void SetApart(StripRef which)
    {
        var heirs = Mix.Parts.Where(p => p.Value.Follows == which.Id && p.Key != which.Id).Select(p => p.Key).OrderBy(p => p).ToList();
        foreach (var heir in heirs)
            Setting(StripRef.Part(heir)).Follows = heir == heirs[0] ? Setting(which).Follows : heirs[0];
        Setting(which).Follows = null;
        Capture(which);
        Links++;
        Touch();
    }

    /// <summary>Keeps the parts that are the same instrument the same.
    /// Each has a CalmSynth of its own, and the changes made in the tree
    /// of one are sent to the others one by one, which is quick and cuts
    /// no note off; that needs a module to have the same number in each,
    /// which patches loaded from one saved state have. So parts newly the
    /// same are each given the state of the part they are the same as,
    /// that part too. And with <paramref name="settled"/>, said once the
    /// plugins have been quiet a while after a change, parts whose
    /// patches are no longer the same, as after something that could not
    /// be sent on, are each given the state of the one that changed:
    /// the one the player is in (<paramref name="prefer"/>) before any
    /// other. A patch so given starts its sounding notes afresh.</summary>
    public void Follow(bool settled, Func<int, bool>? prefer = null)
    {
        if (!settled && _again.Count == 0)
            return;
        var roots = _partStrips.Keys.Select(Root).Distinct().ToList();
        var grouped = new HashSet<int>();
        foreach (var root in roots)
        {
            var members = Same(root);
            if (members.Count == 0)
                continue;
            grouped.UnionWith(members);
            var patches = members.ToDictionary(m => m, m => Patch(_engine.PluginState(_partStrips[m], effect: false)));
            var again = members.Any(_again.Contains);
            if (again && members.All(_fresh.Contains) && !members.Any(_joined.Contains) && patches.Values.Distinct().Count() == 1)
            {
                foreach (var member in members)
                    _seen[member] = patches[member];
                continue;
            }
            var source = root;
            if (!again)
            {
                if (!settled || patches.Values.Distinct().Count() == 1)
                {
                    if (settled)
                        foreach (var member in members)
                            _seen[member] = patches[member];
                    continue;
                }
                var changed = members.Where(m => _seen.TryGetValue(m, out var seen) && seen != patches[m]).ToList();
                source = changed.FirstOrDefault(m => prefer?.Invoke(m) == true, changed.Count > 0 ? changed[0] : root);
            }
            if (_engine.PluginState(_partStrips[source], effect: false) is not { } state)
                continue;
            foreach (var member in members)
            {
                _engine.SetPluginState(_partStrips[member], false, state);
                _seen[member] = Patch(_engine.PluginState(_partStrips[member], effect: false));
            }
        }
        _again.Clear();
        _fresh.Clear();
        _joined.Clear();
        foreach (var gone in _seen.Keys.Where(p => !grouped.Contains(p)).ToList())
            _seen.Remove(gone);
    }

    /// <summary>Reads a strip's plugins' states into its settings.</summary>
    private void Capture(StripRef which)
    {
        if (StripOf(which) is not { } strip)
            return;
        var setting = Setting(which);
        if (setting.Instrument is { } instrument)
            instrument.State = _engine.PluginState(strip, effect: false) ?? instrument.State;
        // The instrument every track starts with is written down once its
        // patch is not the one it started with.
        else if (which.IsPart && _untouched is not null && _engine.PluginState(strip, effect: false) is { } state
                 && Patch(state) != _untouched)
            setting.Instrument = new PluginSetting { Id = InstrumentId, State = state, FromDefault = true };
        if (setting.Effect is { } effect)
            effect.State = _engine.PluginState(strip, effect: true) ?? effect.State;
    }

    public BusSetting AddBus(string name)
    {
        var bus = new BusSetting { Id = Mix.Buses.Count == 0 ? 1 : Mix.Buses.Max(b => b.Id) + 1, Name = name };
        Mix.Buses.Add(bus);
        Touch();
        return bus;
    }

    public void RemoveBus(int id)
    {
        // Its effect's state is read first, for an undo to bring it back with.
        Capture(StripRef.Bus(id));
        Mix.Buses.RemoveAll(b => b.Id == id);
        foreach (var setting in Mix.Parts.Values.Concat(Mix.Buses))
        {
            setting.Sends.RemoveAll(s => s.Bus == id);
            if (setting.Output == id)
                setting.Output = -1;
        }
        Touch();
    }

    /// <summary>The mix as files to keep with the score: the settings as
    /// JSON and each plugin's state, read from the plugin now. Parts are
    /// numbered as the file numbers them, in the order they come in the
    /// score; a part that is not in the score is left out. Nothing where
    /// the mix is as a new score's.</summary>
    public Dictionary<string, byte[]> Save(Score score)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var parts = score.Tracks.Select(t => t.Part).Distinct().ToList();
        var saved = new Mix { Buses = Mix.Buses, Master = Mix.Master };
        void Keep(StripRef which, string name)
        {
            Capture(which);
            var setting = Setting(which);
            // The audio itself goes in the file, each sound once however many items are of it.
            foreach (var audio in setting.Audio)
            {
                var same = setting.Audio.Concat(Audio().Select(a => a.Audio))
                    .FirstOrDefault(a => a.Kept.Length > 0 && files.ContainsKey(a.Kept) && Same(a.File, audio.File));
                if (same is not null)
                    audio.Kept = same.Kept;
                else if (System.IO.File.Exists(audio.File))
                {
                    try
                    {
                        audio.Kept = $"audio{audio.Id}{Path.GetExtension(audio.File).ToLowerInvariant()}";
                        files[audio.Kept] = System.IO.File.ReadAllBytes(audio.File);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        audio.Kept = "";
                    }
                }
            }
            foreach (var (plugin, slot) in new[] { (setting.Instrument, "instrument"), (setting.Effect, "effect") })
            {
                if (plugin is null)
                    continue;
                plugin.StateFile = plugin.State is null ? "" : $"{name}-{slot}.clapstate";
                if (plugin.State is { } state)
                    files[plugin.StateFile] = state;
            }
        }
        for (var i = 0; i < parts.Count; i++)
        {
            Keep(StripRef.Part(parts[i]), $"part{i + 1}");
            // A file numbers the parts as they come, and so the part one is the same as.
            var kept = new StripSetting();
            Setting(StripRef.Part(parts[i])).CopyTo(kept);
            kept.Follows = kept.Follows is { } leader && parts.IndexOf(leader) is var at and >= 0 ? at : null;
            saved.Parts[i] = kept;
        }
        foreach (var bus in Mix.Buses)
            Keep(StripRef.Bus(bus.Id), $"bus{bus.Id}");
        Keep(StripRef.Master, "master");
        if (IsPlain(saved))
            return new Dictionary<string, byte[]>();
        files[MixFile] = JsonSerializer.SerializeToUtf8Bytes(saved, MixJsonContext.Default.Mix);
        return files;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Where audio a project carried is put on a machine that
    /// has not its file where it was: a folder for each sound, named by
    /// what it holds, so the same sound is written once.</summary>
    public static string CarriedFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CalmComputers", "MusicEditor", "audio");

    private static bool IsPlain(StripSetting s) =>
        s.Db == 0 && s.Pan == 0 && !s.Mute && !s.Solo && !s.Bypass && s.Instrument is null && s.Effect is null && s.Follows is null && s.Output == -1
        && s.Sends.Count == 0 && s.Lanes.All(l => l.Points.Count == 0) && s.Audio.Count == 0;

    private static bool IsPlain(Mix mix) =>
        mix.Buses.Count == 0 && IsPlain(mix.Master) && mix.Parts.Values.All(IsPlain);

    /// <summary>Whether there is anything in the mix a plain MusicXML
    /// file would lose.</summary>
    public bool HasSomethingToKeep(Score score)
    {
        var parts = score.Tracks.Select(t => t.Part).Distinct().ToList();
        // An instrument whose patch has been changed is something to keep.
        foreach (var part in parts)
            Capture(StripRef.Part(part));
        return Mix.Buses.Count > 0 || !IsPlain(Mix.Master) || parts.Any(p => !IsPlain(Setting(StripRef.Part(p))));
    }

    /// <summary>The mix a file's extras hold; a new one where they hold
    /// none, or one that cannot be read.</summary>
    public static Mix Read(IReadOnlyDictionary<string, byte[]> files)
    {
        if (!files.TryGetValue(MixFile, out var json))
            return new Mix();
        Mix mix;
        try
        {
            mix = JsonSerializer.Deserialize(json, MixJsonContext.Default.Mix) ?? new Mix();
        }
        catch (JsonException)
        {
            return new Mix();
        }
        foreach (var plugin in mix.Parts.Values.Concat(mix.Buses).Append(mix.Master)
                     .SelectMany(s => new[] { s.Instrument, s.Effect }))
            if (plugin is not null && files.TryGetValue(plugin.StateFile, out var state))
                plugin.State = state;
        // Audio whose file is not where it was on this machine is the audio the project carried.
        foreach (var audio in mix.Parts.Values.SelectMany(s => s.Audio))
        {
            if (System.IO.File.Exists(audio.File) || !files.TryGetValue(audio.Kept, out var sound))
                continue;
            try
            {
                var folder = Path.Combine(CarriedFolder, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(sound))[..16]);
                var name = Path.GetFileName(audio.File) is { Length: > 0 } was ? was : audio.Kept;
                Directory.CreateDirectory(folder);
                var path = Path.Combine(folder, name);
                if (!System.IO.File.Exists(path))
                    System.IO.File.WriteAllBytes(path, sound);
                audio.File = path;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
            }
        }
        return mix;
    }

    // -- What is said --

    public static string Db(double db) =>
        db <= -90 ? "off" : db == 0 ? "0 dB" : $"{(db < 0 ? "minus " : "plus ")}{Math.Abs(db).ToString("0.#", CultureInfo.InvariantCulture)} dB";

    public static string PanName(double pan) =>
        Math.Abs(pan) < 0.005 ? "centre" : $"{Math.Round(Math.Abs(pan) * 100)}% {(pan < 0 ? "left" : "right")}";

    public static readonly string[] PortNames = { "input", "sidechain 1", "sidechain 2", "sidechain 3" };
}
