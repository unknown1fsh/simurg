using System.Text.Json.Serialization;
using SsayCare.Core.Actions;
using SsayCare.Core.Exceptions;
using SsayCare.Core.Primitives;

namespace SsayCare.Core.Findings;

public enum Certainty
{
    Measured,
    Estimated,
}

/// <summary>Bir bulgunun kazancı. Her sayı ya ölçülmüş ya da açıkça tahmini olarak işaretlidir.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$kind")]
[JsonDerivedType(typeof(BytesGain), "bytes")]
[JsonDerivedType(typeof(DurationGain), "duration")]
[JsonDerivedType(typeof(RiskReductionGain), "risk")]
[JsonDerivedType(typeof(NoGain), "none")]
public abstract record Gain;

public sealed record BytesGain(long Bytes, Certainty Certainty) : Gain;

public sealed record DurationGain(TimeSpan Duration, Certainty Certainty) : Gain;

public sealed record RiskReductionGain(LocalizedText Description) : Gain;

public sealed record NoGain : Gain;

public enum EvidenceKind
{
    FilePath,
    DirectoryPath,
    RegistryKey,
    RegistryValue,
    Service,
    ScheduledTask,
    Package,
    Measurement,
}

/// <summary>Bir bulgunun kanıtı (hangi dosya, hangi değer, hangi ölçüm).</summary>
public sealed record Evidence(EvidenceKind Kind, string Subject, LocalizedText? Note = null);

public sealed record Finding
{
    public Finding(
        FindingId id,
        LocalizedText title,
        LocalizedText why,
        RiskLevel risk,
        Gain gain,
        IReadOnlyList<Evidence> evidence,
        bool selectedByDefault)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(why);
        ArgumentNullException.ThrowIfNull(gain);
        ArgumentNullException.ThrowIfNull(evidence);

        if (risk > RiskLevel.Low && selectedByDefault)
        {
            throw new InvalidFindingException($"{id}: findings above Low risk must not be selected by default.");
        }

        Id = id;
        Title = title;
        Why = why;
        Risk = risk;
        Gain = gain;
        Evidence = evidence;
        SelectedByDefault = selectedByDefault;
    }

    public FindingId Id { get; }

    public LocalizedText Title { get; }

    public LocalizedText Why { get; }

    public RiskLevel Risk { get; }

    public Gain Gain { get; }

    public IReadOnlyList<Evidence> Evidence { get; }

    public bool SelectedByDefault { get; }
}
