using R3Cli;

internal static partial class ContractCases
{
    internal static void EnvironmentConfigurationIsExplicitAndFresh()
    {
        const string variable = "R3CLI_CONFIG";
        const string settings = "r3cli output.toml";
        const string missing = "missing settings.toml";
        string? previousValue = Environment.GetEnvironmentVariable(variable);
        string previousDirectory = Environment.CurrentDirectory;
        var directory = Directory.CreateTempSubdirectory("r3cli environment configuration ");
        try
        {
            Environment.CurrentDirectory = directory.FullName;
            Environment.SetEnvironmentVariable(variable, null);
            Check(ReferenceEquals(OutputConfiguration.Default, OutputConfiguration.FromEnvironment()),
                "An unset variable must return the built-in configuration.");

            Environment.SetEnvironmentVariable(variable, " \t ");
            Check(ReferenceEquals(OutputConfiguration.Default, OutputConfiguration.FromEnvironment()),
                "An all-whitespace variable must return the built-in configuration.");

            Environment.SetEnvironmentVariable(variable, settings);
            WriteEnvironmentSettings(settings, "#123456");
            var first = OutputConfiguration.FromEnvironment();
            Check(HasRgb(RenderThemeSample(first), 38, "18;52;86"),
                "A relative path with spaces must load the selected TOML file.");

            WriteEnvironmentSettings(settings, "#654321");
            Check(HasRgb(RenderThemeSample(OutputConfiguration.FromEnvironment()), 38, "101;67;33"),
                "A new call must read changes to the same file.");
            Check(HasRgb(RenderThemeSample(first), 38, "18;52;86"),
                "Reloading must not mutate a configuration already returned to a caller.");

            File.WriteAllText(settings, "[output]\ncolour = \"invalid\"\n");
            ExpectEnvironmentConfigurationError(settings, "output.colour");

            Environment.SetEnvironmentVariable(variable, missing);
            ExpectEnvironmentConfigurationError(missing, expectedKey: null);

            using var writer = new StringWriter();
            using (Output.Use(writer))
                Output.Show(new Warning("Message sample"));
            Contains(writer.ToString(), "Message sample");
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, previousValue);
            Environment.CurrentDirectory = previousDirectory;
            File.Delete(Path.Combine(directory.FullName, settings));
            directory.Delete();
        }
    }

    private static void WriteEnvironmentSettings(string path, string warningColour) =>
        File.WriteAllText(path, $"""
            [output]
            colour = "always"

            [tokens]
            "warning.symbol.foreground" = "{warningColour}"
            """);

    private static void ExpectEnvironmentConfigurationError(string path, string? expectedKey)
    {
        try
        {
            OutputConfiguration.FromEnvironment();
        }
        catch (OutputConfigurationException error)
        {
            Check(error.Path == Path.GetFullPath(path) && error.Key == expectedKey,
                "Loading from the environment must preserve the configured file and failing setting.");
            return;
        }

        throw new Exception($"Loading '{path}' from the environment must propagate OutputConfigurationException.");
    }
}
