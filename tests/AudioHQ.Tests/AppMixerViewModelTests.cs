using AudioHQ.App;
using AudioHQ.App.ViewModels;

namespace AudioHQ.Tests;

/// <summary>
/// Host-visibility gating for the per-app mixer. Only the hidden/collapsed paths are
/// exercised here: a visible refresh would enumerate the machine's real default render
/// device.
/// </summary>
public sealed class AppMixerViewModelTests
{
    private static AppMixerViewModel Create(out MixerSettings settings, Action? save = null)
    {
        settings = new MixerSettings();
        return new AppMixerViewModel(settings, save ?? (() => { }));
    }

    [Fact]
    public void SetHostVisible_IsIdempotent_AndRaisesNoChangeNotifications()
    {
        var vm = Create(out _);
        try
        {
            int notifications = 0;
            vm.PropertyChanged += (_, _) => notifications++;

            vm.SetHostVisible(true);   // already the default
            vm.SetHostVisible(false);
            vm.SetHostVisible(false);
            vm.SetHostVisible(true);
            vm.SetHostVisible(true);

            Assert.Equal(0, notifications);
        }
        finally
        {
            vm.Dispose();
        }
    }

    [Fact]
    public void OpeningWhileHostHidden_DoesNotRefresh()
    {
        var vm = Create(out var settings);
        try
        {
            vm.SetHostVisible(false);

            vm.IsExpanded = true; // remembered, but no session snapshot may run while hidden
            vm.Refresh();          // explicit refresh is a no-op too

            Assert.True(vm.IsExpanded);
            Assert.True(settings.AppMixerExpanded);
            Assert.Empty(vm.Apps);
            Assert.True(vm.IsEmpty);
        }
        finally
        {
            vm.Dispose();
        }
    }

    [Fact]
    public void SetHostVisibleHidden_WhileCollapsed_DoesNotExpandOrRefresh()
    {
        var vm = Create(out _);
        try
        {
            vm.SetHostVisible(false);

            Assert.False(vm.IsExpanded);
            Assert.Empty(vm.Apps);
        }
        finally
        {
            vm.Dispose();
        }
    }

    [Fact]
    public void Dispose_IsIdempotent_AndIgnoresLaterVisibilityOrExpandChanges()
    {
        int saved = 0;
        var vm = Create(out _, () => saved++);

        vm.Dispose();
        vm.IsExpanded = true;
        vm.SetHostVisible(false);
        vm.Refresh();
        vm.Dispose();

        Assert.False(vm.IsExpanded);
        Assert.Equal(0, saved);
        Assert.Empty(vm.Apps);
    }
}
