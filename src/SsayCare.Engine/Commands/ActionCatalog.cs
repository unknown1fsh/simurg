using SsayCare.Core.Actions;
using SsayCare.Core.Primitives;

namespace SsayCare.Engine.Commands;

internal interface IActionCatalog
{
    IReadOnlyCollection<IActionProvider> Providers { get; }

    IActionProvider? Find(ActionId id);
}

/// <summary>Kayıtlı eylemlerin kapalı listesi (whitelist). İstemci yalnızca buradaki kimlikleri çağırabilir.</summary>
internal sealed class ActionCatalog : IActionCatalog
{
    private readonly Dictionary<ActionId, IActionProvider> _providers;

    public ActionCatalog(IEnumerable<IActionProvider> providers)
    {
        _providers = [];
        foreach (var provider in providers)
        {
            if (!_providers.TryAdd(provider.Descriptor.Id, provider))
            {
                throw new InvalidOperationException($"Duplicate action id '{provider.Descriptor.Id}'.");
            }
        }
    }

    public IReadOnlyCollection<IActionProvider> Providers => _providers.Values;

    public IActionProvider? Find(ActionId id) => _providers.GetValueOrDefault(id);
}
