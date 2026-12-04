using Microsoft.Win32.SafeHandles;
using SsayCare.Core.Actions;
using Windows.Win32;
using Windows.Win32.UI.Shell;

namespace SsayCare.Platform.FileSystem;

/// <summary>Çağıranın profil klasörlerini kendi token'ıyla çözer; istemciden yol kabul edilmez (ADR-0016).</summary>
public static class UserFolderResolver
{
    private static readonly Guid Profile = new("5E6C858F-0E22-4760-9AFE-EA3317B67173");
    private static readonly Guid LocalAppData = new("F1B32785-6FBA-4FCF-9D55-7B8E7F157091");
    private static readonly Guid RoamingAppData = new("3EB685DB-65F9-4CF6-A03A-E3EF65729F3D");

    /// <param name="userToken">Çağıranın token'ı; <c>null</c> = geçerli süreç kullanıcısı.</param>
    public static UserFolders Resolve(SafeAccessTokenHandle? userToken) =>
        new(Get(Profile, userToken), Get(LocalAppData, userToken), Get(RoamingAppData, userToken));

    public static SystemFolders ResolveSystem() =>
        new(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));

    internal static string? TryGet(Guid folderId, SafeAccessTokenHandle? userToken)
    {
        var hr = PInvoke.SHGetKnownFolderPath(folderId, KNOWN_FOLDER_FLAG.KF_FLAG_DONT_VERIFY, userToken, out var pathHandle);
        using (pathHandle)
        {
            if (!hr.Succeeded)
            {
                return null;
            }

            unsafe
            {
                return new string((char*)pathHandle.DangerousGetHandle());
            }
        }
    }

    private static string Get(Guid folderId, SafeAccessTokenHandle? userToken) =>
        TryGet(folderId, userToken) ?? throw new InvalidOperationException($"Known folder {folderId} could not be resolved for the caller.");
}
