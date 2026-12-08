using System.Collections.Immutable;
using System.Text;
using Tomlyn;
using Tomlyn.Model;
using R3Cli.Configuration;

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

    /// <summary>Loads and validates output preferences from a TOML file.</summary>
    /// <remarks>The built-in preferences supply any keys omitted from the file.</remarks>
    /// <param name="path">The path to the TOML configuration file.</param>
    /// <exception cref="OutputConfigurationException">The configuration cannot be parsed or contains an unsupported setting.</exception>
    public static OutputConfiguration Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string source = Path.GetFullPath(path);
        var reader = new ConfigurationReader(source);
        TomlTable root = reader.Read();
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

    internal string Colour => _preferences.Colour;
    internal string Characters => _preferences.Characters;
    internal string Motion => _preferences.Motion;
    internal string Background => _preferences.Background;
    internal string TextAlignment => _preferences.TextAlignment;
    internal string HeaderAlignment => _preferences.HeaderAlignment;
    internal bool MultilineSpacing => _preferences.MultilineSpacing;
    internal long? AutoActivityAfterMs => _preferences.AutoActivityAfterMs;
    internal string? ThemeBackground => _theme?.ReferenceBackground;

    internal string? GetToken(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (_preferences.Overrides.TryGetValue(name, out string? chosen))
            return chosen;
        if (!BuiltInThemes.StandardTokens.Contains(name))
            throw new ArgumentException($"Colour token '{name}' is not configured.", nameof(name));
        return _theme?.Tokens[name];
    }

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

    private sealed class Preferences
    {
        internal bool ThemeIsExplicit { get; init; }
        internal string Background { get; init; } = "terminal";
        internal string Colour { get; init; } = "auto";
        internal string Characters { get; init; } = "auto";
        internal string Motion { get; init; } = "auto";
        internal bool MultilineSpacing { get; init; } = true;
        internal long? AutoActivityAfterMs { get; init; } = 500;
        internal string TextAlignment { get; init; } = "left";
        internal string HeaderAlignment { get; init; } = "center";
        internal TableAlignment CellAlignment { get; init; } = new("right", "left", "left", "left", "left", "left", "left");
        internal ImmutableDictionary<string, string> Overrides { get; init; } = ImmutableDictionary<string, string>.Empty;
    }

    private sealed record TableAlignment(
        string Number, string Text, string Boolean, string DateTime, string Duration, string Other, string Mixed);

    private sealed class ConfigurationReader(string path)
    {
        private static readonly TomlTable Empty = new();
        private static readonly UTF8Encoding StrictUtf8 = new(false, true);

        internal TomlTable Read()
        {
            try
            {
                return Toml.ToModel(File.ReadAllText(path, StrictUtf8), path);
            }
            catch (Exception error) when (error is TomlException or IOException or UnauthorizedAccessException or DecoderFallbackException)
            {
                throw new OutputConfigurationException(path, key: null, error.Message, error);
            }
        }

        internal void CheckKeys(TomlTable table, string prefix, params string[] allowed)
        {
            foreach (string key in table.Keys)
            {
                if (!allowed.Contains(key, StringComparer.Ordinal))
                    throw Invalid(Qualified(prefix, key), "unknown setting.");
            }
        }

        internal TomlTable Table(TomlTable parent, string name, string prefix)
        {
            if (!parent.TryGetValue(name, out var value))
                return Empty;
            return value as TomlTable ?? throw Invalid(Qualified(prefix, name), "expected a table.");
        }

        internal string Choice(TomlTable table, string key, string prefix, string fallback, params string[] alternatives)
        {
            if (!table.TryGetValue(key, out var value))
                return fallback;
            if (value is string choice && (choice == fallback || alternatives.Contains(choice, StringComparer.Ordinal)))
                return choice;
            throw Invalid(Qualified(prefix, key), $"expected one of {string.Join(", ", alternatives.Prepend(fallback))}.");
        }

        internal bool Boolean(TomlTable table, string key, string prefix, bool fallback)
        {
            if (!table.TryGetValue(key, out var value))
                return fallback;
            return value is bool flag ? flag : throw Invalid(Qualified(prefix, key), "expected a Boolean.");
        }

        internal long? ActivityDelay(TomlTable output)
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

        internal string CellAlignment(TomlTable table, string key, string fallback) =>
            fallback == "right" ? Choice(table, key, "presentation.table.alignment", fallback, "left", "center")
                : Choice(table, key, "presentation.table.alignment", fallback, "center", "right");

        internal ImmutableDictionary<string, string> Tokens(TomlTable table)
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

        internal OutputConfigurationException Invalid(string key, string reason) => new(path, key, reason);

        private static string Qualified(string prefix, string key) => prefix.Length == 0 ? key : $"{prefix}.{key}";
    }
}

/// <summary>Reports the location and cause of invalid output preferences.</summary>
public sealed class OutputConfigurationException : FormatException
{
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
