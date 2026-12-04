using System.Text;
using System.Text.RegularExpressions;
using SsayCare.Client.Repair;

namespace SsayCare.Client.Updates;

public enum WingetUpgradeOutcome
{
    Updated,

    /// <summary>Kurulum bitti ama yeniden başlatma istiyor.</summary>
    RebootRequired,

    /// <summary>Paket artık güncellenebilir değil (başka yoldan güncellenmiş).</summary>
    NotApplicable,
    Failed,
}

public sealed record WingetUpgradeResult(string Id, WingetUpgradeOutcome Outcome, int ExitCode);

/// <summary>
/// winget ile yazılım güncelleme (ADR-0020 §3a). Kullanıcı yetkisiyle istemcide çalışır; argümanlar sabittir, paket kimliği
/// yalnızca listeden gelir ve desene uymalıdır. Sözleşmeleri kullanıcı adına kabul eder: arayüz bunu onay penceresinde yazar.
/// </summary>
public sealed partial class WingetUpdater(ICommandRunner runner, string wingetPath)
{
    // DOĞRULA: winget hata kodları (AppInstallerErrors.h): UPDATE_NOT_APPLICABLE ve INSTALL_REBOOT_REQUIRED_TO_FINISH.
    internal const int UpdateNotApplicable = unchecked((int)0x8A15002B);
    internal const int RebootRequiredToFinish = unchecked((int)0x8A150109);

    /// <summary>winget, Uygulama Yükleyicisi'nin kullanıcıya özgü yürütme takma adıdır.</summary>
    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "winget.exe");

    public static WingetUpdater ForThisUser() => new(new ProcessCommandRunner(), DefaultPath);

    public bool IsAvailable => File.Exists(wingetPath);

    /// <summary>Güncellenebilir paketler; hariç tutulan kimlikler çıkarılır. Paket kaynağını yenilemek için ağa çıkar.</summary>
    public async Task<IReadOnlyList<WingetUpgrade>> ListAsync(IReadOnlyCollection<string> excludedIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(excludedIds);
        var lines = new List<string>();
        var collector = new SynchronousProgress(lines);
        var exitCode = await runner.RunAsync(
            wingetPath, ["upgrade", "--include-unknown", "--accept-source-agreements", "--disable-interactivity"], collector, ct, Encoding.UTF8).ConfigureAwait(false);
        var upgrades = WingetOutputParser.ParseUpgrades(collector.Snapshot());
        if (exitCode != 0 && upgrades.Count == 0)
        {
            throw new InvalidOperationException($"winget exited with code 0x{exitCode:X8}.");
        }

        var excluded = new HashSet<string>(excludedIds, StringComparer.OrdinalIgnoreCase);
        return [.. upgrades.Where(u => !excluded.Contains(u.Id))];
    }

    public async Task<WingetUpgradeResult> UpgradeAsync(WingetUpgrade package, IProgress<string>? output, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(package);
        if (package.IdTruncated || !IsValidId(package.Id))
        {
            throw new ArgumentException("Package id is not a complete winget id.", nameof(package));
        }

        string[] arguments =
        [
            "upgrade", "--id", package.Id, "--exact", "--silent",
            "--accept-source-agreements", "--accept-package-agreements", "--disable-interactivity",
        ];
        var exitCode = await runner.RunAsync(wingetPath, arguments, output, ct, Encoding.UTF8).ConfigureAwait(false);
        var outcome = exitCode switch
        {
            0 => WingetUpgradeOutcome.Updated,
            RebootRequiredToFinish => WingetUpgradeOutcome.RebootRequired,
            UpdateNotApplicable => WingetUpgradeOutcome.NotApplicable,
            _ => WingetUpgradeOutcome.Failed,
        };
        return new WingetUpgradeResult(package.Id, outcome, exitCode);
    }

    public static bool IsValidId(string id) => id.Length <= 128 && PackageId().IsMatch(id);

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9.\-_+]*$", RegexOptions.CultureInvariant)]
    private static partial Regex PackageId();

    /// <summary><see cref="Progress{T}"/> bağlamda sıraya koyar; satırların sırası ve tamlığı için doğrudan eklenir.</summary>
    private sealed class SynchronousProgress(List<string> lines) : IProgress<string>
    {
        private readonly Lock _gate = new();

        public void Report(string value)
        {
            lock (_gate)
            {
                lines.Add(value);
            }
        }

        public List<string> Snapshot()
        {
            lock (_gate)
            {
                return [.. lines];
            }
        }
    }
}
