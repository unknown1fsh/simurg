namespace SsayCare.Core.Primitives;

/// <summary>
/// Kullanıcıya gösterilecek metnin kaynak anahtarı. Engine dil bağımsızdır; çeviri sunum katmanında (.resx) yapılır.
/// </summary>
/// <remarks>Tek kurucu bilinçlidir: IPC JSON (source-gen) birden fazla public kurucuyla nesneyi geri okuyamaz.</remarks>
public sealed record LocalizedText(string Key, params IReadOnlyList<string> Args)
{
    public bool Equals(LocalizedText? other) =>
        other is not null && Key == other.Key && Args.SequenceEqual(other.Args);

    public override int GetHashCode() => HashCode.Combine(Key, Args.Count);
}
