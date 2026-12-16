using System.Text;
using PSysExplorer.Core.Code;

namespace PSysExplorer;

/// <summary>The segments and procedures of a code file on the left, and the p-code of the selected one on the right.</summary>
internal sealed class CodeView : UserControl
{
    private readonly TreeView _tree = new() { Dock = DockStyle.Fill, HideSelection = false };
    private readonly TextBox _listing = new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ReadOnly = true,
        WordWrap = false,
        ScrollBars = ScrollBars.Both,
        Font = new Font("Consolas", 10),
        BackColor = SystemColors.Window,
    };
    private readonly Dictionary<int, string> _segmentNames = [];

    public CodeView()
    {
        var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, Size = LogicalToDeviceUnits(new Size(700, 300)) };
        split.SplitterDistance = LogicalToDeviceUnits(200);
        split.Panel1.Controls.Add(_tree);
        split.Panel2.Controls.Add(_listing);
        Controls.Add(split);
        _tree.AfterSelect += (_, _) => ShowSelected();
    }

    public void ShowCode(CodeFile? code)
    {
        _tree.BeginUpdate();
        _tree.Nodes.Clear();
        _segmentNames.Clear();
        _listing.Clear();
        foreach (var segment in code?.Segments ?? [])
        {
            if (segment.Number is int number)
                _segmentNames.TryAdd(number, segment.Name);
            var node = _tree.Nodes.Add(segment.Name);
            node.Tag = segment;
            foreach (var procedure in segment.Procedures)
                node.Nodes.Add(L.F("Procedure {0}", procedure.Number)).Tag = procedure;
        }
        _tree.EndUpdate();
        if (_tree.Nodes.Count > 0)
            _tree.SelectedNode = _tree.Nodes[0];
    }

    private void ShowSelected() => _listing.Text = _tree.SelectedNode switch
    {
        { Tag: CodeSegment segment } => Describe(segment),
        { Tag: CodeProcedure procedure, Parent.Tag: CodeSegment segment } => Describe(segment, procedure),
        _ => "",
    };

    private static string Describe(CodeSegment segment)
    {
        var text = new StringBuilder();
        Line(text, L.T("Segment"), segment.Number == null ? segment.Name : $"{segment.Name} ({segment.Number})");
        Line(text, L.T("First block in the file"), segment.FirstBlock.ToString());
        Line(text, L.T("Size in bytes"), segment.Length.ToString("N0"));
        if (segment.FirstBlock == 0)
            text.AppendLine().AppendLine(L.T("A data segment, which has no code."));
        else if (segment.Procedures.Count == 0)
            text.AppendLine().AppendLine(L.T("The procedures cannot be read: the format is not known, or the file is damaged."));
        else
        {
            Line(text, L.T("Procedures"), segment.Procedures.Count.ToString());
            if (segment.DamagedProcedures > 0)
                text.AppendLine().AppendLine(L.F("{0} more procedures cannot be read. The file may be damaged.", segment.DamagedProcedures));
        }
        return text.ToString();
    }

    private string Describe(CodeSegment segment, CodeProcedure procedure)
    {
        var text = new StringBuilder();
        Line(text, L.T("Procedure"), $"{segment.Name} {procedure.Number}");
        if (!procedure.IsNative)
        {
            Line(text, L.T("Lexical level"), procedure.LexLevel.ToString());
            Line(text, L.T("Parameters, bytes"), procedure.ParameterBytes.ToString());
            Line(text, L.T("Local variables, bytes"), procedure.DataBytes.ToString());
        }
        text.AppendLine();
        try
        {
            var instructions = PCode.List(segment, procedure, n => _segmentNames.GetValueOrDefault(n));
            var targets = instructions.SelectMany(i => i.Targets).ToHashSet();
            foreach (var i in instructions)
                text.Append($"{i.Address,6} {(targets.Contains(i.Address) ? '>' : ' ')} ").AppendLine(i.Text);
        }
        catch (InvalidDataException ex)
        {
            text.AppendLine(ex.Message);
        }
        return text.ToString();
    }

    private static void Line(StringBuilder text, string title, string value) => text.AppendLine($"{title}: {value}");
}
