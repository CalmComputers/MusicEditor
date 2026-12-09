namespace Lightspeed.MusicEditor;

/// <summary>What a track appears as in the score: the instrument its
/// part is written for, which says how it is written and nothing of how
/// it sounds (the sound is its CalmSynth's). A scoring program's list
/// and not General MIDI's 128, which is a list of sounds (Rory, 10
/// December 2026).</summary>
/// <param name="Id">What the file keeps it by, as MusicXML names
/// instrument sounds where it has a name for one.</param>
/// <param name="Name">Its name, as the list has it and as print heads
/// the staff.</param>
/// <param name="Short">The name print puts before each later system.</param>
/// <param name="Clef">The clef of its staff, or of its upper staff.</param>
/// <param name="Chromatic">How many semitones higher it sounds than it
/// is written, lower where less than nothing: -2 for a clarinet in B
/// flat, whose written C sounds the B flat below.</param>
/// <param name="Diatonic">The same in letter names, -1 for the clarinet
/// in B flat: a written D is a sounding C, and not a B sharp.</param>
/// <param name="Program">The nearest General MIDI instrument, 0 to 127,
/// for a program that reads the file and has no CalmSynth.</param>
/// <param name="Second">The clef of a second staff, for an instrument
/// written on two.</param>
public sealed record Appearance(string Id, string Name, string Short, string Family, Clef Clef, int Chromatic = 0,
    int Diatonic = 0, int Program = 0, Clef? Second = null);

public static class Appearances
{
    private static Appearance Grand(string id, string name, string @short, string family, int program,
        int chromatic = 0, int diatonic = 0) =>
        new(id, name, @short, family, Clef.Treble, chromatic, diatonic, program, Clef.Bass);

