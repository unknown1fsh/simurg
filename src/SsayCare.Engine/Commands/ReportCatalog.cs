using SsayCare.Core.Primitives;
using SsayCare.Core.Reports;

namespace SsayCare.Engine.Commands;

internal interface IReportCatalog
{
    IReadOnlyCollection<IReportProvider> Providers { get; }

    IReportProvider? Find(ActionId id);
}

/// <summary>Kayıtlı salt okuma raporlarının kapalı listesi (ADR-0019). Kimlikler eylem kimlikleriyle çakışamaz.</summary>
internal sealed class ReportCatalog : IReportCatalog
{
    private readonly Dictionary<ActionId, IReportProvider> _providers = [];

    public ReportCatalog(IEnumerable<IReportProvider> providers, IActionCatalog? actions = null)
    {
        foreach (var provider in providers)
        {
            var id = provider.Descriptor.Id;
            if ((actions?.Find(id) is not null) || !_providers.TryAdd(id, provider))
            {
                throw new InvalidOperationException($"Duplicate report id '{id}'.");
            }
        }
    }

    public IReadOnlyCollection<IReportProvider> Providers => _providers.Values;

    public IReportProvider? Find(ActionId id) => _providers.GetValueOrDefault(id);
}
