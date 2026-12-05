using Binder.Core.Settings;

namespace Binder.Core.Tests;

public class SettingsLocationTests
{
    [Fact]
    public void Settings_LiveIn_AppData_Fezcode_Binder_LikeEveryFezcodeApp() =>
        Assert.Equal(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "fezcode", "Binder"),
            BinderSettings.AppFolder);
}
