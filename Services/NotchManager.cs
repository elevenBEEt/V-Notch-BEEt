using System.Windows;
using System.Windows.Forms;
using VNotch.Interop;
using VNotch.Models;

namespace VNotch.Services;

public sealed unsafe class NotchManager : IDisposable
{
    private const double SafeAreaMarginDip = 4.0;

    private NotchSettings _settings;
    private readonly HoverDetectionService? _hoverService;

    private Screen? _currentScreen;
    private PlatformShellNative.VnNotchGeometryV2 _geometry;
    internal Func<System.Drawing.Point?>? GetAnchor { get; set; }
    private Rect _safeArea;
    private double _hoverScale = 1.0;
    private bool _disposed;

    /// <summary>Full-size notch bounds in screen pixels, before any mini-notch scaling.</summary>
    internal Rect NotchBounds { get; private set; }

    internal int GeometryComputeCount { get; private set; }

    public HoverDetectionService HoverService => _hoverService!;

    public Rect SafeArea => _safeArea;

    public NotchManager(Window window, NotchSettings settings)
    {
        _settings = settings;
        if (window != null)
        {
            // Margin 0: only the notch itself opens it, not a band around it
            // (the old 60 px band caught browser tab-strip clicks under the notch).
            // The 3 px top-edge reveal strip keeps the wider margin, so a hidden notch is easy to bring back.
            _hoverService = new HoverDetectionService(hoverZoneMargin: 0, window, revealMargin: settings.HoverZoneMargin);
            _hoverService.Start();
        }
    }

    internal NotchManager(NotchSettings settings) => _settings = settings;

    public void UpdateSettings(NotchSettings settings)
    {
        AnimationConfig.Configure(settings.AnimationFps, settings.AutoAnimationFps);
        UpdatePosition(settings);
    }

    internal void UpdatePosition(NotchSettings settings)
    {
        _settings = settings;
        UpdatePosition();
    }

    public void UpdatePosition()
    {
        _currentScreen = GetTargetScreen();
        AnimationConfig.Refresh(_currentScreen.DeviceName);
        ComputeGeometry(_currentScreen, out _geometry);
        RefreshAnchor();
    }

    internal void RefreshAnchor()
    {
        var geom = _geometry;
        if (GetAnchor?.Invoke() is { } anchor)
        {
            double dx = anchor.X - geom.NotchWidth / 2 - geom.NotchLeft;
            double dy = anchor.Y - geom.NotchTop;
            geom.NotchLeft += dx;
            geom.SafeLeft += dx;
            geom.NotchTop += dy;
            geom.SafeTop += dy;
        }

        NotchBounds = new Rect(geom.NotchLeft, geom.NotchTop, geom.NotchWidth, geom.NotchHeight);

        // Hover only on the visible notch: shrink the hover rect with the mini notch, top-centre anchored.
        double width = geom.NotchWidth * _hoverScale;
        double height = geom.NotchHeight * _hoverScale;
        double left = geom.NotchLeft + (geom.NotchWidth - width) / 2;
        _hoverService?.UpdateNotchBounds(left, geom.NotchTop, width, height, NotchBounds);
        ApplySafeArea(in geom);
    }

    /// <summary>Scales the hover area to match the visible notch (1 = full size).</summary>
    internal void SetHoverScale(double scale)
    {
        if (Math.Abs(scale - _hoverScale) < 0.001)
        {
            return;
        }

        _hoverScale = scale;
        RefreshAnchor();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _hoverService?.Dispose();
        _disposed = true;
    }

    private void ComputeGeometry(Screen screen, out PlatformShellNative.VnNotchGeometryV2 geom)
    {
        GeometryComputeCount++;
        var bounds = screen.Bounds;
        var req = new PlatformShellNative.VnNotchGeometryRequest
        {
            SettingsWidth = _settings.Width,
            SettingsHeight = _settings.Height,
            Scale = MonitorSelection.GetScale(screen),
            Margin = SafeAreaMarginDip,
            ScreenLeft = bounds.Left,
            ScreenTop = bounds.Top,
            ScreenWidth = bounds.Width
        };
        PlatformShellNative.VnNotchGeometryV2 outGeom = default;
        NativeResult.RequireSuccess(
            PlatformShellNative.vn_shell_notch_compute_geometry_v2(&req, &outGeom),
            nameof(PlatformShellNative.vn_shell_notch_compute_geometry_v2));
        geom = outGeom;
    }

    private void ApplySafeArea(in PlatformShellNative.VnNotchGeometryV2 geom)
    {
        _safeArea = new Rect(geom.SafeLeft, geom.SafeTop, geom.SafeWidth, geom.SafeHeight);
    }

    private Screen GetTargetScreen() => MonitorSelection.Resolve(_settings);
}
