using System.Security.Cryptography;
using System.Text;
using SsayCare.Core.Actions;
using SsayCare.Core.Findings;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;
using SsayCare.Core.Registry;
using SsayCare.Modules.Optimization.Registry;

namespace SsayCare.Modules.Optimization.Startup;

/// <summary>
/// Başlangıç öğelerini listeler ve devre dışı bırakmayı Windows'un <c>StartupApproved</c> değeriyle planlar (Görev
/// Yöneticisi ile aynı mekanizma). Girdinin kendisi asla silinmez.
/// </summary>
/// <remarks>
/// StartupApproved değeri 12 bayttır: ilk bayt durum (çift = açık, tek = kapalı; Windows 0x02/0x03 yazar), ardından
/// devre dışı bırakılma zamanı (FILETIME). Değer yoksa öğe açıktır.
/// VARSAYIM: HKLM Run/Run32 için onay değerleri HKLM'deki StartupApproved altında tutulur (Görev Yöneticisi davranışı).
/// DOĞRULA: Sandbox'ta Görev Yöneticisi ile devre dışı bırakılan HKLM öğesinin yazdığı anahtar.
/// </remarks>
internal sealed class StartupPlanner(ActionScope scope) : IRegistryPlanner
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Wow64RunKey = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedRoot = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";
    private const byte Disabled = 0x03;

    public IReadOnlyList<PlannedChange> Plan(AnalysisContext context, ActionEnvironment environment, ICollection<AnalysisWarning> warnings, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(environment);
        var root = scope == ActionScope.CurrentUser ? RegistryRoot.CurrentUser : RegistryRoot.LocalMachine;
        var approved = new RegistryKeyPath(root, ApprovedRoot);
        var changes = new List<PlannedChange>();

        changes.AddRange(RunEntries(context, environment, new RegistryKeyPath(root, RunKey), approved.Child("Run"), "run"));
        if (scope == ActionScope.Machine)
        {
            changes.AddRange(RunEntries(context, environment, new RegistryKeyPath(root, Wow64RunKey), approved.Child("Run32"), "run32"));
        }

        var folder = scope == ActionScope.CurrentUser
            ? Path.Combine(environment.User.RoamingAppData, @"Microsoft\Windows\Start Menu\Programs\Startup")
            : Path.Combine(environment.System.ProgramData, @"Microsoft\Windows\Start Menu\Programs\StartUp");
        changes.AddRange(FolderEntries(context, folder, approved.Child("StartupFolder")));

        if (changes.Count > 0)
        {
            warnings.Add(new AnalysisWarning(new LocalizedText(OptimizationText.StartupImpactNotMeasured)));
        }

        return changes;
    }

    private static IEnumerable<PlannedChange> RunEntries(AnalysisContext context, ActionEnvironment environment, RegistryKeyPath run, RegistryKeyPath approved, string source)
    {
        foreach (var name in context.Registry.GetValueNames(run))
        {
            if (name.Length == 0 || context.Registry.GetValue(new RegistryValuePath(run, name)) is not { } value ||
                value.Type is not (RegistryValueType.Sz or RegistryValueType.ExpandSz))
            {
                continue;
            }

            var approval = new RegistryValuePath(approved, name);
            var current = context.Registry.GetValue(approval);
            if (IsDisabled(current))
            {
                continue;
            }

            var command = Encoding.Unicode.GetString(value.Span).TrimEnd('\0');
            var executable = CommandLineParser.ExecutablePath(command, environment.User, environment.System);
            var (why, signature) = Assess(context, environment, executable);
            var evidence = new List<Evidence>
            {
                new(EvidenceKind.RegistryValue, new RegistryValuePath(run, name).ToString()),
                new(EvidenceKind.Measurement, command),
            };
            if (executable is not null)
            {
                evidence.Add(new Evidence(EvidenceKind.FilePath, executable, signature is { } s ? new LocalizedText(OptimizationText.Signature(s)) : null));
            }

            yield return Change($"startup:{source}:{Hash(name)}", name, why, evidence, approval, current, context.Clock.UtcNow);
        }
    }

    private static IEnumerable<PlannedChange> FolderEntries(AnalysisContext context, string folder, RegistryKeyPath approved)
    {
        foreach (var entry in context.FileSystem.EnumerateEntries(folder))
        {
            var name = Path.GetFileName(entry.FullPath);
            if (entry.IsDirectory || entry.IsReparsePoint || name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var approval = new RegistryValuePath(approved, name);
            var current = context.Registry.GetValue(approval);
            if (IsDisabled(current))
            {
                continue;
            }

            // Kısayol hedefi IShellLink (COM) gerektirir; servis tarafında çözülmez. Kanıt kısayolun kendisidir.
            yield return Change(
                $"startup:folder:{Hash(name)}",
                name,
                new LocalizedText(OptimizationText.StartupWhyShortcut),
                [new Evidence(EvidenceKind.FilePath, entry.FullPath)],
                approval,
                current,
                context.Clock.UtcNow);
        }
    }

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

    private static PlannedChange Change(string id, string name, LocalizedText why, IReadOnlyList<Evidence> evidence, RegistryValuePath approval, RegistryValue? current, DateTimeOffset now)
    {
        var after = new byte[12];
        after[0] = Disabled;
        BitConverter.TryWriteBytes(after.AsSpan(4), now.ToFileTime());
        var finding = new Finding(
            new FindingId(id),
            new LocalizedText(OptimizationText.StartupFinding, [name]),
            why,
            RiskLevel.Low,
            new NoGain(),
            evidence,
            selectedByDefault: false);
        return new PlannedChange(finding, [new RegistryEdit(approval, current, RegistryValue.FromBinary(after))]);
    }

    internal static bool IsDisabled(RegistryValue? approval) =>
        approval is { Type: RegistryValueType.Binary } v && v.Span.Length > 0 && (v.Span[0] & 1) == 1;

    private static string Hash(string name) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(name.ToUpperInvariant())))[..16];
}
