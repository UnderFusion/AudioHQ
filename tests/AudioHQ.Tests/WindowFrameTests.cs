using AudioHQ.App;
using AudioHQ.App.ViewModels;

namespace AudioHQ.Tests;

/// <summary>Window header choice, strip sizing and the saved window size.</summary>
public class WindowFrameTests
{
    [Fact]
    public void HeaderIsSeamlessUntilTheOtherLookIsChosen()
    {
        var settings = new MixerSettings();
        var applied = new List<bool>();
        int saves = 0;
        var appearance = new AppearanceViewModel(settings, () => saves++, applied.Add);
        Assert.True(appearance.IsHeaderSeamless);

        appearance.IsHeaderRaised = true;
        // The radio button that loses its mark writes false back; that must change nothing.
        appearance.IsHeaderSeamless = false;
        Assert.True(settings.RaisedHeader);
        Assert.Equal([false, true], applied);
        Assert.Equal(1, saves);

        appearance.IsHeaderSeamless = true;
        Assert.False(appearance.IsHeaderRaised);
        Assert.Equal([false, true, false], applied);
    }

    [Theory]
    [InlineData(554, 3, 118)]  // the automatic width: exactly the narrowest strips
    [InlineData(814, 3, 183)]  // wider window: every strip grows by the same amount
    [InlineData(4000, 3, 200)] // capped
    [InlineData(300, 3, 118)]  // too narrow: the row scrolls instead
    [InlineData(300, 0, 200)]  // no outputs yet
    public void StripsShareTheWindowWidth(double area, int outputs, double expected) =>
        Assert.Equal(expected, MixerWindowSizer.StripWidth(area, outputs, addCard: 58, gap: 6, min: 118, max: 200));

    [Theory]
    [InlineData(1920, 990, 860, 1.65)]  // 1080p: as tall as the height allows
    [InlineData(1000, 990, 860, 1.163)] // many strips: the width decides
    [InlineData(900, 990, 1800, 1)]     // never smaller than the normal window
    [InlineData(3840, 2110, 860, 2.5)]  // capped
    public void FullScreenEnlargesTheMixer(double width, double height, double minWidth, double expected) =>
        Assert.Equal(expected, MixerZoom.Zoom(new System.Windows.Size(width, height), 600, minWidth, 2.5), 3);

    [Theory]
    [InlineData(700.0, 700.0)]
    [InlineData(double.NaN, null)]
    [InlineData(-5.0, null)]
    [InlineData(null, null)]
    public void DamagedWindowSizeIsDropped(double? saved, double? expected)
    {
        var settings = new MixerSettings { MainWindowWidth = saved, MainWindowHeight = saved };
        MixerSettingsSanitizer.Normalize(settings);
        Assert.Equal(expected, settings.MainWindowWidth);
        Assert.Equal(expected, settings.MainWindowHeight);
    }
}
