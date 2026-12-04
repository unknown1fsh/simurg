using SsayCare.Core.Exceptions;
using SsayCare.Core.Primitives;
using SsayCare.Core.Registry;
using SsayCare.Safety.RegistryBackup;
using SsayCare.Testing;

namespace SsayCare.Safety.Tests;

public sealed class RegistryBackupTests : IDisposable
{
    private static readonly RegistryKeyPath Root = new(RegistryRoot.CurrentUser, @"Software\Vendor\App");
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    private static InMemoryRegistry Seed()
    {
        var registry = new InMemoryRegistry();
        registry.SetValue(new RegistryValuePath(Root, string.Empty), RegistryValue.FromString("default"));
        registry.SetValue(new RegistryValuePath(Root, "quote\"and\\slash"), RegistryValue.FromString("C:\\Path \"x\""));
        registry.SetValue(new RegistryValuePath(Root, "dword"), RegistryValue.FromDWord(0x01020304));
        registry.SetValue(new RegistryValuePath(Root.Child("Sub"), "qword"), RegistryValue.FromQWord(42));
        registry.SetValue(new RegistryValuePath(Root.Child("Sub"), "multi"), RegistryValue.FromMultiString(["a", "ğ"]));
        registry.SetValue(new RegistryValuePath(Root.Child("Sub").Child("Deep"), "odd"), new RegistryValue(RegistryValueType.Sz, [0x41, 0x00, 0x42]));
        registry.SetValue(new RegistryValuePath(Root.Child("Sub").Child("Deep"), "exp"), RegistryValue.FromString("%TEMP%\\x", expand: true));
        registry.SetValue(new RegistryValuePath(Root.Child("Sub").Child("Deep"), "bin"), RegistryValue.FromBinary([]));
        return registry;
    }

    [Fact]
    public void Snapshot_and_restore_round_trip_the_tree()
    {
        var registry = Seed();
        var before = registry.Snapshot();
        var snapshot = RegistrySnapshotter.Capture(registry, Root);

        registry.DeleteKeyTree(Root);
        RegistrySnapshotter.Restore(registry, snapshot);

        registry.Snapshot().Should().BeEquivalentTo(before);
        snapshot.ValueCount.Should().Be(8);
    }

    [Fact]
    public void Oversized_trees_are_refused()
    {
        var act = () => RegistrySnapshotter.Capture(Seed(), Root, maxValues: 3);
        act.Should().Throw<RegistryPolicyException>();
    }

    [Fact]
    public void Reg_file_round_trips_every_value_byte_for_byte()
    {
        var registry = Seed();
        var snapshot = RegistrySnapshotter.Capture(registry, Root);

        var text = RegFile.Write(snapshot);
        var parsed = RegFile.Parse(text);

        text.Should().StartWith(RegFile.Header);
        parsed.Should().HaveCount(snapshot.ValueCount);
        foreach (var (path, value) in parsed)
        {
            registry.GetValue(path).Should().Be(value, because: path.ToString());
        }
    }

    [Fact]
    public void Reg_file_writes_simple_strings_readably()
    {
        var text = RegFile.Write(RegistrySnapshotter.Capture(Seed(), Root));

        text.Should().Contain("@=\"default\"");
        text.Should().Contain("\"dword\"=dword:01020304");
        text.Should().Contain("\"quote\\\"and\\\\slash\"=\"C:\\\\Path \\\"x\\\"\"");
    }

    [Fact]
    public async Task Store_saves_snapshot_and_audit_file_and_loads_it_back()
    {
        var store = new RegistryBackupStore(_temp.Path);
        var cs = ChangesetId.New();
        var snapshot = RegistrySnapshotter.Capture(Seed(), Root);

        var (snapshotFile, regFile) = await store.SaveAsync(cs, snapshot, CancellationToken.None);
        var loaded = await store.LoadAsync(cs, snapshotFile, CancellationToken.None);

        File.Exists(Path.Combine(_temp.Path, cs.ToString(), regFile)).Should().BeTrue();
        loaded.Root.Should().Be(snapshot.Root);
        loaded.Keys.SelectMany(k => k.Values).Select(v => v.Value).Should().Equal(snapshot.Keys.SelectMany(k => k.Values).Select(v => v.Value));
    }

    [Theory]
    [InlineData(@"..\..\evil.json")]
    [InlineData(@"C:\evil.json")]
    public async Task Store_refuses_paths_outside_the_changeset(string relative)
    {
        var act = () => new RegistryBackupStore(_temp.Path).LoadAsync(ChangesetId.New(), relative, CancellationToken.None);
        await act.Should().ThrowAsync<ArgumentException>();
    }
}

