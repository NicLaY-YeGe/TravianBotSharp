using MainCore.Commands.Features.NeverAttack;

namespace MainCore.Test.Commands.Features.NeverAttack
{
    public class NeverAttackRulesTest
    {
        [Theory]
        [InlineData("12|-34", 12, -34)]
        [InlineData("(12|-34)", 12, -34)]
        [InlineData("12 | -34", 12, -34)]
        [InlineData("12,-34", 12, -34)]
        [InlineData("12 -34", 12, -34)]
        [InlineData("-5|7 Ali koyu", -5, 7)]
        [InlineData("(47|\u221285)", 47, -85)]
        [InlineData("\u202D(\u202D47\u202C|\u202D\u221285\u202C)\u202C", 47, -85)]
        public void Parse_AcceptsCommonFormats(string line, int x, int y)
        {
            var result = NeverAttackRules.Parse(line);
            result.InvalidLines.Count.ShouldBe(0);
            result.List.Contains(x, y).ShouldBeTrue();
            result.List.Count.ShouldBe(1);
        }

        [Fact]
        public void Parse_MultiLine_SkipsCommentsAndReportsInvalid()
        {
            var result = NeverAttackRules.Parse("# not\r\n1|2\n\nabc\n3|4\n99999|1\n");
            result.List.Count.ShouldBe(2);
            result.List.Contains(1, 2).ShouldBeTrue();
            result.List.Contains(3, 4).ShouldBeTrue();
            result.InvalidLines.Count.ShouldBe(2);
        }

        [Fact]
        public void IsBlocked_EmptyOrNull_IsFalse()
        {
            NeverAttackRules.IsBlocked(null, 1, 2).ShouldBeFalse();
            NeverAttackRules.IsBlocked("", 1, 2).ShouldBeFalse();
        }

        [Fact]
        public void IsBlocked_NegativeAndPositiveAreDifferent()
        {
            NeverAttackRules.IsBlocked("1|2", 1, -2).ShouldBeFalse();
            NeverAttackRules.IsBlocked("1|2", 1, 2).ShouldBeTrue();
        }
    }
}
