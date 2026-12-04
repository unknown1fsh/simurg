namespace SsayCare.Core.Primitives;

/// <summary>
/// Kullanıcıya gösterilecek metnin kaynak anahtarı. Engine dil bağımsızdır; çeviri sunum katmanında (.resx) yapılır.
/// </summary>
public sealed record LocalizedText(string Key, IReadOnlyList<string> Args)
{
    public LocalizedText(string key)
        : this(key, [])
    {
    }

    public bool Equals(LocalizedText? other) =>
        other is not null && Key == other.Key && Args.SequenceEqual(other.Args);

    public override int GetHashCode() => HashCode.Combine(Key, Args.Count);
}
