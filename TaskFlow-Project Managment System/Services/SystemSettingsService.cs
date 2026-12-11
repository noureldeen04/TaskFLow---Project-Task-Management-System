using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Models.Enums;

namespace TaskFlow_Project_Managment_System.Services;

/// <summary>Reads and saves the platform-wide settings row. Reads are cached briefly because the layout uses them on every page.</summary>
public sealed class SystemSettingsService(WorkFlowContext db, IMemoryCache cache, IConfiguration configuration)
{
    public const int MinAttachmentSizeMb = 1;
    public const int MaxAttachmentSizeMb = 95; // Stays under AttachmentStorage.UploadFileLimit (100,000,000 bytes).
    private const string CacheKey = "TaskFlow.SystemSettings";

    public async Task<SystemSettings> GetAsync(CancellationToken cancellationToken = default)
    {
        if (cache.TryGetValue(CacheKey, out SystemSettings? cached) && cached is not null) return cached;

        var settings = await db.SystemSettings.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == SystemSettings.SingletonId, cancellationToken) ?? new SystemSettings();
        cache.Set(CacheKey, settings, TimeSpan.FromSeconds(30));
        return settings;
    }

    /// <summary>
    /// The Admin Panel's limit. When the server sets Attachments:MaxFileSizeBytes, that value is a hard cap above it.
    /// </summary>
    public async Task<long> GetMaxAttachmentBytesAsync(CancellationToken cancellationToken = default)
    {
        var serverCap = Math.Clamp(configuration.GetValue<long?>("Attachments:MaxFileSizeBytes") ?? AttachmentStorage.UploadFileLimit,
            1, AttachmentStorage.UploadFileLimit);
        return Math.Min((long)(await GetAsync(cancellationToken)).MaxAttachmentSizeMb * 1_048_576, serverCap);
    }

    public async Task SaveAsync(bool allowPublicRegistration, int maxAttachmentSizeMb, string? maintenanceMessage,
        SubscriptionPlan defaultPlan, int updatedByUserId, CancellationToken cancellationToken = default)
    {
        var settings = await db.SystemSettings.SingleOrDefaultAsync(item => item.Id == SystemSettings.SingletonId, cancellationToken);
        if (settings is null)
        {
            settings = new SystemSettings();
            db.SystemSettings.Add(settings);
        }

        settings.AllowPublicRegistration = allowPublicRegistration;
        settings.MaxAttachmentSizeMb = Math.Clamp(maxAttachmentSizeMb, MinAttachmentSizeMb, MaxAttachmentSizeMb);
        settings.MaintenanceMessage = string.IsNullOrWhiteSpace(maintenanceMessage) ? null : maintenanceMessage.Trim();
        settings.DefaultPlan = defaultPlan;
        settings.UpdatedAt = DateTime.UtcNow;
        settings.UpdatedByUserId = updatedByUserId;
        await db.SaveChangesAsync(cancellationToken);
        cache.Remove(CacheKey);
    }
}
