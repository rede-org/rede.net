using Rede.Net.Tests.Support;
using static Rede.Net.Tests.Support.Modules;

namespace Rede.Net.Tests;

/// <summary>Text made from values.</summary>
public sealed class TextTests
{
    private readonly TestBinding _binding = new();

    /// <summary>S-TO-1, with Rede.Language's conformance case. The added operation evaluates 1.50 as Score.</summary>
    [Fact]
    public void Converting_gives_the_expected_trace()
    {
        var (trace, failure) = _binding.Run(Example("converting", module =>
            module.AddStart(PushNum("1.5"), As("$app:Score"), Evaluate())));

        Assert.Null(failure);
        Assert.Equal(ExampleTrace("converting"), trace);
        Assert.Equal(["1.5", "3", "-2.5"], Messages());
    }

    /// <summary>S-TEXT-1: digits, a sign if negative, and a point only if needed. NumberTests has more of these.</summary>
    [Theory]
    [InlineData("0")]
    [InlineData("-7")]
    [InlineData("0.5")]
    [InlineData("1000000000000000000000000000000000000000000000000000000000000")]
    [InlineData("-0.000000000000000000000000000000000000000000000000000000000001")]
    public void A_number_becomes_the_text_it_is_written_as(string number)
    {
        _binding.Run(Load(module => module.ReplaceBody(PushNum(number), Convert(), As(ConsoleMessage), Evaluate())));

        Assert.Equal([number], Messages());
    }

    private IEnumerable<string> Messages() => _binding.Calls.Select(call => call.Arguments.GetObject("message").GetText("itself"));
}
