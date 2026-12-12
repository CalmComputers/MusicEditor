# Music Editor

A Lightspeed program for writing music in notation by ear: a list of
tracks and a timeline, notes typed by letter as MuseScore has it or
played on a MIDI keyboard, MusicXML as the file format, sound through
CalmDAW (a mixer of strips and buses, with CalmSynth as instrument and
effect), and print through MuseScore. The repository, the namespace, and the package key are
`musiceditor`; the name the user hears is Music Editor, a working name.

It ships as a signed assembly the Lightspeed shell loads at startup,
reloads when a new version is installed, and refuses if it does not
verify. Lightspeed's own project guide (`CLAUDE.md` in the Lightspeed
checkout, section 4) is the contract; this file covers what is
specific to this repository.

It is GPL-3.0-only (`LICENSE`), as Lightspeed and every program it
loads are. MuseScore is GPL too, and is only ever run as a separate
program.

# 1. Layout

- `MusicEditor\` - the program, `Lightspeed.MusicEditor.csproj`:
  - `Fraction.cs` - an exact fraction. Every time in the score is one,
    as a fraction of a whole note, so tuplets never round; divisions
    exist only in a file.
  - `Model.cs` - the score (section 2), and the edits that keep its
    rules: `Score.Place`, `Score.Retime`, `Score.Chain`, `Score.Lookup`,
    `Score.Stops`; and `Durations`, which says what one note can write
    and splits what it cannot.
  - `Session.cs` - one open score with where the user is in it, and
    undo, which is whole copies of the score, each with the mix as it
    was.
  - `Words.cs` - everything said about music: pitch names (the letter
    A is spoken "eigh"), note values in American or British names,
    lengths in beats, keys. Also `Spelling`: which name a pitch gets.
  - `TimelineView.cs` - the timeline widget (section 3).
  - `MusicXml.cs` - reading and writing (section 4).
  - `Playback.cs` - the performance pass, which turns the score into
    notes in beats, and the player that keeps the engine's notes those
    of the score (section 5).
  - `Engine.cs` - `IEngine`, what makes the sound, and `CalmDawEngine`,
    which is CalmDAW's library behind it (section 5).
  - `Mix.cs` - the mix: what each strip is set to, kept apart from the
    score, and `Mixer`, which keeps the engine's strips those of the
    score's parts and the mix's buses (section 6).
  - `Recorder.cs` - a take from the keyboard made into notation
    (section 7).
  - `EnvelopeView.cs` - an automation lane as a widget (section 8).
  - `Sections.cs` - sections, the places they are put, and how they
    go to a file (section 9).
  - `AudioView.cs` - the audio editor: one audio item's statements as
    a widget (section 10).
  - `NoteSlider.cs` - a slider whose value is a note.
  - `MusicEditorProgram.cs` - the entry point, the definition, the
    instance (files, tracks, the event commands, the dialogs), and
    `MuseScore`, which runs the engraver.
- `MusicEditor.Tests\` - xUnit, headless, through Lightspeed's
  harness. `ModelTests` hold the score's rules, `MusicXmlTests` the
  files (and print, on a machine with MuseScore 4), `MusicEditorTests`
  what is heard key by key, and `DawTests` the mixer, the keyboard,
  and the mix in a file. `AudioTests` hold audio and its statements. `RecordingEngine` is an `IEngine` that makes
  no sound and writes down what it was asked; it plays in the app's
  time, so a test waits and asks what was heard. One test goes the
  whole way through CalmDAW's library to a WAV file, and one, only
  where `MUSICEDITOR_DEVICE` is set, through the sound device.
- `MusicEditor.slnx` - both.

Lightspeed is a separate checkout, found through the `LIGHTSPEED_ROOT`
environment variable - read live by `Directory.Build.props` on every
build, `c:\CalmcomputersCentral\repos\lscs` when unset - and reached
from both project files as `LightspeedRoot`. SRUI must sit beside it.
`Lightspeed.Core` and `Lightspeed.Files` are project references with
`Private=false`: they are the shell's, shared with every program.

CalmDAW is a separate checkout too, `..\calmdaw` or where the
`CALMDAW_ROOT` environment variable says. The program carries its
`calmdaw.dll` beside its assembly: a publish builds it first, and any
other build takes what its `target\release` has, warning when there is
none. Without the library the program runs and is silent, and says so
once.

# 2. The Score

A `Score` is bars and tracks. A `Bar` holds what changes at the start
of a measure for every track - time signature, key, tempo - and a
length of its own when it is not its time signature's (a pickup bar).
It also holds the repeat signs: `RepeatStart` on a repeat's first
measure, and `RepeatEnd`, how many times it is played, on its last.
`Score.RepeatAt` finds the repeat a measure is in, `Score.AddRepeat`
makes one (any it overlaps gives way, since a repeat does not hold
another), and `Score.ExpandRepeat` writes one out.
A `Track` is one lane: one voice of one staff of one instrument, with
its elements measure by measure. Tracks that share a `Part` are one
instrument, so a piano's two staves, or a second voice, are further
tracks, and the timeline only ever shows one voice.

An `Element` is a chord or a rest: an exact offset in its measure, an
exact duration, and its notes (none is a rest). A `Note` is a spelled
pitch - letter, alteration, octave - and whether it is tied to the
same pitch in the element that follows.

The rules, which every edit keeps or is refused:

1. Within a track's measure, elements are in order, never overlap,
   and never cross the measure's end.
2. Rests are real but not required. Empty space is allowed, and is
   nothing: playback ignores rests and empty space alike.
3. A note crossing a barline, or of a length no one note can write
   (five sixteenths), is tied pieces. Ties are stored on the pieces,
   so the writer's choice between a dotted quarter and a quarter tied
   to an eighth is kept. `Score.Chain` finds the pieces of one note,
   and the time commands work on the chain as the one note it is:
   `Score.Retime` takes the pieces out and puts the note back, split
   afresh, or changes nothing.
4. A note goes in beside what is there and never over it
   (`Score.Place`, `Session.InsertNote`): it takes empty space and
   rests, and a rest it covers part of is left shorter; onto a chord
   of the same length it joins the chord; onto notes of another
   length it is refused, with what to do instead (delete, or another
   voice).

The cursor is a time, not an element (`Pos`: a measure and an offset),
and what is there is looked up each time (`Score.Lookup`: an element
starting there, the inside of one, empty space, or past the end).
Nothing holds a reference to an element across edits. One past the
last measure is a place, read "double barline" as it is come to and
as the bar and beat it would be by Control+Shift+J, and writing there
makes the measure; a file is written with a final barline there, and
a plain final barline read from a file is not kept as a passenger.

# 3. The Timeline

`TimelineView` is the one editing widget, role "timeline", with no
name: it is the only one of its kind, and the track list says which
track it is on. Its item is what is at the cursor, read as "C 4, E 4
quarter", "half rest", "empty, 2 beats" (what is left of the space
from the cursor), or "inside G 4 half, 1 beat in"; "bar 3" leads
when the measure is not the one last read, with what changes there.
A move makes a new item, which is read whole; an edit under a still
cursor rewrites the item, and what the key says (the note's name) is
heard in place of the reading.

- Left and Right go to the next note or rest, and to each stretch
  of empty space in a bar that has something in it: a gap between
  two notes, or before a bar's first or after its last, is a stop,
  however short it is, since it is somewhere to put a note. A bar
  with nothing in it is passed over; it is reached by Home and End
  (the measure's first and last places), the page keys, Jump, and
  Control+End. The space after the last thing in the track is a stop
  even where it is the start of an empty bar, between that thing and
  the double barline: it is where the piece carries on. The start of
  the timeline is a stop for Left in the same way, where only empty
  bars come before the first thing. Empty space
  landed in is one stop that ends at the barline, and is where the
  cursor is left after a note is typed.
  Alt with Left and Right move the cursor a grid unit, to exactly
  that place, whatever is there: into a note, or into empty space.
  They are the timeline's own; elsewhere Alt with the arrows is the
  framework's.
  Up and Down pick one note of a chord, coming in from the bottom
  going up. Page Up and Page Down move a measure and keep the beat.
  Home and End are the measure's ends; with Control, the piece's
  start and the place after its last element. Control+J jumps to a
  measure and beat exactly, which can be inside a note, and can be
  past the end of the piece (Rory, 12 December 2026): the empty bars
  up to the place are then made, in every track, as one step of
  undo, "jump" (`TimelineView.JumpTo`; ten thousand bars at most,
  and not in a section, which is as long as it is said to be); Control+
  Shift+J says where the cursor is.
- A letter puts the note in for the current duration and moves on;
  Shift with a letter puts it in and stays, building a chord. A chord
  remembers which hold of Shift made it (the widget counts Shift's
  releases on the physical key stream): another Shift letter in the
  same hold joins it, one in a new hold starts the next chord, and a
  plain letter goes past it. A letter the chord already has goes in
  at the nearest octave it does not have, then on up. A letter is the nearest one to the note
  before it, as the key signature has it.
- Digits set the grid, the length new notes get and the unit of the
  nudges: 1 a whole note, 2 a half, 4 a quarter, 8 an eighth, 6 a
  16th, 3 a 32nd, as REAPER has them, then 5 a 64th, 7 a 128th, 9 a
  double whole. Shift with a digit changes the note that is there.
  Equals and Dash step the grid a note value longer and shorter
  within its type (dotted eighth to dotted quarter); with Shift they
  turn the type: plain, dotted, triplet. Period dots it. Backspace
  asks for any length as a fraction of a whole note ("1/8", "1 12");
  0 puts in a rest.
- A tuplet is nothing but its length: a twelfth is a triplet eighth.
  `Durations.TryTuplet` reads the tuplet off the odd part of the
  length (3 in 2, 5 in 4, 7 in 4), and whatever makes an element
  (`Score.Place`) sets its ratio from that, so tuplets are typed,
  moved, resized, and copied as any note is.
- The changes act on the note just typed while the cursor has not
  moved since, otherwise on what the cursor is on, or the one note
  picked in it. Control+Up and Control+Down change it by what the
  ring is set to, and Control+Left and Control+Right turn the ring:
  semitone, diatonic step, duration. Control+Shift+Up and Down are
  octaves. N and Shift+N are a semitone up and down, Alt+N and
  Alt+Shift+N an octave; Shift+Period and Shift+Comma are a semitone
  too, and Shift+Apostrophe and Shift+Semicolon an octave, for the
  right hand while the left builds a chord with Shift held; L and Shift+L lengthen and shorten by the
  grid unit; P and Shift+P nudge later and earlier by it, moving
  nothing else; T ties, or slurs; R respells. A semitone is named as the key
  names it, else a natural, else a sharp going up and a flat going
  down (`Spelling`).
- Marks (`Marks`, flags on an element): S staccato, U tenuto, X
  accent, O marcato, Shift+H fermata, each a toggle on the note or on every
  note selected; a fermata goes on a rest too. They are read after
  the note ("C 4 quarter, staccato"), written as MusicXML
  articulations and read back, and go with a note when it is moved,
  resized, or copied. On a tied note they are on its first piece.
  Playback halves a staccato, holds a tenuto, and plays the accents
  louder; a fermata is not played yet.
- A slur (`Marks.Slur`) is a mark too, on the note that is slurred
  into the one after it in its voice, read "C 4 quarter, slur". T
  makes it: where the same note comes straight after, T ties, as it
  did; where another note comes after, and with a selection, it
  slurs, or takes the slur off. Playback holds a slurred note until
  the next is down and 0.03 of a beat more (`Playback.Slurred`),
  from where each of the two is really struck, lateness and all, so
  Humanize and Quantize cannot part them: an instrument slurs or
  glides only where two notes are down at once. A note played further
  into the next than that is as it was played, and a slur taken off
  one lets it go as its marks have it. The same pitch struck
  again is let go first. In a file, notes slurred one into the next
  are one slur, from the first to the note after the last.
- V and Shift+V strike a note a little harder and softer, its
  velocity up and down by 1, and with Alt by 10; where a note had no
  velocity of its own it starts from what its marks give it. They act
  on what the pitch changes act on, and several presses running are
  one step of undo.
- W goes to the start of the track, as Control+Home does. It is the
  program's command too, so it answers from the track list, a slider,
  a dialog, saying what is there; in a box of text it is a letter,
  and on the Keyboard dialog's keyboard a key of the piano.
- Q quantizes and H humanizes, the notes selected or with none the
  whole track. Quantize asks, with two lists kept for the next time,
  what goes to the grid and what becomes of notes that run into the
  next. "Position" rounds each note's start within its bar and plays
  it there. A note written up to the one after it still is, and is
  let go as far from that note's strike as it was; any other keeps
  its length, written and played. "Position and length" rounds
  lengths to grid units too and plays each note as written. The
  second list is Slurs. "Keep as they are" does no more. "Where
  notes overlap", which it starts on, slurs a note that was played
  into the one after it, or was slurred already, and takes the slur
  off one that was not. "Every note" slurs every note into the next.
  "None" (Rory, 10 December 2026) takes every slur off, and lets a
  note that was played into the next, or all but, go
  `Playback.Parted`, 0.01 of a beat, before that is struck: as close
  as notes can be and not be held together. A note written past the
  next, in a voice of its own, is left sounding over it.
  When a played note is let go is `Note.Release`: after where the
  note after it is struck, where one starts as it ends, and
  otherwise after as long as it is written from its own strike
  (`Playback.Sounding`). So legato, and a gap, are kept wherever
  either note is then struck, by Quantize, Humanize, or a nudge. The notes are
  written again as a take from the keyboard is written
  (`Recorder.Tidy`, `Recorder.Write`), so what then overlaps goes to
  another voice; a note keeps its name, its marks, and how hard it is
  struck. Done from its dialog it says only what was not asked for:
  voices added, notes left out. Humanize
  asks, with two sliders, by how many milliseconds and how much
  velocity, and changes how each note is played and not how it is
  written: `Note.Late`, a note's own offset in quarter notes, which
  the performance adds and the file keeps as the note's `attack`.
  Doing it again draws afresh from where the notes are written;
  Quantize clears it, and clears `Note.Release` only where the
  lengths are quantized too. A note's velocity and lateness go with it when
  it is moved, resized, copied, or pasted.
- Repeats. Control+R makes the bars the selection touches, or with
  none the bar the cursor is in, a repeat ("Repeat, bars 2 to 4"). It
  is the bars', so every track's, and a selection that ends on a
  barline does not take in the bar after, unless it took in what starts there. Doing it again over a
  repeat that is there replaces it: that is how its range is changed.
  The signs are read with the bar ("bar 2, repeat start", "bar 4,
  repeat end"). Shift+Q goes to the first bar of the repeat the cursor is
  in. Control+Shift+R expands it: its bars are copied after it, once
  for each further time through, in every track, the signs come off,
  and what follows moves later; a tempo, key, or time that changed
  inside it is put back on the copy's first bar, so it sounds as it
  did. A repeat with numbered endings is not expanded yet. Remove
  Repeat (no key) takes the signs off and leaves the music.
- Shift with a move selects (Rory, 12 December 2026): what the
  cursor is on is selected, unsaid, and the move takes in what it
  lands on and whatever it passes, which is what is said, "D 4
  quarter selected", "3 notes selected"; a move back towards where
  the selection began lets go what it leaves, "D 4 quarter
  unselected". Left and Right, Page Up and Page Down, Home and End
  (End to the bar's last place, as End goes), with Control the
  piece's ends, and Control+A the whole track, which is counted
  whole. A selection is a stretch of time in the one track
  (`Session.Anchor` to the cursor), and holds every element that
  starts in it, at either end too (`Session.Spanning`; until that
  day the element at its later end was not in it, and Shift+Right
  read the note it left). Any move without Shift ends it. The
  audio editor and the automation lanes say theirs the same way:
  the place or point landed on with "selected" after it, and going
  back, the one left with "unselected". With a
  selection, the pitch changes act on every note in it, Nudge Later
  and Earlier move it whole, and Delete empties it.
- Control+C, X, and V copy, cut, and paste the selection, or with
  none the element under the cursor. What is copied is whole notes:
  tied pieces that are all taken are one note, split afresh where
  they are pasted. The clipboard is the program's own, shared by
  every score open in it. Paste goes in at the cursor beside what is
  there, all of it or none, and the cursor lands after it.
- A note moved or pasted onto a chord that starts at the same place
  and lasts the same time joins it (`Score.PlaceOrJoin`); onto notes
  of another length it is refused.
- Delete takes what is under the cursor and leaves empty space.
  Control+Z
  and Control+Y. Space plays from the cursor, and stops.

All of these but the letters and digits are commands of the widget
(`ICommandOwner`), so they are in the palette while the timeline is
where the user is, and can be rebound. The track list is a list beside
the timeline, reached with Tab; choosing a track there changes the
lane and keeps the time.

Alt+T, Alt+S and Alt+L go to the track list, the section list and the
timeline (Rory, 10 December 2026). They are SRUI's shortcuts, each
widget's own (`AddShortcut`), not commands, so each is read with its
widget, "Tracks list Track 1 alt t", and none is in the palette. One
whose widget is hidden does nothing: the section list before there is
a section, the timeline on a bus or the master.

Undo and Redo are the program's commands as well as the timeline's,
so Control+Z and Control+Y answer everywhere in it: in the track
list, a dialog, an automation lane. Where a widget has its own, as a
box of text or a patch tree, the widget's comes first. Asked for from
anywhere but the timeline, what was undone is said and the timeline
is read when it is next come to; the Mixer dialog puts its controls
where the mix now has them (`_mixerShows`), and holds no setting from
before the step, which replaced the mix.

The program's own commands: New, Open, Save, Save As, Export PDF,
Export Audio, Project Settings (Alt+Enter: the first bar's tempo, time
signature and key), Play From Start, New Track, New Voice, Rename Track,
Delete Track, the mixer's (section 6), the keyboard's (section 7), a
Key command for each of the fifteen signatures (the
major and minor that share one are one command, said as the pair:
`KeySig.Paired`; a file that states a mode keeps it), Time commands
for the common signatures and Time Signature for any, Tempo, and a
Clef command for each clef. A dialog left with its work done says nothing
of it (`FromDialog`, `Tell`): the user typed it, nothing went wrong,
and where they go back to is read as any landing is. What is wrong
is said, and leaves the dialog open. The same command from a key,
with no dialog, says its outcome. Project Settings with nothing
changed is no step of undo. Key, time, and tempo go on the measure
the cursor is in; a time signature that would cut notes off is
refused.

# 4. MusicXML

The partwise form, as the file format and never the model. Reading
makes positions exact (the format's running cursor, backup, forward,
and chord flag); writing works them out again. Each staff and voice
of a part with notes in it becomes a track. What is not modelled -
dynamics, text, chord symbols, barlines, layout, grace notes - is
kept as XML by part, measure, and offset (`Score.Passengers`) and
written back where it was. A barline's repeat sign is the exception:
it is read onto the `Bar` and taken off the barline, which is then
kept only if it holds something else (an ending); the writer puts
the sign back on that barline, or on one of its own. Tuplets are written with their brackets,
worked out from where a run of them is back on the plain grid
(`TupletBrackets`); for print the rests that fill a gap finish an
unfinished tuplet. How hard a note was struck, where it was played in,
is the note's `dynamics` attribute, a percentage of forte.

The program's own file is the compressed form, `.mxl`: a zip holding
the score, the container that names it, and, in a folder `calmdaw/`,
the mix as `mix.json` and each plugin's state as a file of its own
(`MusicXml.WriteCompressed`, `Mixer.Save`). Another program reads the
score and passes the folder over (MuseScore 4.7.6 opens one and
prints it); a file it saves again has lost the mix. A plain `.musicxml` is read and saved as it always was, and holds
the score alone: saving one whose mix is more than a new score's says
so, and the mix still counts as unsaved.

Empty space is written as a `forward` element, so a saved file reads
back exactly; another program shows it as nothing. For print
(`fillGaps`), the first voice of each staff has its empty space
written as rests split by the metre (`Durations.SplitByMetre`), an
empty measure as a whole-measure rest. An invisible rest read from a
file is empty space.

Print is MuseScore 4 run as a program: `MuseScore.Render` writes the
print form to a temporary file and runs `MuseScore4.exe -o out.pdf
in.musicxml`, on a worker; the outcome is announced. Its place is a
setting, defaulting to `C:\Program Files\MuseScore 4\bin`. MuseScore
4.7.6 does not export braille from the command line.

# 5. Sound

`IEngine` is what makes the sound, and the one seam the tests
replace. In the program it is `CalmDawEngine`: CalmDAW's library
(`repos\calmdaw`, whose own guide says how it works), heard through
the shell's sound device. SRUI is handed the library's read function
as a `NativeAudioSource`, so nothing of this program runs on the audio
thread, and the library is never unloaded. Lightspeed's audio service
is not used: the program takes the host's `SoundManager`
(`context.App.Audio`) and disposes its one sound, and then the engine,
when the instance closes. A sound fed this way is dropped when the
device is rebuilt, as on a change of buffer size; `Tick` gives it
again.

`Playback.Perform` turns the score into a `Performance`: every note
of every part with its start and length in quarter notes from the
start of the route, ties merged, with its velocity (the note's own
where it was played in, else by its marks); the bars in the order
they are played; and the tempo. Repeats are taken: `Playback.Route`
is the measures in that order, read from the bars' repeat signs and
from the numbered endings on the barlines a file carried, which are
passengers and not part of the model. A repeat with no start sign
goes back to the beginning; an ending is played only on its own time
through. Segno, coda, and da capo are not followed.

The engine always has the score as it is: after every change, the
instance's ticker sees the session's version has moved and gives the
engine each part's notes again (`Playback.Sync`), playing or not, so
an edit made while playing is heard. Playing is then only "from this
beat": the first time the cursor's measure comes up. It stops at the
end of the last bar.

Playing, stopping and moving (Rory, 11 December 2026; CalmDAW's guide
says how the engine does each):

- Played from part way through a note, the note is struck there, as
  hard as it is written, and is something to play from: "Nothing to
  play from here" is said only where nothing sounds from there on. A
  recording's count-in does not strike them.
- Stopped, the notes of the piece are let go and die away as their
  instruments have it, and what the engine had rendered ahead fades
  into that over 8 milliseconds where it was once cut off. A key held
  by hand sounds on.
- The cursor moved while the piece plays takes the playing with it,
  at once (`Playback.Jump`, the engine's `Jump`): by any move, in the
  timeline or an automation lane, Jump included. A note that was
  sounding and is still being played at the new place sounds on, one
  that is not is let go, and one the new place is part way through is
  struck. A move to where the cursor is already, as Home at the
  start of a bar or Left at the start of the piece, is a jump like
  any other (Rory, 11 December 2026): the playing has gone on from
  there, and comes back. The ticker sees the move (`Session.Moves`,
  `_seenMoves`, `_seenVersion`): the cursor was put somewhere with
  the session's version and timeline the same. So a note typed, which moves the cursor and is a change, is
  no jump, nor is an undo, nor going into a section. A recording is
  not moved, and a move to the double barline, which is past the last
  bar, leaves the playing where it is. The place is the first time
  its bar comes up, as for Space.

`Playback.Playhead` is the measure and beat being heard, from the
engine's own clock less how late the mix and the device are, and
Control+Shift+J says it while something plays.

A note is sounded as it is typed and as the cursor lands on it (a
setting), on the current track's strip, which is the engine's live
strip: heard at once, where every other strip is rendered ahead.

The metronome has three ways, which Metronome (Control+Shift+M)
turns through: off, while recording, which is how it starts, and
whenever the piece plays. Where it clicks for a recording it counts
one bar in first; off, a recording starts at once. It clicks on every
counted beat (`TimeSig.Beat`, so twice a bar in 6/8), higher on the
first of a bar. Metronome Settings (Alt+Shift+M) has its level, 3 dB
under the engine's own to begin with, and "Tap division for compound
or unusual time signature": compound time is then clicked on every
unit, the ones between the beats quieter (`Performance.BarClicks`).
A signature that is not compound is counted in its units already, so
five four and seven eight click every unit either way. Either
changed while the piece plays or is recorded is heard from there on
(`Playback.MetronomeChanged`), as the level is.

Export Audio (Alt+R, as REAPER's render) renders the whole piece to a WAV file, with three seconds
after it, on a worker that holds the engine and strings only.

# 6. The Mixer

A strip for each part of the score (not each track: a piano's two
staves, and every voice, are one instrument), one for each bus, and
the master. `Mix` is what each is set to: level in dB, pan, mute,
solo, its plugins, where its output goes, and its sends. It is kept
apart from the score, but undone with it: each step of undo keeps a
copy of the mix beside its copy of the score (`Session.Keep`,
`Mix.Clone`) and puts it back with it (`Session.PutBack`,
`Mixer.Restore`), so every command of the mixer is a step of
Control+Z like any other. A fader or pan moved several steps running
is one step (`Session.RememberOnce`). A step that changed only the
mix says what it undid and reads nothing again, the cursor being on
what it was on (`Session.LastAside`). A copy shares its plugins with
the mix and does not copy them: a `PluginSetting` is one plugin as it
was once put on a strip, with its state as last read. Taking a plugin
off, by a command or by an undo, reads its state first, so the step
that brings it back makes it again as it was. A plugin that is on a
strip before and after a step is left alone: what was done to its
patch is CalmSynth's to undo, in its tree. A part that leaves the
score, as by an undo or Delete Track, keeps its settings in the mix,
with its plugins' states read from them as it went, and gets them
back with its strip if it returns. `Mixer.Reconcile` makes the
engine's strips match after every change. The plugins of the strips
it makes, all of them as a file opens, are made one by one and
started together (`IEngine.PreparePlugin`, `StartPlugins`; Rory, 11
December 2026), each on a thread of its own in CalmDAW, since a
plugin builds its patch as it starts: 24 tracks of CalmSynth's
heaviest patch open in 137 ms where they took 2 seconds, most of
that from CalmSynth building a patch faster (its
docs/engine/performance.md, section 11) and the rest from this.

Every track's instrument is a CalmSynth. It starts with the patch
built into the program, `MusicEditor\saw.calmsynth` (a saw through a
low pass that opens with each note and with how hard it is struck;
made and changed with CalmSynth's command line), wrapped as a
plugin's saved state (`Mixer.DefaultState`); the patch is the track's
own to change in its tree.

The instrument dialog (Rory, 10 December 2026; `AskInstrument`) is
what a new track is made in (New Track, Control+T), what a new
project's first track is asked in (at a start with no file, and
after New; Escape leaves the keyboard, and the project starts with
nothing to save either way), and with Instrument, Control+I, what
the current track becomes. Its tab stops are the instrument, the
name, and the appearance, then OK and Cancel.

- The instrument is a list of presets (`Presets`), each read as its
  name, a comma, and what it does, in Rory's words. Keyboard is the
  patch above. Synth is CalmSynth as it starts, the player's own init
  patch: no state is given the plugin (`Mixer.OwnStart`). Monosynth
  is that with its polyphony set to mono with glide. Drum and Sample
  note are samplers, from the patches `drum.calmsynth` and
  `sample.calmsynth` built in beside the saw: velocity to level, the
  sample at its own level at full velocity for a drum and at a
  quarter of it for a sample note, which is played several at once
  (the voice sum's amplitude, 1 and 0.25; Rory, 10 December 2026), and
  an envelope let go with the note: over 30 milliseconds for a drum
  (mono retriggering, key tracking 0; a hit lasts as long as its
  note, Rory's choice after trying it played whole) and a quarter of
  a second for a sample note (16 voices, key tracking 1). Both then open the sampler's own file dialog, in
  the folder a sample was last opened from in this program, which
  previews the file under its cursor; Sample note has the root key
  looked for where the file does not say it. What is asked of the
  instrument once it is made (`Preset.Then`: `MakeMono`,
  `ChooseSample` on CalmSynth's `EmbeddedController`) waits for its
  instance to connect and for no dialog to be open (`AfterLoads`),
  fifteen seconds at most. The instance is known for the new one by
  its connection (`EmbeddedController.Connection`), which is another
  than the tag had before: an instrument put in place of another
  connects before the old one is heard to go, and both have the tag
  for a moment. The trees shown are known the same way
  (`_treeConnection`), and one whose instance has been replaced is
  shown again as the new one's. Where what is asked opens a
  dialog (`Preset.Opens`), the reading is held from the instrument
  dialog's closing until that dialog has come, three seconds at
  most (`_heldSince`), so the timeline in between is not read only
  to be cut off.
- For a track that is there, the first of the list is "Current
  sound, keeps this track's instrument as it is", so that a name or
  an appearance is changed and the patch kept. Another chosen is put
  on in its place (`Mixer.SetInstrument`), and is one step of undo
  with the rest.
- Where there is another track, the list ends with one line for
  each, "Same as Bass, shares the patch of Bass: ..." (Rory, 11
  December 2026; the idea was Claude's the day before). The track is
  then the same instrument as that one: a CalmSynth of its own on a
  strip of its own, so its own notes, level, pan, effect and one line
  of a mono patch, and one patch between the two, a change to either
  being a change to both, from whichever tree. It is
  `StripSetting.Follows`, the part it is the same as, and so a step
  of undo and kept in the file (by the part's place among the parts).
  A track that is the same as another has "Current sound, ..., the
  same as Bass" first in its list and then "Own copy", which keeps
  the sound and ends the sharing (`Mixer.SetApart`); any preset
  chosen for it ends it too, while one chosen for the track it is the
  same as is chosen for both. Mixer Status says "same instrument as
  Bass". A track whose other has been deleted keeps what it has.
  How they are kept the same (`KeepSame`, `Mixer.Follow`): CalmSynth's
  controller sends each request a tree makes to the other instances
  too (`EmbeddedController.Mirror`; Rory's way, in place of giving
  each the other's whole state at every change, which starts its
  sounding notes afresh). A request names modules by number, which
  are the same in two instances only where both loaded one saved
  state, so when tracks become the same each is given the state of
  the one they are the same as, that one too; as a file opens they
  are each made from their own saved state, which is the same, and
  are given none a second time (`_fresh`, `_joined`), a heavy patch
  taking 80 ms to build (`IEngine.SetPluginState`, CalmDAW's
  `calmdaw_plugin_set_state`). And half a second after the plugins
  last said a patch changed, the patches are compared, and where they
  differ each is given the state of the one that changed, the one the
  user is in before any other: for whatever was not sent on or went
  differently, as an undo in a tree with a longer history.
- The appearance is what the part is written as (`Appearances`, in
  place of General MIDI's 128, which is a list of sounds): its name
  and abbreviation for print, its clef, a second staff where it is
  written on two (a piano, a harp: a new track is then two tracks of
  one part; a track that is there keeps its staves), and its
  transposition. It follows the instrument until one is chosen. The
  file keeps it as the part's `instrument-sound`, in MusicXML's names
  where it has them, with the nearest General MIDI program beside it;
  a file that says only a program is named by that.
- The name follows the instrument, or the appearance once one is
  chosen, numbered where another track has it, until it is typed
  over. A track's own name from another time is left alone: only a
  name the program gave (a preset's, an appearance's, "Track 2") is
  changed for it.

What is said of the notes at a place is a setting ("What is said of
notes", `ChordNaming`; Rory, 10 December 2026): their names, as
before; the chord they make, as a jazz player names it or as a
classical one does; or lengths only, the notes being heard, as a
drum's are. `Chords.Name` names a chord from its notes (Chords.cs
says how): three different notes or more, each tried as the root
against a table of shapes, a shape of four or more allowed without
its fifth; the best root is the one that leaves nothing out, then
the one in the bass, then the plainer shape. Then the key the track
is written in has its say (Rory, 10 December 2026: in A minor, E,
G sharp, C, D, G "is well arguably an e of some kind"): its tonic,
or both tonics of the pair where the signature alone is known, and
a dominant chord on a tonic's dominant, are likelier, and a root
outside the scale less likely. And the spelling has its say: each
note written as something other than what it would be in a reading,
a major third written as a fourth, counts against that reading
(`Chords.Letters`). The altered dominants are among the shapes, so
that chord is E 7 sharp 5 sharp 9. The root is named as its note is spelled. A
chord tone in the bass is an inversion, "C major 7, inversion 2" or
"C major seventh, second inversion"; a bass that is no note of the
chord above it is a slash chord, "C major over D", which is also
chosen over a whole-chord name that leaves its fifth out. A
classical player has no sixth chords, so C E G A is A minor seventh
in first inversion. Notes that make no known chord, two notes, one
note, and a slide are said as notes. The length follows as it always
has: "C major quarter". Roman numerals are not said. Each of the two
has a short form (`ChordNaming.JazzShort`, `ClassicalShort`;
`Chords.Brief`), the same name in fewer syllables: "C maj 7 inv 2",
"G dom 7th inv 3".

R, Respell, on a chord of three notes or more that can be read as
one lists the ways it can be read (`Chords.Readings`), the likeliest
first, ten at most, a black-key root by both its names; on one note,
a note of a chord, or a selection it gives each note its other name
as it always did. The reading chosen is how the chord's notes are
then spelled, each for what it is in that chord (`Chords.Spelled`:
G sharp, C, D sharp read as A flat major is A flat, C, E flat), and
how the project reads such notes from then on wherever they are:
`Score.ChordNames`, the piece's, by the notes as keys within the
octave with the bass first (`Chords.Signature`), kept in the file as
the identification's `miscellaneous-field` named chord-names. It is
one step of undo.

Notes moved up or down, or respelled, are said the same way
(`TimelineView.Saying`): the chord they now make, their names, or
nothing.

Control+K turns the cursor between showing silence and skipping it
(Rory, 10 December 2026; `TimelineView.SkipsSilence`, kept in the
settings), saying "Skip silence" or "Show silence". Skipping, Left
and Right, and Shift with them, pass over rests and the empty space
between and around notes (`CursorStop`), and stop on notes, on
sections, on the place after the last thing in the track, which is
where the piece is carried on, and on the double barline; with
nothing but silence left that way, on the start of the piece.

The same key struck again before the grid has moved on is not lost
(Rory, 10 December 2026): two notes of one pitch brought to the same
place would be one note, the second written onto the first, with
nothing left to say there had been two, whatever grid came after.
Those notes, and only those, are written on a finer grid, half the
grid and half again down to a sixty-fourth, the coarsest that has a
place for each (`Recorder.Finer`), and a note ends where the next of
its pitch begins (`Recorder.Unstack`); what is with them on the
coarse place is a chord with the first. A take, a take written again
for a new grid, and Quantize all do it. Rory chose this over keeping
the strikes inside one written note: "otherwise what purports to be
chords are not".

A section's length is its own to say, and not what happens to be in
it (Rory, 10 December 2026). Its properties, the dialog New Section
makes one in, F2 in the sections list opens, and Section Properties
opens for the one the user is in, are its name, its length, and
whether it loops when played on its own (`Section.Loops`; not, it is
heard once, and a take in it is one pass). The length is typed in
bars, "4", or bars and the beats of a last bar cut short, "3.2"
(`Score.SetLength`, `Score.LengthText`: the last bar's own `Length`,
so no time signature is needed for it, which the sections' list in
the file keeps as `last`). Shorter than the notes in it is refused;
empty bars and rests past the new end go. A section's double barline
says its length, "double barline, 3 bars and 2 beats", whichever
track the user is on; and anywhere, empty space that runs to the end
of its bar says the empty bars after it too, "empty, 2 beats and 3
bars", since those are passed over; from the start of a bar it is
all bars, "empty, 4 bars". A section that goes round does
not grow by being played into: a key struck just before a barline is
written on the bar played next (`Recorder.Quantise`), which at a
section's end is its first bar, and a take begun at its double
barline starts at its first bar; `TimelineView.Regrid` does the same.

Moved by the grid (Alt with Left and Right) onto silence, a rest or
empty space, the cursor says where it is, "bar 1 beat 3 50%", and
not how much silence there is: the grid goes to places, and that one
has nothing at it (Rory, 10 December 2026). Onto a note or into one
it is read as ever, and so is silence come to by the arrows.

Insert Emptiness, Control+E (Rory, 10 December 2026;
`Score.InsertEmpty`), asks how many bars and puts that many of empty
space, with no rests in it, in at the cursor in every track, what is
there going later: before the bar at the start of one, and from part
way through one, what starts at the cursor or after it, and the
note or rest the cursor is inside, goes that many bars on to the
same beat. The bars that move keep their time, key, tempo and repeat
signs. In a section's own timeline it is the section that grows,
wherever it is put; in the piece it is refused where the cursor is
inside a section put there, which is one thing.

A note heard as it is landed on, selected, or typed is heard as it
is played (`Playback.Hearing`, from `Playback.Played`, which is also
what plays the piece): as hard as it is struck or its accent makes
it, staccato or tenuto or slurred, and for as long as it lasts where
that is less than `Playback.Preview`, 350 milliseconds, which is as
long as any is heard. When each note was struck apart from where it
is written is not part of it.

Whatever is said of a note or chord is heard too, where notes are
played as the cursor moves: landed on, and, while selecting, the one
element a move took in; a stretch of several is counted and not
played, each being short.

A slide (Rory, 10 December 2026; `Marks.SlideUp`, `Marks.SlideDown`,
`Element.Slid`) is a chord whose notes are struck one straight after
another, from the lowest up or the highest down, each held until the
next is down and then let go, the last being the note that lasts: on
an instrument that glides, a slide into that note at the
instrument's own glide rate and curve, which a short note slurred
into a long one only comes near. It is read in the order it is
played, "E 2 slides to C 3 quarter". I on a chord of two notes or
more turns it to a slide up, a slide down, and a chord again, saying
"C 4 slides to E 4" or "chord" and sounding it; on one note, "No
chord here". Played, the notes are `Playback.SlideGap`, 2
milliseconds, apart, and each but the last is held
`Playback.SlideHeld`, 10 milliseconds, past the next one's strike
(`Playback.Perform`); heard as it is landed on they are a tick of
the program apart, 12 milliseconds. A slide whose notes were played
in and not yet quantized is played as it was played, its notes'
own `Late` being the slide. On an instrument of one note at a time,
notes that a take or Quantize brings to the same place cannot be a
chord and are a slide, up or down as the last struck is above or
below the first (`Recorder.MarkSlides`), where before they were a
chord of notes struck apart that Quantize then struck together; on
any other instrument they are a chord, and a slide is made by hand.
The file keeps it as its first note's `<play><other-play
type="slide">`, up or down; print shows the chord.

A track in the percussion clef is a drum's (`Track.Unpitched`; Rory,
10 December 2026): its notes are not named, an element reading as
its length alone, "quarter", or "2 notes, quarter", and a note typed
is heard and not said. Where its instrument plays one sound at a
time (`Mixer.Mono`) there is one note at a place: whatever letter or
key makes it, it is written on the middle line (`Track.DrumLine`), a
second typed there is refused, "A note is already there", and keys
struck together in a take are one note (`Recorder.Write`'s `only`).

A transposing instrument's track holds its notes as they are written
(`Track.Chromatic`, `Track.Diatonic`: how far from written it sounds,
in semitones and in letter names, -2 and -1 for a clarinet in B
flat). So: playing and the note heard as it is typed add
`Chromatic`; a key played on the MIDI keyboard, which is what
sounds, is written that much the other way (`Recorder.Write`,
`TimelineView.EnterKey`); the key a track is written in is the
piece's moved round by `Track.KeyShift` fifths (`Score.KeyFor`: two
sharps for the clarinet where the piece is in C, the key's other
name past seven), which is the key letters are typed in, notes are
named by, and the part's `key` in the file, beside its `transpose`;
and a file's key is brought back to the piece's by its first part's
transposition. Giving a part another transposition writes its notes
again so that they sound as they did (`Appearances.Apply`,
`Pitch.Transposed`), in every section too. There is no concert-pitch
view. An
instrument nobody has changed is not written down: `StripSetting.
Instrument` is null, the file keeps nothing of it, and a plain
MusicXML file loses nothing by it. It is written down the first time
its state is read and its patch is no longer the one it started with
(`Mixer.Capture`, comparing patches with their names taken out
against what the first untouched one saved as), and is then kept as
any plugin is. Where CalmSynth cannot be loaded a track plays the
engine's own saw, and why is said once. Effect puts CalmSynth's
effect on a track, a bus, or the master, and Bypass Effect passes it
over. A plugin's state is read when the file is saved. A plugin telling the
host its state changed, as when its patch is edited, makes the
document unsaved.

CalmSynth's controller is built in (`EmbeddedController`; CalmSynth's
docs/controller/embedded.md is the contract). The program references
the controller's project, `..\CalmSynth` or where `CALMSYNTH_ROOT`
says, and so carries a copy of its assembly with the plugin and
command line that travel with it: the plugin loaded is that one
(`EmbeddedController.PluginPath`, unless the setting names another),
so the trees and the instances are one build and speak one protocol
whatever CalmSynth is installed. The instances connect to a socket of
this instance's own, each under a name that says its strip
(`Instance.Tag`), told to it by the environment just before it is made
(`Mixer.BeforeLoad`). They do not appear in the CalmSynth program, or
to its command line's `--live`. The controller is made only where the
engine is CalmDAW; the tests' recording engine has none.

The patch tree of the strip's instrument, and after it its effect's,
are widgets in the window after the track list, a Tab on, named
"Instrument" and "Effect" whatever their patches are called, and
there once their instances have connected. They are those of the strip last chosen from the
timeline or the track list, so going into a tree does not change
whose it is (`PlaceTrees`, from the ticker). Every command of the
controller is the tree's own, and answers there ahead of the
program's on the same keys: Control+O opens a patch, Control+S saves
one. The Mixer and Keyboard dialogs have the strip's trees too, after
their controls, for as long as they are open; a tree keeps its line
through the move. They go back to the window on the tick after the
dialog has closed, since a widget made in the window while a dialog
is open belongs to the dialog.

The track list holds the tracks, then the buses ("Reverb, bus"), then
"Master". Delete there deletes the track or bus it is on. While the list is on a
bus or the master there is no timeline, which is a track's: it is
hidden until the list is on a track again, so nothing of a track is
in reach from a bus. The
mixer's commands act on one strip (`Instance.Target`): the bus or
master the list is on, or with the list on a track the timeline's
track's; and in a dialog opened on a strip, that strip's throughout.
So Delete Track run from the palette deletes the bus the list is on. The list is kept on its bus by which bus it is
(`_listStrip`), not by its row, as tracks and buses come and go:

- Volume Up and Down (Alt+Equals, Alt+Dash) a dB at a time, and
  Volume, typed; Pan Left and Right (Alt+Comma, Alt+Period) a tenth
  at a time, and Pan Centre. Alt with the arrows is the framework's.
- Mute (F5) and Solo (F6): a solo silences the other tracks, not the
  buses or the master. Bypass Effect (F7).
- Mixer Status (Alt+Shift+I) says everything the strip is set to.
  Alt+I goes to the track's Instrument tree: the tree's own SRUI
  shortcut, read with it ("Instrument tree view note alt i"), as the
  lists' and the timeline's are, and not a command. Where there is no
  tree, on a bus or before the instrument has connected, it does
  nothing.
- The engine is told no more than has changed (Rory, 10 December
  2026): going to another track is only another strip to play by
  hand (`SetLive`), and `Playback.Sync` gives a strip its notes
  again only where they are not the ones it was last given. CalmDAW
  then lets go only what has gone (`set_notes`: a note keeps its id
  from one giving to the next, so one that is still there sounds on,
  and one edited or deleted while it sounds is let go, itself);
  until that day it let go everything the strip was sounding, and a
  move between tracks, which gave every strip its notes again, cut
  every sounding note off. Everything is let go when playing stops.
- A strip's output goes to the master, a bus, or nothing, and to a
  bus by one of its inputs: its own, or a sidechain of its effect
  (`StripSetting.OutputPort`; Rory, 10 December 2026). The Mixer
  dialog has the inputs as a list beside the output's, called
  Destination, there only for a bus. To the engine a sidechain is no output and a send of all of
  it to that input, a send being after the fader (`Mixer.Route`).
- Mixer (Alt+P, as OSARA has a track's parameters) is the strip as a
  dialog of sliders: level, pan, mute, solo, bypass, where its output
  goes, and each send's level. It has no heading: the strip is the
  one it was opened on.
  Space plays from a slider, as from the timeline; on a check box it
  is the box's own.
  A level at the bottom of its slider, minus 60, is off.
- Effect (Control+Shift+E) puts a strip's effect on or takes it off.
- New Bus (Control+B); Rename Track and Delete Track act on a
  bus chosen in the list.
- Send: to a bus, to its main input or one of its three sidechains,
  which are the inputs of its CalmSynth effect, at a level in dB;
  "off" takes the send away. Output: the master, a bus, or nothing
  but the sends. What would have a strip hear itself is refused.

# 7. The MIDI Keyboard

The engine opens the MIDI input (a setting names it; blank is the
first there is), plays its keys on the live strip itself, and stamps
each with the beat that was being heard; the program only reads them
from its ticker. So the keyboard plays the current track's instrument
whatever the app's thread is doing, and from any tab of the shell.
The input is one program's at a time: the first score opened has it
until it closes.

Keyboard Mode (F8) turns between two uses of it, saying "Step entry"
or "Live" and no more (Rory, 12 December 2026):

- Live, the default: the keyboard plays. Record (F9) plays from the
  cursor after a bar counted in, and again, or Space, ends the take,
  which is written into the score as one change ("Recorded 12 notes,
  1 voice added"). A take is written on the grid and played as it
  was played: `Recorder` makes it notation, where each key went down
  and where it came up rounded to the grid within their bars, so the
  digit keys choose the resolution and a triplet grid gives triplets;
  and each note keeps how far from the grid it was struck
  (`Note.Late`) and when its key came up (`Note.Release`, worked
  out in `Recorder.Write` once every note is in), which are how it
  sounds. Quantize is
  what brings the playing to the grid: where it starts always, and
  how long it lasts where that is asked for. It goes from where each
  note was struck, its `Late` after where it is written
  (`Recorder.Snap`), so a take written on a coarse grid and quantized
  to a finer one goes to where it was played, and a chord the coarse
  grid made of notes played one after another comes apart (Rory, 10
  December 2026; until then it went from where the note was written,
  and a take quantized to a finer grid than it was recorded on stayed
  where it was and lost how it was played). A chord that comes
  apart so loses the length it shared, which was the coarse grid's:
  each of its notes is written as a take writes it, up to the next
  note struck where its key came up within a grid unit of that and
  otherwise for as long as it was held, and sounds as long as it did.
  A take follows the grid until it is quantized (Rory, 10 December
  2026: "an unquantized take should automatically adjust itself to
  the grid size you are in ... in and out of chords"). Each note a
  take writes is free (`Note.Free`, on the first piece of a note of
  tied pieces). Whenever the grid changes, by a digit, the type keys,
  the step keys or a typed length, every free note of the score is
  written again on the new grid (`TimelineView.Regrid`): the notes are
  made keys held again, each struck where it is played and held for
  as long as it sounds, and go through `Recorder.Quantise` and
  `Recorder.Write` as the take did, the voices of a staff together,
  over bars counted straight through (`Performance.Straight`). So the
  notation is what the take would have been on that grid, the same
  every time, and how it sounds does not change at all. A free note
  keeps its name, its marks other than the slur, which the playing
  says again, and its velocity. The changes are one step of undo
  however many grids are gone through ("regrid"), and nothing is said
  but the grid. Quantize clears `Free`: what it writes is where it is
  played, and stays. A voice a coarse grid needed is left, empty,
  when a finer one no longer does. The file keeps the flag as the
  note's `<play><other-play type="take">`; a file opened is not
  written again until the grid next changes. In the
  notation, a note is written up to the next one struck where it
  was played up to it: a key still down as the next note is struck,
  and let go within a grid unit of it (or 150 ms, `Recorder.Legato`,
  where that is longer) and before that note is, is slurred into
  that note (`Marks.Slur`), so legato playing is written as it is
  played; held longer, it is two parts sounding together and no
  slur; and a key let go before the next note by no more than a
  grid unit, nor a quarter of the way from the one strike to the
  other, is written up to it too, so a quarter played a little
  short is a quarter. Notes struck together and let go within a
  grid unit of each other are one chord; and whatever still overlaps
  goes to the next voice of the same staff that will take it, a new
  voice where none will, as many as it takes. Where the track's
  instrument plays one note at a time there is one line instead: a
  note ends where the next begins, however long its key was down,
  and is slurred into it where it was down as that was struck, so
  nothing goes to another voice (`Recorder.Cut`). Which it is, is
  the patch's to say: the polyphony of its CalmSynth's note, "mono
  with glide" or "mono retriggering", read from the instrument's
  saved state as the take is written (`Mixer.Mono`). Quantize cuts a
  mono track's notes the same way. A take goes in beside what is
  there, by the score's rules, on the cursor's staff. Each note keeps
  how hard it was struck (`Note.Velocity`). The file keeps the three
  as a note's `attack`, `release` and `dynamics`.
- Step entry: each key is a note typed, for the current duration, as
  a letter is, named as the key signature names it; with Shift held
  the keys join one chord (`TimelineView.EnterKey`). Keys are typed
  where the timeline is, or on the Keyboard dialog's keyboard, and
  nowhere else (`HearKeys`); until 12 December 2026 only where the
  timeline was, so in the dialog every key was dropped.

Keyboard (Alt+B, as REAPER's virtual keyboard) is a keyboard played
from the computer's, for as long as its dialog is open: Z plays the
centre note, middle C until it is moved, and from a C, Z to M are the
white keys of an octave with S, D, G, H, J its black keys, and Q to P
with the digits the octave above, each sounding for as long as it is
held. Each row carries on to its right-hand end (Rory, 11 December
2026): the lower through Comma, L, Period, Semicolon to Slash, the E
of the octave above, and the upper through the left bracket, Equals
and the right bracket to the G an octave and a half above Q. Left and Right move it an octave and Up and Down set how hard it
strikes; Control with the right and left brackets are the
instrument's next and previous patch, passed on to CalmSynth
(`EmbeddedController.StepPatch`). Control with a digit sets the grid,
Control with Equals and Dash step it, and Control+Shift with them
turn its type (Rory, 12 December 2026), the keys themselves being
keys of the piano, with Shift too, which in step entry holds a chord
together. In step entry the dialog has the timeline, a Shift+Tab back
from the keyboard: a widget stays where it was made, so it is a
timeline of the dialog's own on the same session (`MakeTimeline`,
`_dialogTimeline`), which is `_timeline` to the whole program while
the dialog is open, with the window's grid (`TakeGridOf`), given back
as it closes. F8 hides it and shows it. Its dialog is the keyboard, the centre note, and the track's
Instrument tree and its Effect's. It has no Close button: Escape
closes it (Rory, 11 December 2026), so the patch is one Tab nearer
the keys coming back round. Closed, it leaves the
user on the timeline wherever it was opened from; the Mixer dialog
goes back to where it was opened, but for a patch tree, which is not
in the window again until the next tick, and then to the timeline
(`LandOffTrees`). The centre note is a
`NoteSlider`: the arrows move it a semitone, the page keys an octave,
and a letter takes it to the nearest note of that name, with Shift
its sharp, or its flat where the key signature is of flats; it is
read as a note is. Its keys are stamped by the program as they are pressed, so
they are as steady as the app's thread, and are recorded as a MIDI
keyboard's are: Record works with it and no MIDI keyboard. It does not
type notes; the letters do that in the timeline.

The program's own commands work in a dialog too, so a widget in one
does not bind their keys again.

Quick Monitoring passes over effects on the track being played that
are later than 12 ms, so playing stays quick under a slow chain.

# 8. Automation

A strip has a lane for each thing of its that is automated
(`LaneSetting`, in the mix): its fader, in dB; its pan; or a parameter
of its instrument or effect. CalmSynth shows its host every input of
a patch that is not for sound as a parameter, named for its module
("filter cutoff") and worded in its own units, and that name is how a
lane knows its parameter, found afresh each time the lanes go to the
engine. A setting is not automated: the host changing one is an edit
to the patch.

A point (`LanePoint`) is in a bar, as a note is, with a value and a
shape, which is how the lane gets from it to the next: hold, linear,
slow start, slow end. So a bar played twice plays its points twice
(`Mixer.SyncLanes`, which lays them along the performance). A point
past the last bar, as one at the double barline for where a lane is
to end up, is played once, as far after the end as it is written. The
engine works a lane out once a block and lines it up with the notes
(CalmDAW's guide). Stopped, the engine is told where the cursor is as
it moves (`Playback.Follow`), and the lanes hold their values there:
a note typed or landed on at bar 9 is heard through the filter as it
is at bar 9. Lanes are part of the mix: saved with it, and a
step of undo like the rest.

`EnvelopeView` is a lane as a widget, role "automation", named for
what it automates. Its cursor is the timeline's. Left and Right go
from point to point; Up and Down move the cursor a grid unit earlier
and later; Enter puts a point there, or changes the one there, asking
its value in the parameter's own words; Control with Up and Down
nudge a value and Shift with them turn the shape; P and Shift+P move
a point by the grid; Shift with Left and Right selects, Control+A all;
Delete, Control+C, X, V. The digits set the grid and Backspace asks
for it, as in the timeline, whose grid it is; Space plays. Control+J
jumps and Control+Shift+J says where the cursor is, as in the
timeline (Rory, 12 December 2026).

In the window it is a Tab on from the patch trees, and is the lane of
the line the cursor of the tree last in is on
(`EmbeddedController.Parameter`), and is there only while that line
is one the plugin gives its host a parameter for. In the Mixer dialog the Volume and
Pan sliders each have theirs a Tab on.

Expand Repeat does not yet copy a repeat's points to the bars it
makes, nor move the points of the bars after it.

# 9. Sections

A `Section` is a stretch of music with a name and a timeline of its
own, written once and used wherever it is put: the pattern of a
pattern sequencer, in notation. Its body is a `Score` with bars of
its own and the piece's tracks, which every timeline shares: a track
has an `Id`, and `Score.Mirror` makes the tracks of the piece and of
every section those of the timeline the user is in, so every track
command works from either. A body's `Root` is the piece, which alone
holds `Sections`. A section has no tempo unless one is put in it; on
its own it is at the piece's first.

An `Instance` is one place a section is put, in the piece or in
another section (a section never holds itself, however deep:
`Score.CannotInsert`): its bar, how many `Times` over it is played,
whether it is in every track (`Track` 0) or one, and whether its
automation is followed. It is the section and not a copy. The bars it
holds are real bars of the timeline it is in, empty in the tracks it
covers, so a bar's number means the same everywhere; `Score.Reflow`
keeps them as many as the section now has, moving what follows, and
in every track makes them the section's bars (time, key, and tempo
where it has one). `Score.Flatten` is a copy of a timeline with every
section in it written out as its notes, bar for bar the same: it is
what is played (the instance's `Sync`), saved as the score, and printed.
`Session.Settle` mirrors and reflows after every change.

`Session.Score` is the timeline the user is in, the piece's or a
section's (`Session.Scope`), and every edit is to it; `Session.Root`
is the piece. Undo keeps the piece, sections and all.

- New Section (Control+Shift+N) makes one in the time and key at the
  cursor, and goes into it. Its properties are asked for as it is
  made (its name, with the next number's there to take, its length,
  one bar unless another is typed, and whether it loops); Escape
  makes nothing.
- The Sections list is a Tab on from the track list, there once there
  is a section: "Song", then each section. Moving in it goes to that
  timeline. F2 is a section's properties; Delete deletes it, asked first where
  it is used, with every place it is put and its automation.
- Insert Section (Shift+Enter) puts one in this track at the cursor,
  and Insert Section In Every Track (Control+Shift+Enter) in all of
  them: a list of the sections that can go there, and "Follow section
  automation". It goes in at the start of the cursor's bar, or the
  next where the cursor is part way through one, and what is there
  moves later: in every track, the bars; in one, that track's notes.
  One track's is refused where the time signatures are not the
  section's throughout, or where a section in every track comes later.
- In the timeline a section is one stop, "section Chorus, 4 bars",
  and nothing is typed over it. Enter goes into it; Escape leaves a
  section, back to where Enter was pressed, or, come to from the
  list, to where it was last put or gone into, else to a place it is
  in the piece, else the piece's start. Delete takes it out with its
  bars. Expand Repeat on one writes it out as its notes. Make Section
  Unique gives that place a copy of its own, and Section Times asks
  how many times over it is played there (neither has a key).
- In a section only the section is heard, and it goes round
  (`SectionLoops` times). A take recorded there is written a pass at a
  time (`WritePasses`), so each pass is heard on the next, and is one
  step of undo. Export Audio is refused there.
- A lane belongs to a timeline (`LaneSetting.Section`), so automation
  made in a section is the section's. Where a section is put with its
  automation followed, its lanes are played there in place of the
  timeline's own for as long as it lasts (`Mixer.Along`); one in a
  single track is that track's strip's alone.
- In a file the score has every section written out, for other
  programs, and the sections are beside the mix: `sections.json`, the
  list and the places, and each body as a score, `section-N.musicxml`
  (`SectionFiles`). Reading takes the written-out notes out again. A
  plain `.musicxml` holds the notes and loses the sections, and says so.

Not yet: selecting, copying, or moving a section's place; a section
in one track is not moved by a later change to a section in every
track before it, and one whose section grows moves its track's notes
through a later section in every track; the points of the bars after
a place are not moved when its section changes length.

# 10. Audio

Audio on a track, and its editor (Rory, 11 December 2026: REAPER's
way of editing audio "is too finicky if you're blind"). Audio is
edited by statements, which say what is done to it and where, and
never by changing its samples; there is no audio clipboard, the
statements being meant to be rich enough to do without one. First
made that day, and to be tried and changed.

An `AudioSetting` is a sound file, by its whole path, and where it
starts in a timeline, with its statements. It is in the mix, on a
part's strip (`StripSetting.Audio`), so it is a step of undo, is saved
in `mix.json`, and is heard beside the track's instrument through its
effect, fader and sends. It runs at its own speed whatever the tempo.
Insert Audio (Control+Shift+A) puts a sound file on the current track
from where the cursor is, saying its name and length. CalmDAW reads
WAV; any other file is read by SRUI's decoder, as CalmSynth's sampler
has its samples, and its frames handed over (`Mixer.Decode`,
`IEngine.NewSound`). Audio that runs
past the last bar is played to its end (`Playback.AudioEnd`), and is
something to play and to export where there are no notes.

An `AudioStatement` is kept in seconds from where its audio starts
(Rory, 11 December 2026), and the item says whether its statements
follow the tempo (`AudioSetting.Synced`). Following it, as a track's
audio does to begin with, they are seconds at 120 quarter notes a
minute, half a beat each, so a statement put at a bar stays at that
bar when the tempo changes, and is heard 120 / tempo times as far in
(by the tempo of each bar it passes, where that changes). Not
following it, they are seconds as heard, and stay there. T in the
editor turns an item between the two, each statement staying where it
is now heard: "Bars: statements follow the tempo", read and typed as
bars and beats, and "Seconds: statements stay where they are whatever
the tempo", read and typed as seconds, "2 s". Being from the audio's
start, statements go with their audio when it is moved. `AudioClock`
is the timeline's time for this, taking no repeat. A statement is
heard where it is. CalmDAW's `engine\src\audio.rs` says exactly
what each does, and works the sound out again, on a thread of its
own, whenever the statements change (`Mixer.SyncAudio`, which gives
the engine only what has changed), so an edit is heard as the piece
plays; the file is not touched.

- Volume, in dB, and Rate, 1 being the sound as it is, are points of
  curves: each lasts until the next of its kind and gets to it by its
  shape, as a lane's points do. Before the first of a kind the sound
  is as it is. A rate is varispeed: 2 is twice as fast and an octave
  up, 0 stands still. It is typed as "0.5", "50%", or "-12 st".
- Play (Rory, 11 December 2026, in place of a repeat that filled its
  own stretch) plays a stretch from somewhere else, so many times:
  what is heard between two places of the timeline, forwards or
  backwards, or the file as it is there. It is a reference and no
  copy: the stretch is played with its volume, its rates, and
  whatever it plays in its turn, so plays nest, and a change to the
  stretch is a change wherever it is played. It is the audio
  clipboard, and, played once, a paste that stays the thing it was
  copied from. The sound waits meanwhile, so what follows a play is
  later by as long as it lasted, until a resync. Rory's stutter: a
  sixteenth into a beat, play the sixteenth before three times, and
  resync at the next beat. A volume or a rate where a play is heard
  is on top of what it brings. A stretch that would play itself, by
  whatever way round, is refused, "That would play itself"
  (`AudioStatement.PlaysItself`, which takes every rate for 1; what
  gets past it the engine plays as silence). A play of the file with
  no end is the sound put there, to go on from.
- Reverse to End: what would be heard of the stretch is heard
  backwards, its volume, rates and plays with it, and what follows is
  where it was. A reverse inside a reverse is forwards again. A rate
  or a volume at the reverse's own place goes by the order (Rory, 12
  December 2026): before the reverse, as it is to begin with, its
  curve is reversed with the sound, a tape stop heard backwards;
  after the reverse, the curve is on top of the reversed sound, the
  way round it is written as far as the reverse's end, the sound
  backwards slowing to a stop. Until then the order made no
  difference. A reverse with no end takes its curves with it either
  way.
- End ends the reverse last begun and not ended; with none, it stops
  a play. A reverse with no end lasts to the end of the sound.
- File (Rory, 12 December 2026) says where in the file the sound is
  read from: from a second of it, to its end or to another second,
  past which is silence. It is what trims and cuts, and every item
  has one, put where the audio starts as "file from 0 s"
  (`AudioSetting.Ensure`); deleted, the last of them is that again.
  The file from half a second, said half a second in, is the sound
  with its start gone and the rest where it was, nothing being read
  before the file is first said; said again further on it is a cut.
  Its seconds are the file's own, whatever the tempo. What follows a
  file statement, as far as the next, goes with the sound it was put
  on (`AudioSetting.Shift`): when the statement is moved, when its
  From is changed, and when one is put in or taken away, a statement
  after it is moved so that it is still on what it was on, and one on
  sound now cut away is left where the file is said. That is worked
  out as though nothing but the file statements changed where the
  sound is.
- Resync puts the sound where it would have been had nothing been
  done since the file was last said, stops a play, and the rate is 1
  from it. The rate before it
  does not make its way there: it stays what it was until the resync
  (until Rory found it, a rate of 0 before a later resync climbed
  back up to it). Rory's tape stop: rate 1 on the last beat of a bar,
  rate 0, or 0.5 for a gentler one, at the next bar, and a resync
  there or later.
- Statements at one place are done in the order they are in, and are
  read in it.
- Where what is read changes, by any of these, what was heard gives
  way to what is over 4 milliseconds, so nothing clicks. A play, a
  resync and the file each have a Crossfade box, checked to begin
  with (`AudioStatement.Sudden`): unchecked, the statement cuts,
  there, and is read "resync, no crossfade".

The Audio list is the last thing in the window, a Tab on from the
patch trees and their lane (Rory, 12 December 2026; it was before
them: the trees are made in a group with no name, `_treeSlot`, that
sits before the list), there once the
project has audio, and reached by Alt+A, its own shortcut: every
audio item of the project, "kick, Track 1, bar 3", found by typing
its name as in any list. Delete takes the item off its track and
leaves its file. Enter, which is the list's own activating of its
row (bound as a key it was Enter again in the editor it opened),
opens the audio editor on it: a dialog of the
item's statements (`AudioView`, with no name and no role, the list
having just said which it is, so it is read as the place and what is
there; Rory, 12 December 2026) and
one button, and Escape closes it. The cursor is the timeline's, and
goes to where the audio starts, on its track and in its timeline.

- A place with statements is one stop (Rory, 12 December 2026),
  read as all of them in the order they are done, "bar 2 beat 1, rate
  0, linear, resync". Left and Right go from place to place; Up and
  Down move the cursor a grid unit, with or without statements there.
  Home and End are the first and last.
- Enter asks what the statements at the cursor's place are to be, in
  one dialog (`AskStatements`, `AudioAsk`): a list of the kinds,
  numbered, those that are there checked and first, and after it the
  boxes of each kind that is checked, a Tab on, there only while it
  is: a volume's level or a rate's with the curve to the next; a
  play's stretch, typed as places are in Jump, "1.1" to "1 1.25", how
  many times, backwards, and "The file as it is, not as it is heard";
  the file's From and To in seconds, To empty for its end. Space
  checks a kind, and unchecks it, which takes its statement away. A
  place can have several plays: a slider, Plays, says how many, eight
  at most, and each has its boxes. It can have several ends too, each
  ending one reverse or stopping a play: a slider, Ends, says how
  many. Statements alike that follow one another at a place are
  read once with how many, "3 ends", "2 of play bar 1 beat 1 to bar 1
  beat 2" (`AudioStatement.SaidAll`). A new play starts as the grid unit
  before the cursor, once; a new file statement as what is being read
  there. Shift with Up and Down move a kind earlier and later in the
  list, read with where it now is, since those at one place are done
  in the list's order; the order is kept for the next time. With
  nothing there and none checked, OK puts in the kind the list is on,
  as it starts. Opened on statements, the dialog is on the first
  one's own box, the list a Shift+Tab back; Shift with Enter opens it
  on the list. All of it is one step of undo.
- Control with Up and Down nudge a value: the volumes among those
  acted on (a dB), with none the rates (0.05), with none the plays'
  times. Shift with them turn a curve's shape, P and Shift+P move the
  statements by the grid.
- Shift with Left and Right selects, Control+A all, each place read
  with "selected" after it and no comma; Delete, Control+C, X and V.
  The clipboard is every audio item's.
- The digits set the grid and Backspace asks for it. An item kept in
  seconds has a grid of seconds, a tenth to begin with, which Equals
  and Dash make longer and shorter, from a millisecond to five
  seconds.
- Control+J jumps, as in the timeline: to a bar and beat, or for an
  item kept in seconds to so many seconds into the audio. Audio runs
  on past the last bar, and so does the editor's cursor, by a jump,
  by Up and Down, and by going to a statement there: no bar is made
  for it (`Session.Beyond`, set while the editor is open; `JumpTo`'s
  `beyond`), and the cursor is put back on the double barline when
  the editor closes. Control+
  Shift+J says where the cursor is as the timeline says it, or "1.5
  s, bar 1 beat 4". The widget that asked for a jump is shown where
  it now is before it is read (`TimelineView.AfterJump`).
- I says what is heard at the cursor, since it cannot be seen: "file
  3.2 s, rate 0.5, backwards, minus 6 dB, play 2 of 3" - where in the
  file it is read from, by whatever plays and reverses it is come to,
  and "Silence", or "After the audio, which ends bar 5 beat 1".
  Shift+I reads the whole of what is heard, as the stretches of the
  file it is made of in the order they are heard, a stretch heard
  again straight after itself said once: "bar 1 beat 1, file 0.5 s to
  2.5 s. bar 2 beat 1, file 2 s to 2.5 s, 3 times. Ends bar 3 beat
  1". CalmDAW works both out without making the sound (`IEngine.
  Probe`, `Outline`, its `audio::probe` and `outline`, a thousand
  times a second).
- Space plays the piece, or for a sampler's sample, which is in no
  timeline, the sample alone. Shift+Space plays the audio alone from
  the cursor, as its statements make it and past the mixer, and
  Control+Space its file as it is, from where in it is being read at
  the cursor (`AuditionAudio`, `IEngine.Audition`: the frames are
  made, written to a temporary file, and played by the shell's sound
  device). What is played comes in over 5 milliseconds and goes out
  over as long at its end; stopped part way, it is cut, SRUI's sound
  having no fade. Any of the three stops what is heard that way, and so
  does closing the editor.
- "Keep as a new file" writes what the statements make to a file
  beside the one it was read from, "kick edit 1.wav", and the item is
  then that file with no statements: one step of undo, which goes
  back to the first file and its statements. The first file is never
  written over.

The samples of the tracks' samplers are in the Audio list too (Rory,
11 December 2026), "kick, Drums, sample", each sampler of each
track's instrument that has a sample whose file is there
(`EmbeddedController.SamplerSamples`, looked at twice a second).
Enter on one that has not been edited makes its item
(`AudioSetting.Module`, the sampler's module as CalmSynth numbers it)
and opens the editor on it. A sample is in no timeline: the
editor's cursor is a ruler from the piece's start, its statements
are from the sample's own start, and are seconds whatever the tempo
until T is pressed. What they make is worked out by CalmDAW at the
sample's own rate (`IEngine.Compile`) and given to the sampler in
place of what it is playing by CalmSynth's controller
(`SupplyPlaying`), which cuts no note (CalmSynth's
docs/engine/state.md, section 10): on every change, and again to an
instance that takes the place of the one it was given to, as when
the project is opened (`SyncSamples`). The sampler's file is left
alone, and is still the sample's as the patch has it; a sample whose
item is deleted, or has nothing done to it, is given as its file has
it. Another sample opened in the sampler is the one the item is then
of, its statements kept (Rory, 12 December 2026): the item is the
sampler's, whatever it plays, found by the sampler's sample having
another path than the item's when the samplers are next looked at. It has no "Keep as a new file". This has no test of its own: the
tests' engine has no CalmSynth.

A project carries its audio: saved as `.mxl`, each sound file is in
the `calmdaw/` folder beside the mix (`AudioSetting.Kept`), once
however many items are of it, and on a machine that has not the file
where it was the audio is that one, written to a folder of the
user's own (`Mixer.CarriedFolder`, by what it holds).

Not yet: going to the next transient, or to where silence ends, the
cursor being a place heard and those places of the file; places of
the file with names, for a play to name; a rate worked out from where
a stretch is to end; a sampler's sample that the patch carries with no file;
audio in a
bar that is repeated starting again each time (it starts the first
time its bar comes up); a section's audio heard where the section is
put (it is heard in the section's own timeline); audio moved when
bars are put in before it; a preview of the file under the cursor
in Insert Audio's dialog, as the sampler's has; a filter box on the
list.

# 11. Build, Test, Publish

- `dotnet build` - builds the program and, because `Lightspeed.Core`
  is a project reference, whatever of Lightspeed it needs. A Debug
  build also packs and signs the program into Lightspeed's
  `artifacts\dev\`, which a Debug Lightspeed shell installs from at
  startup and while it runs. Packing needs this machine's signing key
  (`Pack keygen` in Lightspeed's `Tools\Pack`).
- `cargo build --release -p calmdaw` in the CalmDAW checkout, after
  a change there or on a fresh clone, before building this.
- `dotnet test` - the whole suite, headless, in a few seconds.
  `MUSICEDITOR_PDF=<path>` keeps the PDF the print test makes, and
  `MUSICEDITOR_MXL=<path>` a compressed file with a mix in it.
- `MUSICEDITOR_TAKES=<folder>`, set for the shell, keeps every take
  there as it was played, a JSON file each (`Recorder.Capture`):
  the keys held, the grid, and the score it went into.
  `Recorder.Captured` reads one back for a test, when a take comes
  out wrong.
- `dotnet publish MusicEditor` - packs a signed
  `artifacts\musiceditor-<version>.lsi` in the Lightspeed checkout.

Bump `Version` in `Lightspeed.MusicEditor.csproj` for a release; the
key (`musiceditor`) never changes.

# 12. Conventions

- What is said follows REAPER where it has a word: a measure is a
  "bar", and a place is "bar 3 beat 2 50%", the percentage being how
  far through the beat (`Words.Position`). The code and this file
  say measure for the thing itself.
- Speech follows `c:\CalmcomputersCentral\guidelines\screen-reader.md`.
  Terse; never repeat what was just spoken.
- Tests assert what a reader hears, through SRUI's harness. In a
  test, Shift is a key of its own: `Down` it before the Shift letters
  of a chord and `Up` it after, as a keyboard does.
- A program-defined type never leaves the instance that made it, and
  the instance never pushes a delegate into the shell (Lightspeed's
  guide, section 4.7). The print worker holds strings only.
