using System.IO;
using StarvingDisk.Models;
using StarvingDisk.Services;
using StarvingDisk.ViewModels;
using Xunit;

namespace StarvingDisk.Tests;

public sealed class AppearanceTests
{
    [Theory]
    [InlineData(AppTheme.System, true, AppTheme.Light)]
    [InlineData(AppTheme.System, false, AppTheme.Dark)]
    [InlineData(AppTheme.Dark, true, AppTheme.Dark)]
    [InlineData(AppTheme.Light, false, AppTheme.Light)]
    [InlineData((AppTheme)999, true, AppTheme.Light)]
    public void SystemFollowsWindowsWhileExplicitPreferencesStayFixed(AppTheme preference, bool systemIsLight, AppTheme expected)
        => Assert.Equal(expected, ThemeService.Resolve(preference, systemIsLight));

    [Fact]
    public void OldSettingsDefaultToSystemThemeWithAnimations()
    {
        var path = Path.Combine(Path.GetTempPath(), $"starving-appearance-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{\"rules\":[],\"protectRecentDays\":14}");
            var settings = new SettingsStore(path).Load();
            Assert.Equal(AppTheme.System, settings.Theme);
            Assert.True(settings.AnimationsEnabled);
            Assert.Equal(14, settings.ProtectRecentDays);
        }
        finally { File.Delete(path); File.Delete(path + ".bak"); File.Delete(path + ".lock"); }
    }

    [Fact]
    public void AppearancePersistsWithoutChangingFileProtections()
    {
        var path = Path.Combine(Path.GetTempPath(), $"starving-appearance-{Guid.NewGuid():N}.json");
        try
        {
            var store = new SettingsStore(path);
            store.Save(new AppSettings { ProtectRecentDays = 17, WhitelistPatterns = ["*.important"] });
            var settings = new SettingsViewModel(store) { Theme = AppTheme.Light, AnimationsEnabled = false };
            settings.SelectThemeCommand.Execute("Dark");
            Assert.Equal(AppTheme.Dark, store.LoadForAction().Theme);
            settings.SelectThemeCommand.Execute("Purple");
            Assert.Equal(AppTheme.Dark, settings.Theme);
            settings.SelectThemeCommand.Execute("Light");
            settings.PersistSettings();
            var saved = store.LoadForAction();
            Assert.Equal(AppTheme.Light, saved.Theme);
            Assert.False(saved.AnimationsEnabled);
            Assert.Equal(17, saved.ProtectRecentDays);
            Assert.Equal(["*.important"], saved.WhitelistPatterns);
            Assert.Equal(3, settings.ThemeOptions.Count);
        }
        finally { File.Delete(path); File.Delete(path + ".bak"); File.Delete(path + ".lock"); }
    }
}
