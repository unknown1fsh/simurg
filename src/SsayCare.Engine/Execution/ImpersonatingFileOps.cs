using System.Security.Principal;
using SsayCare.Core.Ports;

namespace SsayCare.Engine.Execution;

/// <summary>
/// CurrentUser kapsamındaki doğrudan silmeleri çağıranın token'ıyla yapar: kullanıcı, Engine aracılığıyla kendi
/// silemeyeceği bir dosyayı sildiremez. Karantina taşımaları (hedef SYSTEM'e ait depo) SYSTEM olarak kalır;
/// onlar Engine'in çözdüğü köklere ve handle tabanlı yeniden doğrulamaya bağlıdır (ADR-0016).
/// </summary>
internal sealed class ImpersonatingFileOps(ISecureFileOps inner, WindowsIdentity caller) : ISecureFileOps
{
    public FileOpResult DeleteFile(string path, PathAuthorization authorization) =>
        WindowsIdentity.RunImpersonated(caller.AccessToken, () => inner.DeleteFile(path, authorization));

    public FileOpResult DeleteEmptyDirectory(string path, PathAuthorization authorization) =>
        WindowsIdentity.RunImpersonated(caller.AccessToken, () => inner.DeleteEmptyDirectory(path, authorization));

    public FileOpResult MoveFile(string sourcePath, string destinationPath, PathAuthorization sourceAuthorization) =>
        inner.MoveFile(sourcePath, destinationPath, sourceAuthorization);

    public FileOpResult MoveOwnedFileInto(string ownedSourcePath, string destinationDirectory, string fileName, PathAuthorization destinationAuthorization) =>
        inner.MoveOwnedFileInto(ownedSourcePath, destinationDirectory, fileName, destinationAuthorization);
}
