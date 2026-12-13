namespace HelpDesk.API.Options;

/// <summary>
/// Strongly typed file storage and upload policy configuration for ticket attachments.
/// </summary>
public sealed class AttachmentStorageOptions
{
    public const string SectionName = "AttachmentStorage";
    public const string QuotasSectionName = "Attachments";
    public const int DefaultMaxFilesPerTicket = 10;
    public const long DefaultMaxTotalBytesPerTicket = 25L * 1024L * 1024L;
    public const long DefaultMaxFileSizeBytes = 10L * 1024L * 1024L;
    public const long MaxSupportedFileSizeBytes = 100L * 1024L * 1024L;
    public const long MultipartEnvelopeOverheadBytes = 256L * 1024L;

    public static readonly string[] DefaultAllowedExtensions =
    [
        ".pdf",
        ".jpg",
        ".jpeg",
        ".png",
        ".docx",
        ".xlsx"
    ];

    public string RootPath { get; set; } = "App_Data/Attachments";

    public long MaxFileSizeBytes { get; set; } = DefaultMaxFileSizeBytes;

    public long MaxFileBytes
    {
        get => MaxFileSizeBytes;
        set => MaxFileSizeBytes = value;
    }

    public int MaxFilesPerTicket { get; set; } = DefaultMaxFilesPerTicket;

    public long MaxTotalBytesPerTicket { get; set; } = DefaultMaxTotalBytesPerTicket;

    public string[] AllowedExtensions { get; set; } = [.. DefaultAllowedExtensions];

    /// <summary>
    /// Validates options and resolves the physical storage directory outside the web root.
    /// </summary>
    public string ResolveValidatedRootPath(string contentRootPath)
    {
        if (string.IsNullOrWhiteSpace(contentRootPath))
        {
            throw new InvalidOperationException("Application content root path is required.");
        }

        if (string.IsNullOrWhiteSpace(RootPath))
        {
            throw new InvalidOperationException(
                $"Missing required configuration value: '{SectionName}:RootPath'.");
        }

        if (MaxFileSizeBytes <= 0 || MaxFileSizeBytes > MaxSupportedFileSizeBytes)
        {
            throw new InvalidOperationException(
                $"Configuration value '{SectionName}:MaxFileSizeBytes' / '{QuotasSectionName}:MaxFileBytes' must be between 1 and {MaxSupportedFileSizeBytes} bytes.");
        }

        if (MaxFilesPerTicket <= 0)
        {
            throw new InvalidOperationException(
                $"Configuration value '{QuotasSectionName}:MaxFilesPerTicket' must be greater than zero.");
        }

        if (MaxTotalBytesPerTicket <= 0)
        {
            throw new InvalidOperationException(
                $"Configuration value '{QuotasSectionName}:MaxTotalBytesPerTicket' must be greater than zero.");
        }

        if (MaxFileSizeBytes > MaxTotalBytesPerTicket)
        {
            throw new InvalidOperationException(
                $"Configuration value '{QuotasSectionName}:MaxFileBytes' cannot exceed '{QuotasSectionName}:MaxTotalBytesPerTicket'.");
        }

        if (AllowedExtensions is null || AllowedExtensions.Length == 0)
        {
            throw new InvalidOperationException(
                $"Configuration value '{SectionName}:AllowedExtensions' must include at least one allowed extension.");
        }

        var normalizedContentRoot = Path.GetFullPath(contentRootPath)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var webRoot = Path.Combine(normalizedContentRoot, "wwwroot");

        var candidateRoot = Path.IsPathRooted(RootPath)
            ? RootPath
            : Path.Combine(normalizedContentRoot, RootPath);

        var resolvedRoot = Path.GetFullPath(candidateRoot)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        var rootAnchor = Path.GetPathRoot(resolvedRoot)?
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (string.IsNullOrWhiteSpace(resolvedRoot) ||
            string.Equals(resolvedRoot, rootAnchor, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Configuration value '{SectionName}:RootPath' cannot point to a filesystem root.");
        }

        if (IsSameOrChildPath(resolvedRoot, webRoot))
        {
            throw new InvalidOperationException(
                $"Configuration value '{SectionName}:RootPath' must be located outside wwwroot.");
        }

        return resolvedRoot;
    }

    public bool TryValidate(string contentRootPath, out string? errorMessage)
    {
        try
        {
            ResolveValidatedRootPath(contentRootPath);
            errorMessage = null;
            return true;
        }
        catch (InvalidOperationException ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    private static bool IsSameOrChildPath(string candidatePath, string parentPath)
    {
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (string.Equals(candidatePath, parentPath, comparison))
        {
            return true;
        }

        var parentWithSeparator = parentPath + Path.DirectorySeparatorChar;
        return candidatePath.StartsWith(parentWithSeparator, comparison);
    }
}
