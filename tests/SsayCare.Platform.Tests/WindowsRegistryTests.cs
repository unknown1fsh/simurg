using SsayCare.Core.Registry;
using SsayCare.Platform.Registry;

namespace SsayCare.Platform.Tests;

/// <summary>Yalnızca HKCU\Software\SsayCare.Tests\{guid} altında çalışır ve sonunda siler.</summary>
public sealed class WindowsRegistryTests : IDisposable
{
    private readonly WindowsRegistry _registry = new();
    private readonly RegistryKeyPath _key = new(RegistryRoot.CurrentUser, $@"Software\SsayCare.Tests\{Guid.NewGuid():N}");

    public void Dispose() => _registry.DeleteKeyTree(_key);

    public static TheoryData<RegistryValue> Values() =>
    [
        RegistryValue.FromDWord(0xDEADBEEF),
        RegistryValue.FromQWord(ulong.MaxValue),
        RegistryValue.FromString("Türkçe ğüşiöç"),
        RegistryValue.FromString(@"%SystemRoot%\x", expand: true),
        RegistryValue.FromMultiString(["a", "b"]),
        RegistryValue.FromBinary([0, 1, 2, 255]),
        new RegistryValue(RegistryValueType.Sz, [0x41, 0x00, 0x42]), // tek sayıda bayt, sonlandırıcısız: kayıpsız olmalı
        new RegistryValue(RegistryValueType.None, []),
    ];

    [Theory]
    [MemberData(nameof(Values))]
    public void Values_round_trip_byte_for_byte(RegistryValue value)
    {
        var path = new RegistryValuePath(_key, "v");

        _registry.SetValue(path, value);

        _registry.GetValue(path).Should().Be(value);
    }

    [Fact]
    public void Default_value_is_addressable()
    {
        var path = new RegistryValuePath(_key, string.Empty);
        _registry.SetValue(path, RegistryValue.FromString("d"));

        _registry.GetValue(path).Should().Be(RegistryValue.FromString("d"));
    }

    [Fact]
    public void Missing_value_and_key_return_null()
    {
        _registry.GetValue(new RegistryValuePath(_key, "missing")).Should().BeNull();
        _registry.KeyExists(_key.Child("nope")).Should().BeFalse();
    }

    [Fact]
    public void Delete_value_and_tree()
    {
        var path = new RegistryValuePath(_key.Child("sub"), "v");
        _registry.SetValue(path, RegistryValue.FromDWord(1));

        _registry.GetSubKeyNames(_key).Should().Contain("sub");
        _registry.DeleteValue(path).Should().BeTrue();
        _registry.DeleteValue(path).Should().BeFalse();
        _registry.DeleteKeyTree(_key.Child("sub")).Should().BeTrue();
        _registry.KeyExists(_key.Child("sub")).Should().BeFalse();
    }

    [Fact]
    public void Refuses_to_delete_a_root()
    {
        var act = () => _registry.DeleteKeyTree(new RegistryKeyPath(RegistryRoot.CurrentUser, string.Empty));
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Current_user_maps_to_users_hive_when_sid_given()
    {
        var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value;
        var mapped = new WindowsRegistry(sid);
        var path = new RegistryValuePath(_key, "mapped");
        _registry.SetValue(path, RegistryValue.FromDWord(5));

        mapped.GetValue(path).Should().Be(RegistryValue.FromDWord(5));
        new WindowsRegistry().GetValue(new RegistryValuePath(new RegistryKeyPath(RegistryRoot.Users, $@"{sid}\{_key.SubKey}"), "mapped"))
            .Should().Be(RegistryValue.FromDWord(5));
    }
}
