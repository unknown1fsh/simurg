namespace SsayCare.Core.Primitives;

/// <summary>Engine'in ürettiği analiz kimliği (zaman sıralı UUIDv7).</summary>
public readonly record struct AnalysisId(Guid Value)
{
    public static AnalysisId New() => new(Guid.CreateVersion7());

    public override string ToString() => Value.ToString("D");
}

/// <summary>Bir toplu değişikliğin (changeset) kimliği (zaman sıralı UUIDv7).</summary>
public readonly record struct ChangesetId(Guid Value)
{
    public static ChangesetId New() => new(Guid.CreateVersion7());

    public static ChangesetId Parse(string value) => new(Guid.Parse(value, null));

    public override string ToString() => Value.ToString("D");
}
