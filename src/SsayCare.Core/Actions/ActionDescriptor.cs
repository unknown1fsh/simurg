using SsayCare.Core.Compatibility;
using SsayCare.Core.Exceptions;
using SsayCare.Core.Primitives;

namespace SsayCare.Core.Actions;

/// <summary>Bir bakım eyleminin değişmez tanımı. Güvenlik değişmezleri yapıcıda zorlanır.</summary>
public sealed record ActionDescriptor
{
    public ActionDescriptor(
        ActionId id,
        ActionCategory category,
        LocalizedText title,
        LocalizedText description,
        RiskLevel risk,
        Reversibility reversibility,
        ActionScope scope,
        bool requiresReboot,
        bool requiresRestorePoint,
        OsRequirement compatibility)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(description);
        ArgumentNullException.ThrowIfNull(compatibility);

        if (id.Value is null)
        {
            throw new InvalidActionDescriptorException("Action id is required.");
        }

        if (risk >= RiskLevel.Moderate && !requiresRestorePoint)
        {
            throw new InvalidActionDescriptorException($"{id}: risk {risk} requires a restore point.");
        }

        if (reversibility == Reversibility.ReversibleViaRestorePoint && !requiresRestorePoint)
        {
            throw new InvalidActionDescriptorException($"{id}: reversibility via restore point requires a restore point.");
        }

        if (reversibility == Reversibility.Irreversible && risk > RiskLevel.Safe && !requiresRestorePoint)
        {
            throw new InvalidActionDescriptorException($"{id}: irreversible actions above Safe must create a restore point.");
        }

        Id = id;
        Category = category;
        Title = title;
        Description = description;
        Risk = risk;
        Reversibility = reversibility;
        Scope = scope;
        RequiresReboot = requiresReboot;
        RequiresRestorePoint = requiresRestorePoint;
        Compatibility = compatibility;
    }

    public ActionId Id { get; }

    public ActionCategory Category { get; }

    public LocalizedText Title { get; }

    public LocalizedText Description { get; }

    public RiskLevel Risk { get; }

    public Reversibility Reversibility { get; }

    public ActionScope Scope { get; }

    public bool RequiresReboot { get; }

    public bool RequiresRestorePoint { get; }

    public OsRequirement Compatibility { get; }
}
