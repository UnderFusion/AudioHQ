using System;
using System.Linq;
using System.Windows;

namespace AudioHQ.App;

/// <summary>
/// Switches every window header between the two looks. Each look is a theme dictionary with the
/// same keys; Seamless is merged in App.xaml and Raised is laid over it.
/// </summary>
public static class HeaderTheme
{
    private static readonly Uri RaisedSource =
        new("/AudioHQ;component/Resources/Theme/HeaderRaised.xaml", UriKind.Relative);

    private static ResourceDictionary? _raised;

    /// <summary>Raised after the look changed, with the difference in header height.</summary>
    public static event Action<double>? Changed;

    /// <summary>Space between the header and the window content in the current look.</summary>
    public static double Gap => ThemeResources.Margin("Gap.HeaderContent").Bottom;

    public static void Apply(bool raised)
    {
        // View models are also created without an Application, in tests.
        if (Application.Current?.Resources.MergedDictionaries is not { } merged) return;
        if (raised == (_raised is not null)) return;

        double before = Gap;
        if (raised) merged.Add(_raised = new ResourceDictionary { Source = RaisedSource });
        else
        {
            merged.Remove(_raised);
            _raised = null;
        }
        Changed?.Invoke(Gap - before);
    }
}
