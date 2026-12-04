namespace SsayCare.Core.Primitives;

/// <summary>
/// Kullanıcıya gösterilecek metnin kaynak anahtarı. Engine dil bağımsızdır; çeviri sunum katmanında (.resx) yapılır.
/// </summary>
/// <remarks>Tek kurucu bilinçlidir: IPC JSON (source-gen) birden fazla public kurucuyla nesneyi geri okuyamaz.</remarks>
public sealed record LocalizedText(string Key, params IReadOnlyList<string> Args)
{
    private const string ResourcePrefix = "res:";

    /// <summary>Kendisi de çevrilecek bir argüman (ör. servis başlangıç tipi adı). Sunum katmanı anahtarı çevirir.</summary>
    public static string ResourceArg(string key) => ResourcePrefix + key;

    public static bool TryGetResourceKey(string arg, out string key)
    {
        ArgumentNullException.ThrowIfNull(arg);
        var isResource = arg.StartsWith(ResourcePrefix, StringComparison.Ordinal) && arg.Length > ResourcePrefix.Length;
        key = isResource ? arg[ResourcePrefix.Length..] : string.Empty;
        return isResource;
    }

    public bool Equals(LocalizedText? other) =>
        other is not null && Key == other.Key && Args.SequenceEqual(other.Args);

    public override int GetHashCode() => HashCode.Combine(Key, Args.Count);
}
