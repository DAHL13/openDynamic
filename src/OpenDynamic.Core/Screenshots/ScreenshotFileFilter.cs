namespace OpenDynamic.Core.Screenshots;

/// <summary>
/// Pure domain filter and path validator for screenshot files.
/// Enforces allowed image extensions (.png, .jpg, .jpeg, .bmp, .gif, .webp),
/// rejects temporary/partial files (.tmp, .partial, names containing '~'),
/// rejects pre-existing files created before watcher activation,
/// and validates canonical paths and symbolic links against watched directory boundaries.
/// </summary>
public static class ScreenshotFileFilter
{
    private static readonly HashSet<string> AllowedExtensionsSet = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png",
        ".jpg",
        ".jpeg",
        ".bmp",
        ".gif",
        ".webp"
    };

    private static readonly string[] IgnoredSuffixes =
    [
        ".tmp",
        ".partial",
        ".crdownload",
        ".part"
    ];

    public static IReadOnlySet<string> AllowedExtensions => AllowedExtensionsSet;

    /// <summary>
    /// Determines whether the file path or file name has an allowed screenshot image extension
    /// and is not a temporary or partial file.
    /// </summary>
    public static bool IsAllowedExtension(string? filePathOrName)
    {
        if (string.IsNullOrWhiteSpace(filePathOrName))
        {
            return false;
        }

        string ext = Path.GetExtension(filePathOrName);
        if (string.IsNullOrWhiteSpace(ext))
        {
            return false;
        }

        return AllowedExtensionsSet.Contains(ext);
    }

    /// <summary>
    /// Determines whether the file name represents a temporary, partial, or backup file
    /// (.tmp, .partial, or containing '~').
    /// </summary>
    public static bool IsTemporaryOrIgnoredName(string? filePathOrName)
    {
        if (string.IsNullOrWhiteSpace(filePathOrName))
        {
            return true;
        }

        string fileName = Path.GetFileName(filePathOrName.Trim());
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return true;
        }

        if (fileName.Contains('~', StringComparison.Ordinal))
        {
            return true;
        }

        if (fileName.StartsWith('.'))
        {
            return true;
        }

        foreach (string suffix in IgnoredSuffixes)
        {
            if (fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        // Also reject compound temporary names like "capture.tmp.png" or "capture.partial.png"
        string nameWithoutExt = Path.GetFileNameWithoutExtension(fileName);
        foreach (string suffix in IgnoredSuffixes)
        {
            if (nameWithoutExt.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Checks whether a candidate file name is both non-temporary and has an allowed image extension.
    /// </summary>
    public static bool IsValidCandidateName(string? filePathOrName)
    {
        if (string.IsNullOrWhiteSpace(filePathOrName))
        {
            return false;
        }

        if (IsTemporaryOrIgnoredName(filePathOrName))
        {
            return false;
        }

        return IsAllowedExtension(filePathOrName);
    }

    /// <summary>
    /// Evaluates whether a candidate file meets all pure filter criteria:
    /// valid image extension, non-temporary name, size &gt; 0, and created/written at or after surveillance started.
    /// </summary>
    public static bool ShouldAcceptFile(
        string? filePath,
        long fileSizeBytes,
        DateTimeOffset fileTimestampUtc,
        DateTimeOffset watchStartedUtc)
    {
        if (!IsValidCandidateName(filePath))
        {
            return false;
        }

        if (fileSizeBytes <= 0)
        {
            return false;
        }

        if (fileTimestampUtc < watchStartedUtc)
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Pure canonical path boundary validation.
    /// Verifies that <paramref name="candidatePath"/> resides inside at least one of <paramref name="watchedFolders"/>
    /// and, if a symbolic link target (<paramref name="resolvedLinkTargetPath"/>) is present, that the target
    /// also resides strictly within the watched folders.
    /// </summary>
    public static bool IsPathWithinWatchedFolders(
        string? candidatePath,
        IEnumerable<string>? watchedFolders,
        string? resolvedLinkTargetPath = null)
    {
        if (string.IsNullOrWhiteSpace(candidatePath) || watchedFolders == null)
        {
            return false;
        }

        List<string> normalizedFolders = NormalizeWatchedFolders(watchedFolders);
        if (normalizedFolders.Count == 0)
        {
            return false;
        }

        string canonicalCandidate;
        try
        {
            canonicalCandidate = Path.GetFullPath(candidatePath.Trim());
        }
        catch
        {
            return false;
        }

        if (!IsCanonicalFileInsideAnyFolder(canonicalCandidate, normalizedFolders))
        {
            return false;
        }

        if (resolvedLinkTargetPath != null)
        {
            if (string.IsNullOrWhiteSpace(resolvedLinkTargetPath))
            {
                return false;
            }

            string canonicalTarget;
            try
            {
                canonicalTarget = Path.GetFullPath(resolvedLinkTargetPath.Trim());
            }
            catch
            {
                return false;
            }

            if (!IsCanonicalFileInsideAnyFolder(canonicalTarget, normalizedFolders))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Validates a file on disk prior to any action (thumbnail load, open, reveal, copy, or recycle).
    /// Ensures allowed image extension, canonical containment within watched folders, and rejects
    /// symbolic links / reparse points on either the file or any ancestor directory escaping watched folders.
    /// </summary>
    public static bool ValidateSafeImageFileOnDisk(string? filePath, IEnumerable<string>? watchedFolders)
    {
        if (!IsValidCandidateName(filePath) || watchedFolders == null)
        {
            return false;
        }

        try
        {
            List<string> normalizedFolders = NormalizeWatchedFolders(watchedFolders);
            if (normalizedFolders.Count == 0)
            {
                return false;
            }

            string fullPath = Path.GetFullPath(filePath!.Trim());
            if (!IsCanonicalFileInsideAnyFolder(fullPath, normalizedFolders))
            {
                return false;
            }

            var fileInfo = new FileInfo(fullPath);
            if (!fileInfo.Exists)
            {
                return false;
            }

            if (!ValidateAncestorDirectoriesWithinWatchedFolders(fileInfo.Directory, fullPath, normalizedFolders))
            {
                return false;
            }

            // Check if the file itself is a symbolic link or reparse point
            if ((fileInfo.Attributes & FileAttributes.ReparsePoint) != 0 || fileInfo.LinkTarget != null)
            {
                var targetInfo = fileInfo.ResolveLinkTarget(returnFinalTarget: true);
                if (targetInfo == null || string.IsNullOrWhiteSpace(targetInfo.FullName))
                {
                    return false;
                }

                string resolvedTarget = Path.GetFullPath(targetInfo.FullName);
                if (!IsValidCandidateName(resolvedTarget) ||
                    !IsCanonicalFileInsideAnyFolder(resolvedTarget, normalizedFolders) ||
                    !ValidateAncestorDirectoriesWithinWatchedFolders(new FileInfo(resolvedTarget).Directory, resolvedTarget, normalizedFolders))
                {
                    return false;
                }
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static List<string> NormalizeWatchedFolders(IEnumerable<string> watchedFolders)
    {
        List<string> normalizedFolders = new();
        foreach (string folder in watchedFolders)
        {
            if (string.IsNullOrWhiteSpace(folder))
            {
                continue;
            }

            try
            {
                string fullFolder = Path.GetFullPath(folder.Trim());
                normalizedFolders.Add(EnsureTrailingSeparator(fullFolder));
            }
            catch
            {
                // Ignore malformed folder path
            }
        }

        return normalizedFolders;
    }

    private static bool ValidateAncestorDirectoriesWithinWatchedFolders(
        DirectoryInfo? startDirectory,
        string fullFilePath,
        List<string> normalizedFolders)
    {
        var dir = startDirectory;
        while (dir != null)
        {
            string dirWithSep = EnsureTrailingSeparator(Path.GetFullPath(dir.FullName));
            bool isWatchedRootItself = normalizedFolders.Any(f =>
                dirWithSep.Equals(f, StringComparison.OrdinalIgnoreCase));
            bool isInsideWatched = normalizedFolders.Any(f =>
                dirWithSep.StartsWith(f, StringComparison.OrdinalIgnoreCase));

            if (!isInsideWatched)
            {
                break;
            }

            bool hasReparseOrLink = (dir.Attributes & FileAttributes.ReparsePoint) != 0 || dir.LinkTarget != null;
            if (hasReparseOrLink)
            {
                var dirTarget = dir.ResolveLinkTarget(returnFinalTarget: true);
                if (dirTarget == null || string.IsNullOrWhiteSpace(dirTarget.FullName))
                {
                    // Allow non-symlink cloud placeholder tags ONLY on the configured watched root itself.
                    if (!isWatchedRootItself || dir.LinkTarget != null)
                    {
                        return false;
                    }
                }
                else
                {
                    string relativeFromDir = Path.GetRelativePath(dir.FullName, fullFilePath);
                    string mappedFilePath = Path.GetFullPath(Path.Combine(dirTarget.FullName, relativeFromDir));
                    if (!IsValidCandidateName(mappedFilePath) ||
                        !IsCanonicalFileInsideAnyFolder(mappedFilePath, normalizedFolders))
                    {
                        return false;
                    }
                }
            }

            if (isWatchedRootItself)
            {
                // Stop at the configured root boundary so benign OS/OneDrive reparse tags above the root do not block valid captures.
                break;
            }

            dir = dir.Parent;
        }

        return true;
    }

    private static bool IsCanonicalFileInsideAnyFolder(string canonicalFilePath, List<string> normalizedWatchedFolders)
    {
        foreach (string folderWithSep in normalizedWatchedFolders)
        {
            if (canonicalFilePath.StartsWith(folderWithSep, StringComparison.OrdinalIgnoreCase) &&
                canonicalFilePath.Length > folderWithSep.Length)
            {
                return true;
            }
        }

        return false;
    }

    private static string EnsureTrailingSeparator(string path)
    {
        if (path.EndsWith(Path.DirectorySeparatorChar) || path.EndsWith(Path.AltDirectorySeparatorChar))
        {
            return path;
        }

        return path + Path.DirectorySeparatorChar;
    }
}
