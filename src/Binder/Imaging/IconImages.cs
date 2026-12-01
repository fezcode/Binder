using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Binder.Core.Shell;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Binder.Imaging;

/// <summary>Turns shell icon bitmaps into XAML images. UI thread only; one bitmap per distinct icon.</summary>
internal static class IconImages
{
    private static readonly ConditionalWeakTable<IconImage, ImageSource> cache = [];

    public static ImageSource ToImageSource(IconImage icon)
    {
        if (cache.TryGetValue(icon, out var existing)) return existing;
        var bmp = new WriteableBitmap(icon.Width, icon.Height);
        using (var s = bmp.PixelBuffer.AsStream()) s.Write(icon.Bgra, 0, icon.Bgra.Length);
        bmp.Invalidate();
        cache.AddOrUpdate(icon, bmp);
        return bmp;
    }
}
