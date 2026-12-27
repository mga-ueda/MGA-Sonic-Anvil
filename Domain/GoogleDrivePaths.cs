using System.IO;
using System.Security;
using System.Text.Json;
using Microsoft.Win32;

namespace MgaSonicAnvil.Domain;

/// <summary>
/// Google Drive for Desktop 由来パスの判定と設定読み取り。
/// 仮想ドライブ（ストリーミング）およびローカル同期フォルダ（ミラーリング／フォルダマウント）に対応する。
/// </summary>
internal static class GoogleDrivePaths
{
    private const string DriveFsRegistrySubKey = @"SOFTWARE\Google\DriveFS";
    private const string PerAccountPreferencesValueName = "PerAccountPreferences";

    private static readonly string[] VolumeLabels =
    [
        "Google Drive",
        "Google ドライブ",
    ];

    private static readonly string[] IconExecutableNames =
    [
        "GoogleDriveFS.exe",
        "GoogleDriveSync.exe",
    ];

    /// <summary>ボリュームラベルが Google Drive を示すか。</summary>
    public static bool IsGoogleDriveVolumeLabel(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return false;
        }

        var trimmed = label.Trim();
        foreach (var candidate in VolumeLabels)
        {
            if (string.Equals(trimmed, candidate, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// シェルアイコンの参照元パス（<c>SHGFI_ICONLOCATION</c> や <c>desktop.ini</c>）が
    /// Google Drive の実行ファイルを指すか。
    /// </summary>
    public static bool IsGoogleDriveIconLocation(string? iconLocation)
    {
        if (string.IsNullOrWhiteSpace(iconLocation))
        {
            return false;
        }

        var cleaned = StripIconResourceIndex(iconLocation);
        if (cleaned.Length == 0)
        {
            return false;
        }

        var fileName = Path.GetFileName(cleaned);
        foreach (var candidate in IconExecutableNames)
        {
            if (string.Equals(fileName, candidate, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary><c>desktop.ini</c> の本文が Google Drive アイコンを指定しているか。</summary>
    public static bool DesktopIniPointsToGoogleDrive(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return false;
        }

        using var reader = new StringReader(content);
        while (reader.ReadLine() is { } line)
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed[0] is ';' or '#' or '[')
            {
                continue;
            }

            var eq = trimmed.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            var key = trimmed[..eq].Trim();
            if (!string.Equals(key, "IconResource", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(key, "IconFile", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var value = trimmed[(eq + 1)..].Trim();
            if (IsGoogleDriveIconLocation(value))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// <c>HKCU\SOFTWARE\Google\DriveFS\PerAccountPreferences</c> の JSON から
    /// マウント先ドライブ／フォルダ・ミラーリング先ルートパスを抽出する。
    /// </summary>
    public static string[] ParsePerAccountPreferencesRoots(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("per_account_preferences", out var accounts)
                || accounts.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            var roots = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var account in accounts.EnumerateArray())
            {
                if (account.ValueKind != JsonValueKind.Object
                    || !account.TryGetProperty("value", out var value)
                    || value.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                CollectAccountRootPaths(value, roots, seen);
            }

            return [.. roots];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// <paramref name="fullPath"/> が <paramref name="roots"/> のいずれかと一致するか、その配下にあるか。
    /// 一致したルートを <paramref name="matchedRoot"/> へ返す。
    /// </summary>
    public static bool TryMatchRoot(
        string? fullPath,
        IEnumerable<string> roots,
        out string matchedRoot)
    {
        matchedRoot = string.Empty;
        if (!PathUtil.TryNormalizePrefixTrimmed(fullPath, out var normalized))
        {
            return false;
        }

        foreach (var rawRoot in roots)
        {
            if (!NormalizeConfiguredRoot(rawRoot, out var root))
            {
                continue;
            }

            if (IsSameOrDescendant(normalized, root))
            {
                matchedRoot = root;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// <paramref name="fullPath"/> からドライブルート手前まで親を辿り、
    /// Google Drive の <c>desktop.ini</c> を持つ最初の祖先フォルダを返す（ミラーリング同期向け）。
    /// </summary>
    public static bool TryFindDesktopIniRoot(string fullPath, out string rootFolder)
    {
        rootFolder = string.Empty;
        if (string.IsNullOrWhiteSpace(fullPath) || fullPath.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return false;
        }

        if (!PathUtil.TryNormalizePrefixTrimmed(fullPath, out var current))
        {
            return false;
        }

        while (!string.IsNullOrEmpty(current))
        {
            if (PathUtil.TryGetBareDriveRoot(current, out _))
            {
                return false;
            }

            if (DirectoryHasGoogleDriveDesktopIni(current))
            {
                rootFolder = current;
                return true;
            }

            var parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent)
                || string.Equals(parent, current, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            current = parent;
        }

        return false;
    }

    /// <summary>現在のユーザーのレジストリから Google Drive の構成済みルートを取得する。</summary>
    public static string[] ReadConfiguredRootsFromRegistry()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(DriveFsRegistrySubKey);
            var json = key?.GetValue(PerAccountPreferencesValueName) as string;
            return ParsePerAccountPreferencesRoots(json);
        }
        catch (Exception ex) when (ex is SecurityException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// 未マウント時などのフォールバック用に、インストール済みの <c>GoogleDriveFS.exe</c> を探す。
    /// </summary>
    public static string? FindInstalledGoogleDriveExe()
    {
        string[] baseDirs =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        ];

        foreach (var baseDir in baseDirs)
        {
            if (string.IsNullOrWhiteSpace(baseDir))
            {
                continue;
            }

            var streamRoot = Path.Combine(baseDir, "Google", "Drive File Stream");
            if (!Directory.Exists(streamRoot))
            {
                continue;
            }

            try
            {
                var direct = Path.Combine(streamRoot, "GoogleDriveFS.exe");
                if (File.Exists(direct))
                {
                    return direct;
                }

                // バージョン番号フォルダが並ぶため降順で最新版を優先する。
                foreach (var dir in Directory.EnumerateDirectories(streamRoot)
                             .OrderByDescending(static d => d, StringComparer.OrdinalIgnoreCase))
                {
                    var exe = Path.Combine(dir, "GoogleDriveFS.exe");
                    if (File.Exists(exe))
                    {
                        return exe;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        return null;
    }

    private static void CollectAccountRootPaths(
        JsonElement accountValue,
        List<string> roots,
        HashSet<string> seen)
    {
        foreach (var prop in accountValue.EnumerateObject())
        {
            if (prop.Value.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            if (!IsRootPathPropertyName(prop.Name))
            {
                continue;
            }

            var raw = prop.Value.GetString();
            if (NormalizeConfiguredRoot(raw, out var normalized) && seen.Add(normalized))
            {
                roots.Add(normalized);
            }
        }
    }

    private static bool IsRootPathPropertyName(string name)
    {
        if (string.Equals(name, "mount_point_path", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var hasMirror = name.Contains("mirror", StringComparison.OrdinalIgnoreCase);
        var hasRootOrPath = name.Contains("path", StringComparison.OrdinalIgnoreCase)
            || name.Contains("root", StringComparison.OrdinalIgnoreCase);
        return hasMirror && hasRootOrPath;
    }

    private static bool NormalizeConfiguredRoot(string? raw, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        // DriveFS の mount_point_path はドライブ文字単体（"V"）で保存される。
        if (trimmed.Length == 1 && char.IsAsciiLetter(trimmed[0]))
        {
            normalized = char.ToUpperInvariant(trimmed[0]) + @":\";
            return true;
        }

        if (PathUtil.TryGetBareDriveRoot(trimmed, out var letter))
        {
            normalized = letter + @":\";
            return true;
        }

        if (!Path.IsPathRooted(trimmed))
        {
            return false;
        }

        return PathUtil.TryNormalizePrefixTrimmed(trimmed, out normalized);
    }

    private static bool IsSameOrDescendant(string normalizedPath, string normalizedRoot)
    {
        if (string.Equals(normalizedPath, normalizedRoot, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (normalizedRoot.EndsWith(Path.DirectorySeparatorChar))
        {
            return normalizedPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase);
        }

        return normalizedPath.Length > normalizedRoot.Length
            && normalizedPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase)
            && normalizedPath[normalizedRoot.Length] == Path.DirectorySeparatorChar;
    }

    private static bool DirectoryHasGoogleDriveDesktopIni(string directory)
    {
        try
        {
            var iniPath = Path.Combine(directory, "desktop.ini");
            if (!File.Exists(iniPath))
            {
                return false;
            }

            // desktop.ini は通常数百バイト。壊れた巨大ファイルを避けるため上限を設ける。
            var info = new FileInfo(iniPath);
            if (info.Length is <= 0 or > 64 * 1024)
            {
                return false;
            }

            return DesktopIniPointsToGoogleDrive(File.ReadAllText(iniPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    private static string StripIconResourceIndex(string iconLocation)
    {
        var text = iconLocation.Trim().Trim('"').Trim();
        var comma = text.LastIndexOf(',');
        if (comma >= 0)
        {
            var tail = text[(comma + 1)..].Trim().Trim('"').Trim();
            if (int.TryParse(tail, out _))
            {
                text = text[..comma].Trim();
            }
        }

        return text.Trim('"').Trim();
    }
}
