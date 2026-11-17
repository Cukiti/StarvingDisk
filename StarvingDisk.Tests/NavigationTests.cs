using System.Globalization;
using System.Windows.Data;
using StarvingDisk.Converters;
using Xunit;

namespace StarvingDisk.Tests;

public sealed class NavigationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RadioNavigationDoesNotThrowOrOverwriteActiveSectionOnReverseBinding(bool selected)
    {
        var converter = new EqualityToBoolConverter();
        Assert.Same(Binding.DoNothing, converter.ConvertBack(selected, typeof(string), "Projects", CultureInfo.InvariantCulture));
        Assert.True((bool)converter.Convert("Projects", typeof(bool), "Projects", CultureInfo.InvariantCulture));
        Assert.False((bool)converter.Convert("AutoClean", typeof(bool), "Projects", CultureInfo.InvariantCulture));
    }
}
