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

/// <summary>
/// Shared column widths and visibility for the List header and every row. Index 0 is Name; index
/// 1 + (int)<see cref="ListColumn"/> is each optional column. Hidden columns get zero width.
/// </summary>
public sealed partial class ColumnLayout : INotifyPropertyChanged
{
    private readonly double[] widths = [330, 190, 190, 100, 160, 90, 120, 90, 160, 190, 80, 260, 90, 200, 150];
    private HashSet<ListColumn> shown = [.. ListColumns.Default];
    public event PropertyChangedEventHandler? PropertyChanged;

    public GridLength NameWidth => new(widths[0]);
    public GridLength ModifiedWidth => Width(ListColumn.Modified);
    public GridLength CreatedWidth => Width(ListColumn.Created);
    public GridLength SizeWidth => Width(ListColumn.Size);
    public GridLength KindWidth => Width(ListColumn.Kind);
    public GridLength TagsWidth => Width(ListColumn.Tags);
    public GridLength DimensionsWidth => Width(ListColumn.Dimensions);
    public GridLength DurationWidth => Width(ListColumn.Duration);
    public GridLength AuthorsWidth => Width(ListColumn.Authors);
    public GridLength AccessedWidth => Width(ListColumn.Accessed);
    public GridLength ExtensionWidth => Width(ListColumn.Extension);
    public GridLength WhereWidth => Width(ListColumn.Where);
    public GridLength AttributesWidth => Width(ListColumn.Attributes);
    public GridLength CommentsWidth => Width(ListColumn.Comments);
    public GridLength OwnerWidth => Width(ListColumn.Owner);
    public Visibility AccessedVisibility => Shown(ListColumn.Accessed);
    public Visibility ExtensionVisibility => Shown(ListColumn.Extension);
    public Visibility WhereVisibility => Shown(ListColumn.Where);
    public Visibility AttributesVisibility => Shown(ListColumn.Attributes);
    public Visibility CommentsVisibility => Shown(ListColumn.Comments);
    public Visibility OwnerVisibility => Shown(ListColumn.Owner);
    public bool NeedsOwner => shown.Contains(ListColumn.Owner);
    public Visibility DimensionsVisibility => Shown(ListColumn.Dimensions);
    public Visibility DurationVisibility => Shown(ListColumn.Duration);
    public Visibility AuthorsVisibility => Shown(ListColumn.Authors);
    /// <summary>Any of the columns read from the item's properties is shown.</summary>
    public bool NeedsMedia => shown.Contains(ListColumn.Dimensions) || shown.Contains(ListColumn.Duration) || shown.Contains(ListColumn.Authors) || shown.Contains(ListColumn.Comments);
    public Visibility ModifiedVisibility => Shown(ListColumn.Modified);
    public Visibility CreatedVisibility => Shown(ListColumn.Created);
    public Visibility SizeVisibility => Shown(ListColumn.Size);
    public Visibility KindVisibility => Shown(ListColumn.Kind);
    public Visibility TagsVisibility => Shown(ListColumn.Tags);
    public double Name => widths[0];

    private double viewport;
    /// <summary>Row and header width: every shown column, or the visible width when that is wider.</summary>
    public double RowWidth => Math.Max(viewport, widths[0] + ListColumns.All.Where(shown.Contains).Sum(c => widths[1 + (int)c]));

    /// <summary>The list's visible width (minus row margins).</summary>
    public void SetViewport(double width)
    {
        if (Math.Abs(width - viewport) < 0.5) return;
        viewport = width;
        Raise(nameof(RowWidth));
    }

    private GridLength Width(ListColumn c) => new(shown.Contains(c) ? widths[1 + (int)c] : 0);
    private Visibility Shown(ListColumn c) => shown.Contains(c) ? Visibility.Visible : Visibility.Collapsed;

    public double this[int i] => widths[i];
    public double[] ToArray() => (double[])widths.Clone();

