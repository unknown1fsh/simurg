using SsayCare.Core.Primitives;

namespace SsayCare.Engine.Commands;

/// <summary>
/// Hızlı temizliğe aday eylemler. Liste yalnızca adaydır: <see cref="CommandDispatcher"/> her eylemi çalıştırmadan
/// önce Safe / restore point yok / reboot yok / yetki / OS uyumu koşullarını yeniden denetler.
/// </summary>
internal sealed record QuickCleanPolicy(IReadOnlyList<ActionId> Actions);
