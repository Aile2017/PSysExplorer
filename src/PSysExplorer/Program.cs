namespace PSysExplorer;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.SetDefaultFont(SystemFonts.MessageBoxFont!);
        Application.Run(new MainForm(args));
    }
}
