using SsayCare.Core.Primitives;

namespace SsayCare.Core.Tests;

public sealed class ActionIdTests
{
    [Theory]
    [InlineData("cleaning.system.user-temp")]
    [InlineData("a.b")]
    public void Valid_ids_are_accepted(string value) => new ActionId(value).Value.Should().Be(value);

    [Theory]
    [InlineData("")]
    [InlineData("nodot")]
    [InlineData("Upper.case")]
    [InlineData("cleaning..double")]
    [InlineData("cleaning.path\\x")]
    [InlineData("cleaning.x;rm")]
    public void Invalid_ids_are_rejected(string value)
    {
        var act = () => new ActionId(value);
        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("C:\\Windows")]
    [InlineData("a b")]
    [InlineData("x/y")]
    public void Finding_ids_cannot_carry_paths(string value) =>
        FindingId.IsValid(value).Should().BeFalse();
}
