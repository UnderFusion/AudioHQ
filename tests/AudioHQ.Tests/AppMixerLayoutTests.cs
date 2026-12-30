using System.Collections.ObjectModel;
using AudioHQ.App;
using AudioHQ.App.ViewModels;

namespace AudioHQ.Tests;

public sealed class AppMixerLayoutTests
{
    [Fact]
    public void TogglePin_MovesRowToPinnedBoundary()
    {
        var rows = Rows(("a", true), ("b", false), ("c", false));

        var changed = AppMixerLayout.TogglePin(rows, rows[2]);

        Assert.True(changed);
        Assert.Equal(new[] { "a", "c", "b" }, rows.Select(r => r.Key));
        Assert.True(rows[1].IsPinned);
    }

    [Fact]
    public void MoveWithinPinGroup_RejectsCrossGroupMove()
    {
        var rows = Rows(("a", true), ("b", false));

        var changed = AppMixerLayout.MoveWithinPinGroup(rows, rows[0], rows[1]);

        Assert.False(changed);
        Assert.Equal(new[] { "a", "b" }, rows.Select(r => r.Key));
    }

    [Fact]
    public void ApplySavedOrder_KeepsPinnedRowsFirstAndUsesSavedOrder()
    {
        var rows = Rows(("c", false), ("b", true), ("a", true), ("d", false));
        var saved = new[]
        {
            new AppMixerDefinition { Key = "a", Pinned = true },
            new AppMixerDefinition { Key = "b", Pinned = true },
            new AppMixerDefinition { Key = "d", Pinned = false },
            new AppMixerDefinition { Key = "c", Pinned = false },
        };

        AppMixerLayout.ApplySavedOrder(rows, saved);

        Assert.Equal(new[] { "a", "b", "d", "c" }, rows.Select(r => r.Key));
    }

    [Fact]
    public void PersistLayout_KeepsAbsentSavedRowsAfterCurrentRows()
    {
        var rows = Rows(("b", true), ("a", false));
        var previous = new[]
        {
            new AppMixerDefinition { Key = "a", Pinned = false },
            new AppMixerDefinition { Key = "missing", Pinned = true },
        };

        var persisted = AppMixerLayout.PersistLayout(rows, previous);

        Assert.Equal(new[] { "b", "a", "missing" }, persisted.Select(r => r.Key));
        Assert.True(persisted[0].Pinned);
        Assert.True(persisted[2].Pinned);
    }

    [Fact]
    public void ApplySavedOrder_WithDuplicateSavedKeys_DoesNotThrow_AndFirstEntryWins()
    {
        // Legacy/hand-edited settings can repeat a key; ToDictionary used to throw here and
        // abort the refresh. The first occurrence must win.
        var rows = Rows(("c", false), ("b", false), ("a", false));
        var saved = new[]
        {
            new AppMixerDefinition { Key = "b", Pinned = false }, // position 0 wins
            new AppMixerDefinition { Key = "a", Pinned = false }, // position 1
            new AppMixerDefinition { Key = "b", Pinned = true },  // duplicate, ignored
            new AppMixerDefinition { Key = "c", Pinned = false }, // position 3
        };

        AppMixerLayout.ApplySavedOrder(rows, saved);

        Assert.Equal(new[] { "b", "a", "c" }, rows.Select(r => r.Key));
    }

    [Fact]
    public void ApplySavedOrder_WithNullEntries_DoesNotThrow()
    {
        var rows = Rows(("b", false), ("a", false));
        var saved = new AppMixerDefinition[] { null!, new() { Key = "a", Pinned = false } };

        AppMixerLayout.ApplySavedOrder(rows, saved);

        Assert.Equal(new[] { "a", "b" }, rows.Select(r => r.Key));
    }

    [Fact]
    public void IndexByKey_FirstDuplicateWins_AndBlankKeysAreSkipped()
    {
        var saved = new[]
        {
            new AppMixerDefinition { Key = "a", Pinned = true },
            new AppMixerDefinition { Key = "a", Pinned = false },
            new AppMixerDefinition { Key = "", Pinned = true },
            new AppMixerDefinition { Key = "b", Pinned = false },
        };

        var index = AppMixerLayout.IndexByKey(saved);

        Assert.Equal(2, index.Count);
        Assert.True(index["a"].Pinned);
        Assert.False(index["b"].Pinned);
    }

    [Fact]
    public void OrderByKey_FirstDuplicateWins()
    {
        var saved = new[]
        {
            new AppMixerDefinition { Key = "x", Pinned = false },
            new AppMixerDefinition { Key = "y", Pinned = false },
            new AppMixerDefinition { Key = "x", Pinned = true },
        };

        var order = AppMixerLayout.OrderByKey(saved);

        Assert.Equal(0, order["x"]);
        Assert.Equal(1, order["y"]);
    }

    [Fact]
    public void PersistLayout_CollapsesDuplicateSavedRows_AndKeepsAbsentOnce()
    {
        var rows = Rows(("a", false));
        var previous = new[]
        {
            new AppMixerDefinition { Key = "a", Pinned = true },     // current row state wins
            new AppMixerDefinition { Key = "a", Pinned = false },    // duplicate, ignored
            new AppMixerDefinition { Key = "ghost", Pinned = true },
            new AppMixerDefinition { Key = "ghost", Pinned = false },
        };

        var persisted = AppMixerLayout.PersistLayout(rows, previous);

        Assert.Equal(new[] { "a", "ghost" }, persisted.Select(r => r.Key));
        Assert.False(persisted[0].Pinned);
        Assert.True(persisted[1].Pinned);
    }

    [Fact]
    public void PersistLayout_WritesEachCurrentRowOnce()
    {
        var rows = Rows(("a", true), ("a", false), ("b", false));

        var persisted = AppMixerLayout.PersistLayout(rows, Array.Empty<AppMixerDefinition>());

        Assert.Equal(new[] { "a", "b" }, persisted.Select(r => r.Key));
        Assert.True(persisted[0].Pinned);
    }

    private static ObservableCollection<Row> Rows(params (string Key, bool Pinned)[] rows) =>
        new(rows.Select(r => new Row(r.Key, r.Pinned)));

    private sealed class Row : IAppMixerRow
    {
        public Row(string key, bool isPinned)
        {
            Key = key;
            IsPinned = isPinned;
        }

        public string Key { get; }
        public bool IsPinned { get; set; }
    }
}
