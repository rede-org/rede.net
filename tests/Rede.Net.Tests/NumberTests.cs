using System.Globalization;
using System.Numerics;
using Rede.Net.Bindings;

namespace Rede.Net.Tests;

/// <summary>S-NUM-1: exact numbers of any size, and the one way each is written.</summary>
public sealed class NumberTests
{
    [Theory]
    [InlineData("0", "0")]
    [InlineData("-0", "0")]
    [InlineData("0.000", "0")]
    [InlineData("007", "7")]
    [InlineData("1.0", "1")]
    [InlineData("2.50", "2.5")]
    [InlineData("-0.50", "-0.5")]
    [InlineData("100", "100")]
    [InlineData("100.00100", "100.001")]
    [InlineData("0.00000000000000000000000000000000000000000001", "0.00000000000000000000000000000000000000000001")]
    [InlineData("-123456789012345678901234567890.5", "-123456789012345678901234567890.5")]
    public void Numbers_are_written_in_their_shortest_form(string text, string shortest)
    {
        Assert.Equal(shortest, Number.Parse(text).ToString());
        Assert.Equal(Number.Parse(shortest), Number.Parse(text));
        Assert.Equal(Number.Parse(shortest).GetHashCode(), Number.Parse(text).GetHashCode());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("-")]
    [InlineData("+1")]
    [InlineData("--1")]
    [InlineData(".5")]
    [InlineData("5.")]
    [InlineData("1.2.3")]
    [InlineData("1,5")]
    [InlineData("1.-5")]
    [InlineData("1e3")]
    [InlineData(" 1")]
    [InlineData("٣")]
    public void Anything_else_is_not_a_number(string? text) => Assert.False(Number.TryParse(text, out _));

    /// <summary>Zeros are removed several at a time, so every count of them has to come out right.</summary>
    [Fact]
    public void Any_count_of_zeros_at_the_end_is_removed()
    {
        for (var zeros = 0; zeros <= 70; zeros++)
        {
            for (var decimals = zeros; decimals <= 70; decimals++)
            {
                var number = new Number(12 * BigInteger.Pow(10, zeros), decimals);

                Assert.Equal(new Number(12, decimals - zeros), number);
                Assert.Equal((12, decimals - zeros), (number.Digits, number.Decimals));
            }
        }
    }

    [Theory]
    [InlineData("-2", "-1.5")]
    [InlineData("-1.5", "0")]
    [InlineData("0", "0.0001")]
    [InlineData("0.09", "0.1")]
    [InlineData("9.99", "10")]
    [InlineData("123456789012345678901234567890.5", "123456789012345678901234567890.51")]
    public void Numbers_are_compared_by_value(string less, string greater)
    {
        var (a, b) = (Number.Parse(less), Number.Parse(greater));

        Assert.True(a < b && a <= b && b > a && b >= a && a != b);
        Assert.False(a > b || a >= b || b < a || b <= a || a == b);
        Assert.True(a.CompareTo(Number.Parse(less)) == 0);
    }

    [Fact]
    public void The_computers_region_makes_no_difference()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            var custom = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            custom.NumberFormat.NumberDecimalSeparator = ",";
            custom.NumberFormat.NegativeSign = "~";
            CultureInfo.CurrentCulture = custom;

            Assert.Equal("-1234.5", Number.Parse("-1234.5").ToString());
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void Bindings_read_numbers_with_and_without_decimals()
    {
        var data = new DataObject([new("whole", new NumberValue(new(12))), new("half", new NumberValue(new(5, 1)))]);

        Assert.Equal(new Number(12), data.GetNumber("whole"));
        Assert.Equal(12, data.GetInteger("whole"));
        Assert.Equal("0.5", data.GetNumber("half").ToString());
        Assert.Equal("The value named 'half' is 0.5, which is not a whole number.", Assert.Throws<InvalidOperationException>(() => data.GetInteger("half")).Message);
        Assert.Throws<InvalidOperationException>(() => new Number(5, 1).ToBigInteger());
    }
}
