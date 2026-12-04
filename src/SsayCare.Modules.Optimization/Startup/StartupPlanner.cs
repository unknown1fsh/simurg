using System.Security.Cryptography;
using System.Text;
using SsayCare.Core.Actions;
using SsayCare.Core.Findings;
using SsayCare.Core.Inventory;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;
using SsayCare.Core.Registry;
using SsayCare.Core.Actions.Registry;

namespace SsayCare.Modules.Optimization.Startup;

/// <summary>
/// Başlangıç öğelerini (<see cref="StartupInventory"/>) listeler ve devre dışı bırakmayı Windows'un <c>StartupApproved</c>
/// değeriyle planlar (Görev Yöneticisi ile aynı mekanizma). Girdinin kendisi asla silinmez.
/// </summary>
internal sealed class StartupPlanner(ActionScope scope) : IRegistryPlanner
{
    private const byte Disabled = 0x03;

    public IReadOnlyList<PlannedChange> Plan(AnalysisContext context, ActionEnvironment environment, ICollection<AnalysisWarning> warnings, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(environment);
        var changes = new List<PlannedChange>();
        foreach (var entry in StartupInventory.Read(context.Registry, context.FileSystem, scope, environment.User, environment.System))
        {
            ct.ThrowIfCancellationRequested();
            if (!entry.IsDisabled)
            {
                changes.Add(entry.Source == StartupSource.StartupFolder ? FolderChange(entry, context) : RunChange(entry, context, environment));
            }
        }

        if (changes.Count > 0)
        {
            warnings.Add(new AnalysisWarning(new LocalizedText(OptimizationText.StartupImpactNotMeasured)));
        }

        return changes;
    }

    internal static bool IsDisabled(RegistryValue? approval) => StartupInventory.IsDisabled(approval);

    private static PlannedChange RunChange(StartupEntry entry, AnalysisContext context, ActionEnvironment environment)
    {
        var (why, signature) = Assess(context, environment, entry.Executable);
        var evidence = new List<Evidence>
        {
            new(EvidenceKind.RegistryValue, entry.Location),
            new(EvidenceKind.Measurement, entry.Command ?? string.Empty),
        };
        if (entry.Executable is not null)
        {
            evidence.Add(new Evidence(EvidenceKind.FilePath, entry.Executable, signature is { } s ? new LocalizedText(OptimizationText.Signature(s)) : null));
        }

        var source = entry.Source == StartupSource.Run32 ? "run32" : "run";
        return Change($"startup:{source}:{Hash(entry.Name)}", entry, why, evidence, context.Clock.UtcNow);
    }

    /// <summary>Kısayol hedefi IShellLink (COM) gerektirir; servis tarafında çözülmez. Kanıt kısayolun kendisidir.</summary>
    private static PlannedChange FolderChange(StartupEntry entry, AnalysisContext context) =>
        Change(
            $"startup:folder:{Hash(entry.Name)}",
            entry,
            new LocalizedText(OptimizationText.StartupWhyShortcut),
            [new Evidence(EvidenceKind.FilePath, entry.Location)],
            context.Clock.UtcNow);

    private static (LocalizedText Why, SignatureState? Signature) Assess(AnalysisContext context, ActionEnvironment environment, string? executable)
    {
        if (executable is null)
        {
            return (new LocalizedText(OptimizationText.StartupWhyUnresolved), null);
        }

        if (context.FileSystem.GetEntry(executable) is null)
        {
            return (new LocalizedText(OptimizationText.StartupWhyMissing), SignatureState.FileNotFound);
        }

        var signature = environment.RequiredControls.Signatures.Verify(executable);
        var why = signature switch
        {
            SignatureState.Valid => OptimizationText.StartupWhySigned,
            SignatureState.NotSigned => OptimizationText.StartupWhyUnsigned,
            SignatureState.FileNotFound => OptimizationText.StartupWhyMissing,
            _ => OptimizationText.StartupWhyInvalid,
        };
        return (new LocalizedText(why), signature);
    }

    private static PlannedChange Change(string id, StartupEntry entry, LocalizedText why, IReadOnlyList<Evidence> evidence, DateTimeOffset now)
    {
        var after = new byte[12];
        after[0] = Disabled;
        BitConverter.TryWriteBytes(after.AsSpan(4), now.ToFileTime());
        var finding = new Finding(
            new FindingId(id),
            new LocalizedText(OptimizationText.StartupFinding, [entry.Name]),
            why,
            RiskLevel.Low,
            new NoGain(),
            evidence,
            selectedByDefault: false);
        return new PlannedChange(finding, [new RegistryEdit(entry.Approval, entry.ApprovalValue, RegistryValue.FromBinary(after))]);
    }

    private static string Hash(string name) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(name.ToUpperInvariant())))[..16];
}
