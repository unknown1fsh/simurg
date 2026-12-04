using System.Security.Cryptography;
using System.Text;
using SsayCare.Core.Actions;
using SsayCare.Core.Findings;
using SsayCare.Core.Primitives;
using SsayCare.Core.Registry;
using SsayCare.Modules.Optimization.Registry;

namespace SsayCare.Modules.Optimization.ContextMenu;

/// <summary>
/// Üçüncü taraf statik bağlam menüsü fiillerini (<c>shell\&lt;fiil&gt;</c>) listeler; devre dışı bırakma Windows'un kendi
/// <c>LegacyDisable</c> değeridir (fiil silinmez). <c>shellex</c> COM işleyicileri ve Windows'un kendi fiilleri listelenmez.
/// </summary>
internal sealed class ContextMenuPlanner(ActionScope scope) : IRegistryPlanner
{
    private static readonly string[] Classes = ["*", "AllFilesystemObjects", "Directory", @"Directory\Background", "Drive", "Folder"];

    /// <summary>Windows'un bilinen fiilleri; komutları %windir% dışında olsa bile listelenmez.</summary>
    private static readonly HashSet<string> WindowsVerbs = new(StringComparer.OrdinalIgnoreCase)
    {
        "open", "opennewwindow", "opennewprocess", "opennewtab", "explore", "find", "print", "printto", "edit", "runas",
        "runasuser", "cmd", "powershell", "pintohome", "pintostartscreen", "properties", "openas", "opencontaining",
        "removeproperties", "UpdateEncryptionSettings", "encrypt-bde", "encrypt-bde-elev", "manage-bde", "resume-bde",
        "resume-bde-elev", "unlock-bde", "format", "change-passphrase", "change-pin", "mount", "burn",
    };

    public IReadOnlyList<PlannedChange> Plan(AnalysisContext context, ActionEnvironment environment, ICollection<AnalysisWarning> warnings, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(environment);
        var root = scope == ActionScope.CurrentUser ? RegistryRoot.CurrentUser : RegistryRoot.LocalMachine;
        var windowsDir = Path.TrimEndingDirectorySeparator(environment.System.Windows);
        var changes = new List<PlannedChange>();

        foreach (var cls in Classes)
        {
            var shell = new RegistryKeyPath(root, $@"Software\Classes\{cls}\shell");
            foreach (var verb in context.Registry.GetSubKeyNames(shell))
            {
                ct.ThrowIfCancellationRequested();
                if (WindowsVerbs.Contains(verb))
                {
                    continue;
                }

                var key = shell.Child(verb);
                var disable = new RegistryValuePath(key, "LegacyDisable");
                if (context.Registry.GetValue(disable) is not null || context.Registry.GetValue(new RegistryValuePath(key, "ProgrammaticAccessOnly")) is not null)
                {
                    continue;
                }

                var command = ReadString(context, new RegistryValuePath(key.Child("command"), string.Empty));
                if (command is null || IsWindowsCommand(command, windowsDir))
                {
                    // Komutsuz fiiller (DelegateExecute) COM ile çalışır; Windows'a aittir ya da COM incelemesi gerektirir.
                    continue;
                }

                var label = ReadString(context, new RegistryValuePath(key, "MUIVerb")) ?? ReadString(context, new RegistryValuePath(key, string.Empty)) ?? verb;
                var finding = new Finding(
                    new FindingId($"context-menu:{Hash(cls + "\\" + verb)}"),
                    new LocalizedText(OptimizationText.ContextMenuFinding, [label.StartsWith('@') ? verb : StripAccelerator(label), cls]),
                    new LocalizedText(OptimizationText.ContextMenuWhy),
                    RiskLevel.Low,
                    new NoGain(),
                    [new Evidence(EvidenceKind.RegistryKey, key.ToString()), new Evidence(EvidenceKind.Measurement, command)],
                    selectedByDefault: false);
                changes.Add(new PlannedChange(finding, [new RegistryEdit(disable, null, RegistryValue.FromString(string.Empty))]));
            }
        }

        return changes;
    }

    /// <summary>Menü etiketindeki klavye kısayolu işareti ("G&amp;rok" → "Grok"; "&amp;&amp;" gerçek "&amp;" karakteridir).</summary>
    internal static string StripAccelerator(string label) =>
        label.Replace("&&", "\u0001", StringComparison.Ordinal).Replace("&", string.Empty, StringComparison.Ordinal).Replace('\u0001', '&');

    private static bool IsWindowsCommand(string command, string windowsDir)
    {
        var trimmed = command.TrimStart('"', ' ');
        return trimmed.StartsWith(windowsDir + "\\", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("%SystemRoot%", StringComparison.OrdinalIgnoreCase) ||
               trimmed.StartsWith("%windir%", StringComparison.OrdinalIgnoreCase);
    }

    private static string? ReadString(AnalysisContext context, RegistryValuePath path) =>
        context.Registry.GetValue(path) is { Type: RegistryValueType.Sz or RegistryValueType.ExpandSz } v
            ? Encoding.Unicode.GetString(v.Span).TrimEnd('\0') is { Length: > 0 } s ? s : null
            : null;

    private static string Hash(string name) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(name.ToUpperInvariant())))[..16];
}
