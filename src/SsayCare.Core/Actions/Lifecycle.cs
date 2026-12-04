using SsayCare.Core.Changes;
using SsayCare.Core.Compatibility;
using SsayCare.Core.Exceptions;
using SsayCare.Core.Findings;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;
using SsayCare.Core.Registry;

namespace SsayCare.Core.Actions;

public sealed record CallerIdentity(string Sid, string UserName, bool IsAdministrator);

/// <summary>
/// Analiz bağlamı. Verilen bağımlılıklar salt okuma görünümlerine sarılır; böylece bir eylem
/// <c>ctx.Registry as IRegistry</c> gibi bir dönüşümle yazma yeteneğine ulaşamaz.
/// </summary>
public sealed class AnalysisContext
{
    public AnalysisContext(IReadOnlyFileSystem fileSystem, IReadOnlyRegistry registry, OsInfo os, IClock clock, CallerIdentity caller)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(os);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(caller);

        FileSystem = new ReadOnlyFileSystemView(fileSystem);
        Registry = new ReadOnlyRegistryView(registry);
        Os = os;
        Clock = clock;
        Caller = caller;
    }

    public IReadOnlyFileSystem FileSystem { get; }

    public IReadOnlyRegistry Registry { get; }

    public OsInfo Os { get; }

    public IClock Clock { get; }

    public CallerIdentity Caller { get; }

    /// <summary>
    /// İstemcinin isteğe bağlı ipucu (ADR-0020 §4): doğrulanmış kısa metin, örn. kaldırılan programın adı. Eylem bunu
    /// yalnızca sıralama ve ön seçim için kullanabilir; ipucu kendi başına bulgu ya da yol üretemez.
    /// </summary>
    public AnalysisHint? Hint { get; init; }

    private sealed class ReadOnlyFileSystemView(IReadOnlyFileSystem inner) : IReadOnlyFileSystem
    {
        public FileSystemEntry? GetEntry(string path) => inner.GetEntry(path);

        public IEnumerable<FileSystemEntry> EnumerateEntries(string directory) => inner.EnumerateEntries(directory);

        public string? ReadSmallTextFile(string path, int maxBytes) => inner.ReadSmallTextFile(path, maxBytes);
    }

    private sealed class ReadOnlyRegistryView(IReadOnlyRegistry inner) : IReadOnlyRegistry
    {
        public bool KeyExists(RegistryKeyPath key) => inner.KeyExists(key);

        public RegistryValue? GetValue(RegistryValuePath path) => inner.GetValue(path);

        public IReadOnlyList<string> GetValueNames(RegistryKeyPath key) => inner.GetValueNames(key);

        public IReadOnlyList<string> GetSubKeyNames(RegistryKeyPath key) => inner.GetSubKeyNames(key);
    }
}

public sealed record AnalysisWarning(LocalizedText Message, string? Subject = null);

public sealed record AnalysisResult(
    AnalysisId Id,
    ActionId Action,
    DateTimeOffset CreatedAt,
    IReadOnlyList<Finding> Findings,
    IReadOnlyList<AnalysisWarning> Warnings);

public enum PreviewOperation
{
    DeleteFile,
    QuarantineFile,
    SetRegistryValue,
    DeleteRegistryValue,
    DeleteRegistryKey,
    ChangeServiceStartType,
    ChangeScheduledTaskState,
    Other,
}

public sealed record PreviewItem(FindingId Finding, PreviewOperation Operation, string Target, RiskLevel Risk);

/// <param name="TotalItems">Toplam değişiklik sayısı. <paramref name="Items"/> IPC çerçeve sınırı nedeniyle kırpılmış olabilir.</param>
public sealed record PreviewResult(AnalysisId Analysis, IReadOnlyList<PreviewItem> Items, int TotalItems, bool RequiresRestorePoint, bool RequiresReboot)
{
    public const int MaxListedItems = 2000;

    public bool IsTruncated => TotalItems > Items.Count;
}

public sealed record ApplyOptions(bool AcknowledgeIrreversible = false, bool ProceedWithoutNewRestorePoint = false);

