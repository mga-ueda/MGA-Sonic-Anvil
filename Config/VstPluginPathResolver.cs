using System.IO;
using MgaSonicAnvil.Audio;

namespace MgaSonicAnvil.Config;

/// <summary>
/// 保存された絶対 PluginPath を、このマシン上の認識済み一覧へ寄せる。
/// パスが生きていればそのまま。死んでいれば ClassId 優先、次に表示名／ファイル名で解決。
/// settings.json の配布をポータブルにする機能ではない。
/// </summary>
internal static class VstPluginPathResolver
{
    /// <summary>
    /// 解決できたら true（元パスが生きている場合も含む）。
    /// 一覧が空／一致無しで実体も無いときは false。
    /// </summary>
    public static bool TryResolve(
        string? pluginPath,
        string? classId,
        string? displayName,
        Vst3PluginListDocument? list,
        out string resolvedPath,
        out string? resolvedClassId)
    {
        resolvedPath = string.Empty;
        resolvedClassId = string.IsNullOrWhiteSpace(classId) ? null : classId.Trim();

        if (TryUseExistingPath(pluginPath, out var existing))
        {
            resolvedPath = existing;
            return true;
        }

        var plugins = list?.Plugins;
        if (plugins is null || plugins.Length == 0)
        {
            return false;
        }

        // ClassId があるときはそれでだけ解決する（一致無しで名前へ落とすと別プラグインに化ける）。
        if (!string.IsNullOrWhiteSpace(classId))
        {
            var byClass = FindRecognized(
                plugins,
                p => string.Equals(p.ClassId, classId, StringComparison.Ordinal));
            if (byClass is not null && TryUseExistingPath(byClass.Path, out existing))
            {
                resolvedPath = existing;
                resolvedClassId = string.IsNullOrWhiteSpace(byClass.ClassId) ? resolvedClassId : byClass.ClassId;
                return true;
            }

            return false;
        }

        var nameHint = FirstNonEmpty(displayName, FileNameHint(pluginPath));
        if (!string.IsNullOrWhiteSpace(nameHint))
        {
            var byName = FindRecognized(
                plugins,
                p => string.Equals(p.Name, nameHint, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(
                        Path.GetFileNameWithoutExtension(p.Path),
                        nameHint,
                        StringComparison.OrdinalIgnoreCase));
            if (byName is not null && TryUseExistingPath(byName.Path, out existing))
            {
                resolvedPath = existing;
                resolvedClassId = string.IsNullOrWhiteSpace(byName.ClassId)
                    ? resolvedClassId
                    : byName.ClassId;
                return true;
            }
        }

        return false;
    }

    /// <summary>スナップショット配列の PluginPath をその場で直す（コピー済み配列向け）。</summary>
    public static void ResolveSnapshots(VstInsertSlotSnapshot[] slots, Vst3PluginListDocument? list = null)
    {
        ArgumentNullException.ThrowIfNull(slots);
        list ??= Vst3PluginList.Load();
        for (var i = 0; i < slots.Length; i++)
        {
            var slot = slots[i];
            if (slot is null || string.IsNullOrWhiteSpace(slot.PluginPath))
            {
                continue;
            }

            if (!TryResolve(slot.PluginPath, slot.ClassId, slot.DisplayName, list, out var path, out var cid))
            {
                continue;
            }

            slot.PluginPath = path;
            if (!string.IsNullOrWhiteSpace(cid))
            {
                slot.ClassId = cid;
            }
        }
    }

    private static Vst3PluginEntry? FindRecognized(
        Vst3PluginEntry[] plugins,
        Func<Vst3PluginEntry, bool> match)
    {
        foreach (var plugin in plugins)
        {
            if (plugin.IsRecognized && match(plugin))
            {
                return plugin;
            }
        }

        return null;
    }

    private static bool TryUseExistingPath(string? pluginPath, out string path)
    {
        path = string.Empty;
        if (string.IsNullOrWhiteSpace(pluginPath))
        {
            return false;
        }

        var trimmed = pluginPath.Trim();
        if (PathExists(trimmed))
        {
            path = trimmed;
            return true;
        }

        if (Vst3Module.TryMapX86CommonFilesToProgramFiles(trimmed, out var mapped) && PathExists(mapped))
        {
            path = mapped;
            return true;
        }

        return false;
    }

    private static bool PathExists(string path)
    {
        try
        {
            return File.Exists(path) || Directory.Exists(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException)
        {
            return false;
        }
    }

    private static string? FileNameHint(string? pluginPath)
    {
        if (string.IsNullOrWhiteSpace(pluginPath))
        {
            return null;
        }

        try
        {
            var name = Path.GetFileNameWithoutExtension(pluginPath.Trim());
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string? FirstNonEmpty(string? a, string? b)
    {
        if (!string.IsNullOrWhiteSpace(a))
        {
            return a.Trim();
        }

        return string.IsNullOrWhiteSpace(b) ? null : b.Trim();
    }
}
