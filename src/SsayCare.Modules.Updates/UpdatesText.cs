namespace SsayCare.Modules.Updates;

/// <summary>Sunum katmanındaki .resx anahtarları. Engine dil bağımsızdır.</summary>
internal static class UpdatesText
{
    public const string DriverFinding = "updates.drivers.finding";
    public const string DriverWhy = "updates.drivers.why";
    public const string DriverWhyUndated = "updates.drivers.why-undated";
    public const string FirmwareWhy = "updates.drivers.why-firmware";
    public const string ResultFailed = "updates.result.failed";
    public const string ResultEula = "updates.result.eula";
    public const string ResultReboot = "updates.result.reboot";
    public const string ResultGone = "updates.result.gone";

    public static string Title(string id) => id + ".title";

    public static string Description(string id) => id + ".description";

    public static string Section(string key) => "updates.section." + key;

    public static string ItemTitle(string key) => "updates.item." + key;

    public static string Detail(string key, string detail) => "updates.detail." + key + "." + detail;

    public static string Remedy(string key) => "updates.remedy." + key;
}
