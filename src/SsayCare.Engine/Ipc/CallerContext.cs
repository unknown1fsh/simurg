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

/// <param name="RequireSignedClient">Release derlemelerinde true. Kimlik/imza kontrolü bir derinlik savunmasıdır (ADR-0011).</param>
/// <param name="AllowedSignerThumbprints">SHA-256 sertifika parmak izleri (yayıncı sabitleme).</param>
internal sealed record ClientSignaturePolicy(bool RequireSignedClient, IReadOnlySet<string> AllowedSignerThumbprints);

internal sealed class WindowsCallerVerifier(ClientSignaturePolicy policy, IAuthenticodeVerifier authenticode) : ICallerVerifier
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

        if (policy.RequireSignedClient)
        {
            var signature = imagePath is null ? new SignatureInfo(SignatureStatus.FileNotFound, null) : authenticode.Verify(imagePath);
            if (signature.Status != SignatureStatus.Valid || signature.SignerThumbprint is null ||
                !policy.AllowedSignerThumbprints.Contains(signature.SignerThumbprint))
            {
                token.Dispose();
                return new CallerVerification(null, $"client image '{imagePath}' signature {signature.Status}");
            }
        }

        var identity = TokenInspector.Describe(token.AccessToken);
        return new CallerVerification(new CallerContext(identity, token, processId, imagePath), null);
    }
}
