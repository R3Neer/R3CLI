using System.Security.Cryptography;

namespace Dropcheck;

internal enum FileState { Declared, Verified, Missing, Mismatch, Unreadable }

internal sealed record FileResult(FileDeclaration File, FileState State, string? Code = null, long BytesRead = 0)
{
    internal string Kind => State.ToString().ToLowerInvariant();
}

internal sealed record DeliveryReport(Manifest Manifest, Operation Operation, IReadOnlyList<FileResult> Files)
{
    internal bool HasIssues => Files.Any(file => file.Code is not null);
    internal string Kind => Operation == Operation.Inspect ? "inspection" : HasIssues ? "issues" : "verified";
}

internal static class Delivery
{
    internal static DeliveryReport Inspect(Manifest manifest) =>
        new(manifest, Operation.Inspect, manifest.Files.Select(file => new FileResult(file, FileState.Declared)).ToArray());

    internal static FileResult Verify(string directory, FileDeclaration file)
    {
        try
        {
            string path = directory;
            foreach (string segment in file.Path.Split('/'))
            {
                if (HasPathAlias(segment) || !IsPlainDirectory(path))
                    return new(file, FileState.Unreadable, "File.Unreadable");
                path = Path.Join(path, segment);
            }

            if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                return new(file, FileState.Unreadable, "File.Unreadable");

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: 64 * 1024, FileOptions.SequentialScan);
            if (stream.Length != file.Size)
                return new(file, FileState.Mismatch, "File.SizeMismatch");

            byte[] checksum = SHA256.HashData(stream);
            if (stream.Position != file.Size)
                return new(file, FileState.Mismatch, "File.SizeMismatch", stream.Position);

            return checksum.AsSpan().SequenceEqual(file.Sha256)
                ? new(file, FileState.Verified, BytesRead: stream.Position)
                : new(file, FileState.Mismatch, "File.HashMismatch", stream.Position);
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return new(file, FileState.Missing, "File.Missing");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException)
        {
            return new(file, FileState.Unreadable, "File.Unreadable");
        }
    }

    // Win32 treats trailing dots and spaces as aliases and can open device names as file paths.
    private static bool HasPathAlias(string segment)
    {
        if (!OperatingSystem.IsWindows())
            return false;
        if (segment.EndsWith('.') || segment.EndsWith(' ') || segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return true;

        string stem = segment.Split('.', 2)[0].TrimEnd().ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$"
            || stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal))
                && stem[3] is >= '0' and <= '9' or '¹' or '²' or '³';
    }

    private static bool IsPlainDirectory(string path)
    {
        const FileAttributes mask = FileAttributes.Directory | FileAttributes.ReparsePoint;
        return (File.GetAttributes(path) & mask) == FileAttributes.Directory;
    }
}
