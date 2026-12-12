using System.Diagnostics;
using System.Security.Cryptography;

namespace BTChargeIndicator.Services;

internal sealed class PendingUpdate : IDisposable
{
    private readonly string _target;
    private readonly string _temp;
    public ReleaseInfo Release { get; }

    private PendingUpdate(ReleaseInfo release, string target)
    {
        Release = release;
        _target = target;
        _temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
    }

    public static bool CanInstall => Environment.ProcessPath is { } path && IsPortable(path);
    internal static bool IsPortable(string path) =>
        Path.GetFileName(path).Equals(UpdateService.FileName, StringComparison.OrdinalIgnoreCase)
        && !path.Contains(@"\WinGet\Packages\", StringComparison.OrdinalIgnoreCase)
        && !path.Contains("L1GHTSHAPER.BTChargeIndicator_", StringComparison.OrdinalIgnoreCase)
        && !File.Exists(Path.ChangeExtension(path, ".dll"))
        && File.Exists(path) && !File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);

    internal static async Task<PendingUpdate> StageAsync(ReleaseInfo release, Stream input,
        string target, CancellationToken token)
    {
        var asset = release.Asset ?? throw new InvalidDataException();
        var update = new PendingUpdate(release, target);
        try
        {
            await using (var output = new FileStream(update._temp, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 81920, FileOptions.Asynchronous))
            {
                var buffer = new byte[81920];
                int count;
                while ((count = await input.ReadAsync(buffer, token)) > 0)
                {
                    if (output.Position + count > asset.Size) throw new InvalidDataException("Oversized file.");
                    await output.WriteAsync(buffer.AsMemory(0, count), token);
                }
            }
            update.Verify();
            return update;
        }
        catch
        {
            update.Dispose();
            throw;
        }
    }

    private void Verify()
    {
        var asset = Release.Asset!;
        using var file = File.OpenRead(_temp);
        if (file.Length != asset.Size ||
            !Convert.ToHexString(SHA256.HashData(file)).Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Unexpected size or SHA-256.");
        var info = FileVersionInfo.GetVersionInfo(_temp);
        if (info.FileVersion != $"{Release.Version}.0" ||
            !string.Equals(info.OriginalFilename, "BTChargeIndicator.dll", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Unexpected executable version or name.");
    }

    public void Install()
    {
        // Never consume a file recovered from disk on a subsequent launch.
        // Validate against the original in-memory GitHub metadata again at exit.
        Verify();
        if (!IsPortable(_target)) throw new InvalidOperationException();
        var current = FileVersionInfo.GetVersionInfo(_target).FileVersion;
        if (!Version.TryParse(current, out var version) || Release.Version <= version)
            throw new InvalidDataException("Target version changed.");
        var backup = $"{_target}.{version}.bak";
        if (Path.Exists(backup)) throw new IOException("Backup already exists.");
        File.Replace(_temp, _target, backup);
    }

    public void Dispose()
    {
        try { File.Delete(_temp); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLogger.Error("Could not remove staged update.", ex);
        }
    }
}
