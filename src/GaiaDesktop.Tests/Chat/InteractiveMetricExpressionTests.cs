using GaiaDesktop.Shared.Models.Chat.Interactive;

namespace GaiaDesktop.Tests;

public sealed class InteractiveMetricExpressionTests
{
    [Theory]
    [InlineData("=---{n} + .25", "-2.25")]
    [InlineData("=+ ( + {n} + 1. ) * -2", "-7")]
    [InlineData("=8 / 4 / 2", "1")]
    [InlineData("=4 - 2 * (3 - 1)", "0")]
    [InlineData("=2 / ({n} - 2.5)", "—")]
    [InlineData("=2(3)", "—")]
    [InlineData("=1 . 0", "—")]
    [InlineData("=({n} + 1", "—")]
    [InlineData("={n} + 1)", "—")]
    [InlineData("=1e2", "—")]
    [InlineData("=1 + {missing}", "—")]
    public void CalculatesOnlyCompleteFiniteExpressions(string expression, string expected)
    {
        Assert.Equal(expected, Calculate(expression));
    }

    [Fact]
    public void UnaryOperatorsAndOpeningParenthesesConsumeTheOperandBudget()
    {
        Assert.Equal("-2.5", Calculate("=" + new string('-', 127) + "{n}"));
        Assert.Equal("—", Calculate("=" + new string('-', 128) + "{n}"));
        Assert.Equal("2.5", Calculate("=" + new string('(', 127) + "{n}" + new string(')', 127)));
        Assert.Equal("—", Calculate("=" + new string('(', 128) + "{n}" + new string(')', 128)));
        Assert.Equal("—", Calculate("=" + new string('9', 300) + " * " + new string('9', 300)));
    }

    private static string Calculate(string expression)
    {
        var input = new AnswerNode("n", "", "input", "Value", "2.5", []);
        var result = new AnswerNode("value", "", "metric", "Result", expression, []);
        var doc = new AnswerDocument(2, "Calculator", [input, result], false, 0);
        return new AnswerBindings(doc, new Dictionary<string, string>()).Resolve(result).Value;
    }
}
