using PSysExplorer.Core.Volumes;

namespace PSysExplorer;

/// <summary>Asks for a p-System name for a Windows file whose own name is not allowed.</summary>
internal sealed class NameDialog : Form
{
    private readonly TextBox _name = new() { CharacterCasing = CharacterCasing.Upper, MaxLength = 15, Dock = DockStyle.Fill };

    private NameDialog(string windowsName, string suggestion)
    {
        Text = "PSysExplorer";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        _name.Text = suggestion;
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
        var skip = new Button { Text = L.T("Skip"), DialogResult = DialogResult.Cancel, AutoSize = true };
        _name.TextChanged += (_, _) => ok.Enabled = Volume.IsValidName(_name.Text);

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.AddRange([skip, ok]);
        var table = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Padding = new Padding(LogicalToDeviceUnits(12)), Dock = DockStyle.Fill };
        table.Controls.Add(new Label
        {
            Text = L.F("{0} is not a name that the p-System allows.\nChoose a name of up to 15 letters, digits and signs:", windowsName),
            AutoSize = true,
            UseMnemonic = false,
            MaximumSize = new Size(LogicalToDeviceUnits(420), 0),
        });
        table.Controls.Add(_name);
        table.Controls.Add(buttons);
        Controls.Add(table);
        AcceptButton = ok;
        CancelButton = skip;
    }

    /// <summary>The chosen name, or null to leave the file out.</summary>
    public static string? Ask(IWin32Window owner, string windowsName, string suggestion)
    {
        using var dialog = new NameDialog(windowsName, suggestion);
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog._name.Text : null;
    }
}
