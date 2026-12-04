using System.Text;
using SsayCare.Core.Actions;
using SsayCare.Core.Ports;
using SsayCare.Core.Primitives;
using SsayCare.Core.Registry;
using SsayCare.Core.Reports;

namespace SsayCare.Modules.Privacy.Reports;

/// <summary>
/// Tarayıcı ana sayfası, başlangıç sayfası, arama motoru ve zorla kurulan uzantılar politika ile yönetiliyor mu?
/// (ADR-0019 §6). Ev bilgisayarında bu politikalar çoğunlukla istenmeyen yazılımın imzasıdır. Salt okumadır: kurumsal
/// yönetimi bozmamak için hiçbir politika silinmez, kullanıcıya nasıl kaldıracağı anlatılır.
/// </summary>
internal sealed class BrowserProtectionReport : IReportProvider
{
    private static readonly (string Browser, string Key)[] Browsers =
    [
        ("Chrome", @"Software\Policies\Google\Chrome"),
        ("Edge", @"Software\Policies\Microsoft\Edge"),
        ("Brave", @"Software\Policies\BraveSoftware\Brave"),
        ("Firefox", @"Software\Policies\Mozilla\Firefox"),
    ];

    /// <summary>Chromium politika adları; Firefox'unkiler <c>Homepage\URL</c> ve <c>SearchEngines\Default</c> altındadır.</summary>
    private static readonly (string Kind, string Value)[] ChromiumValues =
    [
        ("homepage", "HomepageLocation"),
        ("startup", "RestoreOnStartupURLs"),
        ("search", "DefaultSearchProviderSearchURL"),
        ("extensions", "ExtensionInstallForcelist"),
    ];

    public ReportDescriptor Descriptor { get; } = new(
        new ActionId(PrivacyModule.BrowserProtectionReport),
        ActionCategory.Privacy,
        new LocalizedText(PrivacyText.Title(PrivacyModule.BrowserProtectionReport)),
        new LocalizedText(PrivacyText.Description(PrivacyModule.BrowserProtectionReport)),
        ActionScope.CurrentUser);

    public Task<Report> GenerateAsync(ReportEnvironment environment, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var registry = environment.Context.Registry;
        var sections = new List<ReportSection>();
        foreach (var (browser, key) in Browsers)
        {
            ct.ThrowIfCancellationRequested();
            var items = new List<ReportItem>();
            foreach (var root in new[] { RegistryRoot.LocalMachine, RegistryRoot.CurrentUser })
            {
                var policy = new RegistryKeyPath(root, key);
                foreach (var (kind, value) in browser == "Firefox" ? FirefoxValues(policy) : ChromiumValues.Select(c => (c.Kind, Path: Locate(policy, c.Value))))
                {
                    if (Read(registry, value) is { Length: > 0 } setting)
                    {
                        items.Add(new ReportItem(
                            kind,
                            new LocalizedText(PrivacyText.BrowserPolicy(kind)),
                            ReportStatus.Warning,
                            new LocalizedText(PrivacyText.BrowserPolicyDetail, [setting, policy.ToString()]),
                            new LocalizedText(PrivacyText.BrowserPolicyRemedy)));
                    }
                }
            }

            sections.Add(new ReportSection(
                browser.ToLowerInvariant(),
                new LocalizedText(PrivacyText.BrowserSection, [browser]),
                items.Count > 0 ? items : [new ReportItem("none", new LocalizedText(PrivacyText.BrowserNoPolicy), ReportStatus.Good)]));
        }

        return Task.FromResult(new Report(Descriptor.Id, environment.Context.Clock.UtcNow, sections));
    }

    private static IEnumerable<(string Kind, RegistryValuePath Path)> FirefoxValues(RegistryKeyPath policy) =>
    [
        ("homepage", new RegistryValuePath(policy.Child("Homepage"), "URL")),
        ("search", new RegistryValuePath(policy.Child("SearchEngines"), "Default")),
        ("extensions", new RegistryValuePath(policy.Child("Extensions").Child("Install"), "1")),
    ];

    /// <summary>Liste politikaları (ör. <c>RestoreOnStartupURLs</c>) bir alt anahtardır: ilk girdisi "1" adlı değerdir.</summary>
    private static RegistryValuePath Locate(RegistryKeyPath policy, string name) =>
        name is "RestoreOnStartupURLs" or "ExtensionInstallForcelist"
            ? new RegistryValuePath(policy.Child(name), "1")
            : new RegistryValuePath(policy, name);

    private static string? Read(IReadOnlyRegistry registry, RegistryValuePath path) =>
        registry.GetValue(path) is { Type: RegistryValueType.Sz or RegistryValueType.ExpandSz } v
            ? Encoding.Unicode.GetString(v.Span).TrimEnd('\0')
            : null;
}
