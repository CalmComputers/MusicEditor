using Srui;

namespace Lightspeed.MusicEditor;

/// <summary>A slider whose value is a note: the arrows move it a
/// semitone, the page keys an octave, Home and End to its ends, and a
/// letter takes it to the nearest note of that name, with Shift its
/// sharp, or its flat where the key signature is of flats. It is read
/// as a note is, named as the key signature names it.</summary>
public sealed class NoteSlider : Widget
{
    public const int Lowest = 0;
    public const int Highest = 96;

    private readonly Func<int> _fifths;
    private readonly ListItem _item = new("");
    private int _note;

    /// <summary>The note is the slider's item: what is read as it is
    /// come to, and again as it changes.</summary>
    protected override Srui.Element? CurrentItem => _item;

    private void Respell() => _item.Value = Words.PitchName(Spelled(_note, _fifths()));

    /// <param name="fifths">The key signature, sharps counted up and
    /// flats down, asked each time a note is named.</param>
    public NoteSlider(IWidgetContainer parent, string name, int note, Func<int> fifths)
        : base(parent, name, Role.Slider)
    {
        _fifths = fifths;
        _note = Math.Clamp(note, Lowest, Highest);
        Respell();
    }

    /// <summary>The note, as MIDI numbers keys.</summary>
    public int Note
    {
        get => _note;
        set
        {
            _note = Math.Clamp(value, Lowest, Highest);
            Respell();
        }
    }

    /// <summary>A key of a keyboard by name: as the key signature names
    /// it, else a natural, else a sharp, or a flat among flats.</summary>
    public static Pitch Spelled(int midi, int fifths) => fifths < 0
        ? Spelling.Semitone(new Pitch(0, midi + 1, -1), -1, fifths)
        : Spelling.FromKey(midi, fifths);

    public override bool ReservesKey(KeyCombo combo)
    {
        if (!combo.Ctrl && !combo.Alt)
        {
            if (combo.Key == Key.Left || combo.Key == Key.Right || combo.Key == Key.Up || combo.Key == Key.Down
                || combo.Key == Key.Home || combo.Key == Key.End || combo.Key == Key.PageUp || combo.Key == Key.PageDown)
                return true;
            if (combo.Key.IsChar(out var c) && char.ToLowerInvariant(c) is >= 'a' and <= 'g')
                return true;
        }
        return base.ReservesKey(combo);
    }

    protected override bool OnInput(in InputEvent input)
    {
        int target;
        switch (input.Kind)
        {
            case InputKind.MoveRight or InputKind.MoveUp:
                target = _note + 1;
                break;
            case InputKind.MoveLeft or InputKind.MoveDown:
                target = _note - 1;
                break;
            case InputKind.MoveToLineStart:
                target = Lowest;
                break;
            case InputKind.MoveToLineEnd:
                target = Highest;
                break;
            case InputKind.RawKey when (input.Mods & (Mods.Ctrl | Mods.Alt)) == 0 && input.Key == Keys.PageUp:
                target = _note + 12;
                break;
            case InputKind.RawKey when (input.Mods & (Mods.Ctrl | Mods.Alt)) == 0 && input.Key == Keys.PageDown:
                target = _note - 12;
                break;
            case InputKind.TypeChar when input.Ch <= 0x7F && char.ToLowerInvariant((char)input.Ch) is >= 'a' and <= 'g':
                {
                    var c = (char)input.Ch;
                    var shifted = input.Key != 0 ? (input.Mods & Mods.Shift) != 0 : char.IsUpper(c);
                    // Letters to steps: C is 0, so A and B wrap round.
                    var step = (char.ToLowerInvariant(c) - 'a' + 5) % 7;
                    var alter = !shifted ? 0 : _fifths() < 0 ? -1 : 1;
                    // The octave of it nearest where the slider is.
                    var semitone = Pitch.Semitones[step] + alter;
                    target = Enumerable.Range(-1, 10).Select(octave => (octave + 1) * 12 + semitone)
                        .Where(n => n is >= Lowest and <= Highest).OrderBy(n => Math.Abs(n - _note)).ThenBy(n => -n)
                        .DefaultIfEmpty(_note).First();
                    break;
                }
            default:
                return base.OnInput(input);
        }
        var next = Math.Clamp(target, Lowest, Highest);
        if (next == _note)
        {
            // At an end, or on the note already: said again, so the key does not feel dead.
            RereadItem();
            return true;
        }
        _note = next;
        Respell();
        PostChanged();
        return true;
    }
}
