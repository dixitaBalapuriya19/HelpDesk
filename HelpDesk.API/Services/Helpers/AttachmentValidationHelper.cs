using System.IO.Compression;

namespace HelpDesk.API.Services.Helpers;

/// <summary>
/// Centralizes attachment filename, MIME, file-signature, OOXML structure, and safe storage path checks.
/// </summary>
public static class AttachmentValidationHelper
{
    public const int MaxOriginalFileNameLength = 255;
    public const int MaxStoredFileNameLength = 255;
    public const int MaxStoragePathLength = 1000;
    public const int RequiredHeaderProbeBytes = 8;
    public const int MaxOoxmlEntries = 5_000;
    public const long MaxOoxmlUncompressedBytes = 100L * 1024L * 1024L;

    private static readonly HashSet<string> DangerousSecondaryExtensions =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "exe", "dll", "bat", "cmd", "com", "msi", "msp", "mst", "ps1", "psm1", "psd1",
            "vbs", "vbe", "js", "jse", "wsf", "wsh", "hta", "scr", "pif", "cpl", "msc",
            "reg", "inf", "lnk", "url", "scf", "php", "php3", "php4", "php5", "phtml", "phar",
            "asp", "aspx", "ashx", "asmx", "ascx", "cshtml", "vbhtml", "razor", "jsp", "jspx",
            "war", "jar", "sh", "bash", "zsh", "csh", "ksh", "py", "pyc", "pyo", "rb", "pl",
            "cgi", "fcgi", "html", "htm", "xhtml", "svg", "svgz", "swf", "apk", "ipa", "elf",
            "so", "dylib", "app", "deb", "rpm"
        };

    private sealed record SupportedAttachmentFormat(
        string CanonicalContentType,
        string[] AcceptedClientMimeTypes,
        byte[] SignaturePrefix,
        string? RequiredOoxmlPrefix);

    private static readonly Dictionary<string, SupportedAttachmentFormat> SupportedFormats =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [".pdf"] = new(
                "application/pdf",
                ["application/pdf"],
                [0x25, 0x50, 0x44, 0x46, 0x2D], // %PDF-
                null),
            [".jpg"] = new(
                "image/jpeg",
                ["image/jpeg", "image/pjpeg"],
                [0xFF, 0xD8, 0xFF],
                null),
            [".jpeg"] = new(
                "image/jpeg",
                ["image/jpeg", "image/pjpeg"],
                [0xFF, 0xD8, 0xFF],
                null),
            [".png"] = new(
                "image/png",
                ["image/png"],
                [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A],
                null),
            [".docx"] = new(
                "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                ["application/vnd.openxmlformats-officedocument.wordprocessingml.document"],
                [0x50, 0x4B, 0x03, 0x04], // ZIP local file header
                "word/"),
            [".xlsx"] = new(
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                ["application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"],
                [0x50, 0x4B, 0x03, 0x04], // ZIP local file header
                "xl/")
        };

    public static bool TryValidateFileNameAndExtension(
        string? rawFileName,
        IEnumerable<string> configuredAllowedExtensions,
        out string normalizedFileName,
        out string normalizedExtension,
        out string canonicalContentType,
        out string errorMessage)
    {
        normalizedFileName = string.Empty;
        normalizedExtension = string.Empty;
        canonicalContentType = string.Empty;

        if (string.IsNullOrWhiteSpace(rawFileName))
        {
            errorMessage = "Attachment file name is required.";
            return false;
        }

        var trimmed = rawFileName.Trim();
        if (trimmed.Length > MaxOriginalFileNameLength)
        {
            errorMessage = $"Attachment file name must not exceed {MaxOriginalFileNameLength} characters.";
            return false;
        }

        if (trimmed.Contains('\0') ||
            trimmed.Contains('/') ||
            trimmed.Contains('\\') ||
            trimmed.Contains(':') ||
            trimmed.Contains("..", StringComparison.Ordinal))
        {
            errorMessage = "Attachment file name contains invalid path characters.";
            return false;
        }

        var invalidChars = Path.GetInvalidFileNameChars();
        foreach (var ch in trimmed)
        {
            if (char.IsControl(ch) || Array.IndexOf(invalidChars, ch) >= 0)
            {
                errorMessage = "Attachment file name contains unsupported characters.";
                return false;
            }
        }

        if (trimmed.StartsWith('.') || trimmed.EndsWith('.'))
        {
            errorMessage = "Attachment file name must have a valid extension.";
            return false;
        }

        var segments = trimmed.Split('.');
        if (segments.Length < 2 || segments.Any(string.IsNullOrWhiteSpace))
        {
            errorMessage = "Attachment file name must have a valid file name and extension.";
            return false;
        }

        // Reject disguised executable/script double extensions (e.g., shell.php.jpg, payload.exe.pdf)
        // while permitting ordinary multi-dot names such as payslip.january.pdf.
        for (var i = 1; i < segments.Length - 1; i++)
        {
            if (DangerousSecondaryExtensions.Contains(segments[i].Trim()))
            {
                errorMessage = "Attachment file name contains a disallowed embedded extension.";
                return false;
            }
        }

        var extension = "." + segments[^1].Trim().ToLowerInvariant();
        if (extension.Length <= 1)
        {
            errorMessage = "Attachment file extension is required.";
            return false;
        }

        if (extension is ".doc" or ".xls")
        {
            errorMessage = "Legacy binary Office formats (.doc, .xls) are not supported; please upload .docx or .xlsx.";
            return false;
        }

        var allowedSet = configuredAllowedExtensions
            .Where(ext => !string.IsNullOrWhiteSpace(ext))
            .Select(ext => ext.Trim().ToLowerInvariant())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (!allowedSet.Contains(extension) || !SupportedFormats.TryGetValue(extension, out var format))
        {
            errorMessage = $"File extension '{extension}' is not permitted.";
            return false;
        }

        normalizedFileName = trimmed;
        normalizedExtension = extension;
        canonicalContentType = format.CanonicalContentType;
        errorMessage = string.Empty;
        return true;
    }

    public static bool IsClientContentTypeCompatible(string extension, string? rawClientContentType)
    {
        if (string.IsNullOrWhiteSpace(rawClientContentType))
        {
            return true;
        }

        var mediaType = rawClientContentType
            .Split(';', 2)[0]
            .Trim()
            .ToLowerInvariant();

        if (string.IsNullOrEmpty(mediaType) ||
            string.Equals(mediaType, "application/octet-stream", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return SupportedFormats.TryGetValue(extension, out var format) &&
               format.AcceptedClientMimeTypes.Contains(mediaType, StringComparer.OrdinalIgnoreCase);
    }

    public static bool MatchesFileSignature(string extension, ReadOnlySpan<byte> headerBytes)
    {
        if (!SupportedFormats.TryGetValue(extension, out var format))
        {
            return false;
        }

        if (headerBytes.Length < format.SignaturePrefix.Length)
        {
            return false;
        }

        return headerBytes[..format.SignaturePrefix.Length]
            .SequenceEqual(format.SignaturePrefix);
    }

    public static bool RequiresOoxmlValidation(string extension) =>
        SupportedFormats.TryGetValue(extension, out var format) &&
        format.RequiredOoxmlPrefix is not null;

    /// <summary>
    /// Inspects only the ZIP central directory without decompressing or extracting entries to disk.
    /// Rejects malformed archives, traversal entry names, excessive entry counts, and excessive declared uncompressed sizes.
    /// </summary>
    public static bool ValidateOoxmlContainer(string filePath, string extension)
    {
        if (!SupportedFormats.TryGetValue(extension, out var format) ||
            format.RequiredOoxmlPrefix is null)
        {
            return true;
        }

        try
        {
            using var stream = new FileStream(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);

            var entries = archive.Entries;
            if (entries.Count == 0 || entries.Count > MaxOoxmlEntries)
            {
                return false;
            }

            var hasContentTypes = false;
            var hasRequiredFolder = false;
            long totalDeclaredUncompressedBytes = 0;

            foreach (var entry in entries)
            {
                if (string.IsNullOrEmpty(entry.FullName) ||
                    entry.FullName.Contains('\0') ||
                    entry.FullName.Contains('\\') ||
                    entry.FullName.StartsWith('/') ||
                    entry.FullName.Contains("..", StringComparison.Ordinal) ||
                    entry.Length < 0)
                {
                    return false;
                }

                if (entry.Length > MaxOoxmlUncompressedBytes - totalDeclaredUncompressedBytes)
                {
                    return false;
                }

                totalDeclaredUncompressedBytes += entry.Length;

                if (string.Equals(entry.FullName, "[Content_Types].xml", StringComparison.OrdinalIgnoreCase))
                {
                    hasContentTypes = true;
                }
                else if (entry.FullName.StartsWith(format.RequiredOoxmlPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    hasRequiredFolder = true;
                }
            }

            return hasContentTypes && hasRequiredFolder;
        }
        catch (InvalidDataException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }

    public static string GetSafeDownloadContentType(string originalFileName, string? storedContentType)
    {
        var extension = Path.GetExtension(originalFileName)?.ToLowerInvariant();
        if (!string.IsNullOrEmpty(extension) && SupportedFormats.TryGetValue(extension, out var format))
        {
            return format.CanonicalContentType;
        }

        return !string.IsNullOrWhiteSpace(storedContentType) && storedContentType.Length <= 150
            ? storedContentType
            : "application/octet-stream";
    }

    public static bool TryResolveSafePathWithinRoot(
        string validatedRootPath,
        string relativeStoragePath,
        out string fullPath)
    {
        fullPath = string.Empty;

        if (string.IsNullOrWhiteSpace(validatedRootPath) ||
            string.IsNullOrWhiteSpace(relativeStoragePath) ||
            relativeStoragePath.Contains('\0') ||
            relativeStoragePath.Contains(':') ||
            relativeStoragePath.Contains("..", StringComparison.Ordinal) ||
            relativeStoragePath.StartsWith('/') ||
            relativeStoragePath.StartsWith('\\'))
        {
            return false;
        }

        var invalidPathChars = Path.GetInvalidPathChars();
        if (relativeStoragePath.IndexOfAny(invalidPathChars) >= 0)
        {
            return false;
        }

        try
        {
            if (Path.IsPathRooted(relativeStoragePath))
            {
                return false;
            }

            var normalizedRoot = Path.GetFullPath(validatedRootPath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var rootWithSeparator = normalizedRoot + Path.DirectorySeparatorChar;

            var candidate = Path.GetFullPath(Path.Combine(normalizedRoot, relativeStoragePath));
            var comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            if (!candidate.StartsWith(rootWithSeparator, comparison))
            {
                return false;
            }

            if (HasReparsePointInsideRoot(normalizedRoot, candidate))
            {
                return false;
            }

            fullPath = candidate;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static bool HasReparsePointInsideRoot(string normalizedRoot, string candidatePath)
    {
        if (IsReparsePointIfExists(candidatePath, isDirectory: false))
        {
            return true;
        }

        var currentDir = Path.GetDirectoryName(candidatePath)?
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        while (!string.IsNullOrEmpty(currentDir) &&
               currentDir.Length > normalizedRoot.Length &&
               currentDir.StartsWith(normalizedRoot, comparison))
        {
            if (IsReparsePointIfExists(currentDir, isDirectory: true))
            {
                return true;
            }

            currentDir = Path.GetDirectoryName(currentDir)?
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        return false;
    }

    private static bool IsReparsePointIfExists(string path, bool isDirectory)
    {
        try
        {
            if (isDirectory)
            {
                var dir = new DirectoryInfo(path);
                return dir.Exists &&
                       ((dir.Attributes & FileAttributes.ReparsePoint) != 0 || dir.LinkTarget is not null);
            }

            var file = new FileInfo(path);
            return file.Exists &&
                   ((file.Attributes & FileAttributes.ReparsePoint) != 0 || file.LinkTarget is not null);
        }
        catch (IOException)
        {
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }
}
