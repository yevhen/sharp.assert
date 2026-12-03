using FluentAssertions;

namespace SharpAssert;

[TestFixture]
public class ConstantOperandFixture
{
    [TestCase("Assert(value == 5);")]
    [TestCase("Assert(value != 6);")]
    [TestCase("Assert(value > 4);")]
    [TestCase("Assert(value >= 5);")]
    [TestCase("Assert(value < 6);")]
    [TestCase("Assert(value <= 5);")]
    [TestCase("Assert(5 == value);")]
    [TestCase("Assert(value == 5L);")]
    [TestCase("Assert(value == Five);")]
    [TestCase("Assert(value == 5 && value > 4);")]
    [TestCase("var color = Color.Red; Assert(color == 0 && value == 5);")]
    public void Should_pass_when_constant_converts_to_the_other_operand_type(string assertion)
    {
        RewrittenSource.LoadCheck(Sample(assertion))();
    }

    [TestCase("Assert(value == 6);", "Left:  5", "Right: 6")]
    [TestCase("Assert(value == 6 && value > 4);", "value == 6", "Right: 6")]
    public void Should_fail_with_operand_values_when_constant_converts(string assertion, string first, string second)
    {
        var check = RewrittenSource.LoadCheck(Sample(assertion));

        check.Should().Throw<SharpAssertionException>()
            .Which.Message.Should().Contain(first).And.Contain(second);
    }

    static string Sample(string assertion) => $$"""
        using static SharpAssert.Sharp;
        public enum Color { Red, Green }
        public class Sample
        {
            const int Five = 5;

            public static void Check()
            {
                ulong value = 5;
                {{assertion}}
            }
        }
        """;
}
