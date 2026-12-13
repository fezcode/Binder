using Binder.Core.Polish;
using Microsoft.Win32;

namespace Binder.Core.Tests.Polish;

/// <summary>Never sets the real wallpaper or the real Desktop key: only the refusals and a throwaway registry key.</summary>
public sealed class WallpaperTests : IDisposable
{
    private readonly string root = @"Software\BinderTests\" + Guid.NewGuid().ToString("N");

    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(root, throwOnMissingSubKey: false);

    [Theory]
    [InlineData(@"C:\p\a.jpg", true)]
    [InlineData(@"C:\p\a.JPEG", true)]
    [InlineData(@"C:\p\a.png", true)]
    [InlineData(@"C:\p\a.bmp", true)]
    [InlineData(@"C:\p\a.txt", false)]
    [InlineData(@"C:\p\a.mp4", false)]
    [InlineData(@"C:\p\folder", false)]
    public void CanSet_GoesByThePictureKind(string path, bool expected) => Assert.Equal(expected, Wallpaper.CanSet(path));

    [Fact]
    public void Set_RefusesWhatIsNotAPictureOrIsGone()
    {
        Assert.Equal("Windows can't use this kind of picture as a wallpaper.", Wallpaper.Set(@"C:\Windows\notepad.exe"));
        Assert.Equal("It no longer exists.", Wallpaper.Set(@"Q:\nowhere\missing.jpg"));
    }

    [Fact]
    public void KeepFullQuality_AsksWindowsNotToRecompress()
    {
        Wallpaper.KeepFullQuality(root + @"\Desktop");
        using var key = Registry.CurrentUser.OpenSubKey(root + @"\Desktop")!;
        Assert.Equal(100, key.GetValue("JPEGImportQuality"));
        Assert.Equal(RegistryValueKind.DWord, key.GetValueKind("JPEGImportQuality"));
    }
}
