using PSysExplorer.Core.Code;
using PSysExplorer.Core.Disk;
using PSysExplorer.Core.Volumes;

namespace PSysExplorer;

/// <summary>
/// The main window: disk images and their volumes on the left, the files on the right, and a preview below them.
/// </summary>
internal sealed partial class MainForm : Form
{
    private readonly TreeView _tree = new() { Dock = DockStyle.Fill, HideSelection = false, ShowNodeToolTips = true };
    private readonly ListView _list = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, LabelEdit = true };
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
    private readonly TabPage _textPage = new(L.T("Text"));
    private readonly TabPage _codePage = new(L.T("Code"));
    private readonly TabPage _hexPage = new(L.T("Hex"));
    private readonly TabPage _mapPage = new(L.T("Block Map"));
    private readonly BlockMapView _map = new() { Dock = DockStyle.Fill };
    private readonly TextBox _text = PreviewBox();
    private readonly CodeView _code = new() { Dock = DockStyle.Fill };
    private readonly HexBox _hex = new() { Dock = DockStyle.Fill };
    private readonly SplitContainer _mainSplit = new() { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1 };
    private readonly SplitContainer _rightSplit = new() { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal };

    /// <summary>A plain label: a StatusStrip hides text that it thinks does not fit.</summary>
    private readonly Label _status = new() { Dock = DockStyle.Bottom, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false };

    private readonly ToolStripMenuItem _convertText = new(L.T("&Convert text files to and from Windows")) { Checked = true, CheckOnClick = true };

    private readonly string[] _startFiles;
    private (TreeNode VolumeNode, FileEntry File)? _previewed;

    /// <summary>
    /// Someone who is looking at the block map stays there when another file is selected.
    /// Kept here because the list first reports that nothing is selected.
    /// </summary>
    private bool _stayOnMap;
    private int _sortColumn = -1;
    private bool _sortDescending;

    /// <summary>Files dragged to other programs are put here first. Deleted when the program ends.</summary>
    private string? _dragFolder;

    public MainForm(string[] startFiles)
    {
        _startFiles = startFiles;
        Text = "PSysExplorer";
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = LogicalToDeviceUnits(new Size(1000, 680));
        StartPosition = FormStartPosition.CenterScreen;
        AllowDrop = true;

        var small = Icons(16);
        _tree.ImageList = small;
        _list.SmallImageList = small;
        _list.LargeImageList = Icons(32);
        AddColumn(L.T("Name"), 170);
        AddColumn(L.T("Type"), 120);
        AddColumn(L.T("Size"), 90, HorizontalAlignment.Right);
        AddColumn(L.T("Date"), 100);
        AddColumn(L.T("Blocks"), 100);

        _textPage.Controls.Add(_text);
        _codePage.Controls.Add(_code);
        _hexPage.Controls.Add(_hex);
        _mapPage.Controls.Add(_map);
        _rightSplit.Panel1.Controls.Add(_list);
        _rightSplit.Panel2.Controls.Add(_tabs);
        _mainSplit.Panel1.Controls.Add(_tree);
        _mainSplit.Panel2.Controls.Add(_rightSplit);
        _status.Height = LogicalToDeviceUnits(24);
        var menu = BuildMenu();
        Controls.Add(_mainSplit);
        Controls.Add(_status);
        Controls.Add(menu);
        MainMenuStrip = menu;

        var context = new ContextMenuStrip();
        context.Items.Add(L.T("&Extract..."), null, (_, _) => ExtractFiles());
        context.Items.Add(new ToolStripSeparator());
        AddEditItems(context.Items);
        context.Opening += (_, e) =>
        {
            e.Cancel = CurrentVolume == null;
            UpdateEditItems(context.Items);
        };
        _list.ContextMenuStrip = context;
        SetUpDropTargets();

        _tree.AfterSelect += (_, _) => ShowFiles();
        _list.SelectedIndexChanged += (_, _) => ShowPreview();
        _list.ItemActivate += (_, _) => OpenVolumeItem();
        _list.ColumnClick += (_, e) => SortBy(e.Column);
        _list.ItemDrag += (_, _) => DragFilesOut();
        _list.KeyDown += OnListKeyDown;
        _map.FileClicked += SelectFile;
        _hex.ModifiedChanged += (_, _) => _hexPage.Text = L.T("Hex") + (_hex.Modified ? " *" : "");
        _list.BeforeLabelEdit += (_, e) => e.CancelEdit = !CanEditCurrent;
        _list.AfterLabelEdit += OnAfterLabelEdit;
        ShowFiles();
    }

    private Volume? CurrentVolume => _tree.SelectedNode?.Tag as Volume;

    private static TextBox PreviewBox() => new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ReadOnly = true,
        WordWrap = false,
        ScrollBars = ScrollBars.Both,
        Font = new Font("Consolas", 10),
        BackColor = SystemColors.Window,
    };

    private void AddColumn(string title, int width, HorizontalAlignment align = HorizontalAlignment.Left) =>
        _list.Columns.Add(title, LogicalToDeviceUnits(width), align);

    private ImageList Icons(int size)
    {
        int pixels = LogicalToDeviceUnits(size);
        var images = new ImageList { ImageSize = new Size(pixels, pixels), ColorDepth = ColorDepth.Depth32Bit };
        foreach (var (key, id) in new[]
        {
            ("image", StockIconId.Drive35),
            ("volume", StockIconId.Folder),
            ("file", StockIconId.DocumentNoAssociation),
            ("text", StockIconId.DocumentWithAssociation),
            ("code", StockIconId.Application),
        })
        {
            using var icon = SystemIcons.GetStockIcon(id, pixels);
            images.Images.Add(key, icon.ToBitmap()); // The list reads the picture later, after the icon is disposed
        }
        return images;
    }

    private MenuStrip BuildMenu()
    {
        var file = new ToolStripMenuItem(L.T("&File"));
        file.DropDownItems.Add(new ToolStripMenuItem(L.T("&Open..."), null, (_, _) => ChooseImages(), Keys.Control | Keys.O));
        var close = new ToolStripMenuItem(L.T("&Close Image"), null, (_, _) => CloseImage(), Keys.Control | Keys.W);
        file.DropDownItems.Add(close);
        file.DropDownItems.Add(new ToolStripSeparator());
        var extract = new ToolStripMenuItem(L.T("&Extract..."), null, (_, _) => ExtractFiles(), Keys.Control | Keys.E);
        file.DropDownItems.Add(extract);
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(L.T("E&xit"), null, (_, _) => Close());
        file.DropDownOpening += (_, _) =>
        {
            close.Enabled = _tree.SelectedNode != null;
            extract.Enabled = CurrentVolume != null;
        };
        // The shortcut keys must work again after the menu closes
        file.DropDownClosed += (_, _) => close.Enabled = extract.Enabled = true;

        var view = new ToolStripMenuItem(L.T("&View"));
        foreach (var (title, mode) in new[] { (L.T("Large &Icons"), View.LargeIcon), (L.T("&List"), View.List), (L.T("&Details"), View.Details) })
            view.DropDownItems.Add(new ToolStripMenuItem(title, null, (_, _) => _list.View = mode) { Tag = mode });
        view.DropDownOpening += (_, _) =>
        {
            foreach (ToolStripMenuItem item in view.DropDownItems)
                item.Checked = item.Tag is View mode && mode == _list.View;
        };

        var options = new ToolStripMenuItem(L.T("&Options"));
        options.DropDownItems.Add(_convertText);

        var menu = new MenuStrip();
        menu.Items.AddRange([file, BuildEditMenu(), view, options]);
        return menu;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        _mainSplit.SplitterDistance = LogicalToDeviceUnits(300);
        _rightSplit.SplitterDistance = _rightSplit.Height / 2;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        OpenImages(_startFiles);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        e.Cancel |= !LeavePreview();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        try
        {
            if (_dragFolder != null)
                Directory.Delete(_dragFolder, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Still in use by another program: it stays in the temporary folder
        }
    }

    // ---- Opening and closing images ----

    private void ChooseImages()
    {
        using var dialog = new OpenFileDialog
        {
            Multiselect = true,
            Filter = $"{L.T("Disk images")}|*.dsk;*.do;*.po;*.d88;*.fdi;*.img;*.ima;*.vol;*.svol|{L.T("All files")}|*.*",
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
            OpenImages(dialog.FileNames);
    }

    private void OpenImages(IEnumerable<string> paths)
    {
        foreach (string path in paths)
        {
            try
            {
                string full = Path.GetFullPath(path);
                var node = _tree.Nodes.Cast<TreeNode>()
                    .FirstOrDefault(n => string.Equals(((DiskImageFile)n.Tag!).FilePath, full, StringComparison.OrdinalIgnoreCase))
                    ?? AddImage(DiskImageFile.Open(full));
                _tree.SelectedNode = node.Nodes[0];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException)
            {
                MessageBox.Show(this, $"{L.F("Could not open {0}", Path.GetFileName(path))}\n\n{ex.Message}", Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    private TreeNode AddImage(DiskImageFile image)
    {
        var node = new TreeNode(Path.GetFileName(image.FilePath)) { Tag = image, ToolTipText = image.FilePath };
        node.ImageKey = node.SelectedImageKey = "image";
        foreach (var volume in image.Volumes)
            node.Nodes.Add(new TreeNode(VolumeTitle(image, volume)) { Tag = volume, ImageKey = "volume", SelectedImageKey = "volume", ToolTipText = volume.Image.FormatName });
        _tree.Nodes.Add(node);
        node.Expand();
        return node;
    }

    /// <summary>
    /// The volume name with a colon, as the p-System writes it.
    /// Where one image has several volumes, what tells them apart is added (they often have the same name).
    /// </summary>
    private static string VolumeTitle(DiskImageFile image, Volume volume)
    {
        string? detail = volume.DiskLabel ?? (image.Volumes.Count > 1 ? volume.Image.FormatName : null);
        return detail == null ? $"{volume.Directory.Name}:" : $"{volume.Directory.Name}: ({detail})";
    }

    private void CloseImage()
    {
        var node = _tree.SelectedNode;
        if (node == null || !LeavePreview())
            return;
        (node.Parent ?? node).Remove();
        ShowFiles(); // AfterSelect does not come when the last node goes
    }

    // ---- The file list ----

    private void ShowFiles()
    {
        _list.BeginUpdate();
        _list.ListViewItemSorter = null;
        _list.Items.Clear();
        switch (_tree.SelectedNode?.Tag)
        {
            case DiskImageFile image:
                foreach (var v in image.Volumes)
                    AddRow(VolumeTitle(image, v), "volume", v, L.T("Volume"), v.Directory.BlockCount * 512L, v.Directory.Date, "");
                _status.Text = L.F("{0} volumes", image.Volumes.Count);
                break;
            case Volume volume:
                foreach (var f in volume.Directory.Files)
                {
                    var item = AddRow(f.Name, f.IsText ? "text" : f.Kind == FileKind.Code ? "code" : "file", f, KindName(f.Kind), f.Size, f.Date,
                        f.BlockCount == 0 ? "" : $"{f.FirstBlock}–{f.EndBlock - 1}");
                    if (f.EndBlock > volume.Image.BlockCount)
                        item.ForeColor = SystemColors.GrayText;
                }
                _status.Text = VolumeSummary(volume);
                break;
            default:
                _status.Text = L.T("Open a disk image, or drop one here.");
                break;
        }
        ApplySort();
        _list.EndUpdate();
        if (!_hex.Modified) // otherwise it is still needed, to save the changes
            _previewed = null;
        _stayOnMap = false;
        _map.ShowMap(CurrentVolume is Volume shown ? BlockMap.Create(shown) : []);
        ShowPreview();
    }

    private static string VolumeSummary(Volume volume) =>
        L.F("{0} files, {1} of {2} blocks free", volume.Directory.Files.Count, volume.FreeBlocks, volume.Directory.BlockCount)
        + $"  |  {volume.Image.FormatName}";

    private ListViewItem AddRow(string name, string icon, object tag, string type, long size, DateOnly? date, string blocks)
    {
        var item = new ListViewItem([name, type, size.ToString("N0"), date?.ToString("yyyy-MM-dd") ?? "", blocks], icon) { Tag = tag };
        return _list.Items.Add(item);
    }

    private static string KindName(FileKind kind) => kind switch
    {
        FileKind.Untyped => L.T("Untyped file"),
        FileKind.Bad => L.T("Bad blocks"),
        FileKind.Code => L.T("Code file"),
        FileKind.Text => L.T("Text file"),
        FileKind.Info => L.T("Info file"),
        FileKind.Data => L.T("Data file"),
        FileKind.Graf => L.T("Graf file"),
        FileKind.Foto => L.T("Foto file"),
        _ => L.F("Type {0}", (int)kind),
    };

    private void SortBy(int column)
    {
        _sortDescending = column == _sortColumn && !_sortDescending;
        _sortColumn = column;
        ApplySort();
    }

    private void ApplySort() =>
        _list.ListViewItemSorter = _sortColumn < 0 ? null : Comparer<ListViewItem>.Create((a, b) =>
        {
            int order = a.Tag is FileEntry x && b.Tag is FileEntry y
                ? _sortColumn switch
                {
                    2 => x.Size.CompareTo(y.Size),
                    3 => Nullable.Compare(x.Date, y.Date),
                    4 => x.FirstBlock.CompareTo(y.FirstBlock),
                    _ => string.CompareOrdinal(a.SubItems[_sortColumn].Text, b.SubItems[_sortColumn].Text),
                }
                : 0;
            return _sortDescending ? -order : order;
        });

    private void OpenVolumeItem()
    {
        if (_list.SelectedItems is [ListViewItem { Tag: Volume volume }])
            _tree.SelectedNode = _tree.SelectedNode!.Nodes.Cast<TreeNode>().First(n => ReferenceEquals(n.Tag, volume));
    }

    // ---- Preview ----

    private void ShowPreview()
    {
        if (_hex.Modified)
        {
            // Asked later, because a message in the middle of a mouse click would disturb the list
            BeginInvoke(() =>
            {
                while (!LeavePreview(canCancel: false)) { }
                ShowPreview();
            });
            return;
        }
        var file = _list.SelectedItems.Count == 1 ? _list.SelectedItems[0].Tag as FileEntry : null;
        if (_previewed != null)
            _stayOnMap = _tabs.SelectedTab == _mapPage;
        _previewed = null;
        _map.SelectFiles(SelectedFiles());
        _tabs.TabPages.Clear();
        _text.Clear();
        _code.ShowCode(null);
        _hex.ReadOnly = true;
        _hex.SetData([]);
        if (CurrentVolume is not Volume volume)
            return;
        if (file == null)
        {
            _tabs.TabPages.Add(_mapPage);
            return;
        }
        try
        {
            byte[] bytes = volume.ReadFile(file);
            if (file.IsText)
            {
                _text.Text = TextFile.Decode(bytes);
                _tabs.TabPages.Add(_textPage);
            }
            if (file.Kind == FileKind.Code && CodeFile.TryParse(bytes, volume.Directory.IsBigEndian) is CodeFile code)
            {
                _code.ShowCode(code);
                _tabs.TabPages.Add(_codePage);
            }
            _hex.SetData(bytes);
            _hex.ReadOnly = !CanEditCurrent;
            _previewed = (_tree.SelectedNode!, file);
        }
        catch (InvalidDataException ex)
        {
            _hex.SetData([], ex.Message);
        }
        _tabs.TabPages.Add(_hexPage);
        _tabs.TabPages.Add(_mapPage);
        if (_stayOnMap)
            _tabs.SelectedTab = _mapPage;
    }

    /// <summary>Selects a file that was clicked in the block map.</summary>
    private void SelectFile(FileEntry file)
    {
        _stayOnMap = true;
        foreach (ListViewItem item in _list.Items)
        {
            item.Selected = item.Tag is FileEntry f && f == file;
            if (item.Selected)
                item.EnsureVisible();
        }
    }

    // ---- Extracting ----

    private List<FileEntry> SelectedFiles() =>
        [.. _list.SelectedItems.Cast<ListViewItem>().Select(i => i.Tag).OfType<FileEntry>()];

    /// <summary>Extracts the selected files, or all of them when none is selected.</summary>
    private void ExtractFiles()
    {
        if (CurrentVolume is not Volume volume)
            return;
        IReadOnlyList<FileEntry> files = SelectedFiles();
        if (files.Count == 0)
            files = volume.Directory.Files;
        using var dialog = new FolderBrowserDialog
        {
            Description = L.F("Choose the folder to extract {0} files to", files.Count),
            UseDescriptionForTitle = true,
        };
        if (files.Count == 0 || dialog.ShowDialog(this) != DialogResult.OK)
            return;
        var paths = Extract(volume, files, dialog.SelectedPath);
        _status.Text = L.F("{0} files were extracted to {1}", paths.Count, dialog.SelectedPath);
    }

    /// <summary>Extracts what can be extracted, then tells about the rest.</summary>
    private List<string> Extract(Volume volume, IEnumerable<FileEntry> files, string folder)
    {
        var paths = new List<string>();
        var errors = new List<string>();
        foreach (var file in files)
        {
            try
            {
                paths.Add(FileExtractor.Extract(volume, file, folder, _convertText.Checked));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                errors.Add($"{file.Name}: {ex.Message}");
            }
        }
        if (errors.Count > 0)
            MessageBox.Show(this, $"{L.T("Some files could not be extracted:")}\n\n{string.Join("\n", errors)}", Text,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return paths;
    }

    private void DragFilesOut()
    {
        var files = SelectedFiles();
        if (CurrentVolume is not Volume volume || files.Count == 0)
            return;
        _dragFolder ??= Directory.CreateTempSubdirectory("PSysExplorer-").FullName;
        // A new folder each time, so that the names do not get numbers
        string folder = Directory.CreateDirectory(Path.Combine(_dragFolder, Guid.NewGuid().ToString("N"))).FullName;
        var paths = Extract(volume, files, folder);
        if (paths.Count == 0)
            return;
        _dragged = (volume, files);
        try
        {
            _list.DoDragDrop(new DataObject(DataFormats.FileDrop, paths.ToArray()), DragDropEffects.Copy);
        }
        finally
        {
            _dragged = null;
        }
    }

    // ---- Images dropped on the window ----

    protected override void OnDragEnter(DragEventArgs e)
    {
        base.OnDragEnter(e);
        if (_dragged == null && e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
            e.Effect = DragDropEffects.Copy;
    }

    protected override void OnDragDrop(DragEventArgs e)
    {
        base.OnDragDrop(e);
        if (_dragged == null && e.Data?.GetData(DataFormats.FileDrop) is string[] paths)
            BeginInvoke(() => OpenImages(paths)); // Let the other program finish the drop first
    }
}
