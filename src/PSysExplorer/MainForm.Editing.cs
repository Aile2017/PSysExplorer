using PSysExplorer.Core.Code;
using PSysExplorer.Core.Disk;
using PSysExplorer.Core.Volumes;

namespace PSysExplorer;

/// <summary>Changes to volumes: adding, copying, deleting and renaming files, and Krunch.</summary>
internal sealed partial class MainForm
{
    /// <summary>The files being dragged from the list, while they are dragged.</summary>
    private (Volume Volume, List<FileEntry> Files)? _dragged;

    private sealed record NewFile(string Name, FileKind Kind, Func<byte[]> Contents, DateOnly? Date);

    private static DiskImageFile? ImageOf(TreeNode? node) => (node?.Parent ?? node)?.Tag as DiskImageFile;

    private static bool CanEdit(TreeNode? node) =>
        node?.Tag is Volume { IsWriteProtected: false, IsLayoutUncertain: false } && ImageOf(node)!.IsEditable;

    private bool CanEditCurrent => CanEdit(_tree.SelectedNode);

    private ToolStripMenuItem BuildEditMenu()
    {
        var edit = new ToolStripMenuItem(L.T("&Edit"));
        edit.DropDownItems.Add(new ToolStripMenuItem(L.T("&Save Hex Changes"), null, (_, _) => SaveHexChanges(), Keys.Control | Keys.S) { Name = "save" });
        edit.DropDownItems.Add(new ToolStripSeparator());
        AddEditItems(edit.DropDownItems);
        edit.DropDownOpening += (_, _) =>
        {
            UpdateEditItems(edit.DropDownItems);
            edit.DropDownItems["save"]!.Enabled = _hex.Modified;
        };
        // The shortcut key must work again after the menu closes
        edit.DropDownClosed += (_, _) => edit.DropDownItems["save"]!.Enabled = true;
        return edit;
    }

    /// <summary>The same items are in the Edit menu and the context menus. Tag: whether the item can be used now.</summary>
    private void AddEditItems(ToolStripItemCollection items)
    {
        items.Add(new ToolStripMenuItem(L.T("&Allow Changes to This Image"), null, (_, _) => ToggleEditing()) { Name = "allow" });
        items.Add(new ToolStripSeparator());
        Add(L.T("Add &Files..."), "", ChooseFilesToAdd, () => CanEditCurrent);
        Add(L.T("&Rename"), "F2", BeginRename, () => CanEditCurrent && _list.SelectedItems.Count == 1);
        Add(L.T("&Delete"), "Del", DeleteFiles, () => CanEditCurrent && _list.SelectedItems.Count > 0);
        items.Add(new ToolStripSeparator());
        Add(L.T("&Krunch (Join Free Space)..."), "", Krunch, () => CanEditCurrent);

        void Add(string title, string key, Action action, Func<bool> enabled) =>
            items.Add(new ToolStripMenuItem(title, null, (_, _) => action()) { ShortcutKeyDisplayString = key, Tag = enabled });
    }

    private void UpdateEditItems(ToolStripItemCollection items)
    {
        foreach (ToolStripItem item in items)
        {
            if (item.Tag is Func<bool> enabled)
                item.Enabled = enabled();
            if (item is ToolStripMenuItem { Name: "allow" } allow)
            {
                allow.Enabled = _tree.SelectedNode != null;
                allow.Checked = ImageOf(_tree.SelectedNode)?.IsEditable == true;
            }
        }
    }

    private void ToggleEditing()
    {
        var node = _tree.SelectedNode;
        if (ImageOf(node) is not DiskImageFile image || !LeavePreview())
            return;
        if (!image.IsEditable && WhyNotEditable(image) is string reason)
        {
            ShowWarning(reason);
            return;
        }
        image.IsEditable = !image.IsEditable;
        var root = node!.Parent ?? node;
        root.Text = Path.GetFileName(image.FilePath) + (image.IsEditable ? " " + L.T("[changes allowed]") : "");
        ShowFiles();
        if (image.IsEditable)
            _status.Text = node.Tag is Volume { IsWriteProtected: true }
                ? L.T("This disk is write-protected.")
                : L.T("Changes are saved at once. A backup of the image is made before the first one.");
    }

    private static string? WhyNotEditable(DiskImageFile image)
    {
        if (image.Volumes.All(v => !v.Image.CanWrite))
            return L.T("Images in this format can be read but not changed.");
        if (image.Volumes.Any(v => v.IsLayoutUncertain))
            return L.T("The order of the blocks in this image is not certain, because no code file shows it. To avoid damage it cannot be changed.");
        try
        {
            return File.GetAttributes(image.FilePath).HasFlag(FileAttributes.ReadOnly) ? L.T("The image file is read-only.") : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex.Message; // for example, the file was deleted
        }
    }

