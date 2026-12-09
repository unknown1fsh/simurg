using System.Globalization;
using SsayCare.Client.Repair;

namespace SsayCare.Client.Tools;

public enum PowerTimerAction
{
    ShutDown,
    Restart,
}

/// <summary>
/// Windows'un kendi <c>shutdown.exe</c> zamanlayıcısı. Süre sıfırdan büyükse Windows uygulamaları zorla kapatır: çağıran
/// bunu kullanıcıya söyler. Bekleyen kapatma her zaman iptal edilebilir.
/// </summary>
public sealed class PowerTimer(ICommandRunner runner, string systemDirectory)
{
    public const int MaxMinutes = 24 * 60;

    /// <summary>Zamanlanmış temizlikten sonraki kapatmada kullanıcıya kalan süre.</summary>
    public const int AfterCleaningMinutes = 5;

    public static PowerTimer ForThisPc() => new(new ProcessCommandRunner(), Environment.SystemDirectory);

    /// <returns>0 = kabul edildi; 1190 = zaten bekleyen bir kapatma var.</returns>
    public Task<int> StartAsync(PowerTimerAction action, int minutes, string message, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(minutes, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(minutes, MaxMinutes);
        return Run([action == PowerTimerAction.Restart ? "/r" : "/s", "/t", (minutes * 60).ToString(CultureInfo.InvariantCulture), "/c", message], ct);
    }

    /// <returns>0 = iptal edildi; 1116 = bekleyen kapatma yok.</returns>
    public Task<int> CancelAsync(CancellationToken ct) => Run(["/a"], ct);

    private Task<int> Run(IReadOnlyList<string> arguments, CancellationToken ct) =>
        runner.RunAsync(Path.Combine(systemDirectory, "shutdown.exe"), arguments, null, ct);
}
