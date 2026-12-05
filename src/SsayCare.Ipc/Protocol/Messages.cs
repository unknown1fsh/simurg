using System.Text.Json.Serialization;
using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Health;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;
using SsayCare.Core.Reports;
using SsayCare.Core.Safety;

namespace SsayCare.Ipc.Protocol;

/// <summary>Pipe üzerindeki tek zarf tipi. Kapalı tip listesi: listede olmayan tür deserileştirmede reddedilir.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]
[JsonDerivedType(typeof(RequestMessage), "request")]
[JsonDerivedType(typeof(ResponseMessage), "response")]
[JsonDerivedType(typeof(EventMessage), "event")]
public abstract record IpcMessage(Guid CorrelationId);

public sealed record RequestMessage(Guid CorrelationId, IpcCommand Command) : IpcMessage(CorrelationId);

public sealed record ResponseMessage(Guid CorrelationId, IpcResult? Result, IpcError? Error) : IpcMessage(CorrelationId);

public sealed record EventMessage(Guid CorrelationId, IpcEvent Event) : IpcMessage(CorrelationId);

/// <summary>
/// Engine'in kabul ettiği komutların tamamı (ADR-0005). Hiçbir komut yol, registry anahtarı, servis adı ya da
/// komut satırı taşımaz; yalnızca kimlikler ve kapalı tipli seçenekler.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$command")]
[JsonDerivedType(typeof(HelloCommand), "hello")]
[JsonDerivedType(typeof(GetEngineStatusCommand), "engine.status")]
[JsonDerivedType(typeof(GetRestorePointStatusCommand), "restore-point.status")]
[JsonDerivedType(typeof(ListChangesetsCommand), "changesets.list")]
[JsonDerivedType(typeof(ListInterruptedCommand), "changesets.interrupted")]
[JsonDerivedType(typeof(AnalyzeCommand), "action.analyze")]
[JsonDerivedType(typeof(PreviewCommand), "action.preview")]
[JsonDerivedType(typeof(ApplyCommand), "action.apply")]
[JsonDerivedType(typeof(RollbackCommand), "changeset.rollback")]
[JsonDerivedType(typeof(GetCatalogCommand), "catalog.list")]
[JsonDerivedType(typeof(QuickCleanCommand), "maintenance.quick-clean")]
[JsonDerivedType(typeof(ListReportsCommand), "report.list")]
[JsonDerivedType(typeof(GetReportCommand), "report.get")]
[JsonDerivedType(typeof(GetSettingsDriftCommand), "settings.drift")]
[JsonDerivedType(typeof(GetHealthCommand), "health.get")]
[JsonDerivedType(typeof(GetMetricsHistoryCommand), "metrics.history")]
public abstract record IpcCommand;

public sealed record HelloCommand(int ProtocolVersion, string ClientVersion) : IpcCommand;

public sealed record GetEngineStatusCommand : IpcCommand;

public sealed record GetRestorePointStatusCommand : IpcCommand;

public sealed record ListChangesetsCommand(int Limit) : IpcCommand;

public sealed record ListInterruptedCommand : IpcCommand;

/// <param name="Hint">Protokol v3: isteğe bağlı kısa ipucu (bkz. <c>AnalysisHint</c>); Engine doğrular, geçersizse reddeder.</param>
public sealed record AnalyzeOptions(bool IncludeModerateAndAbove = false, string? Hint = null);

public sealed record AnalyzeCommand(ActionId Action, AnalyzeOptions Options) : IpcCommand;

public sealed record PreviewCommand(AnalysisId Analysis, IReadOnlyList<FindingId> Selection) : IpcCommand;

public sealed record ApplyCommand(AnalysisId Analysis, IReadOnlyList<FindingId> Selection, ApplyOptions Options) : IpcCommand;

public sealed record RollbackCommand(ChangesetId Changeset) : IpcCommand;

/// <summary>Bu sistemde desteklenen eylemlerin tanımları (UI listeleri için).</summary>
public sealed record GetCatalogCommand : IpcCommand;

/// <summary>
/// Tek tık hızlı temizlik (yüzen buton, tray). Hangi eylemlerin dahil olduğuna Engine karar verir; yalnızca
/// Safe, geri yükleme noktası ve yeniden başlatma gerektirmeyen eylemlerin Safe + varsayılan seçili bulguları uygulanır.
/// </summary>
public sealed record QuickCleanCommand : IpcCommand;

/// <summary>Bu sistemde kayıtlı salt okuma raporlarının tanımları (ADR-0019).</summary>
public sealed record ListReportsCommand : IpcCommand;

/// <summary>Kayıtlı bir raporu üretir. Kimlik katalogda değilse reddedilir; rapor hiçbir şey değiştirmez.</summary>
public sealed record GetReportCommand(ActionId Report) : IpcCommand;

