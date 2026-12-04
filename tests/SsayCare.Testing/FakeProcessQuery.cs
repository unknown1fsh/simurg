using SsayCare.Core.Ports;

namespace SsayCare.Testing;

public sealed class FakeProcessQuery : IProcessQuery
{
    public HashSet<string> Running { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> ExecutablePaths { get; } = [];

    public bool IsRunning(string imageName) => Running.Contains(imageName);

    public IReadOnlyList<string> GetExecutablePaths() => ExecutablePaths;
}
