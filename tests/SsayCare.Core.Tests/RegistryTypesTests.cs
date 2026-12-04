using SsayCare.Core.Registry;

namespace SsayCare.Core.Tests;

public sealed class RegistryTypesTests
{
    [Fact]
    public void Key_paths_are_normalized_and_compared_case_insensitively()
    {
        var a = new RegistryKeyPath(RegistryRoot.LocalMachine, "\\Software/Foo\\");
        var b = new RegistryKeyPath(RegistryRoot.LocalMachine, "SOFTWARE\\foo");

        a.SubKey.Should().Be("Software\\Foo");
        a.Should().Be(b);
        a.GetHashCode().Should().Be(b.GetHashCode());
    }

    [Theory]
    [InlineData("Software\\\\Foo")]
    [InlineData("Software\\ \\Foo")]
    [InlineData("Soft\0ware")]
    public void Malformed_sub_keys_are_rejected(string subKey)
    {
        var act = () => new RegistryKeyPath(RegistryRoot.LocalMachine, subKey);
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Descendant_check_respects_segment_boundaries()
    {
        var parent = new RegistryKeyPath(RegistryRoot.CurrentUser, "Software\\Foo");

        new RegistryKeyPath(RegistryRoot.CurrentUser, "Software\\Foo\\Bar").IsSameOrDescendantOf(parent).Should().BeTrue();
        new RegistryKeyPath(RegistryRoot.CurrentUser, "Software\\FooBar").IsSameOrDescendantOf(parent).Should().BeFalse();
        new RegistryKeyPath(RegistryRoot.LocalMachine, "Software\\Foo\\Bar").IsSameOrDescendantOf(parent).Should().BeFalse();
    }

    [Fact]
    public void Values_compare_by_type_and_raw_bytes()
    {
        RegistryValue.FromDWord(1).Should().Be(RegistryValue.FromDWord(1));
        RegistryValue.FromDWord(1).Should().NotBe(RegistryValue.FromDWord(2));
        RegistryValue.FromString("a").Should().NotBe(RegistryValue.FromString("a", expand: true));
    }

    [Fact]
    public void Value_data_is_defensively_copied()
    {
        var bytes = new byte[] { 1, 2, 3 };
        var value = RegistryValue.FromBinary(bytes);
        bytes[0] = 9;
        value.Data[0] = 9;

        value.Span[0].Should().Be(1);
    }
}
