using System.Text;
using SsayCare.Core.Actions;
using SsayCare.Core.Ports;
using SsayCare.Core.Registry;
using SsayCare.Core.Safety;
using Windows.Win32;
using Windows.Win32.UI.Shell;

namespace SsayCare.Platform.FileSystem;

/// <summary>
/// Korunan konumları çözer. Kullanıcıya özgü klasörler (belgeler, OneDrive) çağıran kullanıcıya göre okunur.
/// </summary>
public sealed class ProtectedLocationsProvider(Func<CallerIdentity, IReadOnlyRegistry> userRegistry, Func<CallerIdentity, IReadOnlyList<string>> userKnownFolders)
    : IProtectedLocationsProvider
{
    public ProtectedLocations GetFor(CallerIdentity caller)
    {
        ArgumentNullException.ThrowIfNull(caller);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        var subtrees = new List<string>
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            KnownPaths.EngineDataRoot,
        };
        subtrees.AddRange(KnownPaths.SystemRootProtectedSubfolders.Select(s => Path.Combine(windows, s)));
        subtrees.AddRange(userKnownFolders(caller));
        subtrees.AddRange(ReadOneDriveRoots(userRegistry(caller)));
        subtrees.AddRange(DriveInfo.GetDrives().Where(static d => d.DriveType == DriveType.Network).Select(static d => d.RootDirectory.FullName));

        var exact = new List<string>
        {
            Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) ?? string.Empty, // C:\Users
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        };

        return new ProtectedLocations(
            Clean(subtrees),
            Clean(exact),
            windows,
            KnownPaths.SystemRootCleanableSubfolders.Select(s => Path.Combine(windows, s)).ToList(),
            KnownPaths.VolumeRootProtectedNames);
    }

    /// <summary>Verilen kullanıcı token'ı için bilinen belge klasörlerini çözer (token <c>null</c> = geçerli kullanıcı).</summary>
    public static IReadOnlyList<string> ResolveKnownFolders(Microsoft.Win32.SafeHandles.SafeAccessTokenHandle? userToken)
    {
        var result = new List<string>();
        foreach (var id in KnownPaths.ProtectedUserKnownFolders)
        {
            var hr = PInvoke.SHGetKnownFolderPath(id, KNOWN_FOLDER_FLAG.KF_FLAG_DONT_VERIFY, userToken, out var pathHandle);
            using (pathHandle)
            {
                if (hr.Succeeded)
                {
                    unsafe
                    {
                        result.Add(new string((char*)pathHandle.DangerousGetHandle()));
                    }
                }
            }
        }

        return result;
    }

    private static IEnumerable<string> ReadOneDriveRoots(IReadOnlyRegistry registry)
    {
        var accounts = KnownRegistryKeys.OneDriveAccounts;
        foreach (var account in registry.GetSubKeyNames(accounts))
        {
            var value = registry.GetValue(new RegistryValuePath(accounts.Child(account), "UserFolder"));
            if (value is { Type: RegistryValueType.Sz or RegistryValueType.ExpandSz })
            {
                var path = Encoding.Unicode.GetString(value.Span).TrimEnd('\0');
                if (path.Length > 0)
                {
                    yield return Environment.ExpandEnvironmentVariables(path);
                }
            }
        }
    }

    private static List<string> Clean(IEnumerable<string> paths) =>
        paths.Where(static p => !string.IsNullOrWhiteSpace(p) && Path.IsPathFullyQualified(p))
            .Select(static p => p.TrimEnd('\\'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
}