/// <summary>
/// Uygulanmış ve geri alınmamış ayarların bugünkü değerlerini journal'daki hedef değerlerle karşılaştırır. Yalnızca
/// bildirir; hiçbir ayar yeniden uygulanmaz (CLAUDE.md §6.5).
/// </summary>
public sealed record GetSettingsDriftCommand : IpcCommand;

/// <summary>
/// Protokol v4: açıklanabilir sağlık skoru (docs/SCORING.md). Güvenlik ve güncelleme raporlarını üretir, hızlı temizliğe
/// uygun eylemleri yalnızca analiz eder (hiçbir şey uygulanmaz) ve ölçüm örneğini en fazla saatte bir kaydeder.
/// </summary>
public sealed record GetHealthCommand : IpcCommand;

/// <summary>Protokol v4: çağıranın ölçüm geçmişi; <see cref="Days"/> Engine'de 1-90 aralığına sıkıştırılır.</summary>
public sealed record GetMetricsHistoryCommand(int Days) : IpcCommand;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$result")]
[JsonDerivedType(typeof(HelloResult), "hello")]
[JsonDerivedType(typeof(EngineStatusResult), "engine.status")]
[JsonDerivedType(typeof(RestorePointStatusResult), "restore-point.status")]
[JsonDerivedType(typeof(ChangesetListResult), "changesets")]
[JsonDerivedType(typeof(AnalyzeResult), "action.analysis")]
[JsonDerivedType(typeof(PreviewCommandResult), "action.preview")]
[JsonDerivedType(typeof(ApplyCommandResult), "action.apply")]
[JsonDerivedType(typeof(RollbackCommandResult), "changeset.rollback")]
[JsonDerivedType(typeof(CatalogResult), "catalog")]
[JsonDerivedType(typeof(QuickCleanResult), "maintenance.quick-clean")]
[JsonDerivedType(typeof(ReportCatalogResult), "report.list")]
[JsonDerivedType(typeof(ReportResult), "report")]
[JsonDerivedType(typeof(SettingsDriftResult), "settings.drift")]
[JsonDerivedType(typeof(HealthResult), "health")]
[JsonDerivedType(typeof(MetricsHistoryResult), "metrics.history")]
public abstract record IpcResult;

public sealed record HelloResult(int ProtocolVersion, string EngineVersion, string UserName, bool IsAdministrator) : IpcResult;

public sealed record EngineStatusResult(string EngineVersion, int RegisteredActions, int InterruptedChangesets) : IpcResult;

public sealed record RestorePointStatusResult(RestorePointStatus Status) : IpcResult;

public sealed record ChangesetListResult(IReadOnlyList<ChangesetSummary> Changesets) : IpcResult;

public sealed record AnalyzeResult(AnalysisResult Analysis) : IpcResult;

public sealed record PreviewCommandResult(PreviewResult Preview) : IpcResult;

public sealed record ApplyCommandResult(ApplyResult Result, RestorePointResult? RestorePoint) : IpcResult;

public sealed record RollbackCommandResult(RollbackResult Result) : IpcResult;

public sealed record CatalogResult(IReadOnlyList<ActionDescriptor> Actions) : IpcResult;

/// <param name="Changeset">Hiçbir şey uygulanmadıysa null.</param>
public sealed record QuickCleanItem(ActionId Action, ChangesetId? Changeset, long BytesFreed, int FailedItems, IReadOnlyList<AnalysisWarning> Warnings);

public sealed record QuickCleanResult(IReadOnlyList<QuickCleanItem> Items, long BytesFreed) : IpcResult;

public sealed record ReportCatalogResult(IReadOnlyList<ReportDescriptor> Reports) : IpcResult;

public sealed record ReportResult(Report Report) : IpcResult;

/// <param name="Expected">Ayar uygulanırken yazılan değer (insan okunur); <c>Current</c> null ise değer artık yok.</param>
public sealed record DriftItem(ChangesetId Changeset, ActionId Action, DateTimeOffset AppliedAt, string Target, string Expected, string? Current);

public sealed record SettingsDriftResult(IReadOnlyList<DriftItem> Items, int CheckedValues) : IpcResult;

public sealed record HealthResult(HealthScore Score, MetricSample Current) : IpcResult;

public sealed record MetricsHistoryResult(IReadOnlyList<MetricSample> Samples) : IpcResult;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "$event")]
[JsonDerivedType(typeof(ProgressEvent), "progress")]
public abstract record IpcEvent;

public sealed record ProgressEvent(ActionProgress Progress) : IpcEvent;

/// <summary>Hata; stack trace içermez. <see cref="Code"/> kararlıdır ve UI'da kaynak anahtarına eşlenir.</summary>
public sealed record IpcError(string Code, string Message);
