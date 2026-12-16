using System.Runtime.CompilerServices;
using PSysExplorer.Core.Localization;

namespace PSysExplorer.Tests;

/// <summary>
/// Real disk images are not in the repository. The environment variable PSYSEXPLORER_MEDIA names the folder
/// that has them; the tests that need them are skipped without it.
/// </summary>
internal static class TestMedia
{
    public static readonly string? Root = Environment.GetEnvironmentVariable("PSYSEXPLORER_MEDIA");

    [ModuleInitializer]
    internal static void Init() => L.Language = UiLanguage.English;
}

internal sealed class MediaFactAttribute : FactAttribute
{
    public MediaFactAttribute()
    {
        if (!Directory.Exists(TestMedia.Root))
            Skip = "PSYSEXPLORER_MEDIA is not set.";
    }
}
