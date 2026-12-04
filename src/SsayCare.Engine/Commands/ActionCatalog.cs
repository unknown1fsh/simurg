using SsayCare.Core.Actions;
using SsayCare.Core.Primitives;

namespace SsayCare.Engine.Commands;

internal interface IActionCatalog
{
    IReadOnlyCollection<IMaintenanceAction> Actions { get; }

    IMaintenanceAction? Find(ActionId id);
}

/// <summary>Kayıtlı eylemlerin kapalı listesi (whitelist). Faz 0'da boştur; modüller Faz 1'den itibaren eklenir.</summary>
internal sealed class ActionCatalog : IActionCatalog
{
    private readonly Dictionary<ActionId, IMaintenanceAction> _actions;

    public ActionCatalog(IEnumerable<IMaintenanceAction> actions)
    {
        _actions = [];
        foreach (var action in actions)
        {
            if (!_actions.TryAdd(action.Descriptor.Id, action))
            {
                throw new InvalidOperationException($"Duplicate action id '{action.Descriptor.Id}'.");
            }
        }
    }

    public IReadOnlyCollection<IMaintenanceAction> Actions => _actions.Values;

    public IMaintenanceAction? Find(ActionId id) => _actions.GetValueOrDefault(id);
}
