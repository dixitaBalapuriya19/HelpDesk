using System.Buffers;
using System.Collections.Concurrent;
using System.Data;
using HelpDesk.API.Data;
using HelpDesk.API.DTOs.TicketAttachments;
using HelpDesk.API.Models;
using HelpDesk.API.Options;
using HelpDesk.API.Services.Helpers;
using HelpDesk.API.Services.Interfaces;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace HelpDesk.API.Services;

/// <summary>
/// Implements validated attachment storage outside wwwroot and role-aware retrieval/downloads.
/// </summary>
public sealed class TicketAttachmentService : ITicketAttachmentService
{
    private const int CopyBufferSize = 81_920;
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> NonRelationalTicketLocks = new();

    private readonly HelpDeskDbContext _dbContext;
    private readonly AttachmentStorageOptions _options;
    private readonly string _resolvedRootPath;
    private readonly ILogger<TicketAttachmentService> _logger;

    public TicketAttachmentService(
        HelpDeskDbContext dbContext,
        IOptions<AttachmentStorageOptions> options,
        IHostEnvironment hostEnvironment,
        ILogger<TicketAttachmentService> logger)
    {
        _dbContext = dbContext;
        _options = options.Value;
        _resolvedRootPath = _options.ResolveValidatedRootPath(hostEnvironment.ContentRootPath);
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<AttachmentResponseDto>> UploadAttachmentAsync(
        Guid ticketId,
        Guid currentUserId,
        IFormFile? file,
        Guid? commentId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (currentUserId == Guid.Empty)
        {
            return TicketOperationResult<AttachmentResponseDto>.Forbidden(
                "Authenticated user identifier is invalid.");
        }

        var (isActive, roles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            currentUserId,
            cancellationToken);

        if (!isActive)
        {
            return TicketOperationResult<AttachmentResponseDto>.Forbidden(
                "User account is inactive or does not exist.");
        }

        if (ticketId == Guid.Empty)
        {
            return TicketOperationResult<AttachmentResponseDto>.NotFound("Ticket was not found.");
        }

        var visibleTicket = await TicketService.ApplyVisibilityFilter(
                _dbContext.Tickets.AsNoTracking(),
                currentUserId,
                roles)
            .Where(t => t.Id == ticketId)
            .Select(t => new { t.Id, t.RequesterId, t.AssignedToId })
            .FirstOrDefaultAsync(cancellationToken);

        if (visibleTicket is null)
        {
            return TicketOperationResult<AttachmentResponseDto>.NotFound("Ticket was not found.");
        }

        var canAccessInternal = TicketCommentService.CanAccessInternalComments(
            currentUserId,
            roles,
            visibleTicket.RequesterId,
            visibleTicket.AssignedToId);

        if (commentId.HasValue)
        {
            if (commentId.Value == Guid.Empty)
            {
                return TicketOperationResult<AttachmentResponseDto>.NotFound(
                    "Target comment was not found on this ticket.");
            }

            var visibleCommentExists = await _dbContext.TicketComments
                .AsNoTracking()
                .AnyAsync(
                    c => c.Id == commentId.Value &&
                         c.TicketId == visibleTicket.Id &&
                         (canAccessInternal || !c.IsInternal),
                    cancellationToken);

            if (!visibleCommentExists)
            {
                return TicketOperationResult<AttachmentResponseDto>.NotFound(
                    "Target comment was not found on this ticket.");
            }
        }

        if (file is null || file.Length <= 0)
        {
            return TicketOperationResult<AttachmentResponseDto>.BadRequest(
                "Attachment file is required and cannot be empty.");
        }

        if (file.Length > _options.MaxFileSizeBytes)
        {
            return TicketOperationResult<AttachmentResponseDto>.PayloadTooLarge(
                $"Attachment file exceeds the maximum allowed size of {_options.MaxFileSizeBytes} bytes.");
        }

        if (!AttachmentValidationHelper.TryValidateFileNameAndExtension(
                file.FileName,
                _options.AllowedExtensions,
                out var normalizedOriginalFileName,
                out var normalizedExtension,
                out var canonicalContentType,
                out var fileNameError))
        {
            return TicketOperationResult<AttachmentResponseDto>.BadRequest(fileNameError);
        }

        if (!AttachmentValidationHelper.IsClientContentTypeCompatible(normalizedExtension, file.ContentType))
        {
            return TicketOperationResult<AttachmentResponseDto>.BadRequest(
                "Attachment content type does not match the file extension.");
        }

        var attachmentId = Guid.NewGuid();
        var storedFileName = $"{attachmentId:N}{normalizedExtension}";
        var relativeStoragePath = $"{visibleTicket.Id:N}/{storedFileName}";

        if (storedFileName.Length > AttachmentValidationHelper.MaxStoredFileNameLength ||
            relativeStoragePath.Length > AttachmentValidationHelper.MaxStoragePathLength ||
            !AttachmentValidationHelper.TryResolveSafePathWithinRoot(
                _resolvedRootPath,
                relativeStoragePath,
                out var fullTargetPath))
        {
            return TicketOperationResult<AttachmentResponseDto>.Unexpected(
                "Unable to resolve a safe storage location for the attachment.");
        }

        var stagedTempPath = $"{fullTargetPath}.tmp";
        var headerBuffer = new byte[AttachmentValidationHelper.RequiredHeaderProbeBytes];
        int headerBytesRead;
        long totalBytesWritten = 0;
        bool writeCompleted = false;

        await using (var uploadStream = file.OpenReadStream())
        {
            headerBytesRead = await ReadHeaderBytesAsync(uploadStream, headerBuffer, cancellationToken);
            if (headerBytesRead == 0)
            {
                return TicketOperationResult<AttachmentResponseDto>.BadRequest(
                    "Attachment file cannot be empty.");
            }

            if (!AttachmentValidationHelper.MatchesFileSignature(
                    normalizedExtension,
                    headerBuffer.AsSpan(0, headerBytesRead)))
            {
                return TicketOperationResult<AttachmentResponseDto>.BadRequest(
                    "Attachment file signature does not match its declared extension.");
            }

            var targetDirectory = Path.GetDirectoryName(fullTargetPath);
            if (string.IsNullOrEmpty(targetDirectory))
            {
                return TicketOperationResult<AttachmentResponseDto>.Unexpected(
                    "Unable to determine attachment storage directory.");
            }

            Directory.CreateDirectory(targetDirectory);

            // Re-validate containment after creating the target directory in case an intermediate reparse point exists.
            if (!AttachmentValidationHelper.TryResolveSafePathWithinRoot(
                    _resolvedRootPath,
                    relativeStoragePath,
                    out _))
            {
                return TicketOperationResult<AttachmentResponseDto>.Unexpected(
                    "Unable to verify a safe storage location for the attachment.");
            }

            var copyBuffer = ArrayPool<byte>.Shared.Rent(CopyBufferSize);
            FileStream? destinationStream = null;
            try
            {
                destinationStream = new FileStream(
                    stagedTempPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    CopyBufferSize,
                    useAsync: true);

                totalBytesWritten = headerBytesRead;
                if (totalBytesWritten > _options.MaxFileSizeBytes)
                {
                    return TicketOperationResult<AttachmentResponseDto>.PayloadTooLarge(
                        $"Attachment file exceeds the maximum allowed size of {_options.MaxFileSizeBytes} bytes.");
                }

                await destinationStream.WriteAsync(
                    headerBuffer.AsMemory(0, headerBytesRead),
                    cancellationToken);

                while (true)
                {
                    var bytesRead = await uploadStream.ReadAsync(copyBuffer.AsMemory(), cancellationToken);
                    if (bytesRead == 0)
                    {
                        break;
                    }

                    totalBytesWritten += bytesRead;
                    if (totalBytesWritten > _options.MaxFileSizeBytes)
                    {
                        return TicketOperationResult<AttachmentResponseDto>.PayloadTooLarge(
                            $"Attachment file exceeds the maximum allowed size of {_options.MaxFileSizeBytes} bytes.");
                    }

                    await destinationStream.WriteAsync(
                        copyBuffer.AsMemory(0, bytesRead),
                        cancellationToken);
                }

                await destinationStream.FlushAsync(cancellationToken);
                writeCompleted = true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Failed while storing attachment {AttachmentId} for ticket {TicketId}.",
                    attachmentId,
                    visibleTicket.Id);

                return TicketOperationResult<AttachmentResponseDto>.Unexpected(
                    "Failed to store the attachment file.");
            }
            finally
            {
                if (destinationStream is not null)
                {
                    await destinationStream.DisposeAsync();
                }

                // Always delete incomplete staged files strictly after closing the OS file handle.
                if (!writeCompleted)
                {
                    TryDeleteOrphanedFile(stagedTempPath, attachmentId);
                }

                ArrayPool<byte>.Shared.Return(copyBuffer);
            }
        }

        if (AttachmentValidationHelper.RequiresOoxmlValidation(normalizedExtension) &&
            !AttachmentValidationHelper.ValidateOoxmlContainer(stagedTempPath, normalizedExtension))
        {
            TryDeleteOrphanedFile(stagedTempPath, attachmentId);
            return TicketOperationResult<AttachmentResponseDto>.BadRequest(
                "Attachment content is not a valid Office Open XML document.");
        }

        var attachment = new Attachment
        {
            Id = attachmentId,
            TicketId = visibleTicket.Id,
            CommentId = commentId,
            UploadedByUserId = currentUserId,
            OriginalFileName = normalizedOriginalFileName,
            StoredFileName = storedFileName,
            ContentType = canonicalContentType,
            FileSizeBytes = totalBytesWritten,
            StoragePath = relativeStoragePath,
            UploadedAtUtc = DateTimeOffset.UtcNow
        };

        SemaphoreSlim? nonRelationalLock = null;
        if (!_dbContext.Database.IsRelational())
        {
            nonRelationalLock = NonRelationalTicketLocks.GetOrAdd(visibleTicket.Id, _ => new SemaphoreSlim(1, 1));
            await nonRelationalLock.WaitAsync(cancellationToken);
        }

        try
        {
            await using var transaction = await _dbContext.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted,
                cancellationToken);

            var movedToFinal = false;
            try
            {
                await SqlServerTransactionHelper.AcquireAppLockAsync(
                    _dbContext,
                    transaction,
                    $"HelpDesk_TicketAttachment:{visibleTicket.Id:N}",
                    SqlServerTransactionHelper.DefaultLockTimeoutMs,
                    cancellationToken);

                var quotaStats = await _dbContext.Attachments
                    .AsNoTracking()
                    .Where(a => a.TicketId == visibleTicket.Id)
                    .GroupBy(_ => 1)
                    .Select(g => new
                    {
                        Count = g.Count(),
                        TotalBytes = g.Sum(a => a.FileSizeBytes)
                    })
                    .FirstOrDefaultAsync(cancellationToken);

                var currentCount = quotaStats?.Count ?? 0;
                var currentTotalBytes = quotaStats?.TotalBytes ?? 0L;

                if (currentCount >= _options.MaxFilesPerTicket)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    TryDeleteOrphanedFile(stagedTempPath, attachmentId);
                    return TicketOperationResult<AttachmentResponseDto>.Conflict(
                        $"Maximum attachment limit of {_options.MaxFilesPerTicket} files per ticket has been reached.");
                }

                if (currentTotalBytes > _options.MaxTotalBytesPerTicket - totalBytesWritten)
                {
                    await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                    TryDeleteOrphanedFile(stagedTempPath, attachmentId);
                    return TicketOperationResult<AttachmentResponseDto>.PayloadTooLarge(
                        $"Uploading this file would exceed the maximum cumulative attachment size of {_options.MaxTotalBytesPerTicket} bytes per ticket.");
                }

                File.Move(stagedTempPath, fullTargetPath, overwrite: false);
                movedToFinal = true;

                _dbContext.Attachments.Add(attachment);
                await _dbContext.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, attachment);
                TryDeleteOrphanedFile(stagedTempPath, attachmentId);
                if (movedToFinal)
                {
                    TryDeleteOrphanedFile(fullTargetPath, attachmentId);
                }
                throw;
            }
            catch (Exception ex)
            {
                await SqlServerTransactionHelper.TryRollbackAsync(transaction, _logger);
                SqlServerTransactionHelper.DetachTrackedEntries(_dbContext, attachment);
                TryDeleteOrphanedFile(stagedTempPath, attachmentId);
                if (movedToFinal)
                {
                    TryDeleteOrphanedFile(fullTargetPath, attachmentId);
                }

                _logger.LogError(
                    ex,
                    "Failed to persist attachment {AttachmentId} on ticket {TicketId}.",
                    attachment.Id,
                    attachment.TicketId);

                return TicketOperationResult<AttachmentResponseDto>.Unexpected(
                    "Failed to save attachment metadata.");
            }
        }
        finally
        {
            nonRelationalLock?.Release();
        }

        _logger.LogInformation(
            "Uploaded attachment {AttachmentId} ({FileSizeBytes} bytes) to ticket {TicketId} by user {UserId}.",
            attachment.Id,
            attachment.FileSizeBytes,
            attachment.TicketId,
            attachment.UploadedByUserId);

        return TicketOperationResult<AttachmentResponseDto>.Success(new AttachmentResponseDto
        {
            Id = attachment.Id,
            TicketId = attachment.TicketId,
            CommentId = attachment.CommentId,
            UploadedByUserId = attachment.UploadedByUserId,
            OriginalFileName = attachment.OriginalFileName,
            ContentType = attachment.ContentType,
            FileSizeBytes = attachment.FileSizeBytes,
            UploadedAtUtc = attachment.UploadedAtUtc
        });
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<IReadOnlyList<AttachmentResponseDto>>> GetAttachmentsAsync(
        Guid ticketId,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (ticketId == Guid.Empty || currentUserId == Guid.Empty)
        {
            return TicketOperationResult<IReadOnlyList<AttachmentResponseDto>>.NotFound("Ticket was not found.");
        }

        var (isActive, roles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            currentUserId,
            cancellationToken);

        if (!isActive)
        {
            return TicketOperationResult<IReadOnlyList<AttachmentResponseDto>>.NotFound("Ticket was not found.");
        }

        var visibleTicket = await TicketService.ApplyVisibilityFilter(
                _dbContext.Tickets.AsNoTracking(),
                currentUserId,
                roles)
            .Where(t => t.Id == ticketId)
            .Select(t => new { t.Id, t.RequesterId, t.AssignedToId })
            .FirstOrDefaultAsync(cancellationToken);

        if (visibleTicket is null)
        {
            return TicketOperationResult<IReadOnlyList<AttachmentResponseDto>>.NotFound("Ticket was not found.");
        }

        var canViewInternal = TicketCommentService.CanAccessInternalComments(
            currentUserId,
            roles,
            visibleTicket.RequesterId,
            visibleTicket.AssignedToId);

        var query = _dbContext.Attachments
            .AsNoTracking()
            .Where(a => a.TicketId == visibleTicket.Id);

        if (!canViewInternal)
        {
            query = query.Where(a => a.CommentId == null || !a.Comment!.IsInternal);
        }

        var attachments = await query
            .OrderBy(a => a.UploadedAtUtc)
            .ThenBy(a => a.Id)
            .Select(a => new AttachmentResponseDto
            {
                Id = a.Id,
                TicketId = a.TicketId,
                CommentId = a.CommentId,
                UploadedByUserId = a.UploadedByUserId,
                OriginalFileName = a.OriginalFileName,
                ContentType = a.ContentType,
                FileSizeBytes = a.FileSizeBytes,
                UploadedAtUtc = a.UploadedAtUtc
            })
            .ToListAsync(cancellationToken);

        return TicketOperationResult<IReadOnlyList<AttachmentResponseDto>>.Success(attachments);
    }

    /// <inheritdoc />
    public async Task<TicketOperationResult<AttachmentDownloadResult>> DownloadAttachmentAsync(
        Guid ticketId,
        Guid attachmentId,
        Guid currentUserId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (ticketId == Guid.Empty || attachmentId == Guid.Empty || currentUserId == Guid.Empty)
        {
            return TicketOperationResult<AttachmentDownloadResult>.NotFound("Attachment was not found.");
        }

        var (isActive, roles) = await TicketService.GetServerSideUserAccessAsync(
            _dbContext,
            currentUserId,
            cancellationToken);

        if (!isActive)
        {
            return TicketOperationResult<AttachmentDownloadResult>.NotFound("Attachment was not found.");
        }

        var visibleTicket = await TicketService.ApplyVisibilityFilter(
                _dbContext.Tickets.AsNoTracking(),
                currentUserId,
                roles)
            .Where(t => t.Id == ticketId)
            .Select(t => new { t.Id, t.RequesterId, t.AssignedToId })
            .FirstOrDefaultAsync(cancellationToken);

        if (visibleTicket is null)
        {
            return TicketOperationResult<AttachmentDownloadResult>.NotFound("Ticket was not found.");
        }

        var canViewInternal = TicketCommentService.CanAccessInternalComments(
            currentUserId,
            roles,
            visibleTicket.RequesterId,
            visibleTicket.AssignedToId);

        var attachment = await _dbContext.Attachments
            .AsNoTracking()
            .Where(a => a.Id == attachmentId &&
                        a.TicketId == visibleTicket.Id &&
                        (canViewInternal || a.CommentId == null || !a.Comment!.IsInternal))
            .Select(a => new
            {
                a.OriginalFileName,
                a.ContentType,
                a.StoragePath
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (attachment is null)
        {
            return TicketOperationResult<AttachmentDownloadResult>.NotFound("Attachment was not found.");
        }

        if (!AttachmentValidationHelper.TryResolveSafePathWithinRoot(
                _resolvedRootPath,
                attachment.StoragePath,
                out var fullPath) ||
            !File.Exists(fullPath))
        {
            _logger.LogWarning(
                "Attachment {AttachmentId} for ticket {TicketId} could not be resolved safely on disk.",
                attachmentId,
                visibleTicket.Id);

            return TicketOperationResult<AttachmentDownloadResult>.NotFound("Attachment file was not found.");
        }

        var safeContentType = AttachmentValidationHelper.GetSafeDownloadContentType(
            attachment.OriginalFileName,
            attachment.ContentType);

        var readStream = new FileStream(
            fullPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            CopyBufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        return TicketOperationResult<AttachmentDownloadResult>.Success(
            new AttachmentDownloadResult(readStream, safeContentType, attachment.OriginalFileName));
    }

    private static async Task<int> ReadHeaderBytesAsync(
        Stream stream,
        byte[] buffer,
        CancellationToken cancellationToken)
    {
        var totalRead = 0;
        while (totalRead < buffer.Length)
        {
            var bytesRead = await stream.ReadAsync(
                buffer.AsMemory(totalRead, buffer.Length - totalRead),
                cancellationToken);

            if (bytesRead == 0)
            {
                break;
            }

            totalRead += bytesRead;
        }

        return totalRead;
    }

    private void TryDeleteOrphanedFile(string fullTargetPath, Guid attachmentId)
    {
        try
        {
            if (File.Exists(fullTargetPath))
            {
                File.Delete(fullTargetPath);
            }
        }
        catch (Exception cleanupEx)
        {
            _logger.LogWarning(
                cleanupEx,
                "Failed to delete orphaned physical file for attachment {AttachmentId}.",
                attachmentId);
        }
    }
}
