namespace SsayCare.Modules.Toolbox;

/// <summary>Sunum katmanındaki .resx anahtarları. Engine dil bağımsızdır.</summary>
internal static class ToolboxText
{
    public const string ToolFailed = "toolbox.result.tool-failed";
    public const string LeftoverFolder = "toolbox.leftovers.finding.folder";
    public const string LeftoverKey = "toolbox.leftovers.finding.key";
    public const string LeftoverWhyMatch = "toolbox.leftovers.why.match";
    public const string LeftoverWhyPartial = "toolbox.leftovers.why.partial";
    public const string LeftoverMoved = "toolbox.leftovers.result.moved";
    public const string LeftoverPartial = "toolbox.leftovers.result.partial";
    public const string LeftoverDenied = "toolbox.leftovers.result.denied";

    public const string OrphanWhy = "toolbox.registry.why";

    public static string OrphanFinding(RegistryCleaning.OrphanKind kind) => "toolbox.registry.finding." + kind;

    public static string Title(string id) => id + ".title";

    public static string Description(string id) => id + ".description";

    public static string Finding(string id) => id + ".finding";

    public static string Why(string id) => id + ".why";
}
