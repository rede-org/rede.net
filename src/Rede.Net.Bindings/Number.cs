using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;

namespace Rede.Net.Bindings;

/// <summary>
/// An exact decimal number of any size (S-NUM-1): <see cref="Digits"/> with the last <see cref="Decimals"/> of them after
/// the decimal point. 2.5 is 25 with 1 decimal. Zeros at the end are always removed, so equal numbers have equal parts.
/// </summary>
public readonly struct Number : IEquatable<Number>, IComparable<Number>
{
    /// <summary>Creates <paramref name="digits"/> / 10^<paramref name="decimals"/>.</summary>
    public Number(BigInteger digits, int decimals = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(decimals);
        if (digits.IsZero)
        {
            return;
        }

        // Removes 2^n zeros at a time, from the largest that could fit, so that long numbers don't take one division per zero.
        for (var zeros = decimals == 0 ? 0 : 1 << BitOperations.Log2((uint)decimals); zeros > 0 && digits.IsEven; zeros /= 2)
        {
            if (zeros <= decimals)
            {
                var shorter = BigInteger.DivRem(digits, BigInteger.Pow(10, zeros), out var remainder);
                if (remainder.IsZero)
                {
                    digits = shorter;
                    decimals -= zeros;
                }
            }
        }

        Digits = digits;
        Decimals = decimals;
    }

    /// <summary>The number without its decimal point, and with its sign.</summary>
    public BigInteger Digits { get; }

    /// <summary>How many of the digits are after the decimal point: 0 for a whole number.</summary>
    public int Decimals { get; }

    public bool IsWhole => Decimals == 0;

    public static bool operator ==(Number left, Number right) => left.Equals(right);

    public static bool operator !=(Number left, Number right) => !left.Equals(right);

    public static bool operator <(Number left, Number right) => left.CompareTo(right) < 0;

    public static bool operator >(Number left, Number right) => left.CompareTo(right) > 0;

    public static bool operator <=(Number left, Number right) => left.CompareTo(right) <= 0;

    public static bool operator >=(Number left, Number right) => left.CompareTo(right) >= 0;

    /// <summary>Reads an optional <c>-</c>, digits, and optionally a decimal point with more digits after it.</summary>
    /// <exception cref="FormatException">The text is anything else.</exception>
    public static Number Parse(string text) =>
        TryParse(text, out var number) ? number : throw new FormatException($"'{text}' is not a Num.");

    /// <inheritdoc cref="Parse"/>
    /// <returns>False if the text is anything else.</returns>
    public static bool TryParse([NotNullWhen(true)] string? text, out Number number)
    {
        number = default;
        var unsigned = text is ['-', .. var rest] ? rest : text ?? "";
        var point = unsigned.IndexOf('.', StringComparison.Ordinal);
        var whole = point < 0 ? unsigned : unsigned[..point];
        var decimals = point < 0 ? "" : unsigned[(point + 1)..];
        if (whole.Length == 0
            || (point >= 0 && decimals.Length == 0)
            || whole.AsSpan().ContainsAnyExceptInRange('0', '9')
            || decimals.AsSpan().ContainsAnyExceptInRange('0', '9'))
        {
            return false;
        }

        var digits = BigInteger.Parse(whole + decimals, NumberStyles.None, CultureInfo.InvariantCulture);
        number = new(text is ['-', ..] ? -digits : digits, decimals.Length);
        return true;
    }

    /// <summary>The number as a whole one.</summary>
    /// <exception cref="InvalidOperationException">It has decimals, which are never dropped silently.</exception>
    public BigInteger ToBigInteger() =>
        IsWhole ? Digits : throw new InvalidOperationException($"{this} is not a whole number.");

    public bool Equals(Number other) => Digits == other.Digits && Decimals == other.Decimals;

    public override bool Equals(object? obj) => obj is Number other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Digits, Decimals);

    public int CompareTo(Number other) => Digits.Sign != other.Digits.Sign
        ? Digits.Sign.CompareTo(other.Digits.Sign)
        : DigitsWith(Math.Max(Decimals, other.Decimals)).CompareTo(other.DigitsWith(Math.Max(Decimals, other.Decimals)));

    /// <summary>
    /// The one way a number is written, in text, traces and bytecode alike (S-TEXT-1): the shortest that keeps its value,
    /// without an exponent or separators, whatever the computer's language or region.
    /// </summary>
    public override string ToString()
    {
        var digits = BigInteger.Abs(Digits).ToString(CultureInfo.InvariantCulture);
        if (Decimals > 0)
        {
            digits = digits.PadLeft(Decimals + 1, '0').Insert(Math.Max(digits.Length, Decimals + 1) - Decimals, ".");
        }

        return Digits.Sign < 0 ? "-" + digits : digits;
    }

    /// <summary>The digits it has when written with more decimals than it needs.</summary>
    private BigInteger DigitsWith(int decimals) =>
        decimals == Decimals ? Digits : Digits * BigInteger.Pow(10, decimals - Decimals);
}
