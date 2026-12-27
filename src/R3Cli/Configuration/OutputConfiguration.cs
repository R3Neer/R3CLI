using System.Collections.Immutable;
using System.Text;
using Tomlyn;
using R3Cli.Configuration;
using ConfigurationTable = System.Collections.Generic.OrderedDictionary<string, object>;

namespace R3Cli;

/// <summary>Defines output preferences for colours, characters, motion and presentation layout.</summary>
public sealed class OutputConfiguration
{
    private readonly Preferences _preferences;
    private readonly ThemePreset? _theme;

    private OutputConfiguration(Preferences preferences, ThemePreset? theme = null)
    {
        _preferences = preferences;
        _theme = theme;
    }

    /// <summary>Gets the built-in output preferences used without a configuration file.</summary>
    public static OutputConfiguration Default { get; } = new(new Preferences());

    /// <summary>Loads the TOML file selected by the process's R3CLI_CONFIG variable.</summary>
    /// <returns>The selected configuration, or <see cref="Default"/> when the variable is unset or blank.</returns>
    /// <exception cref="OutputConfigurationException">The selected file cannot be read or its contents are invalid.</exception>
    public static OutputConfiguration FromEnvironment()
    {
        string? path = Environment.GetEnvironmentVariable("R3CLI_CONFIG");
        return string.IsNullOrWhiteSpace(path) ? Default : Load(path);
    }

    /// <summary>Loads and validates output preferences from a TOML file.</summary>
    /// <remarks>The built-in preferences supply any keys omitted from the file.</remarks>
    /// <param name="path">The path to the TOML configuration file.</param>
    /// <exception cref="OutputConfigurationException">The configuration cannot be parsed or contains an unsupported setting.</exception>
    public static OutputConfiguration Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string source = Path.GetFullPath(path);
        var reader = new ConfigurationReader(source);
        ConfigurationTable root = reader.Read();
        reader.CheckKeys(root, "", "schema-version", "output", "presentation", "tokens");
        if (root.TryGetValue("schema-version", out var version) && version is not 1L)
            throw reader.Invalid("schema-version", "expected the supported integer version 1.");

        var output = reader.Table(root, "output", "");
        reader.CheckKeys(output, "output", "theme", "background", "colour", "characters",
            "motion", "multiline-spacing", "auto-activity-after-ms");
        var presentation = reader.Table(root, "presentation", "");
        reader.CheckKeys(presentation, "presentation", "text", "table");
        var text = reader.Table(presentation, "text", "presentation");
        reader.CheckKeys(text, "presentation.text", "alignment");
        var table = reader.Table(presentation, "table", "presentation");
        reader.CheckKeys(table, "presentation.table", "alignment");
        var alignment = reader.Table(table, "alignment", "presentation.table");
        reader.CheckKeys(alignment, "presentation.table.alignment", "headers", "number", "text", "boolean",
            "date-time", "duration", "other", "mixed");

        ThemePreset? theme = null;
        if (output.TryGetValue("theme", out var setting))
        {
            if (setting is not string identifier || !BuiltInThemes.TryGet(identifier, out theme))
                throw reader.Invalid("output.theme", "expected a built-in theme identifier.");
        }

