namespace SsayCare.Core.Primitives;

/// <summary>
/// Kullanıcıya gösterilecek metnin kaynak anahtarı. Engine dil bağımsızdır; çeviri sunum katmanında (.resx) yapılır.
/// </summary>
/// <remarks>Tek kurucu bilinçlidir: IPC JSON (source-gen) birden fazla public kurucuyla nesneyi geri okuyamaz.</remarks>
public sealed record LocalizedText(string Key, params IReadOnlyList<string> Args)
{
    private const string ResourcePrefix = "res:";
    private const string TimePrefix = "time:";
    private const string BytesPrefix = "bytes:";

    /// <summary>Kendisi de çevrilecek bir argüman (ör. servis başlangıç tipi adı). Sunum katmanı anahtarı çevirir.</summary>
    public static string ResourceArg(string key) => ResourcePrefix + key;

    public static bool TryGetResourceKey(string arg, out string key)
    {
        ArgumentNullException.ThrowIfNull(arg);
        var isResource = arg.StartsWith(ResourcePrefix, StringComparison.Ordinal) && arg.Length > ResourcePrefix.Length;
        key = isResource ? arg[ResourcePrefix.Length..] : string.Empty;
        return isResource;
    }

    /// <summary>Kullanıcının kültüründe okunur boyut olarak gösterilecek bayt miktarı ("1,8 GB").</summary>
    public static string BytesArg(long bytes) => BytesPrefix + bytes.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static bool TryGetBytes(string arg, out long bytes)
    {
        ArgumentNullException.ThrowIfNull(arg);
        bytes = 0;
        return arg.StartsWith(BytesPrefix, StringComparison.Ordinal)
               && long.TryParse(arg.AsSpan(BytesPrefix.Length), System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out bytes);
    }

    /// <summary>Kullanıcının kültüründe ve yerel saatinde gösterilecek zaman (Engine dil ve saat dilimi bağımsızdır).</summary>
    public static string TimeArg(DateTimeOffset time) => TimePrefix + time.UtcTicks.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static bool TryGetTime(string arg, out DateTimeOffset time)
    {
        ArgumentNullException.ThrowIfNull(arg);
        time = default;
        if (!arg.StartsWith(TimePrefix, StringComparison.Ordinal) ||
            !long.TryParse(arg.AsSpan(TimePrefix.Length), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var ticks) ||
            ticks < DateTimeOffset.MinValue.UtcTicks || ticks > DateTimeOffset.MaxValue.UtcTicks)
        {
            return false;
        }

        time = new DateTimeOffset(ticks, TimeSpan.Zero);
        return true;
    }

    public bool Equals(LocalizedText? other) =>
        other is not null && Key == other.Key && Args.SequenceEqual(other.Args);

    public override int GetHashCode() => HashCode.Combine(Key, Args.Count);
}
