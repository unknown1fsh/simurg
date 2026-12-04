using SsayCare.Core.Actions;
using SsayCare.Core.Primitives;

namespace SsayCare.Modules.Security.Tests;

public sealed class SecurityModuleTests
{
    [Fact]
    public void Reports_have_unique_valid_ids_in_the_security_category()
    {
        ActionId.IsValid(SecurityModule.Status).Should().BeTrue();
        SecurityModule.Reports.Should().OnlyHaveUniqueItems(static r => r.Descriptor.Id)
            .And.OnlyContain(static r => r.Descriptor.Category == ActionCategory.Security);
    }
}
