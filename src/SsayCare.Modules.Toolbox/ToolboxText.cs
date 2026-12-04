namespace SsayCare.Modules.Toolbox;

/// <summary>Sunum katmanındaki .resx anahtarları. Engine dil bağımsızdır.</summary>
internal static class ToolboxText
{
    public const string ToolFailed = "toolbox.result.tool-failed";

    public static string Title(string id) => id + ".title";

    public static string Description(string id) => id + ".description";

    public static string Finding(string id) => id + ".finding";

    public static string Why(string id) => id + ".why";
}
