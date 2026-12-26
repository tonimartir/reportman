using Reportman.Drawing;

namespace Reportman.Designer.Server;

/// <summary>Process-wide engine settings: the fonts of the PDF driver.</summary>
public static class EngineSetup
{
    /// <summary>
    /// Adds the host's own font folder (null: none) to what the PDF driver sees. The files there are
    /// the installation's own: FreeType embeds them in the PDF next to the system ones. Where there is
    /// fontconfig (Linux, the Docker image) they go into it now, so matching sees them from the first
    /// report and the diagnostics can list them; the engine would also add them when it starts, this
    /// only does it earlier.
    /// </summary>
    public static void ConfigureFonts(string? fontsFolder, ILogger logger)
    {
        if (!string.IsNullOrEmpty(fontsFolder) && Directory.Exists(fontsFolder) && !FontInfoFt.ExtraFontDirectories.Contains(fontsFolder))
            FontInfoFt.ExtraFontDirectories.Add(fontsFolder);
        if (!OperatingSystem.IsWindows())
        {
            FontConfig.Init();
            if (!string.IsNullOrEmpty(fontsFolder)) FontConfig.AddApplicationFontDirectory(fontsFolder);
        }

        logger.LogInformation("Report engine fonts ready. Own fonts: {Fonts} ({Count} files)",
            fontsFolder ?? "(none)", OwnFontFiles(fontsFolder));
    }

    /// <summary>
    /// What the PDF driver can do with fonts on this machine, for a diagnostics page: whether it
    /// has fontconfig to resolve names and metric substitutes, HarfBuzz to shape (Arabic, Indic…),
    /// hb-subset to embed OpenType/CFF fonts and collections (CJK), ICU for right-to-left text, and
    /// which families it sees, the installation's own ones apart.
    /// </summary>
    public static object FontStatus(string? fontsFolder)
    {
        FontConfig.Init();
        HbSubset.Init();
        bool shaping;
        try { using var probe = new HarfBuzzSharp.Buffer(); shaping = true; }
        catch { shaping = false; }
        string? icuVersion = null;
        try { Icu.Wrapper.Init(); icuVersion = Icu.Wrapper.IcuVersion; }
        catch { icuVersion = null; }
        return new
        {
            fontconfig = FontConfig.Available,
            fontconfigLibrary = FontConfig.LibraryName,
            shaping,
            subset = HbSubset.Available,
            subsetLibrary = HbSubset.LibraryName,
            icu = icuVersion != null,
            icuVersion,
            systemFamilies = FontConfig.ListFamilies(false).Length,
            ownFolder = fontsFolder,
            ownFiles = OwnFontFiles(fontsFolder),
            ownFamilies = FontConfig.ListFamilies(true),
        };
    }

    private static readonly string[] FontExtensions = { ".ttf", ".otf", ".ttc", ".otc", ".pfb" };

    /// <summary>Font files in the installation's fonts folder, subfolders included (fontconfig reads them too).</summary>
    private static int OwnFontFiles(string? folder) =>
        !string.IsNullOrEmpty(folder) && Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Count(f => FontExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
            : 0;
}