    /// <summary>Every appearance, a family at a time, in score order
    /// within each. The first four are what the instruments a track is
    /// made with start as.</summary>
    public static readonly IReadOnlyList<Appearance> All = new Appearance[]
    {
        new("keyboard", "Keyboard", "Kbd.", "General", Clef.Treble, Program: 0),
        new("synth", "Synthesizer", "Synth.", "General", Clef.Treble, Program: 80),
        new("synth.bass", "Synth Bass", "S. Bass", "General", Clef.Bass, Program: 38),
        new("drum.group.set", "Drums", "Dr.", "General", Clef.Percussion, Program: 0),

        Grand("keyboard.piano", "Piano", "Pno.", "Keyboards", 0),
        Grand("keyboard.piano.electric", "Electric Piano", "E. Pno.", "Keyboards", 4),
        Grand("keyboard.harpsichord", "Harpsichord", "Hpsd.", "Keyboards", 6),
        Grand("keyboard.organ", "Organ", "Org.", "Keyboards", 19),
        Grand("keyboard.celesta", "Celesta", "Cel.", "Keyboards", 8, 12, 7),
        new("keyboard.accordion", "Accordion", "Acc.", "Keyboards", Clef.Treble, Program: 21),

        new("wind.flutes.flute.piccolo", "Piccolo", "Picc.", "Woodwinds", Clef.Treble, 12, 7, 72),
        new("wind.flutes.flute", "Flute", "Fl.", "Woodwinds", Clef.Treble, Program: 73),
        new("wind.flutes.recorder", "Recorder", "Rec.", "Woodwinds", Clef.Treble, Program: 74),
        new("wind.reed.oboe", "Oboe", "Ob.", "Woodwinds", Clef.Treble, Program: 68),
        new("wind.reed.english-horn", "English Horn", "E. Hn.", "Woodwinds", Clef.Treble, -7, -4, 69),
        new("wind.reed.clarinet.bflat", "Clarinet in B flat", "Cl.", "Woodwinds", Clef.Treble, -2, -1, 71),
        new("wind.reed.clarinet.a", "Clarinet in A", "Cl.", "Woodwinds", Clef.Treble, -3, -2, 71),
        new("wind.reed.clarinet.bass", "Bass Clarinet", "B. Cl.", "Woodwinds", Clef.Treble, -14, -8, 71),
        new("wind.reed.bassoon", "Bassoon", "Bsn.", "Woodwinds", Clef.Bass, Program: 70),
        new("wind.reed.saxophone.soprano", "Soprano Saxophone", "S. Sax.", "Woodwinds", Clef.Treble, -2, -1, 64),
        new("wind.reed.saxophone.alto", "Alto Saxophone", "A. Sax.", "Woodwinds", Clef.Treble, -9, -5, 65),
        new("wind.reed.saxophone.tenor", "Tenor Saxophone", "T. Sax.", "Woodwinds", Clef.Treble, -14, -8, 66),
        new("wind.reed.saxophone.baritone", "Baritone Saxophone", "B. Sax.", "Woodwinds", Clef.Treble, -21, -12, 67),

        new("brass.french-horn", "Horn in F", "Hn.", "Brass", Clef.Treble, -7, -4, 60),
        new("brass.trumpet.bflat", "Trumpet in B flat", "Tpt.", "Brass", Clef.Treble, -2, -1, 56),
        new("brass.trumpet.c", "Trumpet in C", "Tpt.", "Brass", Clef.Treble, Program: 56),
        new("brass.trombone", "Trombone", "Tbn.", "Brass", Clef.Bass, Program: 57),
        new("brass.euphonium", "Euphonium", "Euph.", "Brass", Clef.Bass, Program: 58),
        new("brass.tuba", "Tuba", "Tba.", "Brass", Clef.Bass, Program: 58),

        new("drum.timpani", "Timpani", "Timp.", "Percussion", Clef.Bass, Program: 47),
        new("pitched-percussion.glockenspiel", "Glockenspiel", "Glock.", "Percussion", Clef.Treble, 24, 14, 9),
        new("pitched-percussion.xylophone", "Xylophone", "Xyl.", "Percussion", Clef.Treble, 12, 7, 13),
        new("pitched-percussion.vibraphone", "Vibraphone", "Vib.", "Percussion", Clef.Treble, Program: 11),
        Grand("pitched-percussion.marimba", "Marimba", "Mar.", "Percussion", 12),
        new("drum.group.percussion", "Percussion", "Perc.", "Percussion", Clef.Percussion, Program: 0),

        new("voice.soprano", "Soprano", "S.", "Voices", Clef.Treble, Program: 52),
        new("voice.alto", "Alto", "A.", "Voices", Clef.Treble, Program: 52),
        new("voice.tenor", "Tenor", "T.", "Voices", Clef.Treble, -12, -7, 52),
        new("voice.bass", "Bass", "B.", "Voices", Clef.Bass, Program: 52),
        new("voice.vocals", "Voice", "Vo.", "Voices", Clef.Treble, Program: 52),

        Grand("pluck.harp", "Harp", "Hp.", "Strings", 46),
        new("pluck.guitar", "Guitar", "Gtr.", "Strings", Clef.Treble, -12, -7, 24),
        new("pluck.guitar.electric", "Electric Guitar", "E. Gtr.", "Strings", Clef.Treble, -12, -7, 27),
        new("pluck.bass.electric", "Bass Guitar", "Bass", "Strings", Clef.Bass, -12, -7, 33),
        new("strings.violin", "Violin", "Vln.", "Strings", Clef.Treble, Program: 40),
        new("strings.viola", "Viola", "Vla.", "Strings", Clef.Alto, Program: 41),
        new("strings.cello", "Cello", "Vc.", "Strings", Clef.Bass, Program: 42),
        new("strings.contrabass", "Double Bass", "Cb.", "Strings", Clef.Bass, -12, -7, 43),
        new("strings.group", "Strings", "Str.", "Strings", Clef.Treble, Program: 48),
    };

    public static Appearance? Find(string id) => All.FirstOrDefault(a => a.Id == id);

    /// <summary>What a part appears as: what its tracks say, or for a
    /// file that says only a General MIDI instrument, that name.</summary>
    public static string NameOf(Track track) =>
        Find(track.Instrument)?.Name ?? Instruments.Names[Math.Clamp(track.Program, 0, 127)];

    /// <summary>Gives a part an appearance: its name for print, its clefs
    /// (the upper staff's, and the lower's where it has two and the
    /// appearance says), and its transposition. Where the transposition
    /// changes, every note of the part is written again so that it
    /// sounds as it did: a line for flute given to a clarinet in B flat
    /// is written a tone higher, as its player reads it.</summary>
    public static void Apply(Score score, int part, Appearance appearance)
    {
            foreach (var track in score.Tracks.Where(t => t.Part == part))
            {
                var (diatonic, chromatic) = (track.Diatonic - appearance.Diatonic, track.Chromatic - appearance.Chromatic);
                if ((diatonic, chromatic) != (0, 0))
                    foreach (var note in track.Measures.SelectMany(m => m).SelectMany(e => e.Notes))
                        note.Pitch = note.Pitch.Transposed(diatonic, chromatic);
                foreach (var element in track.Measures.SelectMany(m => m))
                    element.Sort();
                (track.Instrument, track.Program, track.Diatonic, track.Chromatic) =
                    (appearance.Id, appearance.Program, appearance.Diatonic, appearance.Chromatic);
                track.Clef = track.Staff == 2 && appearance.Second is { } second ? second
                    : track.Staff == 1 ? appearance.Clef : track.Clef;
            }
    }
}
