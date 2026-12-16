using System.Drawing.Drawing2D;
using PSysExplorer.Core.Volumes;

namespace PSysExplorer;

/// <summary>
/// The blocks of a volume as a grid. The blocks of a file are joined, with a gap where the next one begins.
/// Clicking a block selects its file.
/// </summary>
internal sealed class BlockMapView : Control
{
    // Three hues that can be told apart in any arrangement, also by color-blind people; the rest are grays
    private static readonly Color CodeColor = Color.FromArgb(0x25, 0x7D, 0xE0);
    private static readonly Color TextColor = Color.FromArgb(0xF4, 0x72, 0x30);
    private static readonly Color DataColor = Color.FromArgb(0x00, 0xB8, 0x94);
    private static readonly Color SystemColor = Color.FromArgb(0x66, 0x66, 0x66);
    private static readonly Color FreeColor = Color.FromArgb(0xE4, 0xE4, 0xE4);

    private readonly VScrollBar _scroll = new() { Dock = DockStyle.Right, TabStop = false, Visible = false };
    private readonly ToolTip _tip = new() { InitialDelay = 200, ReshowDelay = 50 };
    private BlockInfo[] _map = [];
    private HashSet<FileEntry> _selected = [];
    private int _columns = 64;
    private int _cell = 8;
    private int _tipBlock = -1;