    // ---- Changes ----

    /// <summary>Makes the change, saves the image and shows the result.</summary>
    /// <returns>Whether it worked.</returns>
    private bool Change(TreeNode volumeNode, Action<Volume> change)
    {
        if (!LeavePreview())
            return false;
        bool done = TryChange(volumeNode, change);
        if (_tree.SelectedNode == volumeNode)
            ShowFiles();
        return done;
    }

    private bool TryChange(TreeNode volumeNode, Action<Volume> change)
    {
        try
        {
            ImageOf(volumeNode)!.Change(() => change((Volume)volumeNode.Tag!));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ShowWarning($"{L.T("The image was not changed.")}\n\n{ex.Message}");
            return false;
        }
    }

    private bool SaveHexChanges()
    {
        if (!_hex.Modified || _previewed is not var (node, file))
            return true;
        byte[] bytes = _hex.GetData();
        if (!TryChange(node, v => v.Overwrite(file, bytes)))
            return false;
        _hex.AcceptChanges();
        _status.Text = L.F("{0} was saved", file.Name);
        if (_tree.SelectedNode != node)
            return true; // another volume is shown by now
        _map.ShowMap(BlockMap.Create((Volume)node.Tag!));
        _map.SelectFiles([file]);
        if (file.IsText)
            _text.Text = TextFile.Decode(bytes);
        if (_tabs.TabPages.Contains(_codePage))
            _code.ShowCode(CodeFile.TryParse(bytes, ((Volume)node.Tag!).Directory.IsBigEndian));
        return true;
    }

    /// <summary>Asks what to do with hex changes that are not saved yet.</summary>
    /// <returns>Whether the preview may be replaced.</returns>
    private bool LeavePreview(bool canCancel = true)
    {
        if (!_hex.Modified || _previewed is not var (_, file))
            return true;
        switch (MessageBox.Show(this, L.F("Save the changes to {0}?", file.Name), Text,
            canCancel ? MessageBoxButtons.YesNoCancel : MessageBoxButtons.YesNo, MessageBoxIcon.Question))
        {
            case DialogResult.Yes:
                return SaveHexChanges();
            case DialogResult.No:
                _hex.SetData([]);
                ShowPreview();
                return true;
            default:
                return false;
        }
    }

    private void ShowWarning(string message) =>
        MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    private void ChooseFilesToAdd()
    {
        using var dialog = new OpenFileDialog { Multiselect = true, Filter = $"{L.T("All files")}|*.*" };
        if (CanEditCurrent && dialog.ShowDialog(this) == DialogResult.OK)
            AddWindowsFiles(_tree.SelectedNode!, dialog.FileNames);
    }

    private void AddWindowsFiles(TreeNode target, IEnumerable<string> paths)
    {
        var files = new List<NewFile>();
        var errors = new List<string>();
        foreach (string path in paths)
        {
            try
            {
                var file = FileImporter.Read(path, _convertText.Checked);
                string name = file.Name;
                if (!Volume.IsValidName(name))
                {
                    string? chosen = NameDialog.Ask(this, Path.GetFileName(path), Volume.SuggestName(name));
                    if (chosen == null)
                        continue;
                    name = chosen;
                }
                files.Add(new NewFile(name, FileImporter.KindOf(name), () => file.Contents, file.Date));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                errors.Add($"{Path.GetFileName(path)}: {ex.Message}");
            }
        }
        AddFiles(target, files, errors);
    }

    /// <summary>Adds the files that can be added, then tells about the rest.</summary>
    private void AddFiles(TreeNode target, List<NewFile> files, List<string> errors)
    {
        var volume = (Volume)target.Tag!;
        var accepted = new List<NewFile>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            if (!names.Add(file.Name))
            {
                errors.Add($"{file.Name}: {L.T("There is already a file with this name.")}");
                continue;
            }
            if (volume.Find(file.Name) != null)
            {
                var answer = MessageBox.Show(this, L.F("{0} already has a file named {1}. Replace it?", volume.Directory.Name + ":", file.Name), Text,
                    MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                if (answer == DialogResult.Cancel)
                    return;
                if (answer == DialogResult.No)
                    continue;
            }
            accepted.Add(file);
        }

        int added = 0;
        bool done = accepted.Count == 0 || Change(target, v =>
        {
            foreach (var file in accepted)
            {
                try
                {
                    v.Add(file.Name, file.Kind, file.Contents(), file.Date, replace: true);
                    added++;
                }
                catch (InvalidDataException ex)
                {
                    errors.Add($"{file.Name}: {ex.Message}");
                }
            }
        });
        if (done && added > 0)
            _status.Text = L.F("{0} files were copied to {1}", added, volume.Directory.Name + ":");
        if (errors.Count > 0)
            ShowWarning($"{L.T("Some files could not be copied:")}\n\n{string.Join("\n", errors)}");
    }

