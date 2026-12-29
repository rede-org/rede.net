using System.Globalization;
using System.Numerics;
using Rede.Net.Bindings;

namespace Rede.Net.Runtime.Execution;

/// <summary>
/// Calculates as S-NUM-2 says. Dividing by zero throws <see cref="DivideByZeroException"/>; what that means depends on
/// what the calculation is for.
/// </summary>
internal static class Arithmetic
{
    /// <summary>How many significant digits a quotient has when its digits never end.</summary>
    public const int SignificantDigits = 34;

    public static Number Add(Number left, Number right)
    {
        var (a, b, decimals) = Align(left, right);
        return new(a + b, decimals);
    }

    public static Number Subtract(Number left, Number right) => Add(left, Negative(right));

    public static Number Multiply(Number left, Number right) =>
        new(left.Digits * right.Digits, checked(left.Decimals + right.Decimals));

    public static Number Negative(Number value) => new(-value.Digits, value.Decimals);

    /// <summary>Exact if the quotient's digits end, and otherwise the nearest number with 34 significant digits.</summary>
    public static Number Divide(Number left, Number right)
    {
        var (numerator, denominator, _) = Align(left, right);
        if (denominator.IsZero)
        {
            throw new DivideByZeroException();
        }

        if (numerator.IsZero)
        {
            return default;
        }

        var common = BigInteger.GreatestCommonDivisor(numerator, denominator) * denominator.Sign;
        numerator /= common;
        denominator /= common;
        return TryCountDecimals(denominator, out var decimals)
            ? new(numerator * BigInteger.Pow(10, decimals) / denominator, decimals)
            : Round(numerator, denominator);
    }

    /// <summary><c>a - b * q</c>, where q is the exact quotient rounded down, so the result has the sign of b.</summary>
    public static Number Remainder(Number left, Number right)
    {
        var (a, b, decimals) = Align(left, right);
        if (b.IsZero)
        {
            throw new DivideByZeroException();
        }

        var remainder = BigInteger.Remainder(a, b);
        return new(remainder.Sign * b.Sign < 0 ? remainder + b : remainder, decimals);
    }

    /// <summary>Both numbers' digits, with the same number of decimals.</summary>
    private static (BigInteger Left, BigInteger Right, int Decimals) Align(Number left, Number right)
    {
        var decimals = Math.Max(left.Decimals, right.Decimals);
        return (
            left.Digits * BigInteger.Pow(10, decimals - left.Decimals),
            right.Digits * BigInteger.Pow(10, decimals - right.Decimals),
            decimals);
    }

    /// <summary>
    /// How many decimals a reduced fraction with this denominator has. They end only if it has no prime factors but 2
    /// and 5, and there are then as many as the more frequent of the two.
    /// </summary>
    private static bool TryCountDecimals(BigInteger denominator, out int decimals)
    {
        var twos = (int)BigInteger.TrailingZeroCount(denominator);
        var rest = denominator >> twos;
        var fives = 0;
        while (BigInteger.DivRem(rest, 5, out var remainder) is var fifth && remainder.IsZero)
        {
            rest = fifth;
            fives++;
        }

        decimals = Math.Max(twos, fives);
        return rest.IsOne;
    }

    /// <summary>
    /// Rounds a fraction whose digits never end. It is never halfway between two numbers with 34 digits, because the
    /// digits of such a number do end.
    /// </summary>
    private static Number Round(BigInteger numerator, BigInteger denominator)
    {
        // The quotient has this many digits before the decimal point, or one more. Below 1, zeros after it count as negative.
        var whole = DigitCount(numerator) - DigitCount(denominator);
        var decimals = SignificantDigits - whole;
        var quotient = Scaled(decimals, out var remainder, out var divisor);
        if (DigitCount(quotient) > SignificantDigits)
        {
            quotient = Scaled(--decimals, out remainder, out divisor);
        }

        if (BigInteger.Abs(remainder) * 2 > divisor)
        {
            quotient += numerator.Sign;
        }

        return decimals >= 0 ? new(quotient, decimals) : new(quotient * BigInteger.Pow(10, -decimals));

        BigInteger Scaled(int decimals, out BigInteger remainder, out BigInteger divisor)
        {
            divisor = decimals >= 0 ? denominator : denominator * BigInteger.Pow(10, -decimals);
            return BigInteger.DivRem(decimals >= 0 ? numerator * BigInteger.Pow(10, decimals) : numerator, divisor, out remainder);
        }
    }

    private static int DigitCount(BigInteger value) => BigInteger.Abs(value).ToString(CultureInfo.InvariantCulture).Length;
}
