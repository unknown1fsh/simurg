using SsayCare.Core.Ports;

namespace SsayCare.Testing;

public sealed class FakeClock(DateTimeOffset start) : IClock
{
    public FakeClock()
        : this(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero))
    {
    }

    public DateTimeOffset UtcNow { get; private set; } = start;

    public void Advance(TimeSpan by) => UtcNow += by;
}
