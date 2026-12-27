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

    /// <summary>
    /// マップ済みネットワークドライブの表示名（エクスプローラー形式）。
    /// 例: <c>R:</c> + <c>\\fileserver\Share</c> → <c>Share (\\fileserver) (R:)</c>。
    /// リモート先が取れない場合はドライブレターのみ返す。
    /// </summary>
    public static string FormatNetworkDriveHeader(string driveLetter, string? remotePath)
    {
        var letter = driveLetter.Trim().TrimEnd('\\', '/');
        if (string.IsNullOrWhiteSpace(remotePath))
        {
            return letter;
        }

        var trimmed = remotePath.Trim().TrimEnd('\\', '/');
        if (!trimmed.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return letter;
        }

        var parts = trimmed[2..].Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
        {
            return letter;
        }

        var leaf = parts[^1];
        var parent = @"\\" + string.Join('\\', parts[..^1]);
        return $"{leaf} ({parent}) ({letter})";
    }

    /// <summary><c>\\server</c> ちょうど（共有名なしの UNC ホスト）なら正規化形を返す。</summary>
    public static bool TryNormalizeUncHostRoot(string? path, out string hostPath)
    {
        hostPath = string.Empty;
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var trimmed = path.Trim().TrimEnd('\\', '/');
        if (!trimmed.StartsWith(@"\\", StringComparison.Ordinal) || trimmed.Length <= 2)
        {
            return false;
        }

        var host = trimmed[2..];
        if (host.IndexOfAny(['\\', '/', ':']) >= 0)
        {
            return false;
        }

        // \\? や \\. はデバイスパス接頭辞なのでホスト扱いしない。
        if (host is "?" or ".")
        {
            return false;
        }

        hostPath = @"\\" + host;
        return true;
    }

    public static bool IsUncHostRoot(string? path) => TryNormalizeUncHostRoot(path, out _);

    public static string UncHostDisplayName(string hostPath) =>
        TryNormalizeUncHostRoot(hostPath, out var normalized)
            ? normalized[2..]
            : hostPath.Trim().TrimStart('\\', '/');

    /// <summary>実フォルダではないナビノード（ネットワーク見出し・UNC ホスト）。</summary>
    public static bool IsNonFolderNode(string? path) =>
        IsGroupTag(path) || IsUncHostRoot(path);

    /// <summary>展開していたフォルダ。無いローカルパス・グループ／UNC 以外は落とす。</summary>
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

            if (TryNormalizeUncHostRoot(raw, out var host))
            {
                if (seen.Add(host))
                {
                    result.Add(host);
                }

                continue;
            }

            if (!PathUtil.TryGetFullPathTrimmedSeparators(raw, out var full)
                || !seen.Add(full))
            {
                continue;
            }

            // UNC パスは起動時の同期 Directory.Exists でオフライン時に十数秒固まるため、形式のみ検証する。
            if (!full.StartsWith(@"\\", StringComparison.Ordinal) && !Directory.Exists(full))
            {
                seen.Remove(full);
                continue;
            }

            result.Add(full);
        }

        return [.. result];
    }

    public static string[] SerializeExpanded(IEnumerable<string> paths) => ResolveExpanded(paths);

    /// <summary>
    /// ドライブルート／UNC ホスト／UNC 共有ルート／ネットワーク見出しは * の再帰対象外（直下1段のみ）。
    /// </summary>
    public static bool IsRestrictedExpandRoot(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return true;
        }

        if (IsNonFolderNode(path))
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
    /// リネーム／削除の対象外（ドライブ根・UNC ホスト・UNC 共有根・ネットワーク見出し）。
    /// ライブラリツリーの「ルート自体は消さない／改名しない」に相当。
    /// </summary>
    public static bool IsProtectedMutationRoot(string? path) =>
        IsNonFolderNode(path) || IsRestrictedExpandRoot(path);

    /// <summary>直下に新しいフォルダを作れるか（非フォルダノード以外の実在ディレクトリ）。</summary>
    public static bool CanCreateFolderUnder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || IsNonFolderNode(path))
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
    public static bool IsUncShareRoot(string? path) => TryGetUncShareName(path, out _);

    /// <summary><c>\\server\share</c> ちょうどなら共有名（<c>share</c>）を返す。</summary>
    public static bool TryGetUncShareName(string? path, out string shareName)
    {
        shareName = string.Empty;
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var trim = path.Trim().TrimEnd('\\', '/');
        if (!trim.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return false;
        }

        var parts = trim[2..].Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2)
        {
            return false;
        }

        shareName = parts[1];
        return true;
    }
}