    private void DeleteFiles()
    {
        var files = SelectedFiles();
        if (!CanEditCurrent || files.Count == 0)
            return;
        string names = string.Join("\n", files.Take(10).Select(f => f.Name)) + (files.Count > 10 ? "\n..." : "");
        if (MessageBox.Show(this, $"{L.F("Delete {0} files from {1}?", files.Count, CurrentVolume!.Directory.Name + ":")}\n\n{names}", Text,
            MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.OK)
            Change(_tree.SelectedNode!, v => v.Delete(files));
    }

    private void Krunch()
    {
        if (CanEditCurrent && MessageBox.Show(this,
            L.T("Move all files together so that the free space is in one piece?\n\nA disk that starts up by itself may stop working if it expects a file at a fixed place."),
            Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.OK)
            Change(_tree.SelectedNode!, v => v.Krunch());
    }

    // ---- Renaming in the list ----

    private void BeginRename()
    {
        if (CanEditCurrent && _list.SelectedItems is [ListViewItem { Tag: FileEntry } item])
            item.BeginEdit();
    }

    private void OnAfterLabelEdit(object? sender, LabelEditEventArgs e)
    {
        e.CancelEdit = true; // The list is made again from the directory
        if (e.Label == null || _list.Items[e.Item].Tag is not FileEntry file || _tree.SelectedNode is not TreeNode node)
            return;
        string name = e.Label.Trim().ToUpperInvariant();
        if (name != file.Name)
            BeginInvoke(() => Change(node, v => v.Rename(file, name)));
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyData == Keys.Delete)
            DeleteFiles();
        else if (e.KeyData == Keys.F2)
            BeginRename();
        else if (e.KeyData == (Keys.Control | Keys.A))
            foreach (ListViewItem item in _list.Items)
                item.Selected = true;
    }

    // ---- Dragging ----

    private void SetUpDropTargets()
    {
        _tree.AllowDrop = _list.AllowDrop = true;
        _tree.DragOver += (_, e) => OnDragOverVolume(e, VolumeNodeAt(e));
        _list.DragOver += (_, e) => OnDragOverVolume(e, _tree.SelectedNode);
        _tree.DragDrop += (_, e) => OnDropOnVolume(e, VolumeNodeAt(e));
        _list.DragDrop += (_, e) => OnDropOnVolume(e, _tree.SelectedNode);
    }

    /// <summary>The volume under the mouse. An image with only one volume stands for that volume.</summary>
    private TreeNode? VolumeNodeAt(DragEventArgs e)
    {
        var node = _tree.GetNodeAt(_tree.PointToClient(new Point(e.X, e.Y)));
        return node is { Parent: null, Nodes.Count: 1 } ? node.Nodes[0] : node;
    }

    private void OnDragOverVolume(DragEventArgs e, TreeNode? target)
    {
        e.Effect = DragDropEffects.None;
        if (_dragged is var (source, _))
        {
            if (target?.Tag is not Volume volume || volume == source)
                return;
            if (CanEdit(target))
                e.Effect = DragDropEffects.Copy;
            else
                _status.Text = volume.IsWriteProtected
                    ? L.T("This disk is write-protected.")
                    : L.T("To copy files here, first choose Edit → Allow Changes to This Image for this image.");
        }
        else if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
            e.Effect = DragDropEffects.Copy;
    }

    /// <summary>
    /// Files from another volume are copied. Files from Windows are added when they are dropped on a volume
    /// that may be changed; otherwise they are opened as images.
    /// </summary>
    private void OnDropOnVolume(DragEventArgs e, TreeNode? target)
    {
        // The work is done later, so that the drag is over before any message is shown
        if (_dragged is var (source, files))
        {
            if (CanEdit(target) && target!.Tag != source)
                BeginInvoke(() => CopyFiles(source, files, target));
        }
        else if (e.Data?.GetData(DataFormats.FileDrop) is string[] paths)
        {
            if (CanEdit(target))
                BeginInvoke(() => AddWindowsFiles(target!, paths));
            else
                BeginInvoke(() => OpenImages(paths));
        }
    }

    private void CopyFiles(Volume source, List<FileEntry> files, TreeNode target)
    {
        var copies = new List<NewFile>();
        var errors = new List<string>();
        foreach (var file in files)
        {
            try
            {
                byte[] contents = source.ReadFile(file);
                copies.Add(new NewFile(file.Name, file.Kind, () => contents, file.Date));
            }
            catch (InvalidDataException ex)
            {
                errors.Add($"{file.Name}: {ex.Message}");
            }
        }
        AddFiles(target, copies, errors);
    }
}
