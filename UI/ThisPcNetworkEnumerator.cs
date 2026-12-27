using System.Runtime.InteropServices;
using System.Text;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.UI;

/// <summary>
/// Windows エクスプローラーの「ネットワーク」およびマップ済みネットワークドライブ接続先を
/// Shell / MPR / NetApi 経由で取得する。
/// </summary>
internal static class ThisPcNetworkEnumerator
{
    internal readonly record struct NetworkHostEntry(string Path, string DisplayName);

    internal readonly record struct NetworkShareEntry(string Path, string DisplayName);

    private static readonly Guid FolderIdNetworkFolder = new("D20BEEC4-5CA8-4905-AE3B-BF251EA09B53");
    private static readonly Guid IidIShellFolder = new("000214E6-0000-0000-C000-000000000046");

    private const uint ShcontfFolders = 0x00000020;
    private const uint ShgdnNormal = 0x0000;
    private const uint ShgdnForParsing = 0x8000;

    private const int ErrorSuccess = 0;
    private const int ErrorMoreData = 234;
    private const uint StypeDiskTree = 0;
    private const uint StypeSpecial = 0x80000000;

    /// <summary>
    /// マップ済みネットワークドライブ（例: <c>R:</c>）の接続先 UNC パス（例: <c>\\fileserver\Share</c>）を取得する。
    /// ローカルの接続テーブルから読むため、切断中でもネットワーク待ちで固まりにくい。
    /// </summary>
    public static string? TryGetMappedDriveRemoteName(string driveName)
    {
        var local = driveName.Trim().TrimEnd('\\', '/');
        if (local.Length != 2 || local[1] != ':')
        {
            return null;
        }

        var capacity = 260;
        var buffer = new StringBuilder(capacity);
        var rc = WNetGetConnection(local, buffer, ref capacity);
        if (rc == ErrorMoreData && capacity > buffer.Capacity)
        {
            buffer = new StringBuilder(capacity);
            rc = WNetGetConnection(local, buffer, ref capacity);
        }

        return rc == ErrorSuccess && buffer.Length > 0 ? buffer.ToString() : null;
    }

    /// <summary>
    /// エクスプローラー左ペインの「ネットワーク」と同じく、ファイル共有可能なコンピューター
    /// （<c>\\host</c>）を <c>FOLDERID_NetworkFolder</c> から順次列挙してコールバックする。
    /// 完了まで十数秒かかることがあるため、バックグラウンドの STA スレッドから呼ぶこと。
    /// </summary>
    public static void EnumerateNetworkHosts(
        Action<NetworkHostEntry> onFound,
        CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var folderId = FolderIdNetworkFolder;
        if (SHGetKnownFolderIDList(ref folderId, 0, IntPtr.Zero, out var pidlNet) != 0
            || pidlNet == IntPtr.Zero)
        {
            return;
        }

        IShellFolder? folder = null;
        IEnumIDList? enumList = null;
        try
        {
            var iid = IidIShellFolder;
            if (SHBindToObject(IntPtr.Zero, pidlNet, IntPtr.Zero, ref iid, out folder) != 0
                || folder is null)
            {
                return;
            }

            if (folder.EnumObjects(IntPtr.Zero, ShcontfFolders, out enumList) != 0
                || enumList is null)
            {
                return;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (!cancellationToken.IsCancellationRequested
                   && enumList.Next(1, out var child, out var fetched) == 0
                   && fetched == 1)
            {
                try
                {
                    if (child == IntPtr.Zero)
                    {
                        continue;
                    }

                    var parsing = GetDisplayName(folder, child, ShgdnForParsing);
                    if (!LibraryThisPcPaths.TryNormalizeUncHostRoot(parsing, out var hostPath)
                        || !seen.Add(hostPath))
                    {
                        continue;
                    }

                    var display = GetDisplayName(folder, child, ShgdnNormal);
                    if (string.IsNullOrWhiteSpace(display))
                    {
                        display = LibraryThisPcPaths.UncHostDisplayName(hostPath);
                    }

                    onFound(new NetworkHostEntry(hostPath, display));
                }
                finally
                {
                    if (child != IntPtr.Zero)
                    {
                        CoTaskMemFree(child);
                    }
                }
            }
        }
        finally
        {
            if (enumList is not null)
            {
                Marshal.ReleaseComObject(enumList);
            }

            if (folder is not null)
            {
                Marshal.ReleaseComObject(folder);
            }

            CoTaskMemFree(pidlNet);
        }
    }

    /// <summary>
    /// 指定ホスト（<c>\\host</c>）の公開ディスク共有フォルダを列挙する。
    /// 通常は <c>NetShareEnum</c> を使い、失敗時は Shell 名前空間へフォールバックする。
    /// </summary>
    public static IReadOnlyList<NetworkShareEntry> EnumerateHostShares(
        string hostPath,
        CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested
            || !LibraryThisPcPaths.TryNormalizeUncHostRoot(hostPath, out var normalizedHost))
        {
            return [];
        }

        if (TryEnumerateHostSharesByNetApi(normalizedHost, cancellationToken, out var shares))
        {
            return shares;
        }

        return EnumerateHostSharesByShell(normalizedHost, cancellationToken);
    }

