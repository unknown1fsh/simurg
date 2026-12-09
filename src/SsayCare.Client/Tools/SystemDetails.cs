using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SsayCare.Client.Tools;

/// <param name="Key">Yerelleştirme anahtarının son parçası (<c>monitoring.system.{Key}</c>).</param>
public sealed record SystemDetail(string Key, string Value);

/// <summary>Windows kurulumunun bilgileri, kullanıcı yetkisiyle ve salt okunur. Hiçbir yere gönderilmez.</summary>
public static class SystemDetails
{
    private const string CurrentVersion = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
    private const string KeyAlphabet = "BCDFGHJKMPQRTVWXY2346789";
    private const int KeyOffset = 52;
    private const int KeyLength = 25;
    private const int FirstWindows11Build = 22000;

    public static IReadOnlyList<SystemDetail> Read()
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = root.OpenSubKey(CurrentVersion);
        var culture = CultureInfo.CurrentCulture;
        var build = Environment.OSVersion.Version.Build;
        var details = new List<SystemDetail>
        {
            new("name", ProductName(key?.GetValue("ProductName") as string ?? "Windows", build)),
            new("version", $"{key?.GetValue("DisplayVersion")} ({build}.{key?.GetValue("UBR")})"),
            new("architecture", RuntimeInformation.OSArchitecture.ToString()),
            new("computer", Environment.MachineName),
            new("user", Environment.UserName),
        };
        if (key?.GetValue("InstallDate") is int installed)
        {
            details.Add(new("installed", DateTimeOffset.FromUnixTimeSeconds(unchecked((uint)installed)).ToLocalTime().ToString("g", culture)));
        }

        details.Add(new("started", DateTime.Now.AddMilliseconds(-Environment.TickCount64).ToString("g", culture)));
        details.Add(new("timezone", TimeZoneInfo.Local.DisplayName));
        details.Add(new("region", $"{RegionInfo.CurrentRegion.DisplayName} ({culture.Name})"));
        details.Add(new("language", CultureInfo.InstalledUICulture.DisplayName));
        if (key?.GetValue("ProductId") is string productId)
        {
            details.Add(new("product-id", productId));
        }

        return details;
    }

    /// <summary>Kurulu ürün anahtarı; okunamazsa <c>null</c>. Dijital lisansta Microsoft'un genel anahtarıdır.</summary>
    public static string? ReadProductKey()
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = root.OpenSubKey(CurrentVersion);
        return key?.GetValue("DigitalProductId") is byte[] id ? DecodeProductKey(id) : null;
    }

    /// <summary>Windows 11'de de <c>ProductName</c> "Windows 10" yazar; sürümü yapı numarası belirler.</summary>
    internal static string ProductName(string name, int build) =>
        build >= FirstWindows11Build ? name.Replace("Windows 10", "Windows 11", StringComparison.Ordinal) : name;

    /// <summary>
    /// Windows 8+ biçimi: 15 baytlık sayı 24 tabanında yazılır; 'N' harfinin yeri son basamakla belirlenir. Microsoft bu
    /// biçimi belgelemez (VARSAYIM: yaygın bilinen çözüm).
    /// </summary>
    internal static string? DecodeProductKey(byte[] productId)
    {
        ArgumentNullException.ThrowIfNull(productId);
        if (productId.Length < KeyOffset + 15)
        {
            return null;
        }

        var data = productId[KeyOffset..(KeyOffset + 15)];
        var isModern = (data[14] / 6) & 1;
        data[14] = (byte)((data[14] & 0xF7) | ((isModern & 2) * 4));
        if (isModern == 0 || data.All(static b => b == 0))
        {
            return null;
        }

        var key = string.Empty;
        var last = 0;
        for (var i = 0; i < KeyLength; i++)
        {
            last = 0;
            for (var j = 14; j >= 0; j--)
            {
                last = (last * 256) + data[j];
                data[j] = (byte)(last / 24);
                last %= 24;
            }

            key = KeyAlphabet[last] + key;
        }

        key = key[1..].Insert(last, "N");
        return string.Join('-', key.Chunk(5).Select(static c => new string(c)));
    }
}
