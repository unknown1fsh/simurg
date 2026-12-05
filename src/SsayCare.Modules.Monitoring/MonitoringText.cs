namespace SsayCare.Modules.Monitoring;

/// <summary>Sunum katmanındaki .resx anahtarları. Engine dil bağımsızdır.</summary>
internal static class MonitoringText
{
    public static string Title(string id) => id + ".title";

    public static string Description(string id) => id + ".description";

    public static string Section(string key) => "monitoring.section." + key;

    public static string ItemTitle(string key) => "monitoring.item." + key;

    public static string Detail(string key) => "monitoring.detail." + key;

    public static string Remedy(string key) => "monitoring.remedy." + key;
}
