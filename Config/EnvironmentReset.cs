using System.IO;
using MgaSonicAnvil.Audio;
using MgaSonicAnvil.Domain;
using MgaSonicAnvil.UI;

namespace MgaSonicAnvil.Config;

/// <summary>
/// 環境の全初期化。設定・VST 一覧・セッション・各種キャッシュを既定／空へ戻す。
/// </summary>
internal static class EnvironmentReset
{
    /// <summary>破壊的初期化を実行する。呼び出し前に確認ダイアログを出すこと。</summary>
    public static void Run()
    {
        // セッション作業ファイル
        AppStorage.ClearAllSessionAudio();
        DocumentSessionStore.RemoveOrphanSessionFiles(AppStorage.SessionDirectory, []);
        DocumentSessionStore.TryDeleteEmptyDirectory(AppStorage.SessionDirectory);
        AppStorage.ClearSessionDocument();

        // VST 認識一覧
        Vst3PluginList.Clear();

        // 設定を既定へ
        var fresh = AppSettings.CreateDefault();
        AppStorage.ReplaceSettings(fresh);
        AppStorage.Save();

        // キャッシュ類
        try
        {
            VideoProxy.ClearAll();
        }
        catch
        {
            // キャッシュ削除失敗は続行。
        }

        try
        {
            LibraryCatalog.Clear();
        }
        catch
        {
        }

        try
        {
            LibraryMediaCache.ClearAll();
        }
        catch
        {
        }

        try
        {
            SpectrogramCache.DeleteLeftoverTempFiles();
        }
        catch
        {
        }

        // 実行時色を既定へ
        try
        {
            UiColors.ResetToDefaults();
            UiThemeService.ApplyFromSettings(force: true);
        }
        catch
        {
        }

        SpectrogramEngine.SetColorPalette(fresh.ResolvedSpectrogramColorPalette());
        LibraryPlaylistDocuments.ApplyFromSettings(fresh);
    }
}
