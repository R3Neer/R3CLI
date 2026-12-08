using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Dropcheck;

internal sealed record FileDeclaration(string Path, long Size, byte[] Sha256);
internal sealed record Manifest(string Title, string Version, DateTimeOffset CreatedAt, DateOnly DeliveryDate,
    TimeOnly Cutoff, string Directory, long TotalSize, IReadOnlyList<FileDeclaration> Files);

internal sealed class ManifestException(string message, Exception? inner = null) : Exception(message, inner);

internal static partial class ManifestReader
{
    internal static Manifest Read(string path)
    {
        try
        {
            string fullPath = Path.GetFullPath(path);
            using var stream = File.OpenRead(fullPath);
            using var document = JsonDocument.Parse(stream);
            return Parse(document.RootElement, Path.GetDirectoryName(fullPath)!);
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException or OverflowException)
        {
            throw new ManifestException(error is OverflowException
                ? "The total declared size exceeds a signed 64-bit byte count."
                : error.Message, error);
        }
    }

    private static Manifest Parse(JsonElement root, string directory)
    {
        string title = RequireText(root, "title");
        if (title.Any(character => char.IsControl(character) || character is '\u2028' or '\u2029'))
            throw new ManifestException("The 'title' field must be a single line without control characters.");
        string version = RequireText(root, "version");
        if (!SemVer().IsMatch(version))
            throw new ManifestException("The 'version' field must be a semantic version.");

        string createdAt = RequireText(root, "createdAt");
        if (!TimestampPattern().IsMatch(createdAt) || createdAt.EndsWith("-00:00", StringComparison.Ordinal)
            || !DateTimeOffset.TryParse(createdAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var timestamp))
            throw new ManifestException("The 'createdAt' field must be a timestamp with an explicit offset.");

        if (!DateOnly.TryParseExact(RequireText(root, "deliveryDate"), "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            throw new ManifestException("The 'deliveryDate' field must be an ISO date.");

        if (!TimeOnly.TryParseExact(RequireText(root, "cutoff"), ["HH:mm:ss", "HH:mm:ss.FFFFFFF"],
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
            throw new ManifestException("The 'cutoff' field must be an ISO local time.");

        if (!root.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array
            || files.GetArrayLength() == 0)
            throw new ManifestException("The 'files' field must be a nonempty array.");

        var declarations = new List<FileDeclaration>(files.GetArrayLength());
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long totalSize = 0;
        foreach (var file in files.EnumerateArray())
        {
            string relativePath = RequireText(file, "path");
            if (relativePath.Contains('\\') || relativePath.Contains(':') || relativePath.Any(char.IsControl)
                || relativePath.Split('/').Any(segment => segment is "" or "." or ".."))
                throw new ManifestException("Each file path must use nonempty, safe relative segments separated by '/'.");

            if (!paths.Add(relativePath))
                throw new ManifestException($"Duplicate file path '{relativePath}'.");

            if (!file.TryGetProperty("size", out var sizeField) || sizeField.ValueKind != JsonValueKind.Number
                || !sizeField.TryGetInt64(out long size) || size < 0)
                throw new ManifestException($"The size for '{relativePath}' must be a nonnegative signed 64-bit integer.");

            string sha256 = RequireText(file, "sha256");
            if (sha256.Length != 64 || !sha256.All(char.IsAsciiHexDigit))
                throw new ManifestException($"The SHA-256 for '{relativePath}' must be 64 hexadecimal digits.");

            totalSize = checked(totalSize + size);
            declarations.Add(new FileDeclaration(relativePath, size, Convert.FromHexString(sha256)));
        }

        foreach (string path in paths)
        {
            for (int slash = path.IndexOf('/'); slash >= 0; slash = path.IndexOf('/', slash + 1))
            {
                if (paths.Contains(path[..slash]))
                    throw new ManifestException($"A declared file is an ancestor of '{path}'.");
            }
        }

        return new Manifest(title, version, timestamp, date, time, directory, totalSize, declarations);
    }

    private static string RequireText(JsonElement item, string field)
    {
        if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty(field, out var value)
            && value.ValueKind == JsonValueKind.String && value.GetString() is { } text
            && !string.IsNullOrWhiteSpace(text))
            return text;

        throw new ManifestException($"The '{field}' field must be a nonblank string.");
    }

    // Numeric prerelease identifiers disallow leading zeroes, while build identifiers allow them.
    [GeneratedRegex(@"\A(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)(?:-(?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)(?:\.(?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*))*)?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex SemVer();

    [GeneratedRegex(@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?(?:Z|[+-][0-9]{2}:[0-9]{2})\z", RegexOptions.CultureInvariant)]
    private static partial Regex TimestampPattern();
}
