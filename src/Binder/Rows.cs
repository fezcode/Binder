using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Binder.Core.Formatting;
using Binder.Core.Model;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI.Text;

namespace Binder;

/// <summary>Shared column widths for the header and every row.</summary>
public sealed partial class ColumnLayout : INotifyPropertyChanged
{
    private readonly double[] widths = [330, 190, 100, 160];
    public event PropertyChangedEventHandler? PropertyChanged;

    public GridLength NameWidth => new(widths[0]);
    public GridLength DateWidth => new(widths[1]);
    public GridLength SizeWidth => new(widths[2]);
    public double Name => widths[0];

    public double this[int i] => widths[i];
    public double[] ToArray() => (double[])widths.Clone();

    public void Set(int i, double value)
    {
        widths[i] = Math.Clamp(value, 60, 1600);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(i switch { 0 => nameof(NameWidth), 1 => nameof(DateWidth), _ => nameof(SizeWidth) }));
    }
}

/// <summary>One visible row of the file list.</summary>
public sealed partial class RowVm : INotifyPropertyChanged
{
    private static readonly CultureInfo Culture = CultureInfo.CurrentCulture;
    private TreeRow row;
    private ImageSource? icon;
    private string displayName = "";
    private double truncatedFor = -1;

    public RowVm(TreeRow row)
    {
        this.row = row;
        displayName = BaseName;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public TreeRow Row => row;
    public string Key => row.Key;
    public FileEntry Entry => row.Entry;
    public bool IsNote => row.Note != RowNote.None;
    public bool IconRequested { get; set; }

    public Thickness Indent => new(row.Depth * 20, 0, 0, 0);
    public double ChevronOpacity => row.Entry.IsFolder && !IsNote ? 1 : 0;
    public double ChevronAngle => row.IsExpanded ? 90 : 0;
    public double IconOpacity => IsNote ? 0 : 1;
    public FontStyle NameStyle => IsNote ? FontStyle.Italic : FontStyle.Normal;
    public double TextOpacity => IsNote ? 0.55 : 1;

    public string BaseName => row.Note switch
    {
        RowNote.Loading => "Loading…",
        RowNote.AccessDenied => "You don't have permission to see this folder.",
        RowNote.Empty => "Empty folder",
        RowNote.Error => "Couldn't read this folder.",
        _ => row.Entry.Name,
    };

    public string DisplayName { get => displayName; private set => Set(ref displayName, value); }
    public string DateText => IsNote ? "" : DateFormatter.Modified(row.Entry.Modified, DateTime.Now, Culture);
    public string SizeText => IsNote ? "" : SizeFormatter.Item(row.Entry.Size, row.Entry.IsFolder, Culture);
    public string KindText => IsNote ? "" : row.Entry.Kind;

    public ImageSource? Icon { get => icon; set => Set(ref icon, value); }

    /// <summary>Middle-truncates the name to fit <paramref name="width"/> DIPs.</summary>
    public void FitName(double width, Func<string, double> measure)
    {
        if (Math.Abs(width - truncatedFor) < 0.5) return;
        truncatedFor = width;
        DisplayName = IsNote ? BaseName : NameTruncator.MiddleTruncate(BaseName, width, measure);
    }

    /// <summary>Takes the new row's data; raises change notifications only for what changed.</summary>
    public void Update(TreeRow next)
    {
        if (next == row) return;
        var before = row;
        row = next;
        if (before.Entry.Name != next.Entry.Name || before.Note != next.Note) { truncatedFor = -1; DisplayName = BaseName; }
        if (before.Depth != next.Depth) Raise(nameof(Indent));
        if (before.IsExpanded != next.IsExpanded) Raise(nameof(ChevronAngle));
        if (before.Entry.IsFolder != next.Entry.IsFolder || before.Note != next.Note)
        {
            Raise(nameof(ChevronOpacity)); Raise(nameof(IconOpacity)); Raise(nameof(NameStyle)); Raise(nameof(TextOpacity));
        }
        if (before.Entry.Modified != next.Entry.Modified) Raise(nameof(DateText));
        if (before.Entry.Size != next.Entry.Size) Raise(nameof(SizeText));
        if (before.Entry.Kind != next.Entry.Kind) Raise(nameof(KindText));
    }

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Raise(name!);
    }

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
