using System.IO.Compression;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using TaskFlow_Project_Managment_System.Data.Context;
using TaskFlow_Project_Managment_System.Models.Entities;
using TaskFlow_Project_Managment_System.Services;

namespace TaskFlow.Collaboration.Tests;

public class AttachmentTests
{
    [Fact]
    public void StorageResolvesRelativeAndAbsoluteRootsWithTrailingSeparator()
    {
        using var temp = new TestDirectory();
        var expected = Path.Combine(temp.Path, "persistent");
        foreach (var configured in new[] { "persistent" + Path.DirectorySeparatorChar, expected + Path.DirectorySeparatorChar })
        {
            var storage = MakeStorage(temp.Path, configured);
            Assert.Equal(Path.Combine(expected, "test.txt"), storage.Resolve("test.txt"));
            Assert.Equal(10_485_760, storage.MaxFileSize);
        }
    }

    [Fact]
    public void StorageRejectsAPathBeneathWebRootAndAnUnwritableRoot()
    {
        using var temp = new TestDirectory();
        Assert.Throws<InvalidOperationException>(() => MakeStorage(temp.Path, "wwwroot/attachments").Resolve("test.txt"));
        File.WriteAllText(Path.Combine(temp.Path, "not-a-directory"), "test");
        var failure = Record.Exception(() => MakeStorage(temp.Path, "not-a-directory").Track(["test.txt"]));
        Assert.True(failure is IOException or UnauthorizedAccessException);
    }

