using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using AudioHQ.App;

namespace AudioHQ.App.ViewModels;

public static class AppMixerLayout
{
    public static bool TogglePin<T>(ObservableCollection<T> rows, T row)
        where T : class, IAppMixerRow
    {
        int current = rows.IndexOf(row);
        if (current < 0) return false;

        row.IsPinned = !row.IsPinned;

        int target = rows.Count(a => a.IsPinned && !ReferenceEquals(a, row));
        target = Math.Clamp(target, 0, rows.Count - 1);
        if (current != target) rows.Move(current, target);
        return true;
    }

    public static bool MoveWithinPinGroup<T>(ObservableCollection<T> rows, T source, T target)
        where T : class, IAppMixerRow
    {
        if (source is null || target is null || ReferenceEquals(source, target)) return false;
        if (source.IsPinned != target.IsPinned) return false;

        int from = rows.IndexOf(source), to = rows.IndexOf(target);
        if (from < 0 || to < 0 || from == to) return false;

        rows.Move(from, to);
        return true;
    }

    /// <summary>
    /// Saved rows indexed by app key, first occurrence wins. Settings can contain duplicate
    /// keys (older builds appended without de-duplicating, or a hand-edited file); a plain
    /// <c>ToDictionary</c> throws on those and would abort every refresh, so duplicates and
    /// null/blank entries are skipped here instead.
    /// </summary>
    public static Dictionary<string, AppMixerDefinition> IndexByKey(
        IReadOnlyList<AppMixerDefinition> savedRows)
    {
        var index = new Dictionary<string, AppMixerDefinition>();
        foreach (var (row, _) in ValidSaved(savedRows))
            index.TryAdd(row.Key, row);
        return index;
    }

    /// <summary>Saved row order keyed by app key, first occurrence wins; duplicate (or
    /// null/blank) entries are ignored so a persisted layout can never throw.</summary>
    public static Dictionary<string, int> OrderByKey(
        IReadOnlyList<AppMixerDefinition> savedRows)
    {
        var order = new Dictionary<string, int>();
        foreach (var (row, position) in ValidSaved(savedRows))
            order.TryAdd(row.Key, position);
        return order;
    }

    public static void ApplySavedOrder<T>(ObservableCollection<T> rows, IReadOnlyList<AppMixerDefinition> savedRows)
        where T : class, IAppMixerRow
    {
        if (savedRows is null || savedRows.Count == 0 || rows.Count < 2) return;

        var savedOrder = OrderByKey(savedRows);

        var ordered = rows
            .Select((row, index) => new { Row = row, CurrentIndex = index })
            .OrderBy(x => x.Row.IsPinned ? 0 : 1)
            .ThenBy(x => x.Row.Key is not null && savedOrder.TryGetValue(x.Row.Key, out var position) ? position : int.MaxValue)
            .ThenBy(x => x.CurrentIndex)
            .Select(x => x.Row)
            .ToList();

        for (int target = 0; target < ordered.Count; target++)
        {
            int current = rows.IndexOf(ordered[target]);
            if (current >= 0 && current != target)
                rows.Move(current, target);
        }
    }

    public static List<AppMixerDefinition> PersistLayout<T>(
        IEnumerable<T> rows,
        IEnumerable<AppMixerDefinition> previousRows)
        where T : IAppMixerRow
    {
        var seen = new HashSet<string>();
        var result = new List<AppMixerDefinition>();

        foreach (var row in rows)
        {
            if (string.IsNullOrEmpty(row.Key)) continue;
            if (!seen.Add(row.Key)) continue; // never persist the same row twice
            result.Add(new AppMixerDefinition { Key = row.Key, Pinned = row.IsPinned });
        }

        if (previousRows is not null)
        {
            foreach (var saved in previousRows)
            {
                // Duplicate saved entries are collapsed, so the persisted list can never carry
                // the same key twice (which used to make the next load throw).
                if (saved is null || string.IsNullOrEmpty(saved.Key)) continue;
                if (!seen.Add(saved.Key)) continue;
                result.Add(saved);
            }
        }

        return result;
    }

    private static IEnumerable<(AppMixerDefinition Row, int Position)> ValidSaved(
        IReadOnlyList<AppMixerDefinition> savedRows)
    {
        if (savedRows is null) yield break;
        for (int i = 0; i < savedRows.Count; i++)
        {
            var row = savedRows[i];
            if (row is null || string.IsNullOrEmpty(row.Key)) continue;
            yield return (row, i);
        }
    }
}
