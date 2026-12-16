using System.Text;

namespace PSysExplorer;

/// <summary>
/// Shows bytes in hex and ASCII, and lets them be typed over when <see cref="ReadOnly"/> is off.
/// The number of bytes never changes. Tab moves between the hex and the ASCII side.
/// </summary>
internal sealed class HexBox : Control
{
    private const int RowBytes = 16;
    private const int HexColumn = 8; // after "000000  "
    private const int AsciiColumn = HexColumn + RowBytes * 3 + 2;
    private const TextFormatFlags DrawFlags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

    private readonly VScrollBar _scroll = new() { Dock = DockStyle.Right, TabStop = false };
    private readonly Stack<(int Index, byte Old)> _undo = new();
    private byte[] _original = [];
    private byte[] _data = [];
    private string _message = "";
    private Size _cell;
    private int _caret;
    private int _anchor;
    private bool _lowDigit; // the next hex digit goes to the low half of the byte
    private bool _ascii;

    public HexBox()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
            | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = SystemColors.Window;
        ForeColor = SystemColors.WindowText;
        Cursor = Cursors.IBeam;
        ImeMode = ImeMode.Disable;
        Font = new Font("Consolas", 10);
        _scroll.Cursor = Cursors.Default;
        _scroll.ValueChanged += (_, _) => Invalidate();
        Controls.Add(_scroll);
    }

    /// <summary>Raised when <see cref="Modified"/> may have changed.</summary>
    public event EventHandler? ModifiedChanged;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool ReadOnly { get; set; } = true;

    public bool Modified => !_data.AsSpan().SequenceEqual(_original);

    public byte[] GetData() => [.. _data];

    /// <param name="message">Text to show in place of the bytes.</param>
    public void SetData(byte[] data, string message = "")
    {
        _original = data;
        _data = [.. data];
        _message = message;
        _undo.Clear();
        _caret = _anchor = 0;
        _lowDigit = _ascii = false;
        UpdateScrollBar();
        _scroll.Value = 0;
        Changed();
    }

    /// <summary>The bytes have been saved: they are the ones to compare with from now on.</summary>
    public void AcceptChanges()
    {
        _original = [.. _data];
        _undo.Clear();
        Changed();
    }

    private void Changed()
    {
        Invalidate();
        ModifiedChanged?.Invoke(this, EventArgs.Empty);
    }

    // ---- Layout ----

    private int VisibleRows => Math.Max(1, ClientSize.Height / _cell.Height);

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        // Measured over many characters, because the width of one is rounded
        var size = TextRenderer.MeasureText(new string('0', 100), Font, Size.Empty, DrawFlags);
        _cell = new Size(Math.Max(1, (int)Math.Round(size.Width / 100.0)), Math.Max(1, size.Height + 1));
        UpdateScrollBar();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        UpdateScrollBar();
    }

    private void UpdateScrollBar()
    {
        int rows = (_data.Length + RowBytes - 1) / RowBytes;
        _scroll.Maximum = Math.Max(0, rows - 1);
        _scroll.LargeChange = VisibleRows;
        _scroll.Enabled = rows > VisibleRows;
        _scroll.Value = Math.Min(_scroll.Value, Math.Max(0, rows - VisibleRows));
    }

    private static int HexX(int column) => HexColumn + column * 3 + (column >= 8 ? 1 : 0);

    // ---- Drawing ----

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        if (_message.Length > 0)
        {
            TextRenderer.DrawText(g, _message, Font, ClientRectangle, ForeColor, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            return;
        }
        var (start, end) = Selection;
        for (int y = 0; y <= VisibleRows; y++)
        {
            int line = (_scroll.Value + y) * RowBytes;
            if (line >= _data.Length)
                break;
            Draw(line.ToString("X6"), 0, y, SystemColors.GrayText);
            for (int i = line; i < Math.Min(line + RowBytes, _data.Length); i++)
            {
                bool selected = i >= start && i < end;
                var color = _data[i] != _original[i] ? Color.Red : ForeColor;
                int hex = HexX(i - line), ascii = AsciiColumn + i - line;
                if (selected)
                {
                    Fill(hex, y, 2, _ascii);
                    Fill(ascii, y, 1, !_ascii);
                }
                Draw(_data[i].ToString("X2"), hex, y, color);
                Draw(_data[i] is >= 0x20 and <= 0x7E ? ((char)_data[i]).ToString() : ".", ascii, y, color);
                if (i == _caret && Focused)
                {
                    var caret = _ascii ? Cell(ascii, y, 1) : Cell(hex + (_lowDigit ? 1 : 0), y, 1);
                    g.DrawRectangle(SystemPens.WindowText, caret.X - 1, caret.Y, caret.Width, caret.Height - 1);
                }
            }
        }

        Rectangle Cell(int x, int y, int width) => new(4 + x * _cell.Width, y * _cell.Height, width * _cell.Width, _cell.Height);
        void Draw(string text, int x, int y, Color color)
        {
            // One character at a time, so that rounding does not move the columns
            for (int i = 0; i < text.Length; i++)
                TextRenderer.DrawText(g, text[i].ToString(), Font, Cell(x + i, y, 1).Location, color, DrawFlags);
        }
        void Fill(int x, int y, int width, bool weak)
        {
            using var brush = new SolidBrush(weak ? SystemColors.ControlLight : Color.FromArgb(170, 210, 250));
            g.FillRectangle(brush, Cell(x, y, width));
        }
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    // ---- The caret and the selection ----

    /// <summary>The selected bytes; empty when only the caret is there.</summary>
    private (int Start, int End) Selection =>
        _caret == _anchor ? (_caret, _caret) : (Math.Min(_caret, _anchor), Math.Min(Math.Max(_caret, _anchor) + 1, _data.Length));

    private void MoveTo(int index, bool extend)
    {
        _caret = Math.Clamp(index, 0, Math.Max(0, _data.Length - 1));
        _lowDigit = false;
        if (!extend)
            _anchor = _caret;
        int row = _caret / RowBytes;
        if (row < _scroll.Value)
            _scroll.Value = row;
        else if (row >= _scroll.Value + VisibleRows)
            _scroll.Value = row - VisibleRows + 1;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button != MouseButtons.Left || _data.Length == 0)
            return;
        _ascii = (e.X - 4) / _cell.Width >= AsciiColumn - 1;
        MoveTo(IndexAt(e.Location), ModifierKeys.HasFlag(Keys.Shift));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (e.Button == MouseButtons.Left && _data.Length > 0)
            MoveTo(IndexAt(e.Location), true);
    }

    private int IndexAt(Point p)
    {
        int x = (p.X - 4) / _cell.Width, column;
        if (_ascii)
            column = x - AsciiColumn;
        else
            column = (x - HexColumn - (x >= HexX(8) ? 1 : 0)) / 3;
        int row = Math.Max(0, _scroll.Value + (int)Math.Floor((double)p.Y / _cell.Height));
        return row * RowBytes + Math.Clamp(column, 0, RowBytes - 1);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        int last = Math.Max(0, _scroll.Maximum + 1 - VisibleRows);
        _scroll.Value = Math.Clamp(_scroll.Value - Math.Sign(e.Delta) * SystemInformation.MouseWheelScrollLines, 0, last);
    }

    // ---- The keyboard ----

    protected override bool IsInputKey(Keys keyData) => (keyData & Keys.KeyCode) switch
    {
        Keys.Left or Keys.Right or Keys.Up or Keys.Down => true,
        Keys.Tab => (keyData & Keys.Modifiers) == 0,
        _ => base.IsInputKey(keyData),
    };

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_data.Length == 0)
            return;
        int row = _caret - _caret % RowBytes;
        int? target = e.KeyCode switch
        {
            Keys.Left => _caret - 1,
            Keys.Right => _caret + 1,
            Keys.Up => _caret >= RowBytes ? _caret - RowBytes : _caret,
            Keys.Down => _caret + RowBytes < _data.Length ? _caret + RowBytes : _caret,
            Keys.PageUp => Math.Max(_caret % RowBytes, _caret - VisibleRows * RowBytes),
            Keys.PageDown => _caret + VisibleRows * RowBytes,
            Keys.Home => e.Control ? 0 : row,
            Keys.End => e.Control ? _data.Length - 1 : row + RowBytes - 1,
            _ => null,
        };
        if (target is int index)
            MoveTo(index, e.Shift);
        else if (e.KeyData == Keys.Tab)
        {
            _ascii = !_ascii;
            MoveTo(_caret, false);
        }
        else if (e.KeyData == (Keys.Control | Keys.A))
        {
            _anchor = 0;
            MoveTo(_data.Length - 1, true);
        }
        else if (e.KeyData == (Keys.Control | Keys.C))
            CopySelection();
        else if (e.KeyData == (Keys.Control | Keys.Z) && _undo.TryPop(out var last))
        {
            _data[last.Index] = last.Old;
            MoveTo(last.Index, false);
            Changed();
        }
        else
            return;
        e.Handled = true;
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        base.OnKeyPress(e);
        if (ReadOnly || _data.Length == 0 || char.IsControl(e.KeyChar))
            return;
        e.Handled = true;
        if (_ascii)
        {
            if (e.KeyChar is < ' ' or > '~')
                return;
            SetByte((byte)e.KeyChar);
            MoveTo(_caret + 1, false);
        }
        else if (char.IsAsciiHexDigit(e.KeyChar))
        {
            int digit = Convert.ToInt32(e.KeyChar.ToString(), 16);
            byte old = _data[_caret];
            if (_lowDigit)
            {
                SetByte((byte)((old & 0xF0) | digit));
                MoveTo(_caret + 1, false);
            }
            else
            {
                SetByte((byte)((old & 0x0F) | digit << 4));
                MoveTo(_caret, false);
                _lowDigit = true;
            }
        }
    }

    private void SetByte(byte value)
    {
        if (_data[_caret] == value)
            return;
        _undo.Push((_caret, _data[_caret]));
        _data[_caret] = value;
        Changed();
    }

    /// <summary>Copies hex digits or ASCII characters, whichever side the caret is on.</summary>
    private void CopySelection()
    {
        var (start, end) = Selection;
        if (start == end)
            end = start + 1;
        var bytes = _data.AsSpan(start, end - start);
        var text = new StringBuilder();
        foreach (byte b in bytes)
            text.Append(!_ascii ? b.ToString("X2") + " " : b is >= 0x20 and <= 0x7E ? ((char)b).ToString() : ".");
        Clipboard.SetText(_ascii ? text.ToString() : text.ToString().TrimEnd());
    }
}
