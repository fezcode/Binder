using System.Runtime.InteropServices;
using Binder.Core.Places;
using Microsoft.UI.Xaml;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using WinRT;

namespace Binder;

/// <summary>Share: the Windows share sheet for the selected files.</summary>
public sealed partial class MainWindow
{
    private DataTransferManager? shareManager;
    private List<string> sharePaths = [];

    [ComImport, Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDataTransferManagerInterop
    {
        nint GetForWindow(nint appWindow, in Guid riid);
        void ShowShareUIForWindow(nint appWindow);
    }

    private static readonly Guid DataTransferManagerId = new("a5caee9b-8708-49d1-8d36-67d25a8da00c");

    private void ShareButtonClick(object sender, RoutedEventArgs e) => ShareSelection();

    private void ShareSelection()
    {
        var files = rows.Where(r => r.IsSelected && !r.IsNote && !r.Entry.IsFolder && Location.KindOf(r.Entry.Path) is not LocationKind.Zip and not LocationKind.Recycle)
            .Select(r => r.Entry.Path).ToList();
        if (files.Count == 0) { ShowBanner("Select files to share (folders can't be shared)."); return; }
        sharePaths = files;
        try
        {
            nint hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            var interop = DataTransferManager.As<IDataTransferManagerInterop>();
            if (shareManager is null)
            {
                nint ptr = interop.GetForWindow(hwnd, DataTransferManagerId);
                shareManager = MarshalInterface<DataTransferManager>.FromAbi(ptr);
                shareManager.DataRequested += ShareDataRequested;
            }
            interop.ShowShareUIForWindow(hwnd);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            ShowBanner("Sharing isn't available.");
        }
    }

    private async void ShareDataRequested(DataTransferManager sender, DataRequestedEventArgs args)
    {
        var deferral = args.Request.GetDeferral();
        try
        {
            var items = new List<IStorageItem>();
            foreach (var path in sharePaths)
            {
                try { items.Add(await StorageFile.GetFileFromPathAsync(path)); }
                catch (Exception e) when (e is FileNotFoundException or UnauthorizedAccessException or COMException) { }
            }
            if (items.Count == 0) { args.Request.FailWithDisplayText("These files can't be shared."); return; }
            args.Request.Data.Properties.Title = items.Count == 1 ? items[0].Name : $"{items.Count} files";
            args.Request.Data.SetStorageItems(items);
        }
        finally { deferral.Complete(); }
    }
}