/// <summary>Doğrulanmış uygulama planı. Yalnızca <see cref="Create"/> ile oluşturulur.</summary>
public sealed class ApplyPlan
{
    private ApplyPlan(ActionDescriptor descriptor, AnalysisResult analysis, IReadOnlySet<FindingId> selection, ChangesetId changeset, ApplyOptions options)
    {
        Descriptor = descriptor;
        Analysis = analysis;
        Selection = selection;
        Changeset = changeset;
        Options = options;
    }

    public ActionDescriptor Descriptor { get; }

    public AnalysisResult Analysis { get; }

    public IReadOnlySet<FindingId> Selection { get; }

    public ChangesetId Changeset { get; }

    public ApplyOptions Options { get; }

    public IEnumerable<Finding> SelectedFindings => Analysis.Findings.Where(f => Selection.Contains(f.Id));

    public static ApplyPlan Create(
        ActionDescriptor descriptor,
        AnalysisResult analysis,
        IReadOnlyCollection<FindingId> selection,
        ChangesetId changeset,
        ApplyOptions options)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(analysis);
        ArgumentNullException.ThrowIfNull(selection);
        ArgumentNullException.ThrowIfNull(options);

        if (analysis.Action != descriptor.Id)
        {
            throw new InvalidApplyPlanException($"Analysis belongs to '{analysis.Action}', not '{descriptor.Id}'.");
        }

        if (selection.Count == 0)
        {
            throw new InvalidApplyPlanException("Selection is empty.");
        }

        var known = analysis.Findings.Select(static f => f.Id).ToHashSet();
        var unknown = selection.Where(id => !known.Contains(id)).ToList();
        if (unknown.Count > 0)
        {
            // İstemci yalnızca Engine'in ürettiği bulguları seçebilir (ADR-0005).
            throw new InvalidApplyPlanException($"Selection contains findings not produced by this analysis: {string.Join(", ", unknown)}.");
        }

        if (descriptor.Reversibility == Reversibility.Irreversible && descriptor.Risk > RiskLevel.Safe && !options.AcknowledgeIrreversible)
        {
            throw new InvalidApplyPlanException($"{descriptor.Id} is irreversible and requires explicit acknowledgement.");
        }

        return new ApplyPlan(descriptor, analysis, selection.ToHashSet(), changeset, options);
    }
}

public enum ItemStatus
{
    Applied,
    Skipped,
    Failed,
}

public sealed record ItemOutcome(FindingId Finding, ItemStatus Status, string Target, LocalizedText? Message = null, long BytesFreed = 0);

public sealed record ApplyResult(ChangesetId Changeset, IReadOnlyList<ItemOutcome> Items)
{
    public long TotalBytesFreed => Items.Sum(static i => i.BytesFreed);
}

public sealed record VerifyResult(ChangesetId Changeset, bool Success, IReadOnlyList<ItemOutcome> Mismatches);

public sealed record RollbackResult(ChangesetId Changeset, int RolledBack, int Failed, int NotReversible, IReadOnlyList<string> Errors);

public sealed record ActionProgress(int Completed, int Total, string? CurrentItem);

/// <summary>Her bakım özelliğinin uyguladığı yaşam döngüsü: Analiz → Önizleme → Uygula → Doğrula → Geri Al.</summary>
public interface IMaintenanceAction
{
    ActionDescriptor Descriptor { get; }

    /// <summary>Yan etkisiz. Yalnızca salt okuma bağlamı alır.</summary>
    Task<AnalysisResult> AnalyzeAsync(AnalysisContext context, IProgress<ActionProgress> progress, CancellationToken ct);

    Task<PreviewResult> PreviewAsync(AnalysisResult analysis, IReadOnlySet<FindingId> selection, CancellationToken ct);

    /// <summary>Her atomik değişiklikten önce <see cref="IChangeJournal.PrepareAsync"/> çağrılmalıdır.</summary>
    Task<ApplyResult> ApplyAsync(ApplyPlan plan, IChangeJournal journal, IProgress<ActionProgress> progress, CancellationToken ct);

    Task<VerifyResult> VerifyAsync(ApplyResult result, CancellationToken ct);

    Task<RollbackResult> RollbackAsync(ChangesetId changeset, IChangeJournal journal, IProgress<ActionProgress> progress, CancellationToken ct);
}
