namespace SsayCare.Modules.Security;

/// <summary>Sunum katmanındaki .resx anahtarları. Engine dil bağımsızdır.</summary>
internal static class SecurityText
{
    public static string Title(string id) => id + ".title";

    public static string Description(string id) => id + ".description";

    public static string Section(string key) => "security.section." + key;

    public static string ItemTitle(string key) => "security.item." + key;

    public static string Detail(string key, string detail) => "security.detail." + key + "." + detail;

    public static string Remedy(string key) => "security.remedy." + key;
}
