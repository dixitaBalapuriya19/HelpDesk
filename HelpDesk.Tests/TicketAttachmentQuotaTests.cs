using System.Net;
using System.Net.Http.Headers;
using HelpDesk.API.Constants;
using HelpDesk.API.Data;
using HelpDesk.API.Models;
using HelpDesk.API.Services;
using HelpDesk.API.Services.Interfaces;
using HelpDesk.Tests.TestHelpers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace HelpDesk.Tests;

public sealed class TicketAttachmentQuotaTests
{
    private sealed class FakeHostEnvironment(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "HelpDesk.Tests";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class ThrowingSaveDbContext(DbContextOptions<HelpDeskDbContext> options) : HelpDeskDbContext(options)
    {
        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
            throw new DbUpdateException("Simulated DB persistence failure");
    }

    private sealed class ThrowingStreamFormFile(string fileName, string contentType, long declaredLength) : IFormFile
    {
        public string ContentType => contentType;
        public string ContentDisposition => $"form-data; name=\"file\"; filename=\"{fileName}\"";
        public IHeaderDictionary Headers { get; } = new HeaderDictionary();
        public long Length => declaredLength;
        public string Name => "file";
        public string FileName => fileName;
        public void CopyTo(Stream target) => throw new IOException("Simulated write failure");
        public Task CopyToAsync(Stream target, CancellationToken cancellationToken = default) => throw new IOException("Simulated write failure");
        public Stream OpenReadStream() => new FailingMidReadStream();
    }

    private sealed class FailingMidReadStream : Stream
    {
        private bool _headerSent;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => 100;
        public override long Position { get; set; }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (!_headerSent)
            {
                _headerSent = true;
                var pdfHeader = "%PDF-1.4"u8;
                var toCopy = Math.Min(count, pdfHeader.Length);
                pdfHeader[..toCopy].CopyTo(buffer.AsSpan(offset));
                return toCopy;
            }
            throw new IOException("Simulated disk/stream read failure mid-upload");
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static FormFile CreatePdfFormFile(string fileName, int totalBytes)
    {
        var bytes = new byte[totalBytes];
        var header = "%PDF-1.4\n"u8;
        header.CopyTo(bytes);
        var stream = new MemoryStream(bytes);
        return new FormFile(stream, 0, totalBytes, "file", fileName)
        {
            Headers = new HeaderDictionary(),
            ContentType = "application/pdf"
        };
    }

    private static string CreateTempRoot()
    {
        var path = Path.Combine(Path.GetTempPath(), $"hd-att-quota-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void TryDeleteDir(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    [Fact]
    public void AttachmentStorageOptions_ValidatesQuotaInvariants()
    {
        var root = CreateTempRoot();
        try
        {
            var valid = new HelpDesk.API.Options.AttachmentStorageOptions
            {
                RootPath = "Attachments",
                MaxFilesPerTicket = 10,
                MaxTotalBytesPerTicket = 25 * 1024 * 1024,
                MaxFileBytes = 10 * 1024 * 1024
            };
            Assert.True(valid.TryValidate(root, out _));

            var zeroCount = new HelpDesk.API.Options.AttachmentStorageOptions { RootPath = "Attachments", MaxFilesPerTicket = 0 };
            Assert.False(zeroCount.TryValidate(root, out _));

            var zeroTotal = new HelpDesk.API.Options.AttachmentStorageOptions { RootPath = "Attachments", MaxTotalBytesPerTicket = 0 };
            Assert.False(zeroTotal.TryValidate(root, out _));

            var fileExceedsTotal = new HelpDesk.API.Options.AttachmentStorageOptions
            {
                RootPath = "Attachments",
                MaxFileBytes = 15 * 1024 * 1024,
                MaxTotalBytesPerTicket = 10 * 1024 * 1024
            };
            Assert.False(fileExceedsTotal.TryValidate(root, out _));
        }
        finally
        {
            TryDeleteDir(root);
        }
    }

    [Fact]
    public async Task CountQuota_AllowsUpToLimit_RejectsExcessWithConflict_AndLeavesNoOrphanFile()
    {
        var contentRoot = CreateTempRoot();
        try
        {
            await using var db = TestDbContextFactory.CreateContext();
            var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "cnt-req@example.com", AppRoles.Requester);
            var (_, subCat) = await TestDbContextFactory.SeedCategoryAsync(db);
            var ticket = await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCat.Id);

            var options = Options.Create(new HelpDesk.API.Options.AttachmentStorageOptions
            {
                RootPath = "Storage",
                MaxFilesPerTicket = 2,
                MaxTotalBytesPerTicket = 10_000,
                MaxFileBytes = 5_000
            });
            var service = new TicketAttachmentService(db, options, new FakeHostEnvironment(contentRoot), NullLogger<TicketAttachmentService>.Instance);

            var r1 = await service.UploadAttachmentAsync(ticket.Id, requester.Id, CreatePdfFormFile("a.pdf", 100), null);
            var r2 = await service.UploadAttachmentAsync(ticket.Id, requester.Id, CreatePdfFormFile("b.pdf", 100), null);
            var r3 = await service.UploadAttachmentAsync(ticket.Id, requester.Id, CreatePdfFormFile("c.pdf", 100), null);

            Assert.True(r1.Succeeded);
            Assert.True(r2.Succeeded);
            Assert.False(r3.Succeeded);
            Assert.Equal(TicketOperationErrorKind.Conflict, r3.ErrorKind);

            Assert.Equal(2, await db.Attachments.CountAsync(a => a.TicketId == ticket.Id));
            var ticketDir = Path.Combine(contentRoot, "Storage", ticket.Id.ToString("N"));
            Assert.Equal(2, Directory.GetFiles(ticketDir).Length);
        }
        finally
        {
            TryDeleteDir(contentRoot);
        }
    }

    [Fact]
    public async Task CumulativeStorageQuota_EnforcesExactLimit_IncludesExisting_AndEnforcesSingleFileLimit()
    {
        var contentRoot = CreateTempRoot();
        try
        {
            await using var db = TestDbContextFactory.CreateContext();
            var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "sz-req@example.com", AppRoles.Requester);
            var (_, subCat) = await TestDbContextFactory.SeedCategoryAsync(db);
            var ticket = await TestDbContextFactory.SeedTicketAsync(db, requester.Id, subCat.Id);

            var options = Options.Create(new HelpDesk.API.Options.AttachmentStorageOptions
            {
                RootPath = "Storage",
                MaxFilesPerTicket = 10,
                MaxTotalBytesPerTicket = 500,
                MaxFileBytes = 300
            });
            var service = new TicketAttachmentService(db, options, new FakeHostEnvironment(contentRoot), NullLogger<TicketAttachmentService>.Instance);

            // Individual file size limit (> 300)
            var tooBigSingle = await service.UploadAttachmentAsync(ticket.Id, requester.Id, CreatePdfFormFile("single.pdf", 301), null);
            Assert.False(tooBigSingle.Succeeded);
            Assert.Equal(TicketOperationErrorKind.PayloadTooLarge, tooBigSingle.ErrorKind);

            // Upload 250 bytes -> succeeds
            var first = await service.UploadAttachmentAsync(ticket.Id, requester.Id, CreatePdfFormFile("first.pdf", 250), null);
            Assert.True(first.Succeeded);

            // Next 251 bytes would total 501 > 500 -> rejected 413
            var overCumulative = await service.UploadAttachmentAsync(ticket.Id, requester.Id, CreatePdfFormFile("over.pdf", 251), null);
            Assert.False(overCumulative.Succeeded);
            Assert.Equal(TicketOperationErrorKind.PayloadTooLarge, overCumulative.ErrorKind);

            // Exact 250 bytes totals 500 == 500 -> succeeds
            var exact = await service.UploadAttachmentAsync(ticket.Id, requester.Id, CreatePdfFormFile("exact.pdf", 250), null);
            Assert.True(exact.Succeeded);

            Assert.Equal(2, await db.Attachments.CountAsync(a => a.TicketId == ticket.Id));
            Assert.Equal(500L, await db.Attachments.Where(a => a.TicketId == ticket.Id).SumAsync(a => a.FileSizeBytes));
        }
        finally
        {
            TryDeleteDir(contentRoot);
        }
    }

    [Fact]
    public async Task ConcurrentUploads_NeverExceedCountOrSizeQuotas_AndDifferentTicketsDoNotBlock()
    {
        var contentRoot = CreateTempRoot();
        var dbName = $"AttConc_{Guid.NewGuid():N}";
        try
        {
            var dbOptions = new DbContextOptionsBuilder<HelpDeskDbContext>()
                .UseInMemoryDatabase(dbName)
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            Guid requesterId;
            Guid ticket1Id;
            Guid ticket2Id;
            await using (var seedDb = new HelpDeskDbContext(dbOptions))
            {
                var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(seedDb, "conc-req@example.com", AppRoles.Requester);
                var (_, subCat) = await TestDbContextFactory.SeedCategoryAsync(seedDb);
                var t1 = await TestDbContextFactory.SeedTicketAsync(seedDb, requester.Id, subCat.Id);
                var t2 = await TestDbContextFactory.SeedTicketAsync(seedDb, requester.Id, subCat.Id);
                requesterId = requester.Id;
                ticket1Id = t1.Id;
                ticket2Id = t2.Id;
            }

            var storageOptions = Options.Create(new HelpDesk.API.Options.AttachmentStorageOptions
            {
                RootPath = "Storage",
                MaxFilesPerTicket = 3,
                MaxTotalBytesPerTicket = 600,
                MaxFileBytes = 250
            });
            var env = new FakeHostEnvironment(contentRoot);

            // 6 concurrent uploads to ticket1 (limit 3 files / 600 bytes) + 1 concurrent upload to ticket2
            var tasks = Enumerable.Range(0, 6).Select(async i =>
            {
                await using var db = new HelpDeskDbContext(dbOptions);
                var svc = new TicketAttachmentService(db, storageOptions, env, NullLogger<TicketAttachmentService>.Instance);
                return await svc.UploadAttachmentAsync(ticket1Id, requesterId, CreatePdfFormFile($"c{i}.pdf", 180), null);
            }).ToList();

            var ticket2Task = Task.Run(async () =>
            {
                await using var db = new HelpDeskDbContext(dbOptions);
                var svc = new TicketAttachmentService(db, storageOptions, env, NullLogger<TicketAttachmentService>.Instance);
                return await svc.UploadAttachmentAsync(ticket2Id, requesterId, CreatePdfFormFile("other.pdf", 180), null);
            });

            var results = await Task.WhenAll(tasks);
            var t2Result = await ticket2Task;

            Assert.True(t2Result.Succeeded);
            Assert.Equal(3, results.Count(r => r.Succeeded));
            Assert.Equal(3, results.Count(r => !r.Succeeded));

            await using var verifyDb = new HelpDeskDbContext(dbOptions);
            Assert.Equal(3, await verifyDb.Attachments.CountAsync(a => a.TicketId == ticket1Id));
            Assert.Equal(540L, await verifyDb.Attachments.Where(a => a.TicketId == ticket1Id).SumAsync(a => a.FileSizeBytes));
            Assert.Equal(1, await verifyDb.Attachments.CountAsync(a => a.TicketId == ticket2Id));

            var ticket1Dir = Path.Combine(contentRoot, "Storage", ticket1Id.ToString("N"));
            Assert.Equal(3, Directory.GetFiles(ticket1Dir).Length);
        }
        finally
        {
            TryDeleteDir(contentRoot);
        }
    }

    [Fact]
    public async Task FailureAndCleanup_CleansUpStagedAndOrphanFiles_PreservesExisting_AndReleasesLock()
    {
        var contentRoot = CreateTempRoot();
        var dbName = $"AttFail_{Guid.NewGuid():N}";
        try
        {
            var dbOptions = new DbContextOptionsBuilder<HelpDeskDbContext>()
                .UseInMemoryDatabase(dbName)
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;

            Guid requesterId;
            Guid ticketId;
            await using (var seedDb = new HelpDeskDbContext(dbOptions))
            {
                var (requester, _) = await TestDbContextFactory.SeedUserWithRoleAsync(seedDb, "fail-req@example.com", AppRoles.Requester);
                var (_, subCat) = await TestDbContextFactory.SeedCategoryAsync(seedDb);
                var t = await TestDbContextFactory.SeedTicketAsync(seedDb, requester.Id, subCat.Id);
                requesterId = requester.Id;
                ticketId = t.Id;
            }

            var storageOptions = Options.Create(new HelpDesk.API.Options.AttachmentStorageOptions
            {
                RootPath = "Storage",
                MaxFilesPerTicket = 5,
                MaxTotalBytesPerTicket = 10_000,
                MaxFileBytes = 5_000
            });
            var env = new FakeHostEnvironment(contentRoot);

            // 1. Seed one valid attachment
            await using (var okDb = new HelpDeskDbContext(dbOptions))
            {
                var okSvc = new TicketAttachmentService(okDb, storageOptions, env, NullLogger<TicketAttachmentService>.Instance);
                var ok = await okSvc.UploadAttachmentAsync(ticketId, requesterId, CreatePdfFormFile("existing.pdf", 120), null);
                Assert.True(ok.Succeeded);
            }

            // 2. Simulate DB persistence failure
            await using (var failingDb = new ThrowingSaveDbContext(dbOptions))
            {
                var failSvc = new TicketAttachmentService(failingDb, storageOptions, env, NullLogger<TicketAttachmentService>.Instance);
                var failRes = await failSvc.UploadAttachmentAsync(ticketId, requesterId, CreatePdfFormFile("dbfail.pdf", 150), null);
                Assert.False(failRes.Succeeded);
                Assert.Equal(TicketOperationErrorKind.UnexpectedFailure, failRes.ErrorKind);
            }

            // 3. Simulate physical file write failure
            await using (var writeFailDb = new HelpDeskDbContext(dbOptions))
            {
                var writeFailSvc = new TicketAttachmentService(writeFailDb, storageOptions, env, NullLogger<TicketAttachmentService>.Instance);
                var writeFailRes = await writeFailSvc.UploadAttachmentAsync(
                    ticketId,
                    requesterId,
                    new ThrowingStreamFormFile("iofail.pdf", "application/pdf", 150),
                    null);
                Assert.False(writeFailRes.Succeeded);
                Assert.Equal(TicketOperationErrorKind.UnexpectedFailure, writeFailRes.ErrorKind);
            }

            // 4. Verify lock is released and subsequent upload succeeds, and no orphaned .tmp or failed files remain
            await using (var afterDb = new HelpDeskDbContext(dbOptions))
            {
                var afterSvc = new TicketAttachmentService(afterDb, storageOptions, env, NullLogger<TicketAttachmentService>.Instance);
                var afterRes = await afterSvc.UploadAttachmentAsync(ticketId, requesterId, CreatePdfFormFile("after.pdf", 100), null);
                Assert.True(afterRes.Succeeded);
            }

            await using var verifyDb = new HelpDeskDbContext(dbOptions);
            Assert.Equal(2, await verifyDb.Attachments.CountAsync(a => a.TicketId == ticketId));
            var ticketDir = Path.Combine(contentRoot, "Storage", ticketId.ToString("N"));
            Assert.Equal(2, Directory.GetFiles(ticketDir).Length);
            Assert.Empty(Directory.GetFiles(ticketDir, "*.tmp"));
        }
        finally
        {
            TryDeleteDir(contentRoot);
        }
    }

    [Fact]
    public async Task UnauthorizedUser_CannotUploadOrConsumeTicketQuota()
    {
        var contentRoot = CreateTempRoot();
        try
        {
            await using var db = TestDbContextFactory.CreateContext();
            var (owner, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "own-att@example.com", AppRoles.Requester);
            var (otherUser, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "oth-att@example.com", AppRoles.Requester);
            var (_, subCat) = await TestDbContextFactory.SeedCategoryAsync(db);
            var ticket = await TestDbContextFactory.SeedTicketAsync(db, owner.Id, subCat.Id);

            var options = Options.Create(new HelpDesk.API.Options.AttachmentStorageOptions
            {
                RootPath = "Storage",
                MaxFilesPerTicket = 1,
                MaxTotalBytesPerTicket = 500,
                MaxFileBytes = 500
            });
            var service = new TicketAttachmentService(db, options, new FakeHostEnvironment(contentRoot), NullLogger<TicketAttachmentService>.Instance);

            var unauth = await service.UploadAttachmentAsync(ticket.Id, otherUser.Id, CreatePdfFormFile("intruder.pdf", 100), null);
            Assert.False(unauth.Succeeded);
            Assert.Equal(TicketOperationErrorKind.NotFound, unauth.ErrorKind);

            // Owner's quota of 1 file is still intact
            var ownerUpload = await service.UploadAttachmentAsync(ticket.Id, owner.Id, CreatePdfFormFile("owner.pdf", 100), null);
            Assert.True(ownerUpload.Succeeded);
        }
        finally
        {
            TryDeleteDir(contentRoot);
        }
    }

    [Fact]
    public async Task HttpEndpoints_Return413And409OnQuotaViolations_AndAllowDownloadOfValidUploads()
    {
        var attachmentRoot = CreateTempRoot();
        var dbName = $"AttHttp_{Guid.NewGuid():N}";
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:DefaultConnection", "Server=(localdb)\\mssqllocaldb;Database=Unused;");
            builder.UseSetting("Jwt:Key", "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=");
            builder.UseSetting("Jwt:Issuer", "HelpDesk.API");
            builder.UseSetting("Jwt:Audience", "HelpDesk.Client");
            builder.UseSetting("Jwt:AccessTokenMinutes", "30");
            builder.UseSetting("AttachmentStorage:RootPath", attachmentRoot);
            builder.UseSetting("Attachments:MaxFilesPerTicket", "2");
            builder.UseSetting("Attachments:MaxTotalBytesPerTicket", "300");
            builder.UseSetting("Attachments:MaxFileBytes", "200");
            builder.UseSetting("RateLimiting:UploadPermitLimit", "50");
            builder.UseSetting("RateLimiting:GlobalPermitLimit", "50");

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<HelpDeskDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<HelpDeskDbContext>>();
                services.AddDbContext<HelpDeskDbContext>(options =>
                    options.UseInMemoryDatabase(dbName)
                           .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
            });
        });

        try
        {
            Guid ticketId;
            string token;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
                var tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();
                var (req, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "http-att@example.com", AppRoles.Requester);
                var (_, subCat) = await TestDbContextFactory.SeedCategoryAsync(db);
                var ticket = await TestDbContextFactory.SeedTicketAsync(db, req.Id, subCat.Id);
                ticketId = ticket.Id;
                token = tokenService.GenerateAccessToken(req, [AppRoles.Requester]).AccessToken;
            }

            var client = factory.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

            // 1. Valid upload (180 bytes) -> 201 Created
            using var f1 = new MultipartFormDataContent();
            var bytes1 = new byte[180];
            "%PDF-1.4\n"u8.CopyTo(bytes1);
            f1.Add(new ByteArrayContent(bytes1), "file", "valid1.pdf");
            var r1 = await client.PostAsync($"/api/tickets/{ticketId}/attachments", f1);
            Assert.Equal(HttpStatusCode.Created, r1.StatusCode);

            // 2. Exceeds cumulative 300 bytes (180 + 150 = 330 > 300) -> 413 Payload Too Large
            using var f2 = new MultipartFormDataContent();
            var bytes2 = new byte[150];
            "%PDF-1.4\n"u8.CopyTo(bytes2);
            f2.Add(new ByteArrayContent(bytes2), "file", "toobigcumul.pdf");
            var r2 = await client.PostAsync($"/api/tickets/{ticketId}/attachments", f2);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, r2.StatusCode);

            // 3. Valid upload within remaining 120 bytes -> 201 Created
            using var f3 = new MultipartFormDataContent();
            var bytes3 = new byte[100];
            "%PDF-1.4\n"u8.CopyTo(bytes3);
            f3.Add(new ByteArrayContent(bytes3), "file", "valid2.pdf");
            var r3 = await client.PostAsync($"/api/tickets/{ticketId}/attachments", f3);
            Assert.Equal(HttpStatusCode.Created, r3.StatusCode);

            // 4. Exceeds MaxFilesPerTicket = 2 -> 409 Conflict
            using var f4 = new MultipartFormDataContent();
            var bytes4 = new byte[20];
            "%PDF-1.4\n"u8.CopyTo(bytes4);
            f4.Add(new ByteArrayContent(bytes4), "file", "overcount.pdf");
            var r4 = await client.PostAsync($"/api/tickets/{ticketId}/attachments", f4);
            Assert.Equal(HttpStatusCode.Conflict, r4.StatusCode);

            // 5. Download still works with nosniff
            var dl = await client.GetAsync(r1.Headers.Location);
            Assert.Equal(HttpStatusCode.OK, dl.StatusCode);
            Assert.Contains("nosniff", dl.Headers.GetValues("X-Content-Type-Options"));
        }
        finally
        {
            TryDeleteDir(attachmentRoot);
        }
    }

    [Fact]
    public async Task MultipartEndpoint_AllowsExactMaxFileBytes_RejectsOneByteOver_AndPreservesCumulativeQuota()
    {
        var attachmentRoot = CreateTempRoot();
        var dbName = $"AttMultipart_{Guid.NewGuid():N}";
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:DefaultConnection", "Server=(localdb)\\mssqllocaldb;Database=Unused;");
            builder.UseSetting("Jwt:Key", "MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=");
            builder.UseSetting("Jwt:Issuer", "HelpDesk.API");
            builder.UseSetting("Jwt:Audience", "HelpDesk.Client");
            builder.UseSetting("Jwt:AccessTokenMinutes", "30");
            builder.UseSetting("AttachmentStorage:RootPath", attachmentRoot);
            builder.UseSetting("Attachments:MaxFilesPerTicket", "5");
            builder.UseSetting("Attachments:MaxTotalBytesPerTicket", "500");
            builder.UseSetting("Attachments:MaxFileBytes", "256");
            builder.UseSetting("RateLimiting:UploadPermitLimit", "50");
            builder.UseSetting("RateLimiting:GlobalPermitLimit", "50");

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<HelpDeskDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<HelpDeskDbContext>>();
                services.AddDbContext<HelpDeskDbContext>(options =>
                    options.UseInMemoryDatabase(dbName)
                           .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
            });
        });

        try
        {
            Guid ticketId;
            string token;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<HelpDeskDbContext>();
                var tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();
                var (req, _) = await TestDbContextFactory.SeedUserWithRoleAsync(db, "mp-att@example.com", AppRoles.Requester);
                var (_, subCat) = await TestDbContextFactory.SeedCategoryAsync(db);
                var ticket = await TestDbContextFactory.SeedTicketAsync(db, req.Id, subCat.Id);
                ticketId = ticket.Id;
                token = tokenService.GenerateAccessToken(req, [AppRoles.Requester]).AccessToken;
            }

            var client = factory.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

            // 1. Valid file exactly at MaxFileBytes (256 bytes) with normal multipart overhead -> 201 Created
            using var exactForm = new MultipartFormDataContent();
            var exactBytes = new byte[256];
            "%PDF-1.4\n"u8.CopyTo(exactBytes);
            exactForm.Add(new ByteArrayContent(exactBytes), "file", "exact-256.pdf");
            var exactRes = await client.PostAsync($"/api/tickets/{ticketId}/attachments", exactForm);
            Assert.Equal(HttpStatusCode.Created, exactRes.StatusCode);

            // 2. File 1 byte above MaxFileBytes (257 bytes) -> 413 Payload Too Large
            using var overOneForm = new MultipartFormDataContent();
            var overOneBytes = new byte[257];
            "%PDF-1.4\n"u8.CopyTo(overOneBytes);
            overOneForm.Add(new ByteArrayContent(overOneBytes), "file", "over-257.pdf");
            var overOneRes = await client.PostAsync($"/api/tickets/{ticketId}/attachments", overOneForm);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, overOneRes.StatusCode);

            // 3. Smaller valid file (100 bytes; cumulative 356 <= 500) -> 201 Created
            using var smallForm = new MultipartFormDataContent();
            var smallBytes = new byte[100];
            "%PDF-1.4\n"u8.CopyTo(smallBytes);
            smallForm.Add(new ByteArrayContent(smallBytes), "file", "small-100.pdf");
            var smallRes = await client.PostAsync($"/api/tickets/{ticketId}/attachments", smallForm);
            Assert.Equal(HttpStatusCode.Created, smallRes.StatusCode);

            // 4. File within MaxFileBytes (200 <= 256) that exceeds cumulative 500 (356 + 200 = 556 > 500) -> 413 Payload Too Large
            using var cumulForm = new MultipartFormDataContent();
            var cumulBytes = new byte[200];
            "%PDF-1.4\n"u8.CopyTo(cumulBytes);
            cumulForm.Add(new ByteArrayContent(cumulBytes), "file", "cumul-200.pdf");
            var cumulRes = await client.PostAsync($"/api/tickets/{ticketId}/attachments", cumulForm);
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, cumulRes.StatusCode);
        }
        finally
        {
            TryDeleteDir(attachmentRoot);
        }
    }
}
