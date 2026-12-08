using R3Cli;
using System.Text.Json;

internal static partial class ContractCases
{
    static JsonElement Describe(IComponent component)
    {
        using var document = JsonDocument.Parse(component.ToJson());
        return document.RootElement.GetProperty("component").Clone();
    }

    static string AwaitOutput(ObservedWriter writer, params string[] expected)
    {
        var captured = "";
        var appeared = SpinWait.SpinUntil(() =>
        {
            captured = writer.Snapshot();
            return expected.All(text => captured.Contains(text, StringComparison.Ordinal));
        }, TimeSpan.FromSeconds(4));
        Check(appeared, $"Timed out waiting for {string.Join(", ", expected)}. Output was {captured}.");
        return captured;
    }

    static void Check(bool success, string message)
    {
        if (!success)
            throw new Exception(message);
    }

    static void Contains(string output, string text) =>
        Check(output.Contains(text, StringComparison.Ordinal), $"Expected output containing '{text}', got {output}.");

    static void Excludes(string output, string text) =>
        Check(!output.Contains(text, StringComparison.Ordinal), $"Unexpected output containing '{text}': {output}");

    static void Reject(Action action, string message)
    {
        try
        {
            action();
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            return;
        }
        throw new Exception(message);
    }

    static void RejectWithoutScope(Action action)
    {
        try
        {
            action();
        }
        catch (InvalidOperationException)
        {
            return;
        }
        throw new Exception("Show must fail with InvalidOperationException when there is no active output scope.");
    }
}
