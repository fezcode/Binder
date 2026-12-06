using Binder.Core.Shell;
using Microsoft.Win32;

namespace Binder.Core.Tests.Shell;

public class CommandLinePathTests
{
    private const string Bin = @"C:\Apps\Binder\bin";

    [Fact]
    public void Add_AppendsOnce_KeepingWhatWasThere()
    {
        string value = CommandLinePath.Add(@"C:\Tools;%USERPROFILE%\go\bin", Bin);
        Assert.Equal(@"C:\Tools;%USERPROFILE%\go\bin;" + Bin, value);
        Assert.Equal(value, CommandLinePath.Add(value, Bin));
    }

    [Fact]
    public void Add_ToEmptyOrTrailingSemicolon_HasNoEmptyEntries()
    {
        Assert.Equal(Bin, CommandLinePath.Add("", Bin));
        Assert.Equal(@"C:\Tools;" + Bin, CommandLinePath.Add(@"C:\Tools;", Bin));
    }

    [Fact]
    public void Contains_IgnoresCase_TrailingSlash_AndQuotes()
    {
        Assert.True(CommandLinePath.Contains(@"C:\Tools;c:\apps\binder\BIN\", Bin));
        Assert.True(CommandLinePath.Contains("\"" + Bin + "\";" + @"C:\Tools", Bin));
        Assert.False(CommandLinePath.Contains(@"C:\Apps\Binder", Bin));
    }

    [Fact]
    public void Remove_TakesOutEveryCopy_AndNothingElse()
    {
        string value = CommandLinePath.Remove($@"{Bin};C:\Tools;{Bin}\;C:\Apps\Binder\bin2", Bin);
        Assert.Equal(@"C:\Tools;C:\Apps\Binder\bin2", value);
    }

    [Fact]
    public void UserPath_AddAndRemove_KeepTheExpandableKind_AndOtherEntries()
    {
        const string key = @"Software\BinderTests\Environment";
        try
        {
            using (var k = Registry.CurrentUser.CreateSubKey(key))
                k.SetValue("Path", @"%USERPROFILE%\go\bin;C:\Tools", RegistryValueKind.ExpandString);
            var path = new CommandLinePath(Bin, key, broadcast: false);

            Assert.False(path.IsOn);
            path.Add();
            Assert.True(path.IsOn);
            using (var k = Registry.CurrentUser.OpenSubKey(key)!)
            {
                Assert.Equal(RegistryValueKind.ExpandString, k.GetValueKind("Path"));
                Assert.Equal(@"%USERPROFILE%\go\bin;C:\Tools;" + Bin,
                    k.GetValue("Path", null, RegistryValueOptions.DoNotExpandEnvironmentNames));
            }
            path.Remove();
            Assert.False(path.IsOn);
            using (var k = Registry.CurrentUser.OpenSubKey(key)!)
                Assert.Equal(@"%USERPROFILE%\go\bin;C:\Tools", k.GetValue("Path", null, RegistryValueOptions.DoNotExpandEnvironmentNames));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(@"Software\BinderTests\Environment", throwOnMissingSubKey: false); }
    }

    [Fact]
    public void UserPath_MissingValue_IsCreatedExpandable()
    {
        const string key = @"Software\BinderTests\EnvironmentEmpty";
        try
        {
            Registry.CurrentUser.CreateSubKey(key).Dispose();
            var path = new CommandLinePath(Bin, key, broadcast: false);
            path.Add();
            using var k = Registry.CurrentUser.OpenSubKey(key)!;
            Assert.Equal(RegistryValueKind.ExpandString, k.GetValueKind("Path"));
            Assert.Equal(Bin, k.GetValue("Path"));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false); }
    }
}
