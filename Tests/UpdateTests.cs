using System.Security.Cryptography;
using System.Text.Json;
using BTChargeIndicator.Services;

internal static class UpdateTests
{
    internal static async Task RunAsync()
    {
        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
        var assembly = typeof(UpdateService).Assembly;
        var version = assembly.GetName().Version!.ToString(3);
        var name = UpdateService.FileName;
        var assetPath = Environment.GetEnvironmentVariable("BT_TEST_PACKAGE") ?? assembly.Location;
        var data = await File.ReadAllBytesAsync(assetPath);
        var hash = Convert.ToHexString(SHA256.HashData(data));
        var url = $"{UpdateService.Releases}/download/v{version}/{name}";
        ReleaseInfo Parse(string link, string digest, bool preview = false) => UpdateService.Parse(
            JsonSerializer.SerializeToElement(new
            {
                tag_name = "v" + version, draft = false, prerelease = preview,
                assets = new[] { new { name, browser_download_url = link, digest, size = data.Length } }
            }));
        var release = Parse(url, "sha256:" + hash);
        Check(release.Asset != null && release.Version.ToString() == version, "Valid release digest");
        Check(Parse(url + ".old", "sha256:" + hash).Asset is null && Parse(url, "sha256:bad").Asset is null,
            "Do not install an unexpected asset or invalid digest");
        try { Parse(url, "sha256:" + hash, true); throw new InvalidOperationException("Accepted preview"); }
        catch (InvalidDataException) { }

        var folder = Directory.CreateTempSubdirectory("BTCharge-test-");
        var target = Path.Combine(folder.FullName, name);
        try
        {
            async Task<PendingUpdate> Stage(ReleaseInfo r) =>
                await PendingUpdate.StageAsync(r, new MemoryStream(data), target, CancellationToken.None);
            try
            {
                using var bad = await Stage(Parse(url, "sha256:" + new string('0', 64)));
                throw new InvalidOperationException("Wrong digest accepted");
            }
            catch (InvalidDataException) { }
            Check(folder.GetFiles().Length == 0, "No rejected download left behind");
            using (var canceled = await Stage(release)) { }
            Check(folder.GetFiles().Length == 0, "Cancel removes download");
            using (var changed = await Stage(release))
            {
                File.AppendAllText(folder.GetFiles("*.tmp").Single().FullName, "changed");
                try { changed.Install(); throw new InvalidOperationException("Changed package accepted"); }
                catch (InvalidDataException) { }
            }
            if (Environment.GetEnvironmentVariable("BT_TEST_OLD_EXE") is { } old)
            {
                File.Copy(old, target);
                using var ready = await Stage(release);
                ready.Install();
                Check(File.ReadAllBytes(target).SequenceEqual(data) &&
                      File.ReadAllBytes(folder.GetFiles("*.bak").Single().FullName).SequenceEqual(File.ReadAllBytes(old)),
                    "Replace and keep the original");
                Console.WriteLine("Portable replacement and backup passed.");
            }
        }
        finally { folder.Delete(recursive: true); }
        Console.WriteLine("Release metadata, staging, cancellation and integrity tests passed.");
    }
}
