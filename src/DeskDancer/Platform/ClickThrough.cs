using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;

namespace DeskDancer.Platform;

/// <summary>
/// Lets mouse clicks fall through the empty part of a mate's window to whatever is
/// underneath. A transparent window still swallows clicks across its whole rectangle,
/// so the window is told which rectangle actually holds the character.
///
/// Windows: a window region. This also clips drawing, so callers only shrink it while
/// nothing is being drawn outside the rectangle.
/// Linux (X11): an input shape, which affects mouse input only.
/// macOS: a window cannot be given a shape; it either takes the mouse or ignores it
/// altogether. So it is switched between the two as the pointer moves on and off the
/// rectangle, which means <see cref="FollowPointer"/> has to be called every frame.
/// Anywhere else this does nothing and the whole window stays clickable.
/// </summary>
public static class ClickThrough
{
    static bool _failed;
    static IntPtr _display;

    /// <summary>True where shrinking the clickable area also hides whatever is drawn outside it.</summary>
    public static bool ClipsDrawing => OperatingSystem.IsWindows();

    public static bool Supported =>
        !_failed && (OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS());

    /// <summary>
    /// Makes only <paramref name="solid"/> (in window pixels) receive the mouse, or the whole
    /// window when it is null. Returns false if the platform could not do it.
    /// </summary>
    public static bool Apply(Window window, PixelRect? solid)
    {
        if (!Supported) return false;
        var handle = window.TryGetPlatformHandle();
        if (handle == null || handle.Handle == IntPtr.Zero) return false;

        try
        {
            if (OperatingSystem.IsWindows() && handle.HandleDescriptor == "HWND")
            {
                ApplyWindows(handle.Handle, solid);
                return true;
            }
            if (OperatingSystem.IsLinux() && handle.HandleDescriptor == "XID")
            {
                return ApplyX11(handle.Handle, solid);
            }
            if (OperatingSystem.IsMacOS() && MacWindow(window) != IntPtr.Zero)
            {
                // Only noted here; FollowPointer acts on it.
                MacAreas.GetOrCreateValue(window).Solid = solid;
                return true;
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            // Missing libXext or similar: carry on with a fully clickable window.
            _failed = true;
            Log.Error("Click-through is not available on this system", ex);
        }
        return false;
    }

    /// <summary>
    /// True where a whole window can be made click-through while still drawing everything
    /// on it: Windows, macOS and X11 can; a Wayland window cannot be shaped that way.
    /// </summary>
    public static bool SupportsFullOverlay =>
        !_failed && (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() || OperatingSystem.IsLinux());

    /// <summary>
    /// Makes the whole of <paramref name="window"/> click-through, without clipping what it
    /// draws, and without it ever taking the focus: for an overlay drawn over the desktop.
    /// Windows gets the extra window styles for it, macOS is told to ignore the mouse, and
    /// on X11 it is given an empty input shape (the drawing shape is left alone). Returns
    /// false where that cannot be done (such as Wayland), so that nothing is drawn over the
    /// screen that could swallow a click.
    /// </summary>
    public static bool MakeFullyClickThrough(Window window)
    {
        var handle = window.TryGetPlatformHandle();
        if (handle == null || handle.Handle == IntPtr.Zero) return false;
        try
        {
            if (OperatingSystem.IsWindows() && handle.HandleDescriptor == "HWND")
            {
                MakeFullyClickThroughWindows(handle.Handle);
                return true;
            }
            if (OperatingSystem.IsLinux() && handle.HandleDescriptor == "XID")
            {
                return MakeFullyClickThroughX11(handle.Handle);
            }
            if (OperatingSystem.IsMacOS() && MacWindow(window) is { } nsWindow && nsWindow != IntPtr.Zero)
            {
                Send(nsWindow, sel_registerName("setIgnoresMouseEvents:"), true);
                return true;
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            _failed = true;
            Log.Error("A click-through overlay is not available on this system", ex);
        }
        return false;
    }

    // ---- Windows ----

    const int GwlExStyle = -20;
    const long WsExTransparent = 0x00000020, WsExLayered = 0x00080000, WsExNoActivate = 0x08000000, WsExToolWindow = 0x00000080;
    const uint LwaAlpha = 0x00000002;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    static extern IntPtr GetWindowLongPtrW(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    static extern IntPtr SetWindowLongPtrW(IntPtr hWnd, int nIndex, IntPtr value);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    static extern int GetWindowLongW(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    static extern int SetWindowLongW(IntPtr hWnd, int nIndex, int value);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetLayeredWindowAttributes(IntPtr hWnd, uint colourKey, byte alpha, uint flags);

    static void MakeFullyClickThroughWindows(IntPtr hwnd)
    {
        long add = WsExTransparent | WsExLayered | WsExNoActivate | WsExToolWindow;
        if (IntPtr.Size == 8)
        {
            long style = GetWindowLongPtrW(hwnd, GwlExStyle).ToInt64();
            SetWindowLongPtrW(hwnd, GwlExStyle, (IntPtr)(style | add));
            // A window made layered after it is shown is invisible until it is told how to be drawn.
            if ((style & WsExLayered) == 0) SetLayeredWindowAttributes(hwnd, 0, 255, LwaAlpha);
        }
        else
        {
            int style = GetWindowLongW(hwnd, GwlExStyle);
            SetWindowLongW(hwnd, GwlExStyle, style | (int)add);
            if ((style & WsExLayered) == 0) SetLayeredWindowAttributes(hwnd, 0, 255, LwaAlpha);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, [MarshalAs(UnmanagedType.Bool)] bool redraw);

    [DllImport("gdi32.dll")]
    static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool DeleteObject(IntPtr obj);

    [DllImport("user32.dll")]
    static extern IntPtr WindowFromPoint(NativePoint point);

    [DllImport("user32.dll")]
    static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    struct NativePoint
    {
        public int X, Y;
    }

    static void ApplyWindows(IntPtr hwnd, PixelRect? solid)
    {
        if (solid is not { } r)
        {
            SetWindowRgn(hwnd, IntPtr.Zero, true);
            return;
        }
        IntPtr region = CreateRectRgn(r.X, r.Y, r.Right, r.Bottom);
        // On success the system takes ownership of the region; only free it on failure.
        if (SetWindowRgn(hwnd, region, true) == 0) DeleteObject(region);
    }

    /// <summary>
    /// Whether a click at a screen point would land on <paramref name="window"/>. Windows and
    /// macOS; null where the system cannot be asked. Used by the smoke test to prove
    /// click-through really works.
    /// </summary>
    public static bool? IsWindowAt(Window window, PixelPoint screenPoint)
    {
        if (OperatingSystem.IsMacOS()) return IsWindowAtMac(window, screenPoint);
        if (!OperatingSystem.IsWindows()) return null;
        var handle = window.TryGetPlatformHandle();
        if (handle == null) return null;
        const uint root = 2; // GA_ROOT
        IntPtr hit = WindowFromPoint(new NativePoint { X = screenPoint.X, Y = screenPoint.Y });
        if (hit != IntPtr.Zero) hit = GetAncestor(hit, root);
        return hit == handle.Handle;
    }

    // ---- macOS ----

    const string ObjC = "/usr/lib/libobjc.A.dylib";

    [StructLayout(LayoutKind.Sequential)]
    struct NSPoint
    {
        public double X, Y;
    }

    [DllImport(ObjC)]
    static extern IntPtr objc_getClass(string name);

    [DllImport(ObjC)]
    static extern IntPtr sel_registerName(string name);

    // objc_msgSend has no fixed signature: each use is declared with the arguments and result
    // of the method it calls.
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    static extern nint SendForInteger(IntPtr receiver, IntPtr selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    static extern nint SendForInteger(IntPtr receiver, IntPtr selector, NSPoint point, nint number);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    static extern NSPoint SendForPoint(IntPtr receiver, IntPtr selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    static extern NSPoint SendForPoint(IntPtr receiver, IntPtr selector, NSPoint point);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    static extern void Send(IntPtr receiver, IntPtr selector, [MarshalAs(UnmanagedType.I1)] bool value);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool SendForBool(IntPtr receiver, IntPtr selector);

    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    static extern int CGWarpMouseCursorPosition(NSPoint position);

    /// <summary>What each macOS window has been told to treat as solid, and what it is doing about it.</summary>
    sealed class MacArea
    {
        public PixelRect? Solid;
        public bool Ignoring;
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Window, MacArea> MacAreas = new();

    static IntPtr MacWindow(Window window) => window.TryGetPlatformHandle() switch
    {
        Avalonia.Platform.IMacOSTopLevelPlatformHandle mac => mac.NSWindow,
        { HandleDescriptor: "NSWindow" } other => other.Handle,
        _ => IntPtr.Zero,
    };

    // AppKit measures a window's inside in points, up from its bottom-left corner. The screen is
    // measured in points too, so on a Retina display there is no scaling to undo.
    static NSPoint ToMacInside(Window window, PixelPoint screenPoint) => new()
    {
        X = (screenPoint.X - window.Position.X) / ScreenUnits.PerDip(window),
        Y = window.Bounds.Height - (screenPoint.Y - window.Position.Y) / ScreenUnits.PerDip(window),
    };

    /// <summary>
    /// macOS: makes the window take the mouse while the pointer is over its solid rectangle
    /// and ignore it otherwise, so clicks beside the character reach what is underneath. Call
    /// it every frame; <paramref name="held"/> is whether a mouse button is being held on the
    /// window, which must not be let go of halfway. Returns whether the window is taking the
    /// mouse, or null where none of this applies.
    /// </summary>
    public static bool? FollowPointer(Window window, bool held)
    {
        if (!OperatingSystem.IsMacOS() || _failed || !MacAreas.TryGetValue(window, out var area)) return null;
        IntPtr nsWindow = MacWindow(window);
        if (nsWindow == IntPtr.Zero) return null;
        try
        {
            bool take = held || area.Solid is not { } solid || solid.Contains(PointerInside(window, nsWindow));
            if (take == area.Ignoring)
            {
                Send(nsWindow, sel_registerName("setIgnoresMouseEvents:"), !take);
                area.Ignoring = !take;
            }
            return take;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            _failed = true;
            Log.Error("Click-through is not available on this system", ex);
            return null;
        }
    }

    /// <summary>
    /// Where the pointer is, whether or not the window is being sent mouse events: in screen
    /// units from the window's top-left corner, as its solid rectangle is given.
    /// </summary>
    static PixelPoint PointerInside(Window window, IntPtr nsWindow)
    {
        NSPoint inside = SendForPoint(nsWindow, sel_registerName("mouseLocationOutsideOfEventStream"));
        double scale = ScreenUnits.PerDip(window);
        return new PixelPoint((int)Math.Floor(inside.X * scale), (int)Math.Floor((window.Bounds.Height - inside.Y) * scale));
    }

    /// <summary>
    /// macOS only: where the system says the pointer is and whether the window is ignoring the
    /// mouse, in words, for the smoke test's report. Null anywhere else.
    /// </summary>
    public static string? DescribePointer(Window window)
    {
        if (!OperatingSystem.IsMacOS()) return null;
        IntPtr nsWindow = MacWindow(window);
        if (nsWindow == IntPtr.Zero) return null;
        try
        {
            MacAreas.TryGetValue(window, out var area);
            bool ignoring = SendForBool(nsWindow, sel_registerName("ignoresMouseEvents"));
            return $"the pointer is at {PointerInside(window, nsWindow)} in the window, whose solid area is {area?.Solid}, " +
                   $"and the window {(ignoring ? "is ignoring" : "takes")} the mouse";
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    static bool? IsWindowAtMac(Window window, PixelPoint screenPoint)
    {
        IntPtr nsWindow = MacWindow(window);
        if (nsWindow == IntPtr.Zero) return null;
        try
        {
            // Give AppKit the spot in the window's own terms and let it work out where that is
            // on the screen: it knows where every monitor sits and how each is scaled.
            NSPoint onScreen = SendForPoint(nsWindow, sel_registerName("convertPointToScreen:"), ToMacInside(window, screenPoint));
            // The window a mouse click there would go to. Windows that are ignoring the mouse
            // are not counted.
            nint hit = SendForInteger(objc_getClass("NSWindow"),
                sel_registerName("windowNumberAtPoint:belowWindowWithWindowNumber:"), onScreen, 0);
            return hit == SendForInteger(nsWindow, sel_registerName("windowNumber"));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// macOS only: puts the pointer at a screen point, as if the mouse had been moved there.
    /// False anywhere else. The smoke test uses it, because on macOS what a click lands on
    /// depends on where the pointer is.
    /// </summary>
    public static bool MovePointerTo(Window window, PixelPoint screenPoint)
    {
        if (!OperatingSystem.IsMacOS()) return false;
        IntPtr nsWindow = MacWindow(window);
        if (nsWindow == IntPtr.Zero || window.Screens.Primary is not { } primary) return false;
        try
        {
            // AppKit counts up from the bottom of the main screen; the call that moves the
            // pointer counts down from its top.
            NSPoint onScreen = SendForPoint(nsWindow, sel_registerName("convertPointToScreen:"), ToMacInside(window, screenPoint));
            onScreen.Y = primary.Bounds.Height / primary.Scaling - onScreen.Y;
            return CGWarpMouseCursorPosition(onScreen) == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    // ---- X11 ----

    const int ShapeInput = 2, ShapeSet = 0;

    [StructLayout(LayoutKind.Sequential)]
    struct XRectangle
    {
        public short X, Y;
        public ushort Width, Height;
    }

    [DllImport("libX11.so.6")]
    static extern IntPtr XOpenDisplay(IntPtr name);

    [DllImport("libX11.so.6")]
    static extern int XFlush(IntPtr display);

    [DllImport("libXext.so.6")]
    static extern int XShapeQueryExtension(IntPtr display, out int eventBase, out int errorBase);

    [DllImport("libXext.so.6")]
    static extern void XShapeCombineRectangles(IntPtr display, IntPtr window, int kind, int xOff, int yOff,
        [In] XRectangle[] rectangles, int count, int op, int ordering);

    [DllImport("libXext.so.6")]
    static extern void XShapeCombineMask(IntPtr display, IntPtr window, int kind, int xOff, int yOff, IntPtr mask, int op);

    /// <summary>
    /// Opens the private connection the shapes are set over, once, and makes sure the display
    /// has the shape extension. False (and <see cref="_failed"/>) when it has not.
    /// </summary>
    static bool EnsureDisplay()
    {
        if (_display != IntPtr.Zero) return true;
        // A private connection: any client may set another window's shape.
        _display = XOpenDisplay(IntPtr.Zero);
        if (_display == IntPtr.Zero || XShapeQueryExtension(_display, out _, out _) == 0)
        {
            _failed = true;
            return false;
        }
        return true;
    }

    /// <summary>
    /// X11: an empty input shape, which leaves the whole window drawn and takes no clicks at
    /// all. (The bounding shape, which is what is drawn, is not touched.)
    /// </summary>
    static bool MakeFullyClickThroughX11(IntPtr window)
    {
        if (!EnsureDisplay()) return false;
        XShapeCombineRectangles(_display, window, ShapeInput, 0, 0, [], 0, ShapeSet, 0);
        XFlush(_display);
        return true;
    }

    static bool ApplyX11(IntPtr window, PixelRect? solid)
    {
        if (!EnsureDisplay()) return false;

        if (solid is { } r)
        {
            XRectangle[] rect =
            [
                new()
                {
                    X = (short)Math.Clamp(r.X, short.MinValue, short.MaxValue),
                    Y = (short)Math.Clamp(r.Y, short.MinValue, short.MaxValue),
                    Width = (ushort)Math.Clamp(r.Width, 1, ushort.MaxValue),
                    Height = (ushort)Math.Clamp(r.Height, 1, ushort.MaxValue),
                },
            ];
            XShapeCombineRectangles(_display, window, ShapeInput, 0, 0, rect, 1, ShapeSet, 0);
        }
        else
        {
            // A "None" mask puts the default (whole window) input shape back.
            XShapeCombineMask(_display, window, ShapeInput, 0, 0, IntPtr.Zero, ShapeSet);
        }
        XFlush(_display);
        return true;
    }
}
