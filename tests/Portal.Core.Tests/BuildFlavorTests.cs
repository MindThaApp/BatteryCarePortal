using Portal.Core;
using Xunit;

namespace Portal.Core.Tests;

public sealed class BuildFlavorTests
{
    [Fact]
    public void BuildFlavor_matches_compile_time_flag()
    {
#if PERSONAL_BUILD
        Assert.True(BuildFlavor.IsPersonalBuild);
        Assert.Equal("personal", BuildFlavor.Channel);
#else
        Assert.False(BuildFlavor.IsPersonalBuild);
        Assert.Equal("store", BuildFlavor.Channel);
#endif
    }
}