    private static bool TryEnumerateHostSharesByNetApi(
        string normalizedHost,
        CancellationToken cancellationToken,
        out IReadOnlyList<NetworkShareEntry> shares)
    {
        var list = new List<NetworkShareEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var resume = 0;

        while (!cancellationToken.IsCancellationRequested)
        {
            var rc = NetShareEnum(
                normalizedHost,
                1,
                out var buffer,
                -1,
                out var entriesRead,
                out _,
                ref resume);
            if (rc is not (ErrorSuccess or ErrorMoreData))
            {
                shares = [];
                return false;
            }

            try
            {
                if (buffer != IntPtr.Zero && entriesRead > 0)
                {
                    var stride = Marshal.SizeOf<ShareInfo1>();
                    for (var i = 0; i < entriesRead; i++)
                    {
                        var ptr = IntPtr.Add(buffer, i * stride);
                        var info = Marshal.PtrToStructure<ShareInfo1>(ptr);
                        if (string.IsNullOrWhiteSpace(info.NetName))
                        {
                            continue;
                        }

                        var isSpecial = (info.Type & StypeSpecial) != 0;
                        var baseType = info.Type & 0x0FFFFFFFu;
                        if (isSpecial
                            || baseType != StypeDiskTree
                            || info.NetName.EndsWith('$'))
                        {
                            continue;
                        }

                        var sharePath = $@"{normalizedHost}\{info.NetName}";
                        if (seen.Add(sharePath))
                        {
                            list.Add(new NetworkShareEntry(sharePath, info.NetName));
                        }
                    }
                }
            }
            finally
            {
                if (buffer != IntPtr.Zero)
                {
                    _ = NetApiBufferFree(buffer);
                }
            }

            if (rc != ErrorMoreData)
            {
                break;
            }
        }

        list.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.DisplayName, b.DisplayName));
        shares = list;
        return true;
    }

    private static IReadOnlyList<NetworkShareEntry> EnumerateHostSharesByShell(
        string normalizedHost,
        CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return [];
        }

        if (SHParseDisplayName(normalizedHost, IntPtr.Zero, out var pidlHost, 0, out _) != 0
            || pidlHost == IntPtr.Zero)
        {
            return [];
        }

        IShellFolder? folder = null;
        IEnumIDList? enumList = null;
        var list = new List<NetworkShareEntry>();
        try
        {
            var iid = IidIShellFolder;
            if (SHBindToObject(IntPtr.Zero, pidlHost, IntPtr.Zero, ref iid, out folder) != 0
                || folder is null)
            {
                return [];
            }

            if (folder.EnumObjects(IntPtr.Zero, ShcontfFolders, out enumList) != 0
                || enumList is null)
            {
                return [];
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (!cancellationToken.IsCancellationRequested
                   && enumList.Next(1, out var child, out var fetched) == 0
                   && fetched == 1)
            {
                try
                {
                    if (child == IntPtr.Zero)
                    {
                        continue;
                    }

                    var parsing = GetDisplayName(folder, child, ShgdnForParsing);
                    if (string.IsNullOrWhiteSpace(parsing))
                    {
                        continue;
                    }

                    var trimmed = PathUtil.TrimDirectorySeparators(parsing);
                    if (!LibraryThisPcPaths.IsUncShareRoot(trimmed) || !seen.Add(trimmed))
                    {
                        continue;
                    }

                    var parts = trimmed[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
                    var shareName = parts.Length >= 2 ? parts[1] : trimmed;
                    list.Add(new NetworkShareEntry(trimmed, shareName));
                }
                finally
                {
                    if (child != IntPtr.Zero)
                    {
                        CoTaskMemFree(child);
                    }
                }
            }
        }
        finally
        {
            if (enumList is not null)
            {
                Marshal.ReleaseComObject(enumList);
            }

            if (folder is not null)
            {
                Marshal.ReleaseComObject(folder);
            }

            CoTaskMemFree(pidlHost);
        }

        list.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.DisplayName, b.DisplayName));
        return list;
    }

    private static string GetDisplayName(IShellFolder folder, IntPtr pidl, uint flags)
    {
        if (folder.GetDisplayNameOf(pidl, flags, out var strRet) != 0)
        {
            return string.Empty;
        }

        return StrRetToBSTR(ref strRet, pidl, out var text) == 0 && !string.IsNullOrEmpty(text)
            ? text
            : string.Empty;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShareInfo1
    {
        public string NetName;
        public uint Type;
        public string Remark;
    }

    [StructLayout(LayoutKind.Explicit, Size = 264)]
    private struct StrRet
    {
        [FieldOffset(0)]
        public uint Type;

        [FieldOffset(4)]
        public IntPtr OleStr;
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214E6-0000-0000-C000-000000000046")]
    private interface IShellFolder
    {
        void ParseDisplayName(
            IntPtr hwnd,
            IntPtr pbc,
            [MarshalAs(UnmanagedType.LPWStr)] string displayName,
            out uint eaten,
            out IntPtr pidl,
            ref uint attributes);

        [PreserveSig]
        int EnumObjects(IntPtr hwnd, uint flags, out IEnumIDList? enumIdList);

        [PreserveSig]
        int BindToObject(
            IntPtr pidl,
            IntPtr pbc,
            ref Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out IShellFolder? folder);

        void BindToStorage(IntPtr pidl, IntPtr pbc, ref Guid riid, out IntPtr storage);
        void CompareIDs(IntPtr lParam, IntPtr pidl1, IntPtr pidl2);
        void CreateViewObject(IntPtr hwndOwner, ref Guid riid, out IntPtr viewObject);
        void GetAttributesOf(uint count, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] pidls, ref uint attributes);

        void GetUIObjectOf(
            IntPtr hwndOwner,
            uint count,
            [MarshalAs(UnmanagedType.LPArray)] IntPtr[] pidls,
            ref Guid riid,
            IntPtr reserved,
            out IntPtr uiObject);

        [PreserveSig]
        int GetDisplayNameOf(IntPtr pidl, uint flags, out StrRet name);

        void SetNameOf(
            IntPtr hwnd,
            IntPtr pidl,
            [MarshalAs(UnmanagedType.LPWStr)] string name,
            uint flags,
            out IntPtr pidlOut);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F2-0000-0000-C000-000000000046")]
    private interface IEnumIDList
    {
        [PreserveSig]
        int Next(uint count, out IntPtr pidl, out uint fetched);

        [PreserveSig]
        int Skip(uint count);

        [PreserveSig]
        int Reset();

        [PreserveSig]
        int Clone(out IEnumIDList? enumIdList);
    }

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
    private static extern int WNetGetConnection(string localName, StringBuilder remoteName, ref int length);

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderIDList(ref Guid rfid, uint flags, IntPtr token, out IntPtr pidl);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(
        string name,
        IntPtr pbc,
        out IntPtr pidl,
        uint sfgaoIn,
        out uint sfgaoOut);

    [DllImport("shell32.dll")]
    private static extern int SHBindToObject(
        IntPtr psf,
        IntPtr pidl,
        IntPtr pbc,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellFolder? folder);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int StrRetToBSTR(
        ref StrRet strRet,
        IntPtr pidl,
        [MarshalAs(UnmanagedType.BStr)] out string text);

    [DllImport("ole32.dll")]
    private static extern void CoTaskMemFree(IntPtr pv);

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetShareEnum(
        string serverName,
        int level,
        out IntPtr bufPtr,
        int prefMaxLen,
        out int entriesRead,
        out int totalEntries,
        ref int resumeHandle);

    [DllImport("netapi32.dll")]
    private static extern int NetApiBufferFree(IntPtr buffer);
}
