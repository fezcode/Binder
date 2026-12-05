using Binder.Core.Places;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;

namespace Binder;

/// <summary>Back/forward history menus and the path bar's folder lists.</summary>
public sealed partial class MainWindow
{
    /// <summary>Right-click Back or Forward: the places it would visit, nearest first.</summary>
    private void HistoryRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        e.Handled = true;
        bool back = ReferenceEquals(sender, BackButton);
        var places = back ? history.BackList : history.ForwardList;
        if (places.Count == 0) return;
        var menu = NewMenu();
        for (int i = 0; i < Math.Min(places.Count, 20); i++)
        {
            int steps = back ? -(i + 1) : i + 1;
            string place = places[i];
            var item = Item(Location.Title(place), null, () => NavigateTo(history.Jump(steps), addToHistory: false));
            ToolTipService.SetToolTip(item, place);
            menu.Items.Add(item);
        }
        menu.ShowAt((FrameworkElement)sender, new FlyoutShowOptions { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft });
    }

    /// <summary>The folders inside <paramref name="folder"/>, read off the UI thread, as a menu under the arrow.</summary>
    private async Task ShowSubfolderMenuAsync(FrameworkElement anchor, string folder)
    {
        bool hidden = settings.ShowHidden;
        var subfolders = await Task.Run(() =>
        {
            try
            {
                var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = hidden ? FileAttributes.System : FileAttributes.Hidden | FileAttributes.System };
                return Directory.EnumerateDirectories(folder, "*", options).Take(500)
                    .OrderBy(d => Path.GetFileName(d), Comparer<string>.Create(StrCmpLogicalW)).ToList();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
        });
        var menu = NewMenu();
        if (subfolders.Count == 0) menu.Items.Add(new MenuFlyoutItem { Text = "No folders", IsEnabled = false });
        foreach (var sub in subfolders)
        {
            string target = sub;
            menu.Items.Add(Item(Path.GetFileName(sub), "", () => NavigateTo(target)));
        }
        menu.ShowAt(anchor, new FlyoutShowOptions { Placement = FlyoutPlacementMode.TopEdgeAlignedLeft });
    }

    [System.Runtime.InteropServices.DllImport("shlwapi.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int StrCmpLogicalW(string a, string b);
}
