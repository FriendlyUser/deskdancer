using Avalonia.Controls;

namespace DeskDancer.Platform;

/// <summary>
/// What a mate's world is measured in. Its brain works in the units the system measures
/// screens and window positions in, and its window turns those into its own
/// device-independent pixels to draw them.
///
/// Windows and Linux measure the screen in real pixels, so a device-independent pixel is as
/// many of them as the window's render scaling. macOS measures it in points, which are
/// already device-independent: a Retina display renders at a scaling of 2, two pixels to a
/// point each way, but a window 100 wide is still 100 points across on it. There the desktop
/// scaling, which is always 1, is the one to go by.
/// </summary>
public static class ScreenUnits
{
    /// <summary>How many screen units make one of the window's device-independent pixels.</summary>
    public static double PerDip(WindowBase window) =>
        OperatingSystem.IsMacOS() ? window.DesktopScaling : window.RenderScaling;
}
