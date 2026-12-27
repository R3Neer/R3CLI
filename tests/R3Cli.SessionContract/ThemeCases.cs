using R3Cli;
using System.Text.RegularExpressions;

internal static partial class ContractCases
{
    internal static void ThemeMatchesHostBackground()
    {
        var defaults = LoadThemeConfig();

        var mocha = defaults.WithTerminalBackground("#1E1E2E");
        var latte = defaults.WithTerminalBackground("#eff1f5");
        var dark = RenderThemeSample(mocha);
        var light = RenderThemeSample(latte);

        Check(HasRgb(dark, 38, "205;214;244"), "Mocha body must use #CDD6F4.");
        Check(HasRgb(dark, 48, "49;50;68"), "Mocha local block must use #313244.");
        Check(HasRgb(light, 38, "76;79;105"), "Latte body must use #4C4F69.");
        Check(HasRgb(light, 48, "230;233;239"), "Latte local block must use #E6E9EF.");
        Check(!HasRgb(dark, 48, "30;30;46"), "Selected reference RGB is not a general background fill.");
        Check(!HasRgb(light, 48, "239;241;245"), "Selected reference RGB is not a general background fill.");
    }

    internal static void ThemeMatchesEachCatalogueReference()
    {
        (string Background, string TextRgb)[] profiles =
        [
            ("#1E1E2E", "205;214;244"),
            ("#EFF1F5", "76;79;105"),
            ("#282828", "235;219;178"),
            ("#FBF1C7", "60;56;54"),
            ("#002B36", "139;155;157"),
            ("#FDF6E3", "88;108;115"),
            ("#2E3440", "236;239;244"),
            ("#ECEFF4", "46;52;64"),
            ("#1A1B26", "192;202;245"),
            ("#E1E2E7", "46;81;160")
        ];

        var configuration = LoadThemeConfig();
        foreach (var (background, textRgb) in profiles)
        {
            var sample = RenderThemeSample(configuration.WithTerminalBackground(background));
            Check(HasRgb(sample, 38, textRgb), $"Expected the matching preset for reference background {background}.");
        }
    }

    internal static void NeutralThemeForUnavailableOrUnsuitableBackground()
    {
        var defaults = LoadThemeConfig();
        var mocha = defaults.WithTerminalBackground("#1e1e2e");
        var unanswered = RenderThemeSample(mocha.WithTerminalBackground(null));
        var unsuitable = RenderThemeSample(mocha.WithTerminalBackground("#777777"));

        foreach (var sample in new[] { unanswered, unsuitable, RenderThemeSample(defaults) })
        {
            Contains(sample, "Message sample");
            Contains(sample, "Local block");
            Check(Regex.IsMatch(sample, @"\x1b\[(?:[0-9]+;)*(?:33|93|38;5;11)(?:;[0-9]+)*m"),
                  $"The fallback must use the terminal palette for the warning marker: {sample.Replace("\u001b", "ESC")}");
            Check(!Regex.IsMatch(sample, @"\x1b\[(?:[0-9]+;)*(?:38;2;|48;)"),
                  "The fallback must not set an RGB foreground or paint a background.");
        }
        Check(HasRgb(RenderThemeSample(mocha), 38, "205;214;244"),
              "Deriving the neutral configurations must not mutate the configured dark background.");
    }

    internal static void ExplicitThemeAndTokenOverrideTakePrecedence()
    {
        var configuration = LoadThemeConfig(
            """
            theme = "catppuccin-latte"

            [tokens]
            "warning.symbol.foreground" = "#123456"
            """);
        var withBackground = configuration.WithTerminalBackground("#1e1e2e");
        var baseline = RenderThemeSample(withBackground);

        Check(HasRgb(baseline, 38, "76;79;105"), "The explicit Latte theme must win over the dark host background.");
        Check(HasRgb(baseline, 38, "18;52;86"), "The user warning token must override the selected preset.");
        Check(!HasRgb(baseline, 38, "153;98;20"), "The overridden preset warning token must not appear.");
        foreach (var invalid in new[] { "#123", "#12GG56", "not a colour" })
            Reject(() => withBackground.WithTerminalBackground(invalid), $"Accepted malformed RGB '{invalid}'.");
        Check(RenderThemeSample(withBackground) == baseline, "Rejecting RGB must preserve the existing configuration.");

        var automatic = LoadThemeConfig().WithTerminalBackground("#eff1f5");
        Reject(() => automatic.WithTerminalBackground("#xyzxyz"), "Automatic configuration accepted malformed RGB.");
        Check(HasRgb(RenderThemeSample(automatic), 38, "76;79;105"),
              "Rejecting RGB must preserve the existing automatically selected theme.");
    }

    static OutputConfiguration LoadThemeConfig(string extraSettings = "")
    {
        var directory = Directory.CreateTempSubdirectory("r3cli theme settings ");
        var path = Path.Combine(directory.FullName, "appearance settings.toml");
        try
        {
            File.WriteAllText(path, "[output]\ncolour = \"always\"\n" + extraSettings);
            return OutputConfiguration.Load(path);
        }
        finally
        {
            File.Delete(path);
            directory.Delete();
        }
    }

    static string RenderThemeSample(OutputConfiguration configuration)
    {
        using var writer = new StringWriter();
        using (Output.Use(writer, configuration))
            Output.Show(new IComponent[] { new Warning("Message sample"), new LiteralBlock("Local block") });
        return writer.ToString();
    }

    static bool HasRgb(string sample, int plane, string channels) =>
        Regex.IsMatch(sample, $@"\x1b\[(?:[0-9]+;)*{plane};2;{channels}(?:;[0-9]+)*m");
}
