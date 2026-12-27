using System.Text;
using R3Cli;

internal static partial class ContractCases
{
    internal static void ConfigurationAcceptsEquivalentTomlTables()
    {
        string[] settings =
        [
            """
            schema-version = 1
            [output]
            colour = "always"
            theme = "catppuccin-latte"
            auto-activity-after-ms = 10
            multiline-spacing = false
            [presentation.text]
            alignment = "center"
            [presentation.table.alignment]
            headers = "left"
            number = "center"
            [tokens]
            "warning.symbol.foreground" = "#ab12cd"
            """,
            """
            "schema-version" = 0x1
            'output'.colour = '''
            always'''
            output.theme = 'catppuccin-latte'
            output.auto-activity-after-ms = 1_0
            output.multiline-spacing = false
            presentation.text.alignment = "center"
            presentation.table.alignment.headers = "left"
            presentation.table.alignment.number = "center"
            tokens."warning\u002Esymbol.foreground" = '#ab12cd'
            """,
            """
            schema-version = +1
            output = { colour = "always", theme = 'catppuccin-latte', auto-activity-after-ms = 0b1010, multiline-spacing = false }
            tokens = { "warning.symbol.foreground" = '#ab12cd' }
            ["presentation".table.alignment]
            headers = "left"
            number = "center"
            [presentation]
            text = { alignment = "center" }
            """
        ];

        var directory = Directory.CreateTempSubdirectory("r3cli configuration ");
        try
        {
            string path = Path.Combine(directory.FullName, "config.toml");
            string? expected = null;
            foreach (string toml in settings)
            {
                File.WriteAllText(path, toml, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
                var configuration = OutputConfiguration.Load(path);
                string rendered = RenderThemeSample(configuration.WithTerminalBackground("#1E1E2E"));
                Check(HasRgb(rendered, 38, "171;18;205"), "A quoted token key must supply the normalized RGB override.");
                Check(HasRgb(rendered, 38, "76;79;105"), "An explicit light theme must override the host's dark background.");
                expected ??= rendered;
                Check(rendered == expected, "Equivalent TOML table forms must produce identical presentation.");
            }
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    internal static void ConfigurationPreservesTomlAndSettingErrors()
    {
        (string Toml, string? Key, string Reason)[] cases =
        [
            ("[output\n", null, "error"),
            ("[output]\ncolour = \"always\"\ncolour = \"never\"", null, "already defined"),
            ("[output]\ncolour = [{ flag = false, flag = true }]", null, "already defined"),
            ("[output]\ncolour = \"never\"\n[output]", null, "already defined"),
            ("output.colour = 'always'\n[output]", null, "already defined"),
            ("schema-version = 1.0", "schema-version", "integer version 1"),
            ("[output]\nmultiline-spacing = 'false'", "output.multiline-spacing", "expected a Boolean"),
            ("[output]\nauto-activity-after-ms = true", "output.auto-activity-after-ms", "nonnegative integer or false"),
            ("[output]\ncolour = 2000-01-01", "output.colour", "expected one of"),
            ("[output]\ncolour = ['always']", "output.colour", "expected one of"),
            ("[[output]]\n[output.child]\nlabel = 'a'\n[[output]]", "output", "expected a table"),
            ("[[tokens.custom]]\n[tokens.custom.child]", "tokens.custom", "expected a colour"),
            ("[tokens]\nwarning.symbol.foreground = '#ab12cd'", "tokens.warning", "expected a colour"),
            ("[tokens]\n'literal-block.background' = 'terminal-default'", "tokens.literal-block.background", "expected a colour in #RRGGBB form."),
            ("[presentation.table.alignment]\nheaders = 'justify'", "presentation.table.alignment.headers", "expected one of"),
            ("[presentation.table.alignment]\nHeading = 'left'\ncategory = 'right'", "presentation.table.alignment.Heading", "unknown setting"),
            ("output = 'always'\n[tokens.'']\n[output]\ncolour = 'always'", null, "cannot be used as a table")
        ];

        var directory = Directory.CreateTempSubdirectory("r3cli configuration ");
        try
        {
            string path = Path.Combine(directory.FullName, "config.toml");
            foreach (var (toml, key, reason) in cases)
            {
                File.WriteAllText(path, toml);
                var error = LoadConfigurationError(path, key);
                Contains(error.Reason, reason);
                if (key is null)
                {
                    Contains(error.Reason, path);
                    Check(error.InnerException is not null, "A TOML diagnostic must preserve the parser exception.");
                }
            }

            File.WriteAllBytes(path, [0xC3, 0x28]);
            var encodingError = LoadConfigurationError(path, expectedKey: null);
            Check(encodingError.InnerException is DecoderFallbackException, "Invalid UTF-8 must retain the original decoding failure.");
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static OutputConfigurationException LoadConfigurationError(string path, string? expectedKey)
    {
        try
        {
            OutputConfiguration.Load(path);
        }
        catch (OutputConfigurationException error)
        {
            Check(error.Path == path && error.Key == expectedKey,
                $"Expected configuration error for '{expectedKey}' in '{path}', got: {error.Message}");
            return error;
        }

        throw new Exception($"Loading '{path}' must throw OutputConfigurationException.");
    }
}