    [Theory]
    [InlineData(".pdf", "%PDF-1.7\n", true)]
    [InlineData(".pdf", "A plain text file", false)]
    [InlineData(".txt", "TaskFlow note\nUnicode: مرحبا", true)]
    [InlineData(".txt", "first\0second", false)]
    public async Task ValidatesFileContentRatherThanBrowserMime(string extension, string body, bool valid)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        await using var contents = new MemoryStream(bytes);
        var form = new FormFile(contents, 0, bytes.Length, "file", "sample" + extension)
        {
            Headers = new HeaderDictionary(), ContentType = "application/octet-stream"
        };
        Assert.Equal(valid, await AttachmentContent.MatchesAsync(form, extension));
    }

    [Fact]
    public async Task OfficePackagesMustHaveTheExpectedDocumentType()
    {
        await using var contents = new MemoryStream();
        using (var archive = new ZipArchive(contents, ZipArchiveMode.Create, leaveOpen: true))
        {
            archive.CreateEntry("[Content_Types].xml");
            archive.CreateEntry("word/document.xml");
        }
        contents.Position = 0;
        var form = new FormFile(contents, 0, contents.Length, "file", "sample.docx");
        Assert.True(await AttachmentContent.MatchesAsync(form, ".docx"));
        contents.Position = 0;
        Assert.False(await AttachmentContent.MatchesAsync(form, ".xlsx"));
    }

    [Fact]
    public async Task JournalRetainsCommittedFilesAndRetriesFailedPhysicalCleanup()
    {
        using var temp = new TestDirectory();
        await using var db = new WorkFlowContext(new DbContextOptionsBuilder<WorkFlowContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var storage = MakeStorage(temp.Path, "persistent");
        const string retainedKey = "attached.txt";
        const string pendingKey = "pending.txt";
        using var marker = storage.Track([retainedKey, pendingKey])!;
        await File.WriteAllTextAsync(storage.Resolve(retainedKey), "attached");
        Directory.CreateDirectory(storage.Resolve(pendingKey));
        db.Attachments.Add(new Attachment
        {
            TaskId = 1, UploadedByUserId = 2, StorageKey = retainedKey, StoredFileName = retainedKey,
            FileName = retainedKey, ContentType = "text/plain", FileSize = 8
        });
        await db.SaveChangesAsync();
        Assert.False(await storage.ReconcileAsync(db, marker.MarkerPath));
        marker.Dispose();

        Assert.False(await storage.ReconcileAsync(db, marker.MarkerPath));
        Assert.True(File.Exists(marker.MarkerPath));
        Assert.True(File.Exists(storage.Resolve(retainedKey)));

        Directory.Delete(storage.Resolve(pendingKey));
        await File.WriteAllTextAsync(storage.Resolve(pendingKey), "orphan");
        Assert.True(await storage.ReconcileAsync(db, marker.MarkerPath));
        Assert.True(File.Exists(storage.Resolve(retainedKey)));
        Assert.False(File.Exists(storage.Resolve(pendingKey)));
        Assert.False(File.Exists(marker.MarkerPath));
    }

    [Fact]
    public async Task UploadDownloadAndDeleteEnforceWorkspaceAndUploaderPermissions()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        using var body = UploadBody("notes.txt", "Meeting minutes");
        using var uploaded = await fixture.UploadAsync(body);
        Assert.Equal(HttpStatusCode.Redirect, uploaded.StatusCode);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        var attachment = await db.Attachments.AsNoTracking().SingleAsync();
        var path = Path.Combine(fixture.StorageRoot, attachment.StorageKey);
        Assert.Equal("text/plain", attachment.ContentType);
        Assert.Equal("Meeting minutes", await File.ReadAllTextAsync(path));

        var downloadUrl = $"/Task/DownloadAttachment?taskId=1&attachmentId={attachment.Id}";
        using var download = await fixture.SendAsync(downloadUrl, userId: 5);
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("nosniff", Assert.Single(download.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("Meeting minutes", await download.Content.ReadAsStringAsync());

        using var otherUserDownload = await fixture.SendAsync(downloadUrl, userId: 4);
        Assert.Equal(HttpStatusCode.NotFound, otherUserDownload.StatusCode);
        using var otherTaskDownload = await fixture.SendAsync(downloadUrl.Replace("taskId=1", "taskId=2", StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.NotFound, otherTaskDownload.StatusCode);

        Dictionary<string, string> DeleteFields() => new() { ["taskId"] = "1", ["attachmentId"] = attachment.Id.ToString() };
        using var denied = await fixture.PostAsync("/Task/DeleteAttachment", DeleteFields(), userId: 5);
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        Assert.True(File.Exists(path));
        await fixture.AssignRoleAsync(3, SystemRoles.Admin);
        using var removed = await fixture.PostAsync("/Task/DeleteAttachment", DeleteFields(), userId: 3);
        Assert.Equal(HttpStatusCode.Redirect, removed.StatusCode);
        Assert.False(File.Exists(path));
        Assert.False(await db.Attachments.AnyAsync());
    }

    [Theory]
    [InlineData("empty.txt", "", 1024, 1)]
    [InlineData("oversized.txt", "This file exceeds the limit", 8, 1)]
    [InlineData("unsupported.zip", "Ordinary file content", 1024, 1)]
    [InlineData("fake.pdf", "A plain text file", 1024, 1)]
    [InlineData("archived.txt", "Meeting minutes", 1024, 2)]
    [InlineData("other-workspace.txt", "Meeting minutes", 1024, 3)]
    public async Task RejectsInvalidOrInaccessibleUploads(string filename, string content, int maxSize, int taskId)
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        fixture.App.Configuration["Attachments:MaxFileSizeBytes"] = maxSize.ToString();
        using var body = UploadBody(filename, content, taskId);
        using var result = await fixture.UploadAsync(body);
        Assert.Equal(taskId == 1 ? HttpStatusCode.Redirect : HttpStatusCode.NotFound, result.StatusCode);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        Assert.False(await db.Attachments.AnyAsync());
    }

    [Fact]
    public async Task MissingFileIsReportedAndTaskDeletionRemovesItsStoredFiles()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        using var body = UploadBody("notes.txt", "Meeting minutes");
        using var upload = await fixture.UploadAsync(body);
        Assert.Equal(HttpStatusCode.Redirect, upload.StatusCode);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        var attachment = await db.Attachments.AsNoTracking().SingleAsync();
        var path = Path.Combine(fixture.StorageRoot, attachment.StorageKey);
        File.Delete(path);
        using var missing = await fixture.SendAsync($"/Task/DownloadAttachment?taskId=1&attachmentId={attachment.Id}");
        Assert.Equal(HttpStatusCode.Redirect, missing.StatusCode);
        Assert.EndsWith("#attachments", missing.Headers.Location?.ToString());
        Assert.True(await db.Attachments.AnyAsync());

        await File.WriteAllTextAsync(path, "restore synthetic test file");
        await fixture.AssignRoleAsync(2, SystemRoles.Admin); // Deleting a task needs Admin or the workspace Owner.
        using var removed = await fixture.PostAsync("/Task/Delete/1", []);
        Assert.Equal(HttpStatusCode.Redirect, removed.StatusCode);
        Assert.False(await db.Attachments.AnyAsync());
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task KestrelAcceptsAnApprovedUploadAboveItsDefaultRequestLimit()
    {
        const int size = 31_000_000;
        await using var fixture = await CollaborationFixture.CreateAsync(useKestrel: true);
        fixture.App.Configuration["Attachments:MaxFileSizeBytes"] = "32000000";
        fixture.App.Configuration["Attachments:StoragePath"] = fixture.StorageRoot + Path.DirectorySeparatorChar;
        await using (var settingsScope = fixture.App.Services.CreateAsyncScope())
        {
            // The Admin Panel's limit (10 MB by default) applies below the server cap; raise it to 31 MB.
            var settings = settingsScope.ServiceProvider.GetRequiredService<SystemSettingsService>();
            var current = await settings.GetAsync();
            await settings.SaveAsync(current.AllowPublicRegistration, 31, current.MaintenanceMessage, current.DefaultPlan, 1);
        }

        var payload = new byte[size];
        "%PDF-1.7\n"u8.CopyTo(payload);
        using var body = new MultipartFormDataContent();
        body.Add(new StringContent("1"), "taskId");
        body.Add(new ByteArrayContent(payload), "file", "large-fixture.pdf");
        using var uploaded = await fixture.UploadAsync(body);
        Assert.Equal(HttpStatusCode.Redirect, uploaded.StatusCode);
        Assert.Equal("/Task/Details/1#attachments", uploaded.Headers.Location?.OriginalString);

        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        var saved = await db.Attachments.AsNoTracking().SingleAsync();
        Assert.Equal(size, saved.FileSize);
        Assert.Equal(size, new FileInfo(Path.Combine(fixture.StorageRoot, saved.StorageKey)).Length);
        using var details = await fixture.SendAsync("/Task/Details/1");
        Assert.Contains("large-fixture.pdf", await details.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task FailedMetadataSaveRemovesTheStagedFile()
    {
        await using var fixture = await CollaborationFixture.CreateAsync(new RejectAttachmentInsert());
        using var body = UploadBody("notes.txt", "Meeting minutes");
        using var result = await fixture.UploadAsync(body);
        Assert.Equal(HttpStatusCode.Redirect, result.StatusCode);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        Assert.False(await db.Attachments.AnyAsync());
        Assert.Empty(Directory.EnumerateFiles(fixture.StorageRoot, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task StorageUnavailableDoesNotCreateMetadata()
    {
        await using var fixture = await CollaborationFixture.CreateAsync();
        Directory.CreateDirectory(fixture.StorageRoot);
        var blocked = Path.Combine(fixture.StorageRoot, "storage-is-a-file");
        await File.WriteAllTextAsync(blocked, "fixture");
        fixture.App.Configuration["Attachments:StoragePath"] = blocked;
        using var body = UploadBody("notes.txt", "Meeting minutes");
        using var result = await fixture.UploadAsync(body);
        Assert.Equal(HttpStatusCode.Redirect, result.StatusCode);
        await using var scope = fixture.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkFlowContext>();
        Assert.False(await db.Attachments.AnyAsync());
        Assert.Equal("fixture", await File.ReadAllTextAsync(blocked));
    }

    private static MultipartFormDataContent UploadBody(string filename, string text, int taskId = 1)
    {
        var body = new MultipartFormDataContent();
        body.Add(new StringContent(taskId.ToString()), "taskId");
        body.Add(new StringContent(text, Encoding.UTF8, "application/pdf"), "file", filename);
        return body;
    }

    private static AttachmentStorage MakeStorage(string contentRoot, string configuredPath)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Attachments:StoragePath"] = configuredPath
        }).Build();
        return new AttachmentStorage(new TestEnvironment
        {
            ContentRootPath = contentRoot, WebRootPath = Path.Combine(contentRoot, "wwwroot")
        }, configuration, NullLogger<AttachmentStorage>.Instance);
    }

    private sealed class TestEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "TaskFlow.Collaboration.Tests";
        public string EnvironmentName { get; set; } = "Testing";
        public string ContentRootPath { get; set; } = string.Empty;
        public string WebRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class RejectAttachmentInsert : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context?.ChangeTracker.Entries<Attachment>().Any(entry => entry.State == EntityState.Added) == true)
                throw new DbUpdateException("Simulated attachment metadata save failure.");
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed class TestDirectory : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("taskflow-attachment-test-");
        public string Path => directory.FullName;

        public void Dispose()
        {
            var tempRoot = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetTempPath());
            if (directory.Parent?.FullName == tempRoot && directory.Name.StartsWith("taskflow-attachment-test-", StringComparison.Ordinal))
                directory.Delete(recursive: true);
        }
    }
}