    public void Set(int i, double value)
    {
        widths[i] = Math.Clamp(value, 60, 1600);
        Raise(i == 0 ? nameof(NameWidth) : ((ListColumn)(i - 1)).ToString() + "Width");
        Raise(nameof(RowWidth));
    }

    public void SetShown(IEnumerable<ListColumn> columns)
    {
        shown = [.. columns];
        foreach (var c in ListColumns.All) { Raise(c + "Width"); Raise(c + "Visibility"); }
        Raise(nameof(RowWidth));
    }

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>Icons view tile sizes, from the icon size slider (shared by every tile).</summary>
public sealed partial class TileLayout : INotifyPropertyChanged
{
    private double image = 64;
    public event PropertyChangedEventHandler? PropertyChanged;

    public double ImageSize => image;
    public double BoxSize => image + 16;
    public double TileWidth => Math.Max(108, BoxSize + 32);
    /// <summary>Box, the two-line name and the gaps.</summary>
    public double TileHeight => BoxSize + 4 + 34 + 8;

    public void Set(double size)
    {
        if (Math.Abs(size - image) < 0.5) return;
        image = size;
        foreach (var name in new[] { nameof(ImageSize), nameof(BoxSize), nameof(TileWidth), nameof(TileHeight) })
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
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
    public FontStyle NameStyle => IsNote && row.Note != RowNote.Group ? FontStyle.Italic : FontStyle.Normal;
    public double TextOpacity => row.Note == RowNote.Group ? 0.7 : IsNote ? 0.55 : 1;

    public string BaseName => row.Note switch
    {
        RowNote.Loading => "Loading…",
        RowNote.AccessDenied => "You don't have permission to see this folder.",
        RowNote.Empty => "Empty folder",
        RowNote.Error => "Couldn't read this folder.",
        RowNote.Group => row.Entry.Name,
        _ => ShortName,
    };

    /// <summary>App-wide "Show File Extensions" (set by the window before rows are rebuilt).</summary>
    public static bool ShowExtensions { get; set; } = true;

    /// <summary>The name as shown in every view: without the file extension when extensions are hidden.</summary>
    public string ShortName => DisplayNames.Display(row.Entry.Name, row.Entry.IsFolder, ShowExtensions);

    public string DisplayName { get => displayName; private set => Set(ref displayName, value); }
    public string DateText => IsNote ? "" : DateFormatter.Modified(row.Entry.Modified, DateTime.Now, Culture);
    public string CreatedText => IsNote || row.Entry.Created is not { } c ? "" : DateFormatter.Modified(c, DateTime.Now, Culture);
    public string AccessedText => IsNote || row.Entry.Accessed is not { } a ? "" : DateFormatter.Modified(a, DateTime.Now, Culture);
    public string ExtensionText => IsNote || row.Entry.IsFolder ? "" : Path.GetExtension(row.Entry.Name).TrimStart('.').ToUpperInvariant();
    public string WhereText => IsNote ? "" : Path.GetDirectoryName(row.Entry.Path.TrimEnd('\\')) ?? "";
    public string AttributesText => IsNote ? "" : AttributeText.Short(row.Entry.Attributes);
    public string SizeText => IsNote ? ""
        : row.Entry.IsFolder && folderSize is { } total ? SizeFormatter.Item(total, false, Culture)
        : SizeFormatter.Item(row.Entry.Size, row.Entry.IsFolder, Culture);

    private long? folderSize;
    /// <summary>Calculate All Sizes: a folder's total, once worked out (null shows "--").</summary>
    public long? FolderSize
    {
        get => folderSize;
        set { if (folderSize != value) { folderSize = value; Raise(nameof(SizeText)); } }
    }
    public bool FolderSizeRequested { get; set; }

    private string dimensionsText = "", durationText = "", authorsText = "", commentText = "", ownerText = "";
    public string CommentText { get => commentText; private set => Set(ref commentText, value); }
    public string OwnerText { get => ownerText; set => Set(ref ownerText, value); }
    public bool OwnerRequested { get; set; }
    public string DimensionsText { get => dimensionsText; private set => Set(ref dimensionsText, value); }
    public string DurationText { get => durationText; private set => Set(ref durationText, value); }
    public string AuthorsText { get => authorsText; private set => Set(ref authorsText, value); }
    public bool MediaRequested { get; set; }

    private Binder.Core.Polish.CloudState cloud;
    /// <summary>OneDrive state shown after the name (Explorer's Status column).</summary>
    public Binder.Core.Polish.CloudState Cloud
    {
        get => cloud;
        set { if (cloud != value) { cloud = value; Raise(nameof(CloudGlyph)); Raise(nameof(CloudVisibility)); Raise(nameof(CloudBrush)); Raise(nameof(CloudTip)); } }
    }
    public bool CloudRequested { get; set; }
    public string CloudGlyph => cloud switch
    {
        Binder.Core.Polish.CloudState.OnlineOnly => "",      // cloud
        Binder.Core.Polish.CloudState.AlwaysOnDevice => "",  // filled check
        _ => "",                                               // check
    };
    public Visibility CloudVisibility => cloud == Binder.Core.Polish.CloudState.None ? Visibility.Collapsed : Visibility.Visible;
    public Brush CloudBrush => cloud == Binder.Core.Polish.CloudState.OnlineOnly
        ? (Brush)Application.Current.Resources["SecondaryText"]
        : (Brush)Application.Current.Resources["CloudSynced"];
    public string CloudTip => cloud switch
    {
        Binder.Core.Polish.CloudState.OnlineOnly => "Available when online",
        Binder.Core.Polish.CloudState.AlwaysOnDevice => "Always available on this device",
        Binder.Core.Polish.CloudState.OnDevice => "Available on this device",
        _ => "",
    };

    /// <summary>Dimensions, length and authors from the item's properties (read off the UI thread).</summary>
    public void SetMedia(string? dimensions, TimeSpan? duration, string? authors, string? comment = null)
    {
        CommentText = comment ?? "";
        DimensionsText = dimensions ?? "";
        DurationText = duration is { } t ? (t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss")) : "";
        AuthorsText = authors ?? "";
    }
    /// <summary>The kind, or the entry's context when it has one ("Deleted from …", "In …" for search hits).</summary>
    public string KindText => IsNote ? "" : row.Entry.Detail ?? row.Entry.Kind;

    public ImageSource? Icon { get => icon; set => Set(ref icon, value); }

    private ImageSource? largeIcon;
    /// <summary>Thumbnail or large icon for the Icons and Gallery views (loaded on demand).</summary>
    public ImageSource? LargeIcon { get => largeIcon; set => Set(ref largeIcon, value); }
    public bool LargeIconRequested { get; set; }

    /// <summary>Set when the row leaves the list (another folder, a refresh that rebuilt it): queued thumbnail work for it
    /// is skipped. Read from shell worker threads.</summary>
    public volatile bool Discarded;

    private IReadOnlyList<Brush> tagBrushes = [];
    /// <summary>Colour dots for the item's tags (read lazily).</summary>
    public IReadOnlyList<Brush> TagBrushes { get => tagBrushes; set => Set(ref tagBrushes, value); }

    /// <summary>The item's tags as last read or written (so menus never read files on the UI thread).</summary>
    public IReadOnlyList<Binder.Core.Polish.TagColor> TagList { get; set; } = [];
    public bool TagsRequested { get; set; }

    /// <summary>The icon box in the Icons view and the Gallery strip: grey when selected (coloured icons stay clear on it,
    /// as in Finder), lighter grey on hover.</summary>
    public Brush TileBackground => (Brush)Application.Current.Resources[
        isSelected ? "TileSelected" : isHovered ? "RowHover" : "TransparentBrush"];

    /// <summary>The Gallery strip's selected thumbnail is also outlined with the accent (it has no name below it).</summary>
    public Brush TileOutline => (Brush)Application.Current.Resources[isSelected ? "AccentBrush" : "TransparentBrush"];

    /// <summary>A tile's name sits on the window background: the accent pill and its text colour only when selected,
    /// so the name stays readable with every accent and theme.</summary>
    public Brush NameBackground => (Brush)Application.Current.Resources[isSelected ? "AccentBrush" : "TransparentBrush"];
    public Brush NameBrush => (Brush)Application.Current.Resources[isSelected ? "SelectedText" : "PrimaryText"];

    private bool isRenaming, isCut;

    /// <summary>The name cell shows an edit box while true.</summary>
    public bool IsRenaming
    {
        get => isRenaming;
        set { if (isRenaming != value) { isRenaming = value; Raise(nameof(NameVisibility)); Raise(nameof(RenameVisibility)); } }
    }

    public Visibility NameVisibility => isRenaming ? Visibility.Collapsed : Visibility.Visible;
    public Visibility RenameVisibility => isRenaming ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Cut to the clipboard: shown dimmed until pasted (Explorer behaviour).</summary>
    public bool IsCut
    {
        get => isCut;
        set { if (isCut != value) { isCut = value; Raise(nameof(RowOpacity)); } }
    }

    public double RowOpacity => isCut ? 0.5 : 1;

    private bool isDropTarget;
    /// <summary>A folder row being dragged over: outlined with the accent.</summary>
    public bool IsDropTarget
    {
        get => isDropTarget;
        set { if (isDropTarget != value) { isDropTarget = value; Raise(nameof(DropOutline)); } }
    }

    public Brush DropOutline => (Brush)Application.Current.Resources[isDropTarget ? "AccentBrush" : "TransparentBrush"];

    private bool isSelected, isHovered, isBand;

    /// <summary>Selected rows show their detail columns in white on the accent pill; others in grey.</summary>
    public bool IsSelected
    {
        get => isSelected;
        set { if (isSelected != value) { isSelected = value; Raise(nameof(DetailBrush)); Raise(nameof(RowBackground)); Raise(nameof(TileBackground)); Raise(nameof(TileOutline)); Raise(nameof(NameBackground)); Raise(nameof(NameBrush)); } }
    }

    public bool IsHovered
    {
        get => isHovered;
        set { if (isHovered != value) { isHovered = value; Raise(nameof(RowBackground)); Raise(nameof(TileBackground)); } }
    }

    /// <summary>Odd rows get the alternating band.</summary>
    public bool IsBand
    {
        get => isBand;
        set { if (isBand != value) { isBand = value; Raise(nameof(RowBackground)); } }
    }

    public Brush DetailBrush => (Brush)Application.Current.Resources[isSelected ? "SelectedText" : "DetailText"];

    /// <summary>The row's rounded pill: accent when selected, then hover, then the alternating band.</summary>
    public Brush RowBackground => (Brush)Application.Current.Resources[
        isSelected ? "AccentBrush" : isHovered ? "RowHover" : isBand ? "RowBand" : "TransparentBrush"];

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
        if (before.Entry.Created != next.Entry.Created) Raise(nameof(CreatedText));
        if (before.Entry.Accessed != next.Entry.Accessed) Raise(nameof(AccessedText));
        if (before.Entry.Attributes != next.Entry.Attributes) Raise(nameof(AttributesText));
        if (before.Entry.Size != next.Entry.Size) Raise(nameof(SizeText));
        if (before.Entry.Kind != next.Entry.Kind) Raise(nameof(KindText));
    }

    /// <summary>What screen readers announce for the row (a list item's name comes from ToString).</summary>
    public override string ToString() => IsNote ? BaseName : $"{row.Entry.Name}, {KindText}";

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Raise(name!);
    }

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
