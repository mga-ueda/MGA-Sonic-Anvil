using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Domain;

namespace MgaSonicAnvil.Config;

/// <summary>設定バックアップの JSON バンドル（settings + 任意で VST 一覧）。</summary>
internal sealed class SettingsTransferBundle
{
    public const int CurrentVersion = 1;

    public int BundleVersion { get; set; } = CurrentVersion;

    public AppSettings? Settings { get; set; }

    public Vst3PluginListDocument? VstPlugins { get; set; }
}

/// <summary>インポート結果。Skipped はユーザー向け表示ラベル。</summary>
internal sealed class SettingsTransferApplyResult
{
    public required AppSettings Settings { get; init; }

    public Vst3PluginListDocument? VstPlugins { get; init; }

    public IReadOnlyList<string> Skipped { get; init; } = [];
}

/// <summary>
/// 設定の書き出し／読み込み。デバイス ID・絶対パスは移設先で使えなければスキップし、
/// その項目は移設元（現在）の値を残す。
/// 色関連（<see cref="AppSettings.ColorsDark"/>／<c>ColorsLight</c>／<c>Colors</c>、
/// <see cref="AppSettings.UiTheme"/>、<see cref="AppSettings.SpectrogramColorPalette"/>、
/// <see cref="AppSettings.FileNameColorRules"/>）はマシン非依存のため丸ごと移す（スキップしない）。
/// ファイル直付け色（<see cref="AppSettings.FileNameColorAssignments"/>）だけパス依存で選別する。
/// VST 一覧・検索フォルダ・既定インサート／プリセットも明示的に対象（死んだパスはスキップ通知）。
/// ライブラリ／このPCツリーの展開状態（<see cref="AppSettings.LibraryExplorerExpanded"/> /
/// <see cref="AppSettings.LibraryThisPcExpanded"/>）はバックアップに含めない
/// （ローカルの settings.json では従来どおり復元する）。
/// ファイル関連付け（<see cref="FileAssociations"/>）もバックアップ対象外。AppSettings ではなく
/// この PC の Windows レジストリ（シェル ProgId／UserChoice）で管理するため、ここでは触らない。
/// <para>
/// 【保守注意】転送本体は AppSettings の JSON 丸ごとコピー。新しい設定（特にパス・デバイス・マシン固有値）を
/// AppSettings に追加したら、SanitizeDevices / SanitizePathFields / SanitizePathArrays /
/// SanitizeVstInsertPaths などのスキップ一覧にも必ず追加すること。書かない項目は自動でエクスポートされる。
/// </para>
/// </summary>
internal static class SettingsTransfer
{
    public const string FileExtension = ".anvilsettings.json";

    public static SettingsTransferBundle CreateExport(
        AppSettings settings,
        Vst3PluginListDocument? vstPlugins = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var clone = CloneSettings(settings);
        // セッション／未保存タブは設定バックアップに含めない。
        clone.OpenDocuments = [];
        clone.ClosedDocuments = [];
        // ライブラリ／このPCツリー展開はローカル復元専用。バックアップには含めない。
        clone.LibraryExplorerExpanded = [];
        clone.LibraryThisPcExpanded = [];
        // ファイル関連付けは AppSettings 外（Windows レジストリ・マシン依存）のため、
        // エクスポート対象に含まれず、ここで扱う処理もない。
        clone.SettingsGeneration = AppSettings.CurrentGeneration;
        return new SettingsTransferBundle
        {
            BundleVersion = SettingsTransferBundle.CurrentVersion,
            Settings = clone,
            VstPlugins = vstPlugins,
        };
    }

    public static string Serialize(SettingsTransferBundle bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        bundle.BundleVersion = SettingsTransferBundle.CurrentVersion;
        if (bundle.Settings is not null)
        {
            bundle.Settings.SettingsGeneration = AppSettings.CurrentGeneration;
        }

        return JsonSerializer.Serialize(bundle, SettingsTransferJsonContext.Default.SettingsTransferBundle);
    }

