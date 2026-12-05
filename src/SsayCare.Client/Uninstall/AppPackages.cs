using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace SsayCare.Client.Uninstall;

/// <summary>Bu kullanıcıya kurulu Store (AppX/MSIX) uygulaması.</summary>
public sealed record AppPackage(string FullName, string FamilyName, string DisplayName, string Publisher, string Version, bool IsNonRemovable);

/// <summary>
/// Store uygulamaları (ADR-0020 §4). Yalnızca çağıran kullanıcı için listeler ve kaldırır. Çerçeve, kaynak ve sistem
/// paketleri listelenmez. Provisioned (tüm yeni kullanıcılara kurulan) paketlere dokunulmaz: o işlem yönetici ister ve
/// Debloat kapsamındadır. Kaldırılan uygulama Microsoft Store'dan yeniden kurulabilir.
/// </summary>
public interface IAppPackages
{
    IReadOnlyList<AppPackage> List();

    Task<string?> RemoveAsync(AppPackage package, CancellationToken ct);
}

public sealed class AppPackages : IAppPackages
{
    private readonly PackageManager _manager = new();

    public IReadOnlyList<AppPackage> List()
    {
        var packages = new List<AppPackage>();
        foreach (var package in _manager.FindPackagesForUser(string.Empty))
        {
            if (package.IsFramework || package.IsResourcePackage || package.SignatureKind == PackageSignatureKind.System)
            {
                continue;
            }

            var version = package.Id.Version;
            packages.Add(new AppPackage(
                package.Id.FullName,
                package.Id.FamilyName,
                Text(() => package.DisplayName) ?? package.Id.Name,
                Text(() => package.PublisherDisplayName) ?? package.Id.Publisher,
                $"{version.Major}.{version.Minor}.{version.Build}.{version.Revision}",
                NonRemovable(package)));
        }

        return [.. packages.OrderBy(static p => p.DisplayName, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <returns><c>null</c> başarıda; aksi hâlde Windows'un hata metni.</returns>
    public async Task<string?> RemoveAsync(AppPackage package, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(package);
        if (package.IsNonRemovable)
        {
            return "Non-removable system app.";
        }

        var result = await _manager.RemovePackageAsync(package.FullName).AsTask(ct).ConfigureAwait(false);
        return result.ExtendedErrorCode is null ? null : result.ErrorText;
    }

    /// <summary>Paket bildirimi bozuk ya da yerelleştirilmiş kaynak okunamıyorsa adı boş bırak.</summary>
    private static string? Text(Func<string> read)
    {
        try
        {
            return read() is { Length: > 0 } value ? value : null;
        }
        catch (Exception ex) when (ex is ArgumentException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    private static bool NonRemovable(Package package)
    {
        try
        {
            return package.SignatureKind == PackageSignatureKind.System || package.IsStub;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return true;
        }
    }
}