    public BlockMapView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Color.White;
        ForeColor = Color.FromArgb(0x19, 0x19, 0x19);
        _scroll.ValueChanged += (_, _) => Invalidate();
        Controls.Add(_scroll);
    }

    public event Action<FileEntry>? FileClicked;

    public void ShowMap(BlockInfo[] map)
    {
        _map = map;
        _selected = [];
        _scroll.Value = 0;
        Arrange();
    }

    public void SelectFiles(IEnumerable<FileEntry> files)
    {
        _selected = [.. files];
        Invalidate();
    }

    // ---- Layout ----

    private int Unit(int pixels) => LogicalToDeviceUnits(pixels);
    private int LabelWidth => Unit(48);
    private int LegendHeight => Font.Height + Unit(14);
    private int GridTop => LegendHeight + Unit(6);
    private int RowHeight => _cell + Unit(3);
    private int Rows => (_map.Length + _columns - 1) / _columns;
    private int VisibleRows => Math.Max(1, (ClientSize.Height - GridTop) / RowHeight);

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Arrange();
    }

    /// <summary>Takes the largest cells with which the whole volume can be seen, and scrolls when even the smallest do not fit.</summary>
    private void Arrange()
    {
        int width = ClientSize.Width - LabelWidth - SystemInformation.VerticalScrollBarWidth - Unit(8);
        for (_cell = Unit(20); ; _cell--)
        {
            _columns = Math.Max(8, width / _cell / 8 * 8); // multiples of 8 make the numbers of the rows easy to use
            if (Rows <= VisibleRows || _cell <= Unit(8))
                break;
        }
        _scroll.Maximum = Math.Max(0, Rows - 1);
        _scroll.LargeChange = VisibleRows;
        _scroll.Value = Math.Min(_scroll.Value, Math.Max(0, Rows - VisibleRows));
        _scroll.Visible = Rows > VisibleRows;
        Invalidate();
    }

    private Rectangle CellAt(int block) =>
        new(LabelWidth + block % _columns * _cell, GridTop + (block / _columns - _scroll.Value) * RowHeight, _cell, _cell);

    private int? BlockAt(Point p)
    {
        int column = (p.X - LabelWidth) / _cell, row = (p.Y - GridTop) / RowHeight + _scroll.Value;
        int block = row * _columns + column;
        return p.X >= LabelWidth && p.Y >= GridTop && column < _columns && block < _map.Length ? block : null;
    }

    // ---- Drawing ----

    private static Brush BrushOf(BlockInfo block) => block.Use switch
    {
        BlockUse.System => new SolidBrush(SystemColor),
        BlockUse.Free => new SolidBrush(FreeColor),
        BlockUse.Missing => new HatchBrush(HatchStyle.WideUpwardDiagonal, Color.Silver, Color.White),
        _ => new SolidBrush(block.File!.Kind == FileKind.Code ? CodeColor : block.File.IsText ? TextColor : DataColor),
    };

    private static bool SameOwner(BlockInfo a, BlockInfo b) => a.Use == b.Use && a.File == b.File;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        if (_map.Length == 0)
            return;
        DrawLegend(g);
        g.SetClip(new Rectangle(0, LegendHeight, ClientSize.Width, ClientSize.Height - LegendHeight));
        int labelEvery = (Font.Height + RowHeight - 1) / RowHeight; // rows can be lower than the text
        int last = Math.Min(_map.Length, (_scroll.Value + VisibleRows + 1) * _columns);
        for (int b = _scroll.Value * _columns; b < last; b++)
        {
            var cell = CellAt(b);
            if (b % (_columns * labelEvery) == 0)
                TextRenderer.DrawText(g, b.ToString(), Font, new Rectangle(0, cell.Y + (cell.Height - Font.Height) / 2, LabelWidth - Unit(6), Font.Height), SystemColors.GrayText,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            var block = _map[b];
            if (b + 1 == _map.Length || !SameOwner(block, _map[b + 1]))
                cell.Width -= Unit(2);
            DrawBlock(g, cell, block);
            if (block.File != null && _selected.Contains(block.File))
            {
                using var ink = new SolidBrush(ForeColor);
                int line = Unit(2);
                g.FillRectangle(ink, cell.X, cell.Y - line / 2, cell.Width, line);
                g.FillRectangle(ink, cell.X, cell.Bottom - line / 2, cell.Width, line);
            }
        }
    }

    private void DrawBlock(Graphics g, Rectangle cell, BlockInfo block)
    {
        using (var brush = BrushOf(block))
            g.FillRectangle(brush, cell);
        if (block.IsSuspicious)
        {
            int size = Math.Max(3, _cell * 2 / 5);
            g.FillRectangle(Brushes.White, cell.X + (cell.Width - size) / 2, cell.Y + (cell.Height - size) / 2, size, size);
        }
    }

    private void DrawLegend(Graphics g)
    {
        var any = new FileEntry("", FileKind.Data, 0, 0, 0, null);
        int x = Unit(8), side = Unit(12), y = (LegendHeight - side) / 2;
        Item(L.T("System"), new BlockInfo(BlockUse.System, null, null));
        Item(L.T("Code"), new BlockInfo(BlockUse.File, any with { Kind = FileKind.Code }, null));
        Item(L.T("Text"), new BlockInfo(BlockUse.File, any with { Kind = FileKind.Text }, null));
        Item(L.T("Data and others"), new BlockInfo(BlockUse.File, any, null));
        Item(L.T("Free"), new BlockInfo(BlockUse.Free, null, null));
        if (_map.Any(b => b.Use == BlockUse.Missing))
            Item(L.T("Not in the image or damaged"), new BlockInfo(BlockUse.Missing, null, null));
        if (_map.Any(b => b.IsSuspicious))
            Item(L.T("All bytes the same (not 00)"), new BlockInfo(BlockUse.File, any, 1));

        void Item(string text, BlockInfo sample)
        {
            DrawBlock(g, new Rectangle(x, y, side, side), sample);
            x += side + Unit(4);
            TextRenderer.DrawText(g, text, Font, new Point(x, (LegendHeight - Font.Height) / 2), ForeColor, TextFormatFlags.NoPadding);
            x += TextRenderer.MeasureText(text, Font, Size.Empty, TextFormatFlags.NoPadding).Width + Unit(14);
        }
    }

    // ---- The mouse ----

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int block = BlockAt(e.Location) ?? -1;
        if (block == _tipBlock)
            return;
        _tipBlock = block;
        _tip.SetToolTip(this, block < 0 ? null : Describe(block));
        Cursor = block >= 0 && _map[block].File != null ? Cursors.Hand : Cursors.Default;
    }

    private string Describe(int number)
    {
        var block = _map[number];
        string text = L.F("Block {0}", number) + ": " + (block.File is FileEntry f
            ? L.F("{0}, block {1} of {2}", f.Name, number - f.FirstBlock + 1, f.BlockCount)
            : block.Use switch
            {
                BlockUse.System => number < VolumeDirectory.FirstBlock ? L.T("Boot block") : L.T("Directory"),
                BlockUse.Free => L.T("Free"),
                _ => L.T("Not in the image or damaged"),
            });
        if (block.File != null && block.Use == BlockUse.Missing)
            text += "\n" + L.T("Not in the image or damaged");
        if (block.FillValue is byte value)
            text += "\n" + L.F("All bytes are {0} (hex)", value.ToString("X2"));
        return text;
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left && BlockAt(e.Location) is int block && _map[block].File is FileEntry file)
            FileClicked?.Invoke(file);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_scroll.Visible)
            _scroll.Value = Math.Clamp(_scroll.Value - Math.Sign(e.Delta) * 3, 0, Math.Max(0, Rows - VisibleRows));
    }
}
