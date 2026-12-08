using R3Cli;

namespace Dropcheck;

internal static class ReportData
{
    internal static string Encode(DeliveryReport report)
    {
        var manifest = report.Manifest;
        var data = StructuredResult.Capture(new Dictionary<string, object?>
        {
            ["operation"] = report.Operation == Operation.Inspect ? "inspect" : "verify",
            ["kind"] = report.Kind,
            ["title"] = manifest.Title,
            ["release"] = new SemanticVersion(manifest.Version),
            ["createdAt"] = new Timestamp(manifest.CreatedAt),
            ["deliveryDate"] = new CalendarDate(manifest.DeliveryDate),
            ["cutoff"] = new TimeOfDay(manifest.Cutoff),
            ["totalSize"] = new ByteSize(manifest.TotalSize),
            ["files"] = report.Files.Select(FileFields)
        });

        return new StructuredResult(data).ToJson();
    }

    internal static IReadOnlyDictionary<string, object?> FileFields(FileResult file) =>
        new Dictionary<string, object?>
        {
            ["path"] = file.File.Path,
            ["size"] = new ByteSize(file.File.Size),
            ["sha256"] = new BinaryData(file.File.Sha256),
            ["kind"] = file.Kind,
            ["code"] = file.Code
        };
}