    public static bool TryDeserialize(string json, out SettingsTransferBundle bundle)
    {
        bundle = null!;
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize(json, SettingsTransferJsonContext.Default.SettingsTransferBundle);
            if (parsed?.Settings is null)
            {
                return false;
            }

            // BundleVersion 0 は欠落扱い（現行）。それ以外の不一致は拒否。
            if (parsed.BundleVersion != 0
                && parsed.BundleVersion != SettingsTransferBundle.CurrentVersion)
            {
                return false;
            }

            if (parsed.Settings.SettingsGeneration != 0
                && parsed.Settings.SettingsGeneration != AppSettings.CurrentGeneration)
            {
                return false;
            }

            parsed.Settings.SettingsGeneration = AppSettings.CurrentGeneration;
            parsed.Settings.EnsureSpeakerPresets();
            parsed.Settings.EnsureLayoutPresets();
            bundle = parsed;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>
    /// <paramref name="current"/> をベースに、<paramref name="imported"/> をマージする。
    /// 使えないデバイス／パスはスキップして current 側を残す。
    /// </summary>
    public static SettingsTransferApplyResult Apply(
        AppSettings current,
        SettingsTransferBundle imported,
        Func<string, string, bool>? deviceAvailable = null)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(imported);
        ArgumentNullException.ThrowIfNull(imported.Settings);

        deviceAvailable ??= DeviceExistsOnThisMachine;
        var skips = new List<string>();
        var incoming = CloneSettings(imported.Settings);
        incoming.SettingsGeneration = AppSettings.CurrentGeneration;

        if ((imported.Settings.OpenDocuments is { Length: > 0 })
            || (imported.Settings.ClosedDocuments is { Length: > 0 }))
        {
            skips.Add(SkipLabel.OpenDocuments);
        }

        incoming.OpenDocuments = [];
        incoming.ClosedDocuments = [];
        // 展開状態はバックアップ対象外。古いファイルに入っていても移設先の現行値を残す。
        incoming.LibraryExplorerExpanded = [..(current.LibraryExplorerExpanded ?? [])];
        incoming.LibraryThisPcExpanded = [..(current.LibraryThisPcExpanded ?? [])];

        // 【保守注意】AppSettings は JSON 丸ごとコピーでエクスポートされる。
        // 新しいパス・デバイス・マシン固有の値を AppSettings に足したら、下の Sanitize* にも必ず追加すること。
        // ここに書かない項目はスキップ判定されず、移設先で使えない値でもそのままインポートされる。
        // ファイル関連付け（FileAssociations）はレジストリ管理・マシン依存のためバックアップ対象外。
        // スキップ一覧にも載せず、インポートでもレジストリは変更しない（移設先で設定 UI から再設定）。
        SanitizeDevices(incoming, current, deviceAvailable, skips);
        SanitizePathFields(incoming, current, skips);
        SanitizePathArrays(incoming, current, skips);
        SanitizeFileNameColorAssignments(incoming, current, skips);
        // Colors* / UiTheme / SpectrogramColorPalette / FileNameColorRules は触らない（通常インポート）。
        var vstPlugins = SanitizeVstPlugins(imported.VstPlugins, skips);
        SanitizeVstInsertPaths(incoming, skips);

        incoming.EnsureSpeakerPresets();
        incoming.EnsureLayoutPresets();

        return new SettingsTransferApplyResult
        {
            Settings = incoming,
            VstPlugins = vstPlugins,
            Skipped = skips,
        };
    }

