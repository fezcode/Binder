using Binder.Core.Sidebar;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace Binder;

/// <summary>Drag favorites and pins up and down their section to reorder them.</summary>
public sealed partial class MainWindow
{
    private const string SidebarReorderFormat = "binder.sidebar.reorder";

    private static bool IsSidebarReorder(DragEventArgs e) => e.DataView.Properties.ContainsKey(SidebarReorderFormat);

    private void MakeReorderable(Button button, SidebarItem item, string section)
    {
        button.CanDrag = true;
        button.DragStarting += (_, args) =>
        {
            args.Data.Properties[SidebarReorderFormat] = section + "|" + item.Path;
            args.Data.RequestedOperation = DataPackageOperation.Move;
            args.AllowedOperations = DataPackageOperation.Move;
        };
        button.DragOver += (_, e) =>
        {
            if (Dragged(e) is not { } drag || drag.Section != section) return;
            e.AcceptedOperation = DataPackageOperation.Move;
            e.DragUIOverride.Caption = "Move here";
            e.DragUIOverride.IsCaptionVisible = true;
            e.Handled = true;
        };
        button.Drop += (_, e) =>
        {
            if (Dragged(e) is not { } drag || drag.Section != section) return;
            e.Handled = true;
            bool pinned = section == "Pinned";
            var list = pinned ? settings.Pinned.ToList() : CurrentFavorites();
            int from = IndexOf(list, drag.Path), to = IndexOf(list, item.Path);
            if (from < 0 || to < 0 || from == to) return;
            string moving = list[from];
            list.RemoveAt(from);
            list.Insert(to, moving); // takes the place of the entry it was dropped on
            if (pinned) SetPinned(list); else SetFavorites(list);
        };
    }

    private static (string Section, string Path)? Dragged(DragEventArgs e)
    {
        if (!e.DataView.Properties.TryGetValue(SidebarReorderFormat, out var value) || value is not string s) return null;
        int bar = s.IndexOf('|');
        return bar < 0 ? null : (s[..bar], s[(bar + 1)..]);
    }
}
