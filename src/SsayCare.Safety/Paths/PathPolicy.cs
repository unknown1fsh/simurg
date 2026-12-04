using System.Buffers;
using System.Text.RegularExpressions;
using SsayCare.Core.Safety;

namespace SsayCare.Safety.Paths;

/// <summary>
/// Saf (dosya sistemine dokunmayan) yol politikası: kanonikleştirme → izinli kök → sabit deny-list.
/// Dosya sistemi gerçekleri (junction, kısa ad) <c>SecureFileOps</c>'un handle üzerinden yaptığı yeniden doğrulamayla kapanır.
/// </summary>
public sealed partial class PathPolicy : IPathPolicy
{
    private static readonly SearchValues<char> ForbiddenChars = SearchValues.Create("*?\"<>|");

    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private readonly IReadOnlyList<string> _deniedSubtrees;
    private readonly HashSet<string> _deniedExact;
    private readonly string _restrictedRoot;
    private readonly IReadOnlyList<string> _restrictedExceptions;
    private readonly HashSet<string> _volumeRootNames;

    public PathPolicy(ProtectedLocations locations)
    {
        ArgumentNullException.ThrowIfNull(locations);
        _deniedSubtrees = locations.DeniedSubtrees.Select(TrustedCanonical).ToList();
        _deniedExact = locations.DeniedExact.Select(TrustedCanonical).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _restrictedRoot = TrustedCanonical(locations.RestrictedRoot);
        _restrictedExceptions = locations.RestrictedRootExceptions.Select(TrustedCanonical).ToList();
        _volumeRootNames = locations.VolumeRootProtectedNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public PathDecision Evaluate(string path, IReadOnlyList<string> allowedRoots)
    {
        ArgumentNullException.ThrowIfNull(allowedRoots);
        if (!TryCanonicalize(path, out var canonical, out var reason, out var detail))
        {
            return PathDecision.Deny(reason, path ?? string.Empty, detail);
        }

        var roots = allowedRoots.Select(ValidateAllowedRoot).ToList();
        if (!roots.Exists(root => IsStrictlyUnder(canonical, root)))
        {
            return PathDecision.Deny(PathDenialReason.OutsideAllowedRoots, canonical);
        }

        if (IsDenied(canonical, out var denyDetail))
        {
            return PathDecision.Deny(PathDenialReason.DenyListed, canonical, denyDetail);
        }

        return PathDecision.Allow(canonical);
    }

    internal static bool TryCanonicalize(string? path, out string canonical, out PathDenialReason reason, out string? detail)
    {
        canonical = string.Empty;
        detail = null;
        reason = PathDenialReason.InvalidPath;

        if (string.IsNullOrWhiteSpace(path) || path.Contains('\0', StringComparison.Ordinal))
        {
            return false;
        }

        var p = path.Replace('/', '\\');
        var extended = false;

        if (p.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            var rest = p[4..];
            if (rest.StartsWith(@"UNC\", StringComparison.OrdinalIgnoreCase))
            {
                reason = PathDenialReason.NetworkPath;
                return false;
            }

            if (!IsDriveAbsolute(rest))
            {
                reason = PathDenialReason.DevicePath;
                return false;
            }

            p = rest;
            extended = true;
        }
        else if (p.StartsWith(@"\\.\", StringComparison.Ordinal) || p.StartsWith(@"\??\", StringComparison.Ordinal))
        {
            reason = PathDenialReason.DevicePath;
            return false;
        }
        else if (p.StartsWith(@"\\", StringComparison.Ordinal))
        {
            reason = PathDenialReason.NetworkPath;
            return false;
        }

        if (p.AsSpan().ContainsAny(ForbiddenChars))
        {
            return false;
        }

        if (!IsDriveAbsolute(p))
        {
            detail = "Path must be fully qualified with a drive letter.";
            return false;
        }

        if (p.IndexOf(':', 2) >= 0)
        {
            reason = PathDenialReason.AlternateDataStream;
            return false;
        }

        if (!extended)
        {
            // Win32 normalizasyonu: "..", "." ve sondaki nokta/boşluklar çözülür.
            p = Path.GetFullPath(p);
        }

        var segments = p[3..].Split('\\');
        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];
            if (segment.Length == 0)
            {
                if (i == segments.Length - 1)
                {
                    continue; // sondaki ayırıcı
                }

                detail = "Empty path segment.";
                return false;
            }

            if (segment is "." or ".." || segment.EndsWith('.') || segment.EndsWith(' '))
            {
                detail = $"Ambiguous segment '{segment}'.";
                return false;
            }

            if (ReservedDeviceNames.Contains(segment.Split('.')[0].TrimEnd()))
            {
                reason = PathDenialReason.DevicePath;
                return false;
            }

            if (ShortName().IsMatch(segment))
            {
                // 8.3 kısa adlar deny-list string karşılaştırmasını atlatabilir (PROGRA~1). Muhafazakâr: reddet.
                detail = $"Possible 8.3 short name '{segment}'.";
                return false;
            }
        }

        canonical = char.ToUpperInvariant(p[0]) + p[1..].TrimEnd('\\');
        if (canonical.Length == 2)
        {
            canonical += "\\";
        }

        reason = PathDenialReason.None;
        return true;
    }

    private static bool IsDriveAbsolute(string p) =>
        p.Length >= 3 && char.IsAsciiLetter(p[0]) && p[1] == ':' && p[2] == '\\';

    private static bool IsSameOrUnder(string path, string root) =>
        path.Equals(root, StringComparison.OrdinalIgnoreCase) || IsStrictlyUnder(path, root);

    private static bool IsStrictlyUnder(string path, string root)
    {
        var prefix = root.EndsWith('\\') ? root : root + "\\";
        return path.Length > prefix.Length && path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static string TrustedCanonical(string path)
    {
        if (!TryCanonicalize(path, out var canonical, out var reason, out var detail))
        {
            throw new ArgumentException($"Protected location '{path}' is not canonicalizable: {reason} {detail}");
        }

        return canonical;
    }

    private string ValidateAllowedRoot(string root)
    {
        // İzinli kök bir yapılandırma hatası olabilir; reddetmek yerine fırlatılır ki hata görünür olsun.
        if (!TryCanonicalize(root, out var canonical, out var reason, out _))
        {
            throw new ArgumentException($"Allowed root '{root}' is invalid: {reason}.", nameof(root));
        }

        if (canonical.Length <= 3)
        {
            throw new ArgumentException($"Allowed root '{root}' is a volume root.", nameof(root));
        }

        if (IsDenied(canonical, out _) && !_restrictedExceptions.Any(e => IsSameOrUnder(canonical, e)))
        {
            throw new ArgumentException($"Allowed root '{root}' lies inside a protected location.", nameof(root));
        }

        return canonical;
    }

    private bool IsDenied(string canonical, out string? detail)
    {
        detail = null;
        if (canonical.Length <= 3)
        {
            detail = "volume root";
            return true;
        }

        var firstSegment = canonical[3..].Split('\\')[0];
        if (_volumeRootNames.Contains(firstSegment))
        {
            detail = $"volume root entry '{firstSegment}'";
            return true;
        }

        if (_deniedExact.Contains(canonical))
        {
            detail = "protected location";
            return true;
        }

        foreach (var subtree in _deniedSubtrees)
        {
            if (IsSameOrUnder(canonical, subtree))
            {
                detail = $"protected subtree '{subtree}'";
                return true;
            }
        }

        if (IsSameOrUnder(canonical, _restrictedRoot) && !_restrictedExceptions.Any(e => IsStrictlyUnder(canonical, e)))
        {
            detail = $"restricted root '{_restrictedRoot}'";
            return true;
        }

        return false;
    }

    [GeneratedRegex(@"^[^~.\\]{1,6}~[0-9]{1,6}(\.[^.\\]{0,3})?$", RegexOptions.CultureInvariant)]
    private static partial Regex ShortName();
}
