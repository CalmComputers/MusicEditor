using System.Numerics;

namespace Lightspeed.MusicEditor;

/// <summary>An exact fraction, always in lowest terms with a positive
/// denominator. Every time in the score is one: a duration is a fraction
/// of a whole note, so a quarter is 1/4 and a triplet eighth 1/12, and
/// nothing is rounded until a file is written.</summary>
public readonly struct Fraction : IEquatable<Fraction>, IComparable<Fraction>
{
    public long Num { get; }

    private readonly long _den;

    /// <summary>The denominator; 1 for the default value, which is zero.</summary>
    public long Den => _den == 0 ? 1 : _den;

    public Fraction(long num, long den = 1)
    {
        if (den == 0)
            throw new DivideByZeroException();
        if (den < 0)
        {
            num = -num;
            den = -den;
        }
        var g = (long)BigInteger.GreatestCommonDivisor(num, den);
        if (g > 1)
        {
            num /= g;
            den /= g;
        }
        Num = num;
        _den = den;
    }

    public static readonly Fraction Zero = new(0);
    public static readonly Fraction One = new(1);

    public bool IsZero => Num == 0;
    public bool IsWhole => Den == 1;

    public static Fraction operator +(Fraction a, Fraction b) => new(checked(a.Num * b.Den + b.Num * a.Den), checked(a.Den * b.Den));
    public static Fraction operator -(Fraction a, Fraction b) => new(checked(a.Num * b.Den - b.Num * a.Den), checked(a.Den * b.Den));
    public static Fraction operator *(Fraction a, Fraction b) => new(checked(a.Num * b.Num), checked(a.Den * b.Den));
    public static Fraction operator /(Fraction a, Fraction b) => new(checked(a.Num * b.Den), checked(a.Den * b.Num));
    public static Fraction operator *(Fraction a, long b) => new(checked(a.Num * b), a.Den);
    public static Fraction operator -(Fraction a) => new(-a.Num, a.Den);

    public static bool operator ==(Fraction a, Fraction b) => a.Equals(b);
    public static bool operator !=(Fraction a, Fraction b) => !a.Equals(b);
    public static bool operator <(Fraction a, Fraction b) => a.CompareTo(b) < 0;
    public static bool operator >(Fraction a, Fraction b) => a.CompareTo(b) > 0;
    public static bool operator <=(Fraction a, Fraction b) => a.CompareTo(b) <= 0;
    public static bool operator >=(Fraction a, Fraction b) => a.CompareTo(b) >= 0;

    public static Fraction Min(Fraction a, Fraction b) => a <= b ? a : b;
    public static Fraction Max(Fraction a, Fraction b) => a >= b ? a : b;

    /// <summary>The whole part, rounded toward minus infinity.</summary>
    public long Floor => Num >= 0 ? Num / Den : -((-Num + Den - 1) / Den);

    public double ToDouble() => (double)Num / Den;

    public int CompareTo(Fraction other) => checked(Num * other.Den).CompareTo(checked(other.Num * Den));
    public bool Equals(Fraction other) => Num == other.Num && Den == other.Den;
    public override bool Equals(object? obj) => obj is Fraction f && Equals(f);
    public override int GetHashCode() => HashCode.Combine(Num, Den);
    public override string ToString() => IsWhole ? Num.ToString() : $"{Num}/{Den}";

    public static long Gcd(long a, long b) => (long)BigInteger.GreatestCommonDivisor(a, b);
    public static long Lcm(long a, long b) => a / Gcd(a, b) * b;
}
