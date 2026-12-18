using Binder.Core.Model;
using Binder.Core.Remote;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace Binder;

/// <summary>Dragging server files out of Binder (to Explorer, the desktop, other apps).</summary>
public sealed partial class MainWindow
{
    private void OfferServerFiles(DataPackage data, IReadOnlyList<FileEntry> files)
    {
        var offer = files.Where(f => RemoteNames.WindowsProblem(f.Name) is null).ToList();
        if (offer.Count == 0 || !RemoteGate.On) return;
        data.SetDataProvider(StandardDataFormats.StorageItems, async request =>
        {
            var deferral = request.GetDeferral();
            try
            {
                var items = new List<IStorageItem>();
                foreach (var f in offer)
                {
                    if (RemoteLocation.Parse(f.Path) is not { } where) continue;
                    items.Add(await StorageFile.CreateStreamedFileAsync(where.Name, stream => _ = StreamServerFileAsync(where, stream), null));
                }
                if (items.Count > 0) request.SetData(items);
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ArgumentException or InvalidOperationException) { App.Log("drag out", ex); }
            finally { deferral.Complete(); }
        });
    }

    /// <summary>Fills a streamed file from the server when the drop target reads it; a failure fails the target's copy.</summary>
    private static async Task StreamServerFileAsync(RemoteLocation where, StreamedFileDataRequest stream)
    {
        try
        {
            using var hold = RemoteGate.Hold(where);
            var fs = await RemoteGate.OpenAsync(where, default);
            await using (var source = await fs.OpenReadAsync(where.Path, default))
            await using (var target = stream.AsStreamForWrite())
                await source.CopyToAsync(target, 256 * 1024);
            stream.Dispose();
        }
        catch (Exception e)
        {
            if (e is not (RemoteException or IOException or OperationCanceledException)) App.Log("drag out stream", e); // network trouble isn't a crash
            try { stream.FailAndClose(StreamedFileFailureMode.Failed); } catch (Exception) { /* the target gave up already */ }
        }
    }
}
