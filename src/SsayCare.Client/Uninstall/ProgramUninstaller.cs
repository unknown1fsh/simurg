using System.ComponentModel;
using System.Diagnostics;
using SsayCare.Core.Inventory;
using SsayCare.Core.Ports;

namespace SsayCare.Client.Uninstall;

/// <summary>Kaldırıcının başlatılacağı tam komut. <see cref="Arguments"/> programın kendi tırnaklamasıyla, değiştirilmeden geçer.</summary>
public sealed record UninstallCommand(string Executable, string Arguments);

public enum UninstallOutcome
{
    /// <summary>Kaldırıcı bitti ve program listeden çıktı.</summary>
    Removed,

    /// <summary>Kaldırıcı bitti ama program hâlâ listede (kullanıcı vazgeçti ya da kaldırıcı arka planda sürüyor).</summary>
    StillInstalled,

    /// <summary>Kaldırma komutu güvenle çözülemedi; Windows Ayarlar'dan kaldırılmalı.</summary>
    Unsupported,

    /// <summary>Kullanıcı UAC onayını vermedi; hiçbir şey çalışmadı.</summary>
    Declined,
}

/// <summary>
/// Kaldırma komutu (ADR-0020 §4). MSI ürünlerinde registry metni yerine <c>msiexec /x {ürün kodu}</c> kurulur. Diğerlerinde
/// çalıştırılabilir dosya ayrıştırılır; kabuk (cmd) yoktur. Göreli yol yalnızca System32'ye çözülür; .exe dışı hedef reddedilir.
/// </summary>
public static class UninstallCommandBuilder
{
    public static UninstallCommand? Build(InstalledProgram program, string systemDirectory)
    {
        ArgumentNullException.ThrowIfNull(program);
        if (program.ProductCode is { } code)
        {
            return new UninstallCommand(Path.Combine(systemDirectory, "msiexec.exe"), "/x " + code);
        }

        var command = Environment.ExpandEnvironmentVariables(program.UninstallString ?? string.Empty).Trim();
        if (command.Length == 0)
        {
            return null;
        }

        string executable;
        string arguments;
        if (command[0] == '"')
        {
            var end = command.IndexOf('"', 1);
            if (end < 2)
            {
                return null;
            }

            executable = command[1..end];
            arguments = command[(end + 1)..].Trim();
        }
        else
        {
            var end = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (end < 0)
            {
                return null;
            }

            executable = command[..(end + 4)];
            arguments = command[(end + 4)..].Trim();
        }

        if (!executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || executable.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            return null;
        }

        if (!Path.IsPathFullyQualified(executable))
        {
            if (executable.Contains('\\', StringComparison.Ordinal) || executable.Contains('/', StringComparison.Ordinal))
            {
                return null;
            }

            executable = Path.Combine(systemDirectory, executable);
        }

        return new UninstallCommand(executable, arguments);
    }
}

/// <summary>Kaldırıcıyı başlatır ve bitmesini bekler; çıkış kodunu, kullanıcı UAC onayını vermediyse <c>null</c> döndürür.</summary>
public interface IUninstallLauncher
{
    Task<int?> RunAsync(UninstallCommand command, CancellationToken ct);
}

/// <summary>
/// Programı kullanıcı yetkisiyle kaldırır. Engine'e hiçbir komut gönderilmez: registry'den okunan bir komut SYSTEM olarak
/// çalıştırılırsa yerel yetki yükseltmesi olur. Kaldırıcılar sıklıkla kendini geçici klasöre kopyalayıp ilk süreci
/// kapatır; bu yüzden süreç bittikten sonra programın listeden çıkması bir süre beklenir.
/// </summary>
public sealed class ProgramUninstaller(IUninstallLauncher launcher, IReadOnlyRegistry registry, string systemDirectory, TimeSpan settleTime, TimeSpan pollInterval)
{
    public static ProgramUninstaller ForThisUser() =>
        new(new ProcessUninstallLauncher(), new UserRegistryReader(), Environment.SystemDirectory, TimeSpan.FromMinutes(2), TimeSpan.FromSeconds(2));

    public IReadOnlyList<InstalledProgram> ListPrograms() => UninstallInventory.Read(registry);

    public async Task<UninstallOutcome> UninstallAsync(InstalledProgram program, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(program);
        if (UninstallCommandBuilder.Build(program, systemDirectory) is not { } command)
        {
            return UninstallOutcome.Unsupported;
        }

        if (await launcher.RunAsync(command, ct).ConfigureAwait(false) is null)
        {
            return UninstallOutcome.Declined;
        }

        var deadline = DateTime.UtcNow + settleTime;
        while (registry.KeyExists(program.Key))
        {
            if (DateTime.UtcNow >= deadline)
            {
                return UninstallOutcome.StillInstalled;
            }

            await Task.Delay(pollInterval, ct).ConfigureAwait(false);
        }

        return UninstallOutcome.Removed;
    }
}

/// <summary>
/// Gerçek başlatıcı. Önce kabuksuz (<c>UseShellExecute = false</c>) dener. Kaldırıcının bildirimi yönetici istiyorsa
/// (ERROR_ELEVATION_REQUIRED) aynı dosya ShellExecute ile açılır: UAC onayını Windows sorar. İki yolda da komut
/// yorumlayıcısı yoktur. İptal yalnızca beklemeyi bırakır; yarıda öldürülen kaldırıcı programı bozuk bırakır.
/// </summary>
public sealed class ProcessUninstallLauncher : IUninstallLauncher
{
    private const int ElevationRequired = 740;
    private const int Cancelled = 1223;

    public async Task<int?> RunAsync(UninstallCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        Process? process;
        try
        {
            process = Process.Start(new ProcessStartInfo(command.Executable, command.Arguments) { UseShellExecute = false });
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ElevationRequired)
        {
            try
            {
                process = Process.Start(new ProcessStartInfo(command.Executable, command.Arguments) { UseShellExecute = true });
            }
            catch (Win32Exception declined) when (declined.NativeErrorCode == Cancelled)
            {
                return null;
            }
        }

        if (process is null)
        {
            return -1;
        }

        using (process)
        {
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            return process.ExitCode;
        }
    }
}
