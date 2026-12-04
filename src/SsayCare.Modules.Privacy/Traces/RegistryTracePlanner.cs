using System.Globalization;
using SsayCare.Core.Actions;
using SsayCare.Core.Actions.Registry;
using SsayCare.Core.Findings;
using SsayCare.Core.Primitives;
using SsayCare.Core.Registry;

namespace SsayCare.Modules.Privacy.Traces;

/// <summary>
/// Kullanıcının kendi hive'ındaki geçmiş listeleri (ADR-0019). Yalnızca değerler silinir; anahtarlar ve alt anahtarlar
/// kalır. Her değer önce-değeriyle journal'a girer (<c>RegistryValueDeleted</c>) ve tek tek geri alınabilir.
/// </summary>
internal sealed class RegistryTracePlanner : IRegistryPlanner
{
    private const string Explorer = @"Software\Microsoft\Windows\CurrentVersion\Explorer";
    private const string Office = @"Software\Microsoft\Office\16.0";
    private static readonly string[] OfficeApps = ["Word", "Excel", "PowerPoint"];

    public IReadOnlyList<PlannedChange> Plan(AnalysisContext context, ActionEnvironment environment, ICollection<AnalysisWarning> warnings, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        var changes = new List<PlannedChange>();
        Add(changes, context, "run-history", [User($@"{Explorer}\RunMRU")]);
        Add(changes, context, "typed-paths", [User($@"{Explorer}\TypedPaths")]);
        Add(changes, context, "explorer-search", [User($@"{Explorer}\WordWheelQuery")]);
        ct.ThrowIfCancellationRequested();
        Add(changes, context, "office-recent", [.. OfficeMruKeys(context)]);
        return changes;
    }

    /// <summary>
    /// Office 16.0 (2016–365) listeleri: hesap başına <c>User MRU\&lt;kimlik&gt;</c> altında, eski kurulumlarda doğrudan
    /// uygulama anahtarında.
    /// </summary>
    private static IEnumerable<RegistryKeyPath> OfficeMruKeys(AnalysisContext context)
    {
        foreach (var app in OfficeApps)
        {
            var root = User($@"{Office}\{app}");
            yield return root.Child("File MRU");
            yield return root.Child("Place MRU");
            var users = root.Child("User MRU");
            foreach (var account in context.Registry.GetSubKeyNames(users))
            {
                yield return users.Child(account).Child("File MRU");
                yield return users.Child(account).Child("Place MRU");
            }
        }
    }

    private static void Add(List<PlannedChange> changes, AnalysisContext context, string key, IReadOnlyList<RegistryKeyPath> sources)
    {
        var edits = new List<RegistryEdit>();
        foreach (var source in sources)
        {
            foreach (var name in context.Registry.GetValueNames(source))
            {
                var path = new RegistryValuePath(source, name);
                if (context.Registry.GetValue(path) is { } value)
                {
                    edits.Add(new RegistryEdit(path, value, null));
                }
            }
        }

        if (edits.Count == 0)
        {
            return;
        }

        var finding = new Finding(
            new FindingId("trace:" + key),
            new LocalizedText(PrivacyText.TraceFinding(key)),
            new LocalizedText(PrivacyText.TraceWhy(key)),
            RiskLevel.Low,
            new NoGain(),
            [
                new Evidence(EvidenceKind.Measurement, edits.Count.ToString(CultureInfo.InvariantCulture)),
                .. edits.Select(static e => e.Path.Key).Distinct().Select(static k => new Evidence(EvidenceKind.RegistryKey, k.ToString())),
            ],
            selectedByDefault: true);
        changes.Add(new PlannedChange(finding, edits));
    }

    private static RegistryKeyPath User(string subKey) => new(RegistryRoot.CurrentUser, subKey);
}