public sealed class RegistryWritePolicyTests
{
    private readonly RegistryWritePolicy _policy = new();

    [Theory]
    [InlineData(RegistryRoot.ClassesRoot, @"CLSID\{00000000-0000-0000-0000-000000000000}")]
    [InlineData(RegistryRoot.LocalMachine, @"SOFTWARE\Classes\TypeLib\{x}")]
    [InlineData(RegistryRoot.CurrentUser, @"Software\Classes\Interface\{x}")]
    [InlineData(RegistryRoot.LocalMachine, @"SOFTWARE\WOW6432Node\Classes\AppID\{x}")]
    public void ComKeys_AreDenied(RegistryRoot root, string subKey) =>
        _policy.Evaluate(new RegistryKeyPath(root, subKey), "x").Should().NotBeNull();

    [Theory]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows Defender", "DisableAntiSpyware")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows Defender\Real-Time Protection", "DisableRealtimeMonitoring")]
    [InlineData(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA")]
    [InlineData(@"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\System", "EnableSmartScreen")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoUpdate")]
    [InlineData(@"SYSTEM\CurrentControlSet\Control\DeviceGuard", "EnableVirtualizationBasedSecurity")]
    [InlineData(@"SYSTEM\CurrentControlSet\Services\WinDefend", "Start")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\FVE", "x")]
    public void Security_weakening_locations_are_denied(string subKey, string value) =>
        _policy.Evaluate(new RegistryKeyPath(RegistryRoot.LocalMachine, subKey), value).Should().NotBeNull();

    [Theory]
    [InlineData(@"SOFTWARE\Policies")]
    [InlineData(@"SOFTWARE\Policies\Microsoft\Windows")]
    [InlineData(@"SOFTWARE\Microsoft\Windows\CurrentVersion")]
    public void Deleting_an_ancestor_of_a_protected_location_is_denied(string subKey) =>
        _policy.Evaluate(new RegistryKeyPath(RegistryRoot.LocalMachine, subKey), null).Should().NotBeNull();

    /// <summary>
    /// Anahtar oluşturma ve boş kalan oluşturulmuş anahtarın geri alınması alt ağaçtaki değerleri etkilemez; bu yüzden
    /// anahtar düzeyinde (<c>string.Empty</c>) denetlenir. Korunan alt ağacın kendisi yine kapalıdır.
    /// </summary>
    [Fact]
    public void Creating_a_key_above_a_protected_value_is_allowed_but_inside_a_protected_subtree_is_not()
    {
        _policy.Evaluate(new RegistryKeyPath(RegistryRoot.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System"), string.Empty).Should().BeNull();
        _policy.Evaluate(new RegistryKeyPath(RegistryRoot.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows Defender\Spynet"), string.Empty).Should().NotBeNull();
        _policy.Evaluate(new RegistryKeyPath(RegistryRoot.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System"), null).Should().NotBeNull();
    }

    [Theory]
    [InlineData(RegistryRoot.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry")]
    [InlineData(RegistryRoot.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "EnableActivityFeed")]
    [InlineData(RegistryRoot.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarDa")]
    [InlineData(RegistryRoot.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Ghost", null)]
    public void Ordinary_tweak_locations_are_allowed(RegistryRoot root, string subKey, string? value) =>
        _policy.Evaluate(new RegistryKeyPath(root, subKey), value).Should().BeNull();

    [Theory]
    [InlineData(@"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}", null)]
    [InlineData(@"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32", "")]
    public void Classic_context_menu_override_is_the_only_allowed_com_key_for_the_user(string subKey, string? value) =>
        _policy.Evaluate(new RegistryKeyPath(RegistryRoot.CurrentUser, subKey), value).Should().BeNull();

    [Theory]
    [InlineData(RegistryRoot.LocalMachine, @"SOFTWARE\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32")]
    [InlineData(RegistryRoot.ClassesRoot, @"CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32")]
    [InlineData(RegistryRoot.CurrentUser, @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a3}\InprocServer32")]
    [InlineData(RegistryRoot.CurrentUser, @"Software\Classes\CLSID")]
    public void Classic_context_menu_exception_does_not_widen_to_other_com_keys(RegistryRoot root, string subKey) =>
        _policy.Evaluate(new RegistryKeyPath(root, subKey), string.Empty).Should().NotBeNull();
}
