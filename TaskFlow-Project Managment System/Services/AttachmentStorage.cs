using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TaskFlow_Project_Managment_System.Data.Context;

namespace TaskFlow_Project_Managment_System.Services;

public sealed class AttachmentStorage(
    IWebHostEnvironment environment,
    IConfiguration configuration,
    ILogger<AttachmentStorage> logger)
{
    public const long UploadFileLimit = 100_000_000;
    public const long UploadRequestLimit = UploadFileLimit + 1_000_000;

    public long MaxFileSize => Math.Clamp(
        configuration.GetValue<long?>("Attachments:MaxFileSizeBytes") ?? 10_485_760, 1, UploadFileLimit);

    public string[] AllowedExtensions =>
        (configuration.GetSection("Attachments:AllowedExtensions").Get<string[]>() ?? AttachmentContent.Extensions)
            .Select(extension => "." + extension.Trim().TrimStart('.').ToLowerInvariant())
            .Where(AttachmentContent.Extensions.Contains)
            .Distinct()
            .ToArray();

    internal string Root
    {
        get
        {
            var configured = configuration["Attachments:StoragePath"] ?? "App_Data/TaskAttachments";
            var root = Path.GetFullPath(configured, environment.ContentRootPath);
            var webRoot = Path.GetFullPath(environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot"));
            if (PathIsWithin(webRoot, root))
                throw new InvalidOperationException("Attachment storage must be outside wwwroot.");
            return root;
        }
    }

    internal string Resolve(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key is "." or ".." || key != Path.GetFileName(key) ||
            key.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || key.EndsWith('.') || key.EndsWith(' '))
            throw new InvalidOperationException("Attachment storage key is invalid.");

        var root = Root;
        var path = Path.GetFullPath(Path.Combine(root, key));
        return PathIsWithin(root, path) ? path : throw new InvalidOperationException("Attachment storage key is invalid.");
    }

    private static bool PathIsWithin(string directory, string path)
    {
        var relative = Path.GetRelativePath(directory, path);
        return !Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private string Journal => Path.Combine(Root, ".attachment-cleanup");

    // Hold the marker open until the database operation settles. The retry worker can then trust
    // committed metadata to decide which files still belong to the application.
    internal PendingAttachmentCleanup? Track(IEnumerable<string> storageKeys)
    {
        var keys = storageKeys.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (keys.Length == 0) return null;
        foreach (var key in keys) Resolve(key);
        Directory.CreateDirectory(Journal);
        var markerPath = Path.Combine(Journal, $"{Guid.NewGuid():N}.pending");
        var stream = new FileStream(markerPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        try
        {
            JsonSerializer.Serialize(stream, keys);
            stream.Flush(flushToDisk: true);
            return new PendingAttachmentCleanup(markerPath, stream);
        }
        catch
        {
            stream.Dispose();
            TryDelete(markerPath);
            throw;
        }
    }

    internal void Forget(string markerPath) => TryDelete(markerPath);

    internal async Task<bool> ReconcileAsync(WorkFlowContext db, string markerPath, CancellationToken cancellationToken = default)
    {
        FileStream marker;
        try { marker = File.Open(markerPath, FileMode.Open, FileAccess.Read, FileShare.None); }
        catch (FileNotFoundException) { return true; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException exception)
        {
            logger.LogWarning(exception, "Attachment cleanup marker {Marker} is inaccessible.", Path.GetFileName(markerPath));
            return false;
        }

        try
        {
            await using (marker)
            {
                var keys = await JsonSerializer.DeserializeAsync<string[]>(marker, cancellationToken: cancellationToken) ?? [];
                var referenced = (await db.Attachments.AsNoTracking().Where(attachment => keys.Contains(attachment.StorageKey))
                    .Select(attachment => attachment.StorageKey).ToListAsync(cancellationToken))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var allDeleted = true;
                foreach (var key in keys)
                {
                    if (!referenced.Contains(key) && !TryDelete(Resolve(key))) allDeleted = false;
                }
                if (!allDeleted) return false;
            }
            return TryDelete(markerPath);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "Attachment cleanup marker {Marker} is pending.", Path.GetFileName(markerPath));
            return false;
        }
    }

    internal IEnumerable<string> PendingMarkers() => Directory.Exists(Journal)
        ? Directory.EnumerateFiles(Journal, "*.pending")
        : [];

    private bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Attachment cleanup will retry file {File}.", Path.GetFileName(path));
            return false;
        }
    }
}

internal sealed class PendingAttachmentCleanup(string markerPath, FileStream lease) : IDisposable
{
    public string MarkerPath { get; } = markerPath;
    public void Dispose() => lease.Dispose();
}

public sealed class AttachmentCleanup(
    AttachmentStorage storage,
    IServiceScopeFactory scopes,
    ILogger<AttachmentCleanup> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(2));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                foreach (var marker in storage.PendingMarkers())
                {
                    if (stoppingToken.IsCancellationRequested) return;
                    await using var scope = scopes.CreateAsyncScope();
                    var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
                    await storage.ReconcileAsync(db, marker, stoppingToken);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                logger.LogWarning(exception, "Unable to read the attachment cleanup journal.");
            }
        }
    }
}
