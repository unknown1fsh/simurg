namespace SsayCare.Core.Actions;

public enum RiskLevel
{
    Safe,
    Low,
    Moderate,
    High,
    Expert,
}

public enum Reversibility
{
    FullyReversible,
    ReversibleViaQuarantine,
    ReversibleViaRestorePoint,
    Irreversible,
}

/// <summary>Bir eylemin etki alanı; yetkilendirme ve yürütme bağlamını belirler (ADR-0011).</summary>
public enum ActionScope
{
    /// <summary>Yalnızca çağıran kullanıcının verisi. Çağıranı taklit ederek yürütülür.</summary>
    CurrentUser,

    /// <summary>Makine geneli. Çağıranın Administrators üyesi olmasını gerektirir.</summary>
    Machine,
}

public enum ActionCategory
{
    Cleaning,
    Registry,
    Optimization,
    Privacy,
    Security,
    Updates,
    Monitoring,
    Toolbox,
}