    /// <summary>実体の無い Path のプラグインを一覧から外し、スキップへ載せる。</summary>
    internal static Vst3PluginListDocument? SanitizeVstPlugins(
        Vst3PluginListDocument? document,
        List<string> skips)
    {
        if (document?.Plugins is null || document.Plugins.Length == 0)
        {
            return document;
        }

        var kept = new List<Vst3PluginEntry>(document.Plugins.Length);
        foreach (var plugin in document.Plugins)
        {
            if (plugin is null || string.IsNullOrWhiteSpace(plugin.Path))
            {
                continue;
            }

            if (PathExists(plugin.Path, allowDirectory: true))
            {
                kept.Add(plugin);
                continue;
            }

            skips.Add(SkipLabel.VstPluginList(plugin.Name, plugin.Path));
        }

        return new Vst3PluginListDocument
        {
            SchemaVersion = document.SchemaVersion,
            ScannedAtUtc = document.ScannedAtUtc,
            Plugins = [.. kept],
        };
    }

    public static bool DeviceExistsOnThisMachine(string audioApi, string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return true;
        }

        try
        {
            var api = AudioOutputSettings.ParseApi(audioApi);
            foreach (var device in AudioOutputFactory.EnumerateDevices(api))
            {
                if (string.Equals(device.Id, deviceId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        catch
        {
            return false;
        }

        return false;
    }

    // 【スキップ一覧・デバイス】SpeakerPresets[].AudioDeviceId / 再生デバイス / RecordDeviceId。
    // 新しいデバイス ID を AppSettings に追加したら、ここにも存在確認と差し戻しを足すこと。
    // JSON 丸ごとコピーのため、対象外にしたい項目をここに書かないと自動でエクスポート／インポートされる。
    private static void SanitizeDevices(
        AppSettings incoming,
        AppSettings current,
        Func<string, string, bool> deviceAvailable,
        List<string> skips)
    {
        foreach (var preset in incoming.SpeakerPresets ?? [])
        {
            var api = preset.AudioApi ?? "WaveOut";
            var id = preset.AudioDeviceId ?? string.Empty;
            if (deviceAvailable(api, id))
            {
                continue;
            }

            skips.Add(SkipLabel.SpeakerDevice(preset.DisplayName(), id));
            var fallback = current.FindSpeaker(preset.Id);
            preset.AudioDeviceId = fallback?.AudioDeviceId ?? string.Empty;
            if (fallback is not null && string.IsNullOrWhiteSpace(preset.AudioApi))
            {
                preset.AudioApi = fallback.AudioApi;
            }
        }

        incoming.EnsureSpeakerPresets();
        var active = incoming.ResolvedSpeaker();
        if (!deviceAvailable(active.AudioApi ?? "WaveOut", active.AudioDeviceId ?? string.Empty))
        {
            skips.Add(SkipLabel.ActivePlaybackDevice(active.AudioDeviceId ?? string.Empty));
            var cur = current.ResolvedSpeaker();
            active.AudioDeviceId = cur.AudioDeviceId ?? string.Empty;
            active.AudioApi = cur.AudioApi ?? "WaveOut";
            incoming.EnsureSpeakerPresets();
        }

        if (!string.IsNullOrWhiteSpace(incoming.RecordDeviceId)
            && !RecordDeviceExists(incoming.AudioApi ?? "WaveOut", incoming.RecordDeviceId))
        {
            skips.Add(SkipLabel.RecordDevice(incoming.RecordDeviceId));
            incoming.RecordDeviceId = current.RecordDeviceId ?? string.Empty;
        }
    }

    private static bool RecordDeviceExists(string audioApi, string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return true;
        }

        try
        {
            var api = AudioOutputSettings.ParseApi(audioApi);
            foreach (var device in AudioCaptureFactory.EnumerateDevices(api))
            {
                if (string.Equals(device.Id, deviceId, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        catch
        {
            return false;
        }

        return false;
    }

    // 【スキップ一覧・単一パス】Lame/FFmpeg/壁紙/ライブラリ/最終フォルダ/Waapi など（下の KeepOrSkipPath 列挙）。
    // 新しい絶対パス項目を AppSettings に追加したら、この一覧にも KeepOrSkipPath を足すこと。
    // JSON 丸ごとコピーのため、対象外にしたい項目をここに書かないと自動でエクスポート／インポートされる。
    private static void SanitizePathFields(
        AppSettings incoming,
        AppSettings current,
        List<string> skips)
    {
        KeepOrSkipPath(nameof(AppSettings.LameExePath), () => incoming.LameExePath, v => incoming.LameExePath = v, current.LameExePath, SkipLabel.LameExe, skips);
        KeepOrSkipPath(nameof(AppSettings.FfmpegExePath), () => incoming.FfmpegExePath, v => incoming.FfmpegExePath = v, current.FfmpegExePath, SkipLabel.FfmpegExe, skips);
        KeepOrSkipPath(nameof(AppSettings.WallpaperPath), () => incoming.WallpaperPath, v => incoming.WallpaperPath = v, current.WallpaperPath, SkipLabel.Wallpaper, skips);
        KeepOrSkipPath(nameof(AppSettings.LibraryExplorerPath), () => incoming.LibraryExplorerPath, v => incoming.LibraryExplorerPath = v, current.LibraryExplorerPath, SkipLabel.LibraryExplorerPath, skips, allowDirectory: true);
        KeepOrSkipPath(nameof(AppSettings.LastOpenFolder), () => incoming.LastOpenFolder, v => incoming.LastOpenFolder = v, current.LastOpenFolder, SkipLabel.LastOpenFolder, skips, allowDirectory: true);
        KeepOrSkipPath(nameof(AppSettings.LastExportFolder), () => incoming.LastExportFolder, v => incoming.LastExportFolder = v, current.LastExportFolder, SkipLabel.LastExportFolder, skips, allowDirectory: true);
        KeepOrSkipPath(nameof(AppSettings.LastBouncePath), () => incoming.LastBouncePath, v => incoming.LastBouncePath = v, current.LastBouncePath, SkipLabel.LastBouncePath, skips);
        KeepOrSkipPath(nameof(AppSettings.LastDocumentPath), () => incoming.LastDocumentPath, v => incoming.LastDocumentPath = v, current.LastDocumentPath, SkipLabel.LastDocument, skips);
        KeepOrSkipPath(nameof(AppSettings.WaapiKeptTargetPath), () => incoming.WaapiKeptTargetPath, v => incoming.WaapiKeptTargetPath = v, current.WaapiKeptTargetPath, SkipLabel.WaapiPath, skips, allowDirectory: true);
        KeepOrSkipPath(nameof(AppSettings.WaapiKeptTargetProjectFilePath), () => incoming.WaapiKeptTargetProjectFilePath, v => incoming.WaapiKeptTargetProjectFilePath = v, current.WaapiKeptTargetProjectFilePath, SkipLabel.WaapiProject, skips);
        KeepOrSkipPath(nameof(AppSettings.WaapiLastProjectFilePath), () => incoming.WaapiLastProjectFilePath, v => incoming.WaapiLastProjectFilePath = v, current.WaapiLastProjectFilePath, SkipLabel.WaapiProject, skips);
        KeepOrSkipPath(nameof(AppSettings.WaapiOutputDirectory), () => incoming.WaapiOutputDirectory, v => incoming.WaapiOutputDirectory = v, current.WaapiOutputDirectory, SkipLabel.WaapiOutput, skips, allowDirectory: true);
    }

    // 【スキップ一覧・パス配列】Vst3SearchPaths / LibraryExplorerRoots / 旧 Favorites。
    // LibraryExplorerExpanded / LibraryThisPcExpanded は Apply で現行値を残す（バックアップ対象外）。
    // 新しいパス配列を AppSettings に追加したら、この FilterExistingPaths 一覧にも足すこと。
    // JSON 丸ごとコピーのため、対象外にしたい項目をここに書かないと自動でエクスポート／インポートされる。
    private static void SanitizePathArrays(
        AppSettings incoming,
        AppSettings current,
        List<string> skips)
    {
        _ = current;
        incoming.Vst3SearchPaths = FilterExistingPaths(
            incoming.Vst3SearchPaths,
            SkipLabel.Vst3SearchPath,
            skips,
            directories: true);
        incoming.LibraryExplorerRoots = FilterExistingPaths(
            incoming.LibraryExplorerRoots,
            SkipLabel.LibraryRoot,
            skips,
            directories: true);
        // 旧お気に入りはインポート後にルートへマージされる想定で、存在するパスだけ残す。
        incoming.LibraryFavorites = FilterExistingPaths(
            incoming.LibraryFavorites,
            SkipLabel.LibraryFavorite,
            skips,
            directories: true);
    }

    private static void SanitizeFileNameColorAssignments(
        AppSettings incoming,
        AppSettings current,
        List<string> skips)
    {
        _ = current;
        var kept = new List<FileNameColorAssignment>();
        foreach (var item in incoming.FileNameColorAssignments ?? [])
        {
            if (item is null || string.IsNullOrWhiteSpace(item.Path))
            {
                continue;
            }

            if (PathExists(item.Path, allowDirectory: false))
            {
                kept.Add(item);
                continue;
            }

            skips.Add(SkipLabel.FileNameColor(item.Path));
        }

        incoming.FileNameColorAssignments = [.. kept];
    }

    // 【スキップ一覧・VST PluginPath】DefaultVstInserts / VstInsertChainPresets の各 slot.PluginPath。
    // 新しいネスト型に PluginPath 等のマシン固有パスを足したら、同様のサニタイズを追加すること。
    // JSON 丸ごとコピーのため、対象外にしたい項目をここに書かないと自動でエクスポート／インポートされる。
    private static void SanitizeVstInsertPaths(AppSettings incoming, List<string> skips)
    {
        // 存在しない Path はスキップ通知。ClassId があればスロットは残して Resolver に任せる。
        // ClassId も無ければスロットを空にする。
        void SanitizeSlots(VstInsertSlotSnapshot[]? slots, string kind)
        {
            if (slots is null)
            {
                return;
            }

            for (var i = 0; i < slots.Length; i++)
            {
                var slot = slots[i];
                if (slot is null || string.IsNullOrWhiteSpace(slot.PluginPath))
                {
                    continue;
                }

                if (PathExists(slot.PluginPath, allowDirectory: true))
                {
                    continue;
                }

                skips.Add(SkipLabel.VstPath(kind, slot.DisplayName ?? slot.PluginPath));
                if (!string.IsNullOrWhiteSpace(slot.ClassId))
                {
                    continue;
                }

                slots[i] = new VstInsertSlotSnapshot();
            }
        }

        SanitizeSlots(incoming.DefaultVstInserts, "default");
        foreach (var preset in incoming.VstInsertChainPresets ?? [])
        {
            SanitizeSlots(preset.Slots, preset.Name ?? preset.Id ?? "preset");
        }
    }

    private static void KeepOrSkipPath(
        string _,
        Func<string> get,
        Action<string> set,
        string currentValue,
        Func<string, string> label,
        List<string> skips,
        bool allowDirectory = false)
    {
        var value = get() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        if (PathExists(value, allowDirectory))
        {
            return;
        }

        skips.Add(label(value));
        set(currentValue ?? string.Empty);
    }

    private static string[] FilterExistingPaths(
        string[]? incoming,
        Func<string, string> label,
        List<string> skips,
        bool directories)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in incoming ?? [])
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            if (!PathExists(raw, directories))
            {
                skips.Add(label(raw));
                continue;
            }

            if (seen.Add(raw))
            {
                result.Add(raw);
            }
        }

        return [.. result];
    }

    private static bool PathExists(string path, bool allowDirectory)
    {
        try
        {
            if (File.Exists(path))
            {
                return true;
            }

            return allowDirectory && Directory.Exists(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException)
        {
            return false;
        }
    }

    private static AppSettings CloneSettings(AppSettings settings)
    {
        var json = JsonSerializer.Serialize(settings, AppSettingsJsonContext.Default.AppSettings);
        var clone = JsonSerializer.Deserialize(json, AppSettingsJsonContext.Default.AppSettings)
            ?? AppSettings.CreateDefault();
        clone.EnsureSpeakerPresets();
        clone.EnsureLayoutPresets();
        return clone;
    }

    /// <summary>スキップ理由の表示文言（UiStrings・テスト参照）。</summary>
    internal static class SkipLabel
    {
        public static string OpenDocuments => UiStrings.SkipSettingsOpenDocuments;

        public static string SpeakerDevice(string presetName, string deviceId) =>
            UiStrings.SkipSettingsSpeakerDevice(presetName, deviceId);

        public static string ActivePlaybackDevice(string deviceId) =>
            UiStrings.SkipSettingsPlaybackDevice(deviceId);

        public static string RecordDevice(string deviceId) =>
            UiStrings.SkipSettingsRecordDevice(deviceId);

        public static string LameExe(string path) =>
            UiStrings.SkipSettingsPath(UiStrings.SkipSettingsPathLame, path);

        public static string FfmpegExe(string path) =>
            UiStrings.SkipSettingsPath(UiStrings.SkipSettingsPathFfmpeg, path);

        public static string Wallpaper(string path) =>
            UiStrings.SkipSettingsPath(UiStrings.SkipSettingsPathWallpaper, path);

        public static string LibraryExplorerPath(string path) =>
            UiStrings.SkipSettingsPath(UiStrings.SkipSettingsPathLibrary, path);

        public static string LastOpenFolder(string path) =>
            UiStrings.SkipSettingsPath(UiStrings.SkipSettingsPathLastOpen, path);

        public static string LastExportFolder(string path) =>
            UiStrings.SkipSettingsPath(UiStrings.SkipSettingsPathLastExport, path);

        public static string LastBouncePath(string path) =>
            UiStrings.SkipSettingsPath(UiStrings.SkipSettingsPathLastBounce, path);

        public static string LastDocument(string path) =>
            UiStrings.SkipSettingsPath(UiStrings.SkipSettingsPathLastDocument, path);

        public static string WaapiPath(string path) =>
            UiStrings.SkipSettingsPath(UiStrings.SkipSettingsPathWaapi, path);

        public static string WaapiProject(string path) =>
            UiStrings.SkipSettingsPath(UiStrings.SkipSettingsPathWaapiProject, path);

        public static string WaapiOutput(string path) =>
            UiStrings.SkipSettingsPath(UiStrings.SkipSettingsPathWaapiOutput, path);

        public static string Vst3SearchPath(string path) =>
            UiStrings.SkipSettingsPath(UiStrings.SkipSettingsPathVst3, path);

        public static string LibraryRoot(string path) =>
            UiStrings.SkipSettingsPath(UiStrings.SkipSettingsPathLibraryRoot, path);

        public static string LibraryFavorite(string path) =>
            UiStrings.SkipSettingsPath(UiStrings.SkipSettingsPathLibraryFavorite, path);

        public static string FileNameColor(string path) =>
            UiStrings.SkipSettingsPath(UiStrings.SkipSettingsPathFileColor, path);

        public static string VstPath(string kind, string path) =>
            UiStrings.SkipSettingsVstPath(kind, path);

        public static string VstPluginList(string name, string path) =>
            UiStrings.SkipSettingsVstPluginList(
                string.IsNullOrWhiteSpace(name) ? path : name,
                path);
    }
}

[JsonSerializable(typeof(SettingsTransferBundle))]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(Vst3PluginListDocument))]
[JsonSourceGenerationOptions(WriteIndented = true)]
internal partial class SettingsTransferJsonContext : JsonSerializerContext;
