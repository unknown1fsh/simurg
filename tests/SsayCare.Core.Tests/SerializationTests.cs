using System.Text.Json;
using SsayCare.Core.Changes;
using SsayCare.Core.Findings;
using SsayCare.Core.Registry;

namespace SsayCare.Core.Tests;

public sealed class SerializationTests
{
    [Fact]
    public void Change_records_round_trip_polymorphically()
    {
        ChangeRecord[] records =
        [
            new FileDeleted("C:\\t\\a.tmp", 10),
            new FileQuarantined("C:\\a", "C:\\q\\a", 5),
            new RegistryValueSet(
                new RegistryValuePath(new RegistryKeyPath(RegistryRoot.CurrentUser, "Software\\X"), "V"),
                null,
                RegistryValue.FromDWord(7)),
            new RegistryValueDeleted(
                new RegistryValuePath(new RegistryKeyPath(RegistryRoot.LocalMachine, "Software\\X"), string.Empty),
                RegistryValue.FromMultiString(["a", "b"])),
            new ServiceStartTypeChanged("SysMain", ServiceStartType.Automatic, ServiceStartType.Manual),
            new RestorePointCreated(42, "SSAY Care"),
            new RegistryKeyCreated(new RegistryKeyPath(RegistryRoot.LocalMachine, @"Software\Policies\Microsoft\Dsh")),
            new MaintenanceRun("defrag /O", "C:"),
        ];

        foreach (var record in records)
        {
            var json = JsonSerializer.Serialize(record);
            var back = JsonSerializer.Deserialize<ChangeRecord>(json);

            back.Should().Be(record, because: json);
        }
    }

    [Fact]
    public void Unknown_change_kind_is_rejected()
    {
        var act = () => JsonSerializer.Deserialize<ChangeRecord>("""{"$kind":"process.exec","Command":"cmd"}""");
        act.Should().Throw<JsonException>();
    }

    [Fact]
    public void Gain_carries_certainty()
    {
        var json = JsonSerializer.Serialize<Gain>(new BytesGain(5, Certainty.Estimated));
        JsonSerializer.Deserialize<Gain>(json).Should().Be(new BytesGain(5, Certainty.Estimated));
    }
}
