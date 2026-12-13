using System.IO;
using System.Windows.Input;
using MgaSonicAnvil.Config;
using MgaSonicAnvil.Domain;
using MgaSonicAnvil.UI;
using Xunit;

namespace MgaSonicAnvil.Tests;

public sealed class LibraryExplorerPathsTests
{
    [Fact]
    public void Resolve_Empty_IsDefaultRootFolder()
    {
        var expected = LibraryExplorerPaths.DefaultRootFolder();
        Assert.Equal(expected, LibraryExplorerPaths.Resolve(null));
        Assert.Equal(expected, LibraryExplorerPaths.Resolve(""));
        Assert.Equal(expected, LibraryExplorerPaths.Resolve("   "));
    }

    [Fact]
    public void Resolve_Missing_IsDefaultRootFolder()
    {
        var missing = Path.Combine(Path.GetTempPath(), "mga-anvil-missing-explorer-" + Guid.NewGuid().ToString("N"));
        Assert.Equal(LibraryExplorerPaths.DefaultRootFolder(), LibraryExplorerPaths.Resolve(missing));
    }

    [Fact]
    public void Resolve_Existing_KeepsFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), "mga-anvil-explorer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Assert.Equal(Path.GetFullPath(root), LibraryExplorerPaths.Resolve(root));
        }
        finally
        {
            Directory.Delete(root);
        }
    }

    [Fact]
    public void ResolveRoots_Empty_IsMusic()
    {
        var expected = LibraryExplorerPaths.DefaultRootFolder();
        Assert.Equal([expected], LibraryExplorerPaths.ResolveRoots(null));
        Assert.Equal([expected], LibraryExplorerPaths.ResolveRoots([]));
    }

    [Fact]
    public void ResolveRoots_KeepsExistingUnique()
    {
        var a = Path.Combine(Path.GetTempPath(), "mga-anvil-root-a-" + Guid.NewGuid().ToString("N"));
        var b = Path.Combine(Path.GetTempPath(), "mga-anvil-root-b-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(a);
        Directory.CreateDirectory(b);
        try
        {
            var roots = LibraryExplorerPaths.ResolveRoots([a, b, a]);
            Assert.Equal(2, roots.Length);
            Assert.Contains(Path.GetFullPath(a).TrimEnd('\\', '/'), roots);
            Assert.Contains(Path.GetFullPath(b).TrimEnd('\\', '/'), roots);
        }
        finally
        {
            Directory.Delete(a);
            Directory.Delete(b);
        }
    }

    [Fact]
    public void ResolveRoots_KeepsMissing_MarksIsMissing()
    {
        var existing = Path.Combine(Path.GetTempPath(), "mga-anvil-root-ok-" + Guid.NewGuid().ToString("N"));
        var missing = Path.Combine(Path.GetTempPath(), "mga-anvil-root-missing-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(existing);
        try
        {
            var roots = LibraryExplorerPaths.ResolveRoots([existing, missing, missing]);
            Assert.Equal(2, roots.Length);
            Assert.Contains(Path.GetFullPath(existing).TrimEnd('\\', '/'), roots);
            Assert.Contains(Path.GetFullPath(missing).TrimEnd('\\', '/'), roots);
            Assert.False(LibraryExplorerPaths.IsMissing(existing));
            Assert.True(LibraryExplorerPaths.IsMissing(missing));
        }
        finally
        {
            Directory.Delete(existing);
        }
    }

    [Fact]
    public void ExistingFolders_KeepsDirectories_DropsFilesAndMissing()
    {
        var root = Path.Combine(Path.GetTempPath(), "mga-anvil-exist-folders-" + Guid.NewGuid().ToString("N"));
        var file = Path.Combine(root, "a.wav");
        var missing = Path.Combine(Path.GetTempPath(), "mga-anvil-missing-folder-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        File.WriteAllBytes(file, [0]);
        try
        {
            var folders = LibraryExplorerPaths.ExistingFolders([root, file, missing, root]);
            Assert.Equal([Path.GetFullPath(root).TrimEnd('\\', '/')], folders);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void MoveSelected_Up_ShiftsBlockAndStopsAtTop()
    {
        var items = new List<string> { "a", "b", "c", "d" };
        LibraryExplorerPaths.MoveSelected(items, new HashSet<string> { "b", "c" }, -1);
        Assert.Equal(["b", "c", "a", "d"], items);

        LibraryExplorerPaths.MoveSelected(items, new HashSet<string> { "b" }, -1);
        Assert.Equal(["b", "c", "a", "d"], items);
    }

    [Fact]
    public void MoveSelected_Down_ShiftsBlockAndStopsAtBottom()
    {
        var items = new List<string> { "a", "b", "c", "d" };
        LibraryExplorerPaths.MoveSelected(items, new HashSet<string> { "b", "c" }, 1);
        Assert.Equal(["a", "d", "b", "c"], items);

        LibraryExplorerPaths.MoveSelected(items, new HashSet<string> { "c" }, 1);
        Assert.Equal(["a", "d", "b", "c"], items);
    }

    [Fact]
    public void MoveSelectedToIndex_MovesBlockPreservingOrder()
    {
        var items = new List<string> { "a", "b", "c", "d" };
        LibraryExplorerPaths.MoveSelectedToIndex(items, new HashSet<string> { "b", "c" }, 4);
        Assert.Equal(["a", "d", "b", "c"], items);

        LibraryExplorerPaths.MoveSelectedToIndex(items, new HashSet<string> { "b", "c" }, 0);
        Assert.Equal(["b", "c", "a", "d"], items);

        LibraryExplorerPaths.MoveSelectedToIndex(items, new HashSet<string> { "b", "c" }, 1);
        Assert.Equal(["b", "c", "a", "d"], items);
    }

    [Fact]
    public void FavoritePaths_Resolve_KeepsFoldersAndMissing_DropsFiles()
    {
        var folder = Path.Combine(Path.GetTempPath(), "mga-fav-" + Guid.NewGuid().ToString("N"));
        var file = Path.Combine(folder, "track.mp3");
        var missing = Path.Combine(Path.GetTempPath(), "missing-fav-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(file, [0]);
        try
        {
            var resolved = LibraryFavoritePaths.Resolve([folder, folder, file, missing]);
            Assert.Equal([Path.GetFullPath(folder), Path.GetFullPath(missing)], resolved);
            Assert.False(LibraryFavoritePaths.IsMissing(folder));
            Assert.True(LibraryFavoritePaths.IsMissing(file));
            Assert.True(LibraryFavoritePaths.IsMissing(missing));
            Assert.Equal(Path.GetFileName(folder), LibraryFavoritePaths.DisplayName(folder));
            Assert.DoesNotContain('\\', LibraryFavoritePaths.DisplayName(folder));
            Assert.Equal(Path.GetFileName(missing), LibraryFavoritePaths.DisplayName(missing));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void AppSettings_EmptyExplorerPath_ResolvesToDefaultRoot()
    {
        var settings = new AppSettings();
        Assert.Equal(LibraryExplorerPaths.DefaultRootFolder(), settings.ResolvedLibraryExplorerPath());
        Assert.Equal([LibraryExplorerPaths.DefaultRootFolder()], settings.ResolvedLibraryExplorerRoots());
        settings.ApplyLibraryExplorerPath(Path.Combine(Path.GetTempPath(), "mga-anvil-missing-apply-" + Guid.NewGuid().ToString("N")));
        Assert.Equal(LibraryExplorerPaths.DefaultRootFolder(), settings.LibraryExplorerPath);
        var folder = Path.Combine(Path.GetTempPath(), "mga-anvil-expanded-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            settings.ApplyLibraryExplorerExpanded([folder, folder, Path.Combine(Path.GetTempPath(), "mga-missing-expanded")]);
            Assert.Equal(
                [Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)],
                settings.ResolvedLibraryExplorerExpanded());
        }
        finally
        {
            Directory.Delete(folder);
        }
    }

    [Fact]
    public void ClampLibraryExplorerWidth_UsesDefaultAndBounds()
    {
        var def = DesignMetrics.LibraryExplorerWidth;
        var min = DesignMetrics.LibraryExplorerMinWidth;
        var max = DesignMetrics.LibraryExplorerMaxWidth;
        Assert.Equal(def, DesignMetrics.ClampLibraryExplorerWidth(0));
        Assert.Equal(def, DesignMetrics.ClampLibraryExplorerWidth(-1));
        Assert.Equal(min, DesignMetrics.ClampLibraryExplorerWidth(min - 10));
        Assert.Equal(max, DesignMetrics.ClampLibraryExplorerWidth(max + 50));
        Assert.Equal(min + 40, DesignMetrics.ClampLibraryExplorerWidth(min + 40));
        Assert.Equal(1, DesignMetrics.LibraryExplorerSplitterWidth);
        Assert.Equal(24, DesignMetrics.LibrarySplitterHitThickness);
        Assert.Equal(DesignMetrics.LibrarySplitterHitThickness, DesignMetrics.LibraryFavoritesSplitterHitHeight);
        Assert.Equal(240, DesignMetrics.LibrarySplitterRevealDistance);
        Assert.Equal(320, DesignMetrics.LibraryScrollRevealDistance);
        Assert.Equal(48, DesignMetrics.LibraryPlaylistHorizontalKeyStep);
        Assert.Equal(80, DesignMetrics.LibraryPlaylistHorizontalWheelStep);
    }

    [Fact]
    public void LibraryScrollReveal_NearEdge_UsesDistance()
    {
        Assert.False(LibraryScrollReveal.IsNearEdge(67, 100, 32));
        Assert.True(LibraryScrollReveal.IsNearEdge(68, 100, 32));
        Assert.True(LibraryScrollReveal.IsNearEdge(99, 100, 32));
        Assert.True(LibraryScrollReveal.IsNearEdge(0, 20, 32));
        Assert.False(LibraryScrollReveal.IsNearEdge(50, 0, 32));
        Assert.True(LibraryScrollReveal.IsNearEnd(110, 100, 32, 24));
        Assert.False(LibraryScrollReveal.IsNearEnd(150, 100, 32, 24));
        Assert.False(LibraryScrollReveal.IsNearEnd(50, 100, 32, 24));
        Assert.True(LibraryScrollReveal.IsOverHorizontalBar(50, 90, 100, 100, 32, 24));
        Assert.False(LibraryScrollReveal.IsOverHorizontalBar(400, 90, 100, 100, 32, 24));
        Assert.True(LibraryScrollReveal.IsOverVerticalBar(90, 50, 100, 100, 32, 24));
        Assert.False(LibraryScrollReveal.IsOverVerticalBar(90, 400, 100, 100, 32, 24));
    }

    [Fact]
    public void LibraryScrollReveal_Temporary_KeepsBothAxesAwayFromEdge()
    {
        LibraryScrollReveal.ResolveRevealAxes(
            temporary: true,
            hoverReveal: false,
            nearVertical: false,
            nearHorizontal: false,
            out var vertical,
            out var horizontal);
        Assert.True(vertical);
        Assert.True(horizontal);

        LibraryScrollReveal.ResolveRevealAxes(
            temporary: false,
            hoverReveal: false,
            nearVertical: true,
            nearHorizontal: false,
            out vertical,
            out horizontal);
        Assert.True(vertical);
        Assert.False(horizontal);

        LibraryScrollReveal.ResolveRevealAxes(
            temporary: false,
            hoverReveal: true,
            nearVertical: false,
            nearHorizontal: false,
            out vertical,
            out horizontal);
        Assert.True(vertical);
        Assert.True(horizontal);
    }

    [Fact]
    public void LibraryScrollReveal_ShouldRevealOnScrollChange_IgnoresLayoutOnly()
    {
        Assert.False(LibraryScrollReveal.ShouldRevealOnScrollChange(0, 0));
        Assert.True(LibraryScrollReveal.ShouldRevealOnScrollChange(1, 0));
        Assert.True(LibraryScrollReveal.ShouldRevealOnScrollChange(0, -2));
        Assert.True(LibraryScrollReveal.ShouldRevealOnScrollChange(3, 4));
    }

    [Fact]
    public void LibraryScrollReveal_NavigationKey_RequiresOverflow()
    {
        Assert.True(LibraryScrollReveal.IsScrollRevealNavigationKey(Key.Up, ModifierKeys.None));
        Assert.True(LibraryScrollReveal.IsScrollRevealNavigationKey(Key.Down, ModifierKeys.Shift));
        Assert.True(LibraryScrollReveal.IsScrollRevealNavigationKey(Key.PageUp, ModifierKeys.None));
        Assert.True(LibraryScrollReveal.IsScrollRevealNavigationKey(Key.Home, ModifierKeys.None));
        Assert.False(LibraryScrollReveal.IsScrollRevealNavigationKey(Key.Up, ModifierKeys.Alt));
        Assert.False(LibraryScrollReveal.IsScrollRevealNavigationKey(Key.A, ModifierKeys.None));
        Assert.False(LibraryScrollReveal.NeedsScrollBars(0, 0));
        Assert.False(LibraryScrollReveal.NeedsScrollBars(0.5, 0));
        Assert.True(LibraryScrollReveal.NeedsScrollBars(1, 0));
        Assert.True(LibraryScrollReveal.NeedsScrollBars(0, 2));
    }

    [Fact]
    public void LibrarySplitterReveal_NearLine_UsesDistance()
    {
        Assert.False(LibrarySplitterReveal.IsNearLine(500, 0, 240));
        Assert.True(LibrarySplitterReveal.IsNearLine(240, 0, 240));
        Assert.True(LibrarySplitterReveal.IsNearLine(0, 0, 240));
        Assert.True(LibrarySplitterReveal.IsNearLine(220, 220, 240));
        Assert.False(LibrarySplitterReveal.IsNearLine(500, 220, 240));
    }

    [Fact]
    public void LibraryHoverIdle_HidesWhenStillEvenIfNear()
    {
        Assert.Equal(3, LibraryHoverIdle.HideAfterSeconds);
        Assert.True(LibraryHoverIdle.ShouldReveal(near: true, held: false, idle: false));
        Assert.False(LibraryHoverIdle.ShouldReveal(near: true, held: false, idle: true));
        Assert.True(LibraryHoverIdle.ShouldReveal(near: false, held: true, idle: true));
        Assert.False(LibraryHoverIdle.ShouldReveal(near: false, held: false, idle: false));
    }

    [Fact]
    public void ClampLibraryFavoritesSplit_UsesHalfAndBounds()
    {
        Assert.Equal(DesignMetrics.LibraryFavoritesSplitDefault, DesignMetrics.ClampLibraryFavoritesSplit(0));
        Assert.Equal(DesignMetrics.LibraryFavoritesSplitDefault, DesignMetrics.ClampLibraryFavoritesSplit(-1));
        Assert.Equal(DesignMetrics.LibraryFavoritesSplitDefault, DesignMetrics.ClampLibraryFavoritesSplit(1));
        Assert.Equal(DesignMetrics.LibraryFavoritesSplitMin, DesignMetrics.ClampLibraryFavoritesSplit(0.01));
        Assert.Equal(DesignMetrics.LibraryFavoritesSplitMax, DesignMetrics.ClampLibraryFavoritesSplit(0.99));
        Assert.Equal(0.35, DesignMetrics.ClampLibraryFavoritesSplit(0.35));
    }

    [Fact]
    public void LibraryThisPcPaneCollapsed_DefaultsOpen_ThenRemembersUserChoice()
    {
        var settings = AppSettings.CreateDefault();
        // 既定は開いた状態。
        Assert.False(settings.LibraryThisPcPaneCollapsed);
        Assert.Equal(0, settings.LibraryFavoritesSplit);

        // ユーザーが畳んだ／高さを変えたあとはその値を覚える。
        settings.LibraryFavoritesSplit = 0.4;
        settings.LibraryThisPcPaneCollapsed = true;
        Assert.Equal(0.4, DesignMetrics.ClampLibraryFavoritesSplit(settings.LibraryFavoritesSplit));
        Assert.True(settings.LibraryThisPcPaneCollapsed);

        settings.LibraryThisPcPaneCollapsed = false;
        Assert.False(settings.LibraryThisPcPaneCollapsed);
    }
}