        var preferences = new Preferences
        {
            ThemeIsExplicit = theme is not null,
            Background = reader.Choice(output, "background", "output", "terminal", "theme"),
            Colour = reader.Choice(output, "colour", "output", "auto", "always", "never"),
            Characters = reader.Choice(output, "characters", "output", "auto", "unicode", "ascii"),
            Motion = reader.Choice(output, "motion", "output", "auto", "always", "never"),
            MultilineSpacing = reader.Boolean(output, "multiline-spacing", "output", true),
            AutoActivityAfterMs = reader.ActivityDelay(output),
            TextAlignment = reader.Choice(text, "alignment", "presentation.text", "left", "center", "right", "justify"),
            HeaderAlignment = reader.Choice(alignment, "headers", "presentation.table.alignment", "center", "left", "right"),
            CellAlignment = new TableAlignment(
                reader.CellAlignment(alignment, "number", "right"),
                reader.CellAlignment(alignment, "text", "left"),
                reader.CellAlignment(alignment, "boolean", "left"),
                reader.CellAlignment(alignment, "date-time", "left"),
                reader.CellAlignment(alignment, "duration", "left"),
                reader.CellAlignment(alignment, "other", "left"),
                reader.CellAlignment(alignment, "mixed", "left")),
            Overrides = reader.Tokens(reader.Table(root, "tokens", ""))
        };
        return new OutputConfiguration(preferences, theme);
    }

    /// <summary>
    /// Selects the automatic theme from a terminal background already known to the host.
    /// </summary>
    /// <param name="background">The terminal's default RGB in #RRGGBB form, or null when unavailable.</param>
    /// <returns>The preferences with the chosen automatic palette. An explicit theme is preserved.</returns>
    /// <exception cref="ArgumentException">The supplied background is not a valid RGB colour.</exception>
    public OutputConfiguration WithTerminalBackground(string? background)
    {
        if (background is not null && !BuiltInThemes.IsRgb(background))
            throw new ArgumentException("Expected a terminal background in #RRGGBB form.", nameof(background));

        if (_preferences.ThemeIsExplicit)
            return this;

        var selected = BuiltInThemes.Select(background);
        return ReferenceEquals(_theme, selected) ? this : new OutputConfiguration(_preferences, selected);
    }

    /// <summary>Applies an adapter's explicit command-line options to this session only.</summary>
    internal OutputConfiguration WithOverrides(string? colour = null, bool ascii = false)
    {
        if (colour is not (null or "auto" or "always" or "never"))
            throw new ArgumentOutOfRangeException(nameof(colour));
        if (colour is null && !ascii)
            return this;

        return new OutputConfiguration(_preferences with
        {
            Colour = colour ?? Colour,
            Characters = ascii ? "ascii" : Characters
        }, _theme);
    }

    /// <summary>Gets the policy for enabling terminal colours.</summary>
    internal string Colour => _preferences.Colour;
    /// <summary>Gets the preference for Unicode or ASCII presentation.</summary>
    internal string Characters => _preferences.Characters;
    /// <summary>Gets the policy for live motion and terminal redraws.</summary>
    internal string Motion => _preferences.Motion;
    /// <summary>Gets the chosen background for the painted region.</summary>
    internal string Background => _preferences.Background;
    /// <summary>Gets the default alignment for ordinary text.</summary>
    internal string TextAlignment => _preferences.TextAlignment;
    /// <summary>Gets the default alignment for table column headers.</summary>
    internal string HeaderAlignment => _preferences.HeaderAlignment;
    /// <summary>Indicates whether multiline replies receive surrounding spacing.</summary>
    internal bool MultilineSpacing => _preferences.MultilineSpacing;
    /// <summary>Gets the delay before automatic activity starts, or null when it is disabled.</summary>
    internal long? AutoActivityAfterMs => _preferences.AutoActivityAfterMs;
    /// <summary>Gets the selected theme's reference background, or null for a terminal-default theme.</summary>
    internal string? ThemeBackground => _theme?.ReferenceBackground;

    /// <summary>Resolves a token through explicit overrides, the selected palette or terminal defaults.</summary>
    internal string? GetToken(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (_preferences.Overrides.TryGetValue(name, out string? chosen))
            return chosen;
        if (!BuiltInThemes.StandardTokens.Contains(name))
            throw new ArgumentException($"Colour token '{name}' is not configured.", nameof(name));
        return _theme?.Tokens[name];
    }

    /// <summary>Gets the configured table cell alignment for the captured column category.</summary>
    internal string AlignmentFor(TableColumnCategory category) => category switch
    {
        TableColumnCategory.Number => _preferences.CellAlignment.Number,
        TableColumnCategory.Text => _preferences.CellAlignment.Text,
        TableColumnCategory.Boolean => _preferences.CellAlignment.Boolean,
        TableColumnCategory.DateTime => _preferences.CellAlignment.DateTime,
        TableColumnCategory.Duration => _preferences.CellAlignment.Duration,
        TableColumnCategory.Other => _preferences.CellAlignment.Other,
        TableColumnCategory.Mixed => _preferences.CellAlignment.Mixed,
        _ => throw new ArgumentOutOfRangeException(nameof(category))
    };

    private sealed record Preferences
    {
        /// <summary>Indicates whether the caller chose the palette instead of relying on terminal matching.</summary>
        internal bool ThemeIsExplicit { get; init; }
        /// <summary>Stores the background policy selected for the rendered region.</summary>
        internal string Background { get; init; } = "terminal";
        /// <summary>Stores the preference for terminal colour.</summary>
        internal string Colour { get; init; } = "auto";
        /// <summary>Stores the repertoire used to select Unicode or ASCII glyphs.</summary>
        internal string Characters { get; init; } = "auto";
        /// <summary>Stores the preference for live animation and redraws.</summary>
        internal string Motion { get; init; } = "auto";
        /// <summary>Stores whether multiline output receives surrounding spacing.</summary>
        internal bool MultilineSpacing { get; init; } = true;
        /// <summary>Stores the automatic activity threshold, or null when activity is disabled.</summary>
        internal long? AutoActivityAfterMs { get; init; } = 500;
        /// <summary>Stores the fallback alignment for ordinary text.</summary>
        internal string TextAlignment { get; init; } = "left";
        /// <summary>Stores the fallback alignment for table headings.</summary>
        internal string HeaderAlignment { get; init; } = "center";
        /// <summary>Stores alignment preferences for each classified table column.</summary>
        internal TableAlignment CellAlignment { get; init; } = new("right", "left", "left", "left", "left", "left", "left");
        /// <summary>Stores explicit token choices that override palette defaults.</summary>
        internal ImmutableDictionary<string, string> Overrides { get; init; } = ImmutableDictionary<string, string>.Empty;
    }

    private sealed record TableAlignment(
        string Number, string Text, string Boolean, string DateTime, string Duration, string Other, string Mixed);

    private sealed class ConfigurationReader(string path)
    {
        private static readonly ConfigurationTable Empty = new(StringComparer.Ordinal);
        private static readonly UTF8Encoding StrictUtf8 = new(false, true);

        /// <summary>Reads the configuration file as strict UTF-8 TOML and wraps parsing or file access errors.</summary>
        internal ConfigurationTable Read()
        {
            try
            {
                return ConfigurationToml.Read(File.ReadAllText(path, StrictUtf8), path);
            }
            catch (Exception error) when (error is TomlException or IOException or UnauthorizedAccessException or DecoderFallbackException)
            {
                throw new OutputConfigurationException(path, key: null, error.Message, error);
            }
        }

        /// <summary>Rejects settings outside the accepted keys for the named section.</summary>
        internal void CheckKeys(ConfigurationTable table, string prefix, params string[] allowed)
        {
            foreach (string key in table.Keys)
            {
                if (!allowed.Contains(key, StringComparer.Ordinal))
                    throw Invalid(Qualified(prefix, key), "unknown setting.");
            }
        }

        /// <summary>Returns a named table or an empty table when the setting is absent.</summary>
        internal ConfigurationTable Table(ConfigurationTable parent, string name, string prefix)
        {
            if (!parent.TryGetValue(name, out var value))
                return Empty;
            return value as ConfigurationTable ?? throw Invalid(Qualified(prefix, name), "expected a table.");
        }

        /// <summary>Reads one of the allowed values, using the fallback when the setting is absent.</summary>
        internal string Choice(ConfigurationTable table, string key, string prefix, string fallback, params string[] alternatives)
        {
            if (!table.TryGetValue(key, out var value))
                return fallback;
            if (value is string choice && (choice == fallback || alternatives.Contains(choice, StringComparer.Ordinal)))
                return choice;
            throw Invalid(Qualified(prefix, key), $"expected one of {string.Join(", ", alternatives.Prepend(fallback))}.");
        }

        /// <summary>Reads a Boolean setting or its default if absent.</summary>
        internal bool Boolean(ConfigurationTable table, string key, string prefix, bool fallback)
        {
            if (!table.TryGetValue(key, out var value))
                return fallback;
            return value is bool flag ? flag : throw Invalid(Qualified(prefix, key), "expected a Boolean.");
        }

        /// <summary>Reads a nonnegative activity delay and converts false into a disabled threshold.</summary>
        internal long? ActivityDelay(ConfigurationTable output)
        {
            if (!output.TryGetValue("auto-activity-after-ms", out var value))
                return 500;
            return value switch
            {
                false => null,
                long delay when delay >= 0 => delay,
                _ => throw Invalid("output.auto-activity-after-ms", "expected a nonnegative integer or false.")
            };
        }

        /// <summary>Reads a table alignment supported for the named semantic category.</summary>
        internal string CellAlignment(ConfigurationTable table, string key, string fallback) =>
            fallback == "right" ? Choice(table, key, "presentation.table.alignment", fallback, "left", "center")
                : Choice(table, key, "presentation.table.alignment", fallback, "center", "right");

        /// <summary>Validates token values and normalizes RGB colours for palette resolution.</summary>
        internal ImmutableDictionary<string, string> Tokens(ConfigurationTable table)
        {
            var tokens = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);
            foreach (var (key, value) in table)
            {
                if (value is string rgb && BuiltInThemes.IsRgb(rgb))
                    tokens.Add(key, rgb.ToUpperInvariant());
                else if (value is "terminal-default" && key != BuiltInThemes.LiteralBackground)
                    tokens.Add(key, "terminal-default");
                else
                    throw Invalid($"tokens.{key}", key == BuiltInThemes.LiteralBackground
                        ? "expected a colour in #RRGGBB form."
                        : "expected a colour in #RRGGBB form or terminal-default.");
            }
            return tokens.ToImmutable();
        }

        /// <summary>Creates an error that identifies the setting and configuration file.</summary>
        internal OutputConfigurationException Invalid(string key, string reason) => new(path, key, reason);

        private static string Qualified(string prefix, string key) => prefix.Length == 0 ? key : $"{prefix}.{key}";
    }
}

/// <summary>Reports the location and cause of invalid output preferences.</summary>
public sealed class OutputConfigurationException : FormatException
{
    /// <summary>Records the configuration path, optional setting key and original validation failure.</summary>
    internal OutputConfigurationException(string path, string? key, string reason, Exception? inner = null)
        : base(key is null ? $"{path}: {reason}" : $"{path}: {key}: {reason}", inner)
    {
        Path = path;
        Key = key;
        Reason = reason;
    }

    /// <summary>Gets the path of the configuration file.</summary>
    public string Path { get; }

    /// <summary>Gets the key associated with the error, when identifiable.</summary>
    public string? Key { get; }

    /// <summary>Gets the reason the configuration could not be used.</summary>
    public string Reason { get; }
}
