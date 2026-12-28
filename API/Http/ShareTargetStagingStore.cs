using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace App.API.Http;

public sealed record StagedShareFile(
    string TempPath,
    string OriginalFileName,
    string ContentType,
    long ContentLength
);

public sealed record StagedShareBundle(
    string Token,
    string? Title,
    string? Text,
    string? Url,
    IReadOnlyList<StagedShareFile> Files,
    DateTimeOffset ExpiresAtUtc
);

public interface IShareTargetStagingStore
{
    Task<string> StageFilesAsync(
        string? title,
        string? text,
        string? url,
        IReadOnlyList<IFormFile> files,
        CancellationToken cancellationToken = default
    );

    StagedShareBundle? TryClaimBundle(string token);

    void CleanupBundle(StagedShareBundle bundle);
}

public sealed class ShareTargetStagingStore : IShareTargetStagingStore
{
    private static readonly TimeSpan BundleTtl = TimeSpan.FromMinutes(15);
    private const int MaxBundles = 20;
    public const int MaxFilesPerBundle = 6;
    public const long MaxFileSizeBytes = 25L * 1024 * 1024;

    private static readonly HashSet<string> AllowedExtensions = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        ".png",
        ".jpg",
        ".jpeg",
        ".webp",
        ".heic",
        ".heif",
        ".pdf",
    };

    private readonly string _rootDir = Path.Combine(Path.GetTempPath(), "localroast-share-target");
    private readonly ConcurrentDictionary<string, StagedShareBundle> _bundles = new(
        StringComparer.Ordinal
    );

    public async Task<string> StageFilesAsync(
        string? title,
        string? text,
        string? url,
        IReadOnlyList<IFormFile> files,
        CancellationToken cancellationToken = default
    )
    {
        PruneExpired();

        if (_bundles.Count >= MaxBundles)
        {
            var oldest = _bundles.Values.OrderBy(b => b.ExpiresAtUtc).FirstOrDefault();
            if (oldest is not null && _bundles.TryRemove(oldest.Token, out var evicted))
            {
                CleanupBundle(evicted);
            }
        }

        var token = GenerateToken();
        var bundleDir = Path.Combine(_rootDir, token);
        Directory.CreateDirectory(bundleDir);

        var stagedFiles = new List<StagedShareFile>();
        try
        {
            foreach (var file in files.Take(MaxFilesPerBundle))
            {
                if (file.Length <= 0 || file.Length > MaxFileSizeBytes)
                {
                    continue;
                }

                var safeName = Path.GetFileName(file.FileName ?? "shared-file");
                var ext = Path.GetExtension(safeName);
                if (string.IsNullOrWhiteSpace(ext) || !AllowedExtensions.Contains(ext))
                {
                    continue;
                }

                var tempFileName = $"{Guid.NewGuid():N}{ext.ToLowerInvariant()}";
                var tempPath = Path.Combine(bundleDir, tempFileName);

                await using (var fs = File.Create(tempPath))
                {
                    await file.CopyToAsync(fs, cancellationToken);
                }

                stagedFiles.Add(
                    new StagedShareFile(
                        tempPath,
                        safeName,
                        string.IsNullOrWhiteSpace(file.ContentType)
                            ? "application/octet-stream"
                            : file.ContentType,
                        file.Length
                    )
                );
            }

            if (stagedFiles.Count == 0)
            {
                TryDeleteDirectory(bundleDir);
                return string.Empty;
            }

            var bundle = new StagedShareBundle(
                token,
                title,
                text,
                url,
                stagedFiles,
                DateTimeOffset.UtcNow.Add(BundleTtl)
            );
            _bundles[token] = bundle;
            return token;
        }
        catch
        {
            TryDeleteDirectory(bundleDir);
            throw;
        }
    }

    public StagedShareBundle? TryClaimBundle(string token)
    {
        PruneExpired();
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        if (!_bundles.TryRemove(token, out var bundle))
        {
            return null;
        }

        if (bundle.ExpiresAtUtc <= DateTimeOffset.UtcNow)
        {
            CleanupBundle(bundle);
            return null;
        }

        return bundle;
    }

    public void CleanupBundle(StagedShareBundle bundle)
    {
        var bundleDir = Path.Combine(_rootDir, bundle.Token);
        TryDeleteDirectory(bundleDir);
    }

    private void PruneExpired()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var kvp in _bundles)
        {
            if (kvp.Value.ExpiresAtUtc <= now && _bundles.TryRemove(kvp.Key, out var expired))
            {
                CleanupBundle(expired);
            }
        }
    }

    private static string GenerateToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static void TryDeleteDirectory(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch
        {
            // Best-effort cleanup
        }
    }
}
