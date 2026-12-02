# Music Editor

A Lightspeed program for writing music in notation by ear: a list of
tracks and a timeline, notes typed by letter as MuseScore has it,
MusicXML as the file format, playback through MIDI, and print through
MuseScore. The repository, the namespace, and the package key are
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
    undo, which is whole copies of the score.
  - `Words.cs` - everything said about music: pitch names (the letter
    A is spoken "eigh"), note values in American or British names,
    lengths in beats, keys. Also `Spelling`: which name a pitch gets.
  - `TimelineView.cs` - the timeline widget (section 3).
  - `MusicXml.cs` - reading and writing (section 4).
  - `Playback.cs` - the performance pass, the player, and the MIDI
    output behind `IMidiOut` (section 5).
  - `MusicEditorProgram.cs` - the entry point, the definition, the
    instance (files, tracks, the event commands, the dialogs), and
    `MuseScore`, which runs the engraver.
- `MusicEditor.Tests\` - xUnit, headless, through Lightspeed's
  harness. `ModelTests` hold the score's rules, `MusicXmlTests` the
  files (and print, on a machine with MuseScore 4), `MusicEditorTests`
  what is heard key by key, with a MIDI output that records.
- `MusicEditor.slnx` - both.

Lightspeed is a separate checkout, found through the `LIGHTSPEED_ROOT`
environment variable - read live by `Directory.Build.props` on every
build, `c:\CalmcomputersCentral\repos\lscs` when unset - and reached
from both project files as `LightspeedRoot`. SRUI must sit beside it.
`Lightspeed.Core` and `Lightspeed.Files` are project references with
`Private=false`: they are the shell's, shared with every program.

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
last measure is a place, read "double barline", and writing there
makes the measure; a file is written with a final barline there, and
a plain final barline read from a file is not kept as a passenger.

# 3. The Timeline

`TimelineView` is the one editing widget, role "timeline", named for
its track. Its item is what is at the cursor, read as "C 4, E 4
quarter", "half rest", "empty, 2 beats" (what is left of the space
from the cursor), or "inside G 4 half, 1 beat in"; "bar 3" leads
when the measure is not the one last read, with what changes there.
A move makes a new item, which is read whole; an edit under a still
cursor rewrites the item, and what the key says (the note's name) is
heard in place of the reading.

- Left and Right go to the next note or rest, passing over empty
  space. The one exception is the space after the last thing in the
  track, which is a stop of its own between that thing and the double
  barline: it is where the piece carries on. Other empty
  space is reached by Home and End (the measure's first and last
  places), the page keys, Jump, and Control+End, and is where the
  cursor is left after a note is typed; landed in, it is one stop
  that ends at the barline.
  Up and Down pick one note of a chord, coming in from the bottom
  going up. Page Up and Page Down move a measure and keep the beat.
  Home and End are the measure's ends; with Control, the piece's
  start and the place after its last element. Control+J jumps to a
  measure and beat exactly, which can be inside a note; Control+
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
  nothing else; T ties; R respells. A semitone is named as the key
  names it, else a natural, else a sharp going up and a flat going
  down (`Spelling`).
- Marks (`Marks`, flags on an element): S staccato, U tenuto, V
  accent, O marcato, H fermata, each a toggle on the note or on every
  note selected; a fermata goes on a rest too. They are read after
  the note ("C 4 quarter, staccato"), written as MusicXML
  articulations and read back, and go with a note when it is moved,
  resized, or copied. On a tied note they are on its first piece.
  Playback halves a staccato, holds a tenuto, and plays the accents
  louder; a fermata is not played yet.
- W goes to the start of the track, as Control+Home does.
- Repeats. Control+R makes the bars the selection touches, or with
  none the bar the cursor is in, a repeat ("Repeat, bars 2 to 4"). It
  is the bars', so every track's, and a selection that ends on a
  barline does not take in the bar after. Doing it again over a
  repeat that is there replaces it: that is how its range is changed.
  The signs are read with the bar ("bar 2, repeat start", "bar 4,
  repeat end"). Q goes to the first bar of the repeat the cursor is
  in. Control+Shift+R expands it: its bars are copied after it, once
  for each further time through, in every track, the signs come off,
  and what follows moves later; a tempo, key, or time that changed
  inside it is put back on the copy's first bar, so it sounds as it
  did. A repeat with numbered endings is not expanded yet. Remove
  Repeat (no key) takes the signs off and leaves the music.
- Shift with a move selects, from where the cursor was to where the
  move goes: Left and Right, Page Up and Page Down, Home and End (End
  to the barline), with Control the piece's ends, and Control+A the
  whole track. Each says what it took in or let go ("D 4 quarter
  selected", "3 notes unselected"). A selection is a stretch of time
  in the one track (`Session.Anchor` to the cursor), and holds every
  element that starts in it; any move without Shift ends it. With a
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

The program's own commands: New, Open, Save, Save As, Export PDF, Play
From Start, New Track, New Voice, Rename Track, Delete Track,
Instrument, a Key command for each of the fifteen signatures (the
major and minor that share one are one command, said as the pair:
`KeySig.Paired`; a file that states a mode keeps it), Time commands
for the common signatures and Time Signature for any, Tempo, and a
Clef command for each clef. Key, time, and tempo go on the measure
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
unfinished tuplet. A compressed `.mxl` is
read; it is saved as plain `.musicxml`.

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

# 5. Playback

`Playback.Perform` turns the score into timed MIDI messages from a
place: ties merged, tempo followed, one channel per part (stepping
over channel 10). Repeats are taken: `Playback.Route` is the measures
in the order they are played, read from the bars' repeat signs and
from the numbered endings on the barlines a file carried, which are
passengers and not part of the model, so endings can be heard and
kept but not yet written from the keyboard. A repeat with no start sign goes back to the
beginning; an ending is played only on its own time through. Segno,
coda, and da capo are not followed. Playing from the cursor starts at
the first time its measure comes up. `Playback.Playhead` is the
measure and beat being played, and Control+Shift+J says it ("bar 20
beat 2 50%, playing") while something plays, in place of the cursor. `Playback` sends them from the instance's 5 ms
ticker, on the app's clock, so the tests drive it with `Wait`. A note
is also sounded as it is typed and as the cursor lands on it (a
setting). `WindowsMidiOut` is winmm's default output, which is the
Microsoft GS Wavetable Synth unless the machine is set up otherwise:
about a tenth of a second late. Lightspeed's audio service is not
used; a soundfont synth behind `IMidiOut` is the way to it later.

# 6. Build, Test, Publish

- `dotnet build` - builds the program and, because `Lightspeed.Core`
  is a project reference, whatever of Lightspeed it needs. A Debug
  build also packs and signs the program into Lightspeed's
  `artifacts\dev\`, which a Debug Lightspeed shell installs from at
  startup and while it runs. Packing needs this machine's signing key
  (`Pack keygen` in Lightspeed's `Tools\Pack`).
- `dotnet test` - the whole suite, headless, in a few seconds.
  `MUSICEDITOR_PDF=<path>` keeps the PDF the print test makes.
- `dotnet publish MusicEditor` - packs a signed
  `artifacts\musiceditor-<version>.lsi` in the Lightspeed checkout.

Bump `Version` in `Lightspeed.MusicEditor.csproj` for a release; the
key (`musiceditor`) never changes.

# 7. Conventions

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
