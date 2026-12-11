using System.IO;

namespace MgaSonicAnvil.Domain;

/// <summary>F10 下段「このPC」。ドライブ列挙と展開パス、ドライブルート判定。</summary>
internal static class LibraryThisPcPaths
{
    /// <summary>ネットワーク見出しノード。実パスではない。</summary>
    public const string NetworkGroupTag = "::this-pc-network";

    /// <summary>固定 → リムーバブル／光学 → ネットワーク の順。</summary>
    public static DriveInfo[] EnumerateDrives()
    {
        DriveInfo[] drives;
        try
        {
            drives = DriveInfo.GetDrives();
        }
        catch (IOException)
        {
            return [];
        }
        catch (UnauthorizedAccessException)
        {
            return [];
        }

        return [.. drives
            .Where(ShouldListDrive)
            .OrderBy(DriveSortKey)
            .ThenBy(drive => drive.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// リムーバブル／光学はメディア挿入済み（<see cref="IsReady"/>）だけ。
    /// 固定／ネットワークは列挙する（ネットワークの Ready は同期で問い合わせない）。
    /// </summary>
    public static bool ShouldListDrive(DriveInfo drive) =>
        drive.DriveType switch
        {
            DriveType.Fixed or DriveType.Network => true,
            DriveType.Removable or DriveType.CDRom => IsReady(drive),
            _ => false,
        };

    public static IEnumerable<DriveInfo> FixedAndRemovable(IEnumerable<DriveInfo> drives) =>
        drives.Where(drive => drive.DriveType is DriveType.Fixed
            or DriveType.Removable
            or DriveType.CDRom);

    public static IEnumerable<DriveInfo> NetworkDrives(IEnumerable<DriveInfo> drives) =>
        drives.Where(drive => drive.DriveType == DriveType.Network);

    /// <summary>展開していたフォルダ。無いパス・グループタグ以外は落とす。</summary>
    public static string[] ResolveExpanded(IEnumerable<string>? saved)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (saved is null)
        {
            return [];
        }

        foreach (var raw in saved)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            if (string.Equals(raw, NetworkGroupTag, StringComparison.Ordinal))
            {
                if (seen.Add(NetworkGroupTag))
                {
                    result.Add(NetworkGroupTag);
                }

                continue;
            }

            if (!PathUtil.TryGetFullPathTrimmedSeparators(raw, out var full)
                || !Directory.Exists(full)
                || !seen.Add(full))
            {
                continue;
            }

            result.Add(full);
        }

        return [.. result];
    }

    public static string[] SerializeExpanded(IEnumerable<string> paths) => ResolveExpanded(paths);

    /// <summary>
    /// ドライブルート／UNC ルート／ネットワーク見出しは * の再帰対象外（直下1段のみ）。
    /// </summary>
    public static bool IsRestrictedExpandRoot(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return true;
        }

        if (string.Equals(path, NetworkGroupTag, StringComparison.Ordinal))
        {
            return true;
        }

        if (!PathUtil.TryGetFullPathTrimmedSeparators(path, out var full))
        {
            return true;
        }

        if (IsUncShareRoot(full))
        {
            return true;
        }

        try
        {
            var drive = new DriveInfo(full);
            var root = PathUtil.TrimDirectorySeparators(drive.RootDirectory.FullName);
            return string.Equals(root, full, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static bool IsGroupTag(string? path) =>
        string.Equals(path, NetworkGroupTag, StringComparison.Ordinal);

    public static bool TryGetRootPath(DriveInfo drive, out string path)
    {
        path = string.Empty;
        try
        {
            // Directory / Path.Combine 向けに末尾 \ を残す（"D:" はカレント扱いになる）。
            path = PathUtil.ForDirectoryApi(drive.RootDirectory.FullName);
            return path.Length > 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// メディア／ボリュームの準備状態。
    /// <see cref="DriveType.Network"/> は切断時に十数秒ブロックし得るため、<strong>同期で IsReady を呼ばない</strong>
    /// （常に true＝楽観。展開時に失敗したら空になる）。
    /// </summary>
    public static bool IsReady(DriveInfo drive)
    {
        if (drive.DriveType == DriveType.Network)
        {
            return true;
        }

        try
        {
            return drive.IsReady;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// 挿抜検知用指紋。ネットワークはレター＋種別のみ（IsReady しない）。
    /// リムーバブル／光学／固定は Ready ビットを含めてメディア挿抜を拾う。
    /// </summary>
    public static string DriveFingerprint(IEnumerable<DriveInfo> drives) =>
        string.Join(
            '|',
            drives.Select(drive =>
            {
                if (drive.DriveType == DriveType.Network)
                {
                    return $"{drive.Name}:{((int)drive.DriveType)}";
                }

                var ready = IsReady(drive) ? '1' : '0';
                return $"{drive.Name}:{((int)drive.DriveType)}:{ready}";
            }));

    /// <summary>ボリュームラベル取得が安全か（ネットワークはラベル読みで固まり得る）。</summary>
    public static bool CanReadVolumeLabel(DriveInfo drive) =>
        drive.DriveType is not DriveType.Network && IsReady(drive);

    /// <summary>
    /// リネーム／削除の対象外（ドライブ根・UNC 共有根・ネットワーク見出し）。
    /// ライブラリツリーの「ルート自体は消さない／改名しない」に相当。
    /// </summary>
    public static bool IsProtectedMutationRoot(string? path) =>
        IsGroupTag(path) || IsRestrictedExpandRoot(path);

    /// <summary>直下に新しいフォルダを作れるか（見出しタグ以外の実在ディレクトリ）。</summary>
    public static bool CanCreateFolderUnder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || IsGroupTag(path))
        {
            return false;
        }

        try
        {
            return Directory.Exists(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>リネーム／削除できるか（保護ルート以外の実在フォルダ）。</summary>
    public static bool CanRenameOrDelete(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || IsProtectedMutationRoot(path))
        {
            return false;
        }

        try
        {
            return Directory.Exists(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static int DriveSortKey(DriveInfo drive) =>
        drive.DriveType switch
        {
            DriveType.Fixed => 0,
            DriveType.Removable => 1,
            DriveType.CDRom => 2,
            DriveType.Network => 3,
            _ => 9,
        };

    /// <summary>\\server\share ちょうど（それより深い UNC は通常フォルダ扱い）。</summary>
    private static bool IsUncShareRoot(string full)
    {
        if (!full.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return false;
        }

        var trim = full.TrimEnd('\\');
        var parts = trim.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 2;
    }
}
