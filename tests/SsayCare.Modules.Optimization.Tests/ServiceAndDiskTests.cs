using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Ports;
using SsayCare.Core.Registry;
using SsayCare.Modules.Optimization.Services;
using SsayCare.Testing;

namespace SsayCare.Modules.Optimization.Tests;

public sealed class ServiceAndDiskTests : IAsyncLifetime
{
    private OptimizationFixture _f = null!;

    public async ValueTask InitializeAsync() => _f = await OptimizationFixture.CreateAsync();

    public ValueTask DisposeAsync() => _f.DisposeAsync();

    [Fact]
    public void Profiles_never_contain_locked_services_and_never_enable_anything()
    {
        ServiceCatalog.Balanced.Concat(ServiceCatalog.Safe).Should().NotContain(t => ServiceCatalog.Locked.Contains(t.Name));
        ServiceCatalog.Balanced.Should().OnlyContain(static t => t.Target == ServiceStartType.Manual || t.Target == ServiceStartType.Disabled);
        ServiceCatalog.Balanced.Should().NotContain(static t => t.Name == "SysMain" || t.Name == "WSearch" || t.Name == "iphlpsvc");
    }

    [Fact]
    public void Profile_with_a_locked_service_cannot_be_registered() =>
        FluentActions.Invoking(static () => new ServiceProfileProvider("optimization.services.bad", [new ServiceTarget("WinDefend", ServiceStartType.Disabled)]))
            .Should().Throw<InvalidOperationException>();

    [Fact]
    public void Service_profiles_are_moderate_and_require_a_restore_point() =>
        OptimizationModule.Providers.Where(static p => p.Descriptor.Id.Value.StartsWith("optimization.services.", StringComparison.Ordinal))
            .Should().HaveCount(2).And.OnlyContain(static p => p.Descriptor.Risk == RiskLevel.Moderate && p.Descriptor.RequiresRestorePoint);

    [Fact]
    public async Task Only_services_more_automatic_than_the_target_are_offered_and_rollback_restores_them()
    {
        var services = _f.Controls.Services;
        services.Services["MapsBroker"] = ServiceStartType.AutomaticDelayed;
        services.Services["RemoteRegistry"] = ServiceStartType.Disabled;
        services.Services["Fax"] = ServiceStartType.Manual;
        services.Services["RetailDemo"] = ServiceStartType.Manual;

        var (analysis, result, changeset) = await _f.AnalyzeAndApplyAsync(_f.Create(OptimizationModule.ServicesSafe));

        analysis.Findings.Select(static f => f.Id.Value).Should().BeEquivalentTo(["service:mapsbroker", "service:retaildemo"]);
        analysis.Findings.Should().OnlyContain(static f => !f.SelectedByDefault);
        result.Items.Should().OnlyContain(static i => i.Status == ItemStatus.Applied);
        services.Services["MapsBroker"].Should().Be(ServiceStartType.Manual);

        await _f.Rollback().RollbackAsync(changeset, null, CancellationToken.None);

        services.Services["MapsBroker"].Should().Be(ServiceStartType.AutomaticDelayed);
        services.Services["RetailDemo"].Should().Be(ServiceStartType.Manual);
        services.Services["RemoteRegistry"].Should().Be(ServiceStartType.Disabled);
    }

    [Fact]
    public async Task Protected_service_is_skipped_and_its_journal_entry_is_not_applied()
    {
        _f.Controls.Services.Services["MapsBroker"] = ServiceStartType.Automatic;
        _f.Controls.Services.Protected.Add("MapsBroker");

        var (_, result, changeset) = await _f.AnalyzeAndApplyAsync(_f.Create(OptimizationModule.ServicesSafe));

        result.Items.Should().ContainSingle().Which.Status.Should().Be(ItemStatus.Skipped);
        (await _f.Journal.GetEntriesAsync(changeset, CancellationToken.None)).Should().OnlyContain(static e => e.State == ChangeState.NotApplied);
    }

    [Fact]
    public async Task Disabling_a_service_with_active_dependents_warns()
    {
        _f.Controls.Services.Services["RemoteRegistry"] = ServiceStartType.Manual;
        _f.Controls.Services.Dependents["RemoteRegistry"] = ["SomeAgent"];

        var analysis = await _f.Create(OptimizationModule.ServicesSafe).AnalyzeAsync(_f.AnalysisContext(), new Progress<ActionProgress>(), CancellationToken.None);

        analysis.Warnings.Should().ContainSingle().Which.Message.Key.Should().Be(OptimizationText.ActiveDependents);
    }

    [Fact]
    public async Task Disk_optimization_runs_windows_engine_only_on_healthy_volumes_with_known_media()
    {
        var storage = _f.Controls.Storage.Volumes;
        storage.Add(new VolumeHealth('C', MediaKind.Ssd, "NVMe", "Healthy", 41, 2, 0, 500));
        storage.Add(new VolumeHealth('D', MediaKind.Hdd, "HDD", "Warning", null, null, 12, 1000));
        storage.Add(new VolumeHealth('E', MediaKind.Unknown, null, null, null, null, null, 64));

        var (analysis, result, changeset) = await _f.AnalyzeAndApplyAsync(_f.Create(OptimizationModule.DiskOptimize));

        analysis.Findings.Should().ContainSingle().Which.Why.Key.Should().Be(OptimizationText.DiskWhySsd);
        analysis.Warnings.Select(static w => w.Message.Key).Should().BeEquivalentTo([OptimizationText.DiskUnhealthy, OptimizationText.DiskUnknownMedia]);
        _f.Controls.Tools.Optimized.Should().Equal('C');
        result.Items.Should().ContainSingle().Which.Status.Should().Be(ItemStatus.Applied);
        (await _f.Journal.GetEntriesAsync(changeset, CancellationToken.None)).Should().ContainSingle().Which.Record.Should().BeOfType<MaintenanceRun>();
    }

    [Fact]
    public async Task Disk_tool_failure_is_reported_with_exit_code()
    {
        _f.Controls.Storage.Volumes.Add(new VolumeHealth('C', MediaKind.Hdd, "HDD", "Healthy", null, null, null, 500));
        _f.Controls.Tools.ExitCode = 5;

        var (_, result, _) = await _f.AnalyzeAndApplyAsync(_f.Create(OptimizationModule.DiskOptimize));

        result.Items.Should().ContainSingle().Which.Message!.Args.Should().Equal("5");
    }
}
