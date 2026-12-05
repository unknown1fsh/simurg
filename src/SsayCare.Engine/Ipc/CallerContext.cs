using System.IO.Pipes;
using System.Security.Principal;
using SsayCare.Core.Actions;
using SsayCare.Platform.Security;

namespace SsayCare.Engine.Ipc;

/// <summary>Doğrulanmış pipe istemcisi. Kimlik token'ı bağlantı boyunca tutulur (CurrentUser eylemleri için).</summary>
internal sealed class CallerContext(CallerIdentity identity, WindowsIdentity token, int processId, string? imagePath) : IDisposable
{
    public CallerIdentity Identity { get; } = identity;

    public WindowsIdentity Token { get; } = token;

    public int ProcessId { get; } = processId;

    public string? ImagePath { get; } = imagePath;

    public void Dispose() => Token.Dispose();
}

internal sealed record CallerVerification(CallerContext? Caller, string? RejectionReason);

internal interface ICallerVerifier
{
    CallerVerification Verify(NamedPipeServerStream pipe);
}

/// <summary>
/// İstemci süreç görüntüsü denetimi (ADR-0011). Derinlik savunmasıdır: asıl sınır komut whitelist'idir (ADR-0005).
/// Servis kurulumunda istemci, Engine ile aynı dizindeki (yalnızca yöneticinin yazabildiği Program Files) bilinen bir
/// uygulama olmalıdır. Engine imzalıysa istemci de <b>aynı imzacıyla</b> imzalı olmalıdır: aynı MSI'daki dosyalar aynı
/// çalıştırmada imzalanır; sabit bir parmak izi gömülmez (Trusted Signing sertifikaları kısa ömürlüdür).
/// </summary>
/// <param name="InstallDirectory"><c>null</c> = denetim yok (geliştirme konsolu; pipe zaten yalnızca geçerli kullanıcıya açık).</param>
/// <param name="RequiredSignerThumbprint">Engine'in kendi imzacısı; Engine imzasızsa <c>null</c> (yalnızca dizin denetimi).</param>
internal sealed record ClientImagePolicy(string? InstallDirectory, string? RequiredSignerThumbprint)
{
    public static readonly IReadOnlySet<string> ClientImageNames =
        new HashSet<string>(["SsayCare.exe", "SsayCare.Tray.exe", "scc.exe"], StringComparer.OrdinalIgnoreCase);

    public static ClientImagePolicy Unrestricted { get; } = new(null, null);

    /// <summary>Engine'in kendi konumundan ve imzasından türetilir.</summary>
    public static ClientImagePolicy ForInstalledEngine(string engineImagePath, IAuthenticodeVerifier authenticode)
    {
        ArgumentException.ThrowIfNullOrEmpty(engineImagePath);
        ArgumentNullException.ThrowIfNull(authenticode);
        var own = authenticode.Verify(engineImagePath);
        return new(
            Path.GetDirectoryName(Path.GetFullPath(engineImagePath)),
            own.Status == SignatureStatus.Valid ? own.SignerThumbprint : null);
    }

    /// <returns>Ret nedeni; kabul edilirse <c>null</c>.</returns>
    public string? Reject(string? imagePath, IAuthenticodeVerifier authenticode)
    {
        ArgumentNullException.ThrowIfNull(authenticode);
        if (InstallDirectory is null)
        {
            return null;
        }

        if (string.IsNullOrEmpty(imagePath))
        {
            return "client image unknown";
        }

        var full = Path.GetFullPath(imagePath);
        if (!string.Equals(Path.GetDirectoryName(full), InstallDirectory, StringComparison.OrdinalIgnoreCase) ||
            !ClientImageNames.Contains(Path.GetFileName(full)))
        {
            return $"client image '{imagePath}' is not an installed SSAY Care application";
        }

        if (RequiredSignerThumbprint is null)
        {
            return null;
        }

        var signature = authenticode.Verify(full);
        return signature.Status == SignatureStatus.Valid &&
               string.Equals(signature.SignerThumbprint, RequiredSignerThumbprint, StringComparison.OrdinalIgnoreCase)
            ? null
            : $"client image '{imagePath}' signature {signature.Status} does not match the engine's signer";
    }
}

internal sealed class WindowsCallerVerifier(ClientImagePolicy policy, IAuthenticodeVerifier authenticode) : ICallerVerifier
{
    public CallerVerification Verify(NamedPipeServerStream pipe)
    {
        ArgumentNullException.ThrowIfNull(pipe);
        var processId = PipeProcessInfo.GetClientProcessId(pipe);
        var imagePath = PipeProcessInfo.GetProcessImagePath(processId);

        WindowsIdentity? token = null;
        pipe.RunAsClient(() =>
            token = WindowsIdentity.GetCurrent(TokenAccessLevels.Query | TokenAccessLevels.Duplicate | TokenAccessLevels.Impersonate));

        if (token is null)
        {
            return new CallerVerification(null, "client token unavailable");
        }

        if (token.ImpersonationLevel is not (TokenImpersonationLevel.Impersonation or TokenImpersonationLevel.Delegation) || token.IsAnonymous)
        {
            // CurrentUser eylemleri çağıran kimliğiyle yürütüldüğünden tam taklit seviyesi zorunludur.
            token.Dispose();
            return new CallerVerification(null, $"insufficient impersonation level {token.ImpersonationLevel}");
        }

        if (policy.Reject(imagePath, authenticode) is { } reason)
        {
            token.Dispose();
            return new CallerVerification(null, reason);
        }

        var identity = TokenInspector.Describe(token.AccessToken);
        return new CallerVerification(new CallerContext(identity, token, processId, imagePath), null);
    }
}
