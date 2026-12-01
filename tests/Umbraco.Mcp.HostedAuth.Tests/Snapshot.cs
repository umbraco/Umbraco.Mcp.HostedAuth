using System.Runtime.CompilerServices;

namespace Umbraco.Mcp.HostedAuth.Tests;

/// <summary>
/// Minimal snapshot testing. Compares text with the committed
/// <c>Snapshots/{TestFile}.{TestMethod}.verified.txt</c> next to the test source.
/// </summary>
/// <remarks>
/// On a mismatch (or a missing snapshot) the actual text is written to a
/// <c>.received.txt</c> file beside it and the test fails. To accept it, rename
/// the received file over the verified one, or run the tests with
/// <c>UPDATE_SNAPSHOTS=1</c> to write every verified file directly.
/// </remarks>
internal static class Snapshot
{
    public static void Match(
        string actual,
        string? name = null,
        [CallerFilePath] string testFile = "",
        [CallerMemberName] string testMethod = "")
    {
        string directory = Path.Combine(Path.GetDirectoryName(testFile)!, "Snapshots");
        string stem = $"{Path.GetFileNameWithoutExtension(testFile)}.{name ?? testMethod}";
        string verifiedPath = Path.Combine(directory, $"{stem}.verified.txt");
        string receivedPath = Path.Combine(directory, $"{stem}.received.txt");

        actual = Normalize(actual);
        Directory.CreateDirectory(directory);

        if (Environment.GetEnvironmentVariable("UPDATE_SNAPSHOTS") == "1")
        {
            File.WriteAllText(verifiedPath, actual);
            File.Delete(receivedPath);
            return;
        }

        string? expected = File.Exists(verifiedPath) ? Normalize(File.ReadAllText(verifiedPath)) : null;
        if (expected == actual)
        {
            File.Delete(receivedPath);
            return;
        }

        File.WriteAllText(receivedPath, actual);
        Assert.Fail(expected is null
            ? $"No snapshot yet. Review {receivedPath} and rename it to {Path.GetFileName(verifiedPath)}."
            : $"Snapshot mismatch. Compare {receivedPath} with {verifiedPath}.\n\nExpected:\n{expected}\nActual:\n{actual}");
    }

    // Line endings and the trailing newline don't count as differences.
    private static string Normalize(string text)
        => text.Replace("\r\n", "\n").TrimEnd('\n') + "\n";
}
