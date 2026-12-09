using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;

namespace R3Cli.Configuration;

/// <summary>Defines a named colour palette's family, reference background and token assignments.</summary>
/// <param name="Family">The palette family used in preference order when candidates tie.</param>
/// <param name="ReferenceBackground">The terminal background used when evaluating palette similarity.</param>
/// <param name="Tokens">The eight required presentation colours by token name.</param>
internal sealed record ThemePreset(
    string Family, string ReferenceBackground, ImmutableDictionary<string, string> Tokens);

/// <summary>Loads the embedded theme catalogue and selects suitable palettes for terminal backgrounds.</summary>
internal static class BuiltInThemes
{
    /// <summary>Names the embedded JSON resource containing the built-in palettes.</summary>
    internal const string ResourceName = "R3Cli.BuiltInThemes.json";
    /// <summary>Names the token for ordinary text foreground.</summary>
    internal const string Foreground = "text.foreground";
    /// <summary>Names the token for the literal block background.</summary>
    internal const string LiteralBackground = "literal-block.background";

    /// <summary>Lists the eight tokens that every built-in palette defines.</summary>
    internal static readonly ImmutableHashSet<string> StandardTokens = ImmutableHashSet.Create(
        StringComparer.Ordinal, Foreground, "subtext.foreground", "title.foreground", "accent.foreground",
        "success.symbol.foreground", "warning.symbol.foreground", "failure.symbol.foreground", LiteralBackground);

    private static readonly Lazy<ImmutableDictionary<string, ThemePreset>> Catalog = new(ReadCatalog);

    /// <summary>Looks up a palette by its exact catalogue name.</summary>
    internal static bool TryGet(string name, out ThemePreset? theme) => Catalog.Value.TryGetValue(name, out theme);

    /// <summary>Checks whether the value is an RGB colour in #RRGGBB form.</summary>
    internal static bool IsRgb(string? value) =>
        value is { Length: 7 } && value[0] == '#' && value.Skip(1).All(char.IsAsciiHexDigit);

    /// <summary>Selects the closest palette that meets the contrast target, or returns null when none qualifies.</summary>
    internal static ThemePreset? Select(string? terminalBackground)
    {
        if (!IsRgb(terminalBackground))
            return null;

        var background = LinearRgb.FromHex(terminalBackground!);
        var reference = background.ToOklab();
        return Catalog.Value
            .Where(item => HasContrast(item.Value, background.Luminance))
            .OrderBy(item => reference.SquaredDistanceTo(LinearRgb.FromHex(item.Value.ReferenceBackground).ToOklab()))
            .ThenByDescending(item => item.Value.Family == "Catppuccin")
            .ThenBy(item => item.Key, StringComparer.Ordinal)
            .Select(item => item.Value)
            .FirstOrDefault();
    }

    private static bool HasContrast(ThemePreset preset, double background)
    {
        const double target = 4.5;
        double text = LinearRgb.FromHex(preset.Tokens[Foreground]).Luminance;
        double panel = LinearRgb.FromHex(preset.Tokens[LiteralBackground]).Luminance;
        return Contrast(text, panel) >= target && preset.Tokens
            .Where(token => token.Key != LiteralBackground)
            .All(token => Contrast(LinearRgb.FromHex(token.Value).Luminance, background) >= target);
    }

    // WCAG relative luminance contrast https://www.w3.org/TR/WCAG22/#dfn-contrast-ratio
    private static double Contrast(double foreground, double background) =>
        (Math.Max(foreground, background) + 0.05) / (Math.Min(foreground, background) + 0.05);

    private static ImmutableDictionary<string, ThemePreset> ReadCatalog()
    {
        using var resource = typeof(BuiltInThemes).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("The built-in theme catalogue is missing.");
        using var document = JsonDocument.Parse(resource);
        var themes = ImmutableDictionary.CreateBuilder<string, ThemePreset>(StringComparer.Ordinal);
        foreach (var preset in document.RootElement.EnumerateObject())
        {
            var tokens = preset.Value.GetProperty("tokens").EnumerateObject().ToImmutableDictionary(
                token => token.Name, token => ReadRgb(token.Value), StringComparer.Ordinal);
            if (!StandardTokens.SetEquals(tokens.Keys))
                throw new InvalidOperationException($"Built-in theme '{preset.Name}' must define all eight standard tokens.");

            string family = preset.Value.GetProperty("family").GetString()
                ?? throw new InvalidOperationException($"Built-in theme '{preset.Name}' needs a family.");
            var background = ReadRgb(preset.Value.GetProperty("reference-background"));
            themes.Add(preset.Name, new ThemePreset(family, background, tokens));
        }
        return themes.ToImmutable();
    }

    private static string ReadRgb(JsonElement element)
    {
        string? value = element.GetString();
        return IsRgb(value) ? value!.ToUpperInvariant()
            : throw new InvalidOperationException("A built-in theme has a malformed RGB colour.");
    }

    private readonly record struct LinearRgb(double Red, double Green, double Blue)
    {
        /// <summary>Computes the relative luminance used in contrast comparisons.</summary>
        internal double Luminance => 0.2126 * Red + 0.7152 * Green + 0.0722 * Blue;

        /// <summary>Converts an RGB hex colour to linear channel intensities.</summary>
        internal static LinearRgb FromHex(string hex) =>
            new(ToLinear(hex.AsSpan(1, 2)), ToLinear(hex.AsSpan(3, 2)), ToLinear(hex.AsSpan(5, 2)));

        private static double ToLinear(ReadOnlySpan<char> hex)
        {
            double channel = byte.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);
        }

        // Linear sRGB to Oklab, Björn Ottosson https://bottosson.github.io/posts/oklab/
        /// <summary>Projects the linear colour into Oklab for perceptual distance comparisons.</summary>
        internal Oklab ToOklab()
        {
            double longResponse = Math.Cbrt(0.4122214708 * Red + 0.5363325363 * Green + 0.0514459929 * Blue);
            double mediumResponse = Math.Cbrt(0.2119034982 * Red + 0.6806995451 * Green + 0.1073969566 * Blue);
            double shortResponse = Math.Cbrt(0.0883024619 * Red + 0.2817188376 * Green + 0.6299787005 * Blue);
            return new Oklab(
                0.2104542553 * longResponse + 0.7936177850 * mediumResponse - 0.0040720468 * shortResponse,
                1.9779984951 * longResponse - 2.4285922050 * mediumResponse + 0.4505937099 * shortResponse,
                0.0259040371 * longResponse + 0.7827717662 * mediumResponse - 0.8086757660 * shortResponse);
        }
    }

    private readonly record struct Oklab(double Lightness, double A, double B)
    {
        /// <summary>Computes squared perceptual distance without a square root when ranking candidates.</summary>
        internal double SquaredDistanceTo(Oklab other)
        {
            double lightness = Lightness - other.Lightness;
            double a = A - other.A;
            double b = B - other.B;
            return lightness * lightness + a * a + b * b;
        }
    }
}
