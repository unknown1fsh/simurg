using System.Globalization;
using System.Text;
using SsayCare.Core.Actions;
using SsayCare.Core.Changes;
using SsayCare.Core.Primitives;
using SsayCare.Core.Registry;
using SsayCare.Engine.Ipc;
using SsayCare.Ipc.Protocol;

namespace SsayCare.Engine.Commands;

/// <summary>Sapması izlenen eylemler: uyguladıkları değerlerin kalıcı olması beklenir (ADR-0019 §7).</summary>
internal sealed record DriftPolicy(IReadOnlySet<ActionId> TrackedActions);

/// <summary>
/// Uygulanmış ayarların bugünkü değerini journal'daki hedef değerle karşılaştırır. Salt okumadır ve hiçbir şeyi yeniden
/// uygulamaz: Windows'un ya da başka bir programın geri çevirdiği ayar kullanıcıya yalnızca bildirilir (CLAUDE.md §6.5).
/// </summary>
internal sealed class SettingsDriftDetector(IChangeJournal journal, ICallerScopedFactory scoped, DriftPolicy policy)
{
    /// <summary>Taranan en yeni changeset sayısı; daha eskiler daha yeni bir uygulamayla örtülmüş sayılır.</summary>
    private const int ChangesetWindow = 500;

    public async Task<SettingsDriftResult> DetectAsync(CallerContext caller, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(caller);
        var registry = scoped.CreateAnalysisContext(caller).Registry;
        var changesets = (await journal.ListChangesetsAsync(ChangesetWindow, ct).ConfigureAwait(false))
            .Where(c => policy.TrackedActions.Contains(c.Action) && IsRelevantTo(c, caller))
            .OrderByDescending(static c => c.StartedAt);

        // Aynı değer için yalnızca en yeni kayıt geçerlidir; o kayıt geri alınmışsa değer artık beklenmez.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var drift = new List<DriftItem>();
        var checkedValues = 0;
        foreach (var changeset in changesets)
        {
            var entries = await journal.GetEntriesAsync(changeset.Id, ct).ConfigureAwait(false);
            foreach (var entry in entries.OrderByDescending(static e => e.Sequence))
            {
                if (entry.Record is not RegistryValueSet set || !seen.Add(set.Path.ToString()))
                {
                    continue;
                }

                if (entry.State is not (ChangeState.Applied or ChangeState.Verified))
                {
                    continue;
                }

                checkedValues++;
                var current = registry.GetValue(set.Path);
                if (!Equals(current, set.After))
                {
                    drift.Add(new DriftItem(changeset.Id, changeset.Action, changeset.StartedAt, set.Path.ToString(), Describe(set.After), current is null ? null : Describe(current)));
                }
            }
        }

        return new SettingsDriftResult(drift, checkedValues);
    }

    /// <summary>
    /// Kullanıcı kapsamlı değerler çağıranın hive'ından okunur; bu yüzden yalnızca çağıranın kendi changeset'leri
    /// karşılaştırılabilir. Makine kapsamlı changeset'leri yöneticiler ve sahibi görür (geçmiş görünürlüğüyle aynı).
    /// Sonuç (outcome) filtrelenmez: geri alınmış kayıt da "en yeni kayıt" olarak değeri örter, karar kayıt durumundadır.
    /// </summary>
    private static bool IsRelevantTo(ChangesetSummary changeset, CallerContext caller) =>
        string.Equals(changeset.InitiatedBySid, caller.Identity.Sid, StringComparison.OrdinalIgnoreCase) ||
        (changeset.Scope == ActionScope.Machine && caller.Identity.IsAdministrator);

    internal static string Describe(RegistryValue value) => value.Type switch
    {
        RegistryValueType.DWord when value.Span.Length >= 4 => BitConverter.ToUInt32(value.Span[..4]).ToString(CultureInfo.InvariantCulture),
        RegistryValueType.QWord when value.Span.Length >= 8 => BitConverter.ToUInt64(value.Span[..8]).ToString(CultureInfo.InvariantCulture),
        RegistryValueType.Sz or RegistryValueType.ExpandSz => '"' + Encoding.Unicode.GetString(value.Span).TrimEnd('\0') + '"',
        _ => Convert.ToHexString(value.Span),
    };
}
