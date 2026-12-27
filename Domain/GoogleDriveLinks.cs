using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace MgaSonicAnvil.Domain;

/// <summary>
/// Google Drive for Desktop 仮想ドライブ上のファイル／フォルダから
/// 代替データストリーム（<c>user.drive.id</c>）を読み取り、Google Drive の URL を組み立てる。
/// </summary>
internal static class GoogleDriveLinks
{
    public const string DriveIdStreamName = "user.drive.id";

    private const int MaxDriveIdBytes = 512;
    private const uint GenericRead = 0x80000000;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint FileShareDelete = 0x00000004;
    private const uint OpenExisting = 3;
    private const uint FileFlagBackupSemantics = 0x02000000;

    /// <summary>Drive ID と種別（フォルダ／ファイル拡張子）から Google Drive URL を組み立てる。</summary>
    public static bool TryBuildUrl(
        string? driveId,
        bool isDirectory,
        string? extension,
        out string url)
    {
        url = string.Empty;
        if (string.IsNullOrWhiteSpace(driveId))
        {
            return false;
        }

        var id = driveId.Trim();
        if (!IsValidDriveId(id))
        {
            return false;
        }

        if (isDirectory)
        {
            url = $"https://drive.google.com/drive/folders/{id}";
            return true;
        }

        var ext = extension?.Trim();
        url = ext?.ToLowerInvariant() switch
        {
            ".gdoc" => $"https://docs.google.com/document/d/{id}",
            ".gsheet" => $"https://docs.google.com/spreadsheets/d/{id}",
            ".gslides" => $"https://docs.google.com/presentation/d/{id}",
            ".gdraw" => $"https://docs.google.com/drawings/d/{id}",
            ".gform" => $"https://docs.google.com/forms/d/{id}",
            _ => $"https://drive.google.com/file/d/{id}/view",
        };
        return true;
    }

    /// <summary>ローカルパス（Google Drive 仮想ドライブ）から Google Drive の URL を取得する。</summary>
    public static bool TryGetLink(string? path, out string url)
    {
        url = string.Empty;
        if (string.IsNullOrWhiteSpace(path)
            || !PathUtil.TryGetFullPathTrimmed(path, out var full))
        {
            return false;
        }

        // UNC やマップ済みネットワークドライブは Google Drive 仮想ドライブではないため I/O を避ける。
        if (full.StartsWith(@"\\", StringComparison.Ordinal) || IsNetworkDrivePath(full))
        {
            return false;
        }

        var isDirectory = Directory.Exists(full);
        if (!isDirectory && !File.Exists(full))
        {
            return false;
        }

        var target = isDirectory ? PathUtil.TrimDirectorySeparators(full) : full;
        if (target.Length == 0 || PathUtil.TryGetBareDriveRoot(target, out _))
        {
            return false;
        }

        var driveId = TryReadDriveIdStream(target);
        return TryBuildUrl(
            driveId,
            isDirectory,
            isDirectory ? null : Path.GetExtension(full),
            out url);
    }

    /// <summary>指定パス群の中に 1 件でも Google Drive リンクを取得できる項目があるか。</summary>
    public static bool HasAnyLink(IEnumerable<string?> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path) || !seen.Add(path))
            {
                continue;
            }

            if (TryGetLink(path, out _))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 複数パスから取得できた Google Drive リンクをクリップボード用に CRLF 区切りでまとめる。
    /// 各項目は「ファイル名（またはフルパス）\r\nURL」の 2 行で、複数は空行なしで連続改行する。
    /// 選択順を保ち、同一 URL の重複を除く。
    /// </summary>
    public static string ClipboardLinks(IEnumerable<string?> paths, bool fullPath) =>
        ClipboardLinks(paths, fullPath, static path => TryGetLink(path, out var url) ? url : null);

    internal static string ClipboardLinks(
        IEnumerable<string?> paths,
        bool fullPath,
        Func<string, string?> resolveUrl)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(resolveUrl);

        var lines = new List<string>();
        var seenUrls = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            var url = resolveUrl(path);
            if (string.IsNullOrWhiteSpace(url) || !seenUrls.Add(url))
            {
                continue;
            }

            var label = FormatPathLabel(path, fullPath);
            if (label.Length > 0)
            {
                lines.Add(label);
            }

            lines.Add(url);
        }

        return lines.Count == 0 ? string.Empty : string.Join("\r\n", lines);
    }

    private static string FormatPathLabel(string path, bool fullPath)
    {
        if (!fullPath)
        {
            return DocumentFileNames.FileNameForClipboard(path);
        }

        return PathUtil.TryNormalizePrefixTrimmed(path, out var full) ? full : path.Trim();
    }

    private static bool IsValidDriveId(string id)
    {
        if (id.Length == 0 || id.Length > 256)
        {
            return false;
        }

        foreach (var ch in id)
        {
            if (!char.IsAsciiLetterOrDigit(ch) && ch is not ('-' or '_'))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsNetworkDrivePath(string fullPath)
    {
        if (fullPath.Length < 2 || fullPath[1] != ':' || !char.IsAsciiLetter(fullPath[0]))
        {
            return false;
        }

        try
        {
            return new DriveInfo(fullPath[..2]).DriveType == DriveType.Network;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string? TryReadDriveIdStream(string targetPath)
    {
        var basePath = targetPath.Length >= 248 && !targetPath.StartsWith(@"\\?\", StringComparison.Ordinal)
            ? @"\\?\" + targetPath
            : targetPath;
        var adsPath = $"{basePath}:{DriveIdStreamName}";

        try
        {
            using var handle = CreateFile(
                adsPath,
                GenericRead,
                FileShareRead | FileShareWrite | FileShareDelete,
                IntPtr.Zero,
                OpenExisting,
                FileFlagBackupSemantics,
                IntPtr.Zero);
            if (handle.IsInvalid)
            {
                return null;
            }

            using var stream = new FileStream(handle, FileAccess.Read);
            var buffer = new byte[MaxDriveIdBytes];
            var total = 0;
            while (total < buffer.Length)
            {
                var read = stream.Read(buffer, total, buffer.Length - total);
                if (read <= 0)
                {
                    break;
                }

                total += read;
            }

            return total == 0 ? null : Encoding.UTF8.GetString(buffer, 0, total).Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);
}
