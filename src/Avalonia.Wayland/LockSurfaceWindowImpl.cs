using System;
using Avalonia.Threading;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Dialogs;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Input.TextInput;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Platform.Storage.FileIO;
using Avalonia.Platform.Surfaces;
using Avalonia.Wayland.Server;
using Avalonia.Wayland.Server.Persistent;

namespace Avalonia.Wayland;

/// <summary>
/// Window implementation backed by <c>ext_session_lock_surface_v1</c>: one per
/// output while the session is locked, sized by the compositor. Text input is
/// available (password fields, input method). No popups.
/// </summary>
internal sealed class LockSurfaceWindowImpl : WindowBaseImpl, IWindowImpl
{
    private readonly WSessionLockProxy _lock;
    private readonly string? _outputName;
    private Func<IPlatformRenderSurface[]>? _getSurfaces;
    private WLockSurfaceProxy? _surfaceProxy;
    private FallbackStorageProvider? _storageProvider;
    private WindowState _windowState = WindowState.Normal;
    private string? _title;
    private string? _appId;
    private int _resizeDepth;
    private Size _requestedSize;

    public LockSurfaceWindowImpl(WaylandWorkerClient client, WSessionLockProxy sessionLock, string? outputName)
        : base(client)
    {
        _lock = sessionLock;
        _outputName = outputName;
        _requestedSize = new Size(1, 1);
    }

    public override IPlatformRenderSurface[] Surfaces => _getSurfaces?.Invoke() ?? [];

    internal override WXdgShellSurfaceProxy? SurfaceProxy => null;

    internal override WSurfaceProxy? PopupParentProxy => null;

    internal override WSurfaceProxy? SurfaceProxyForCursor => _surfaceProxy;

    internal override WSurfaceProxy? TextInputSurfaceProxy => _surfaceProxy;


    // Password fields and the input method.
    private WaylandTextInputMethod? _textInputMethod;

    public override IPopupImpl? CreatePopup() => null;

    public override Size? FrameSize => null;

    public override Size MaxAutoSizeHint => new(800, 600);

    public override void Show(bool activate, bool isDialog)
    {
        if (IsDisposed)
            throw new ObjectDisposedException(nameof(LockSurfaceWindowImpl));

        if (CurrentSink is null)
            CurrentSink = new Sink(this);

        Client.AnyThreadWakeupRenderLoop();
    }

    private void ApplyConfigure(LayerConfigure configure)
    {
        var size = new Size(
            Math.Max(1, configure.Width),
            Math.Max(1, configure.Height));

        if (size == ClientSize)
            return;

        ClientSize = size;
        Resized?.Invoke(size, WindowResizeReason.Layout);
    }

    // ---- xdg-only concepts: no-op on a layer surface --------------------

    public WindowState WindowState
    {
        get => _windowState;
        set { }
    }

    public bool WindowStateGetterIsUsable => false;

    public Action<WindowState>? WindowStateChanged { get; set; }

    public void SetTitle(string? title) => _title = title;

    public void SetAppId(string? appId) => _appId = appId;

    public void SetParent(IWindowImpl? parent) { }

    public void SetEnabled(bool enable) => IsEnabled = enable;

    public Action? GotInputWhenDisabled { get; set; }

    public void SetWindowDecorations(WindowDecorations enabled) { }

    public void SetIcon(IWindowIconImpl? icon) { }

    public void ShowTaskbarIcon(bool value) { }

    public void CanResize(bool value) { }

    public void SetCanMinimize(bool value) { }

    public void SetCanMaximize(bool value) { }

    public Func<WindowCloseReason, bool>? Closing { get; set; }

    public bool IsClientAreaExtendedToDecorations => false;

    public Action<bool>? ExtendClientAreaToDecorationsChanged { get; set; }

    public bool NeedsManagedDecorations => false;

    public PlatformRequestedDrawnDecoration RequestedDrawnDecorations =>
        PlatformRequestedDrawnDecoration.None;

    public Action? DrawnDecorationsRequestChanged { get; set; }

    public Thickness ExtendedMargins => default;

    public Thickness OffScreenMargin => default;

    public void BeginMoveDrag(PointerPressedEventArgs e) { }

    public void BeginResizeDrag(WindowEdge edge, PointerPressedEventArgs e) { }

    public void Move(PixelPoint point) { }

    public void SetMinMaxSize(Size minSize, Size maxSize) { }

    public void SetExtendClientAreaToDecorationsHint(bool extendIntoClientAreaHint) { }

    public void SetExtendClientAreaTitleBarHeightHint(double titleBarHeight) { }

    void IWindowImpl.SetShadowExtents(Thickness extents) { }

    // ---- sizing ---------------------------------------------------------

    // The compositor sets a lock surface's size; layout requests are ignored.
    public void Resize(Size clientSize, WindowResizeReason reason = WindowResizeReason.Application) { }

    public override object? TryGetFeature(Type featureType)
    {
        if (featureType == typeof(ITextInputMethodImpl))
            return _textInputMethod ??= new WaylandTextInputMethod(this);

        if (featureType == typeof(IStorageProvider))
            return _storageProvider ??= new FallbackStorageProvider(BuildStorageFactories());

        return base.TryGetFeature(featureType);
    }

    private Func<System.Threading.Tasks.Task<IStorageProvider?>>[] BuildStorageFactories() =>
    [
        // A layer surface has no xdg_toplevel to export via xdg-foreign, so
        // there is no valid parent_window handle for the portal dialog.
        // Use the managed in-process picker instead of an unparented portal
        // window.
        () => System.Threading.Tasks.Task.FromResult<IStorageProvider?>(
            ((PresentationSource?)InputRoot)?.FocusRoot is TopLevel topLevel
                ? new ManagedStorageProvider(topLevel)
                : null),
    ];

    private new sealed class Sink : WindowBaseImpl.Sink, IWLayerSurfaceEventSink
    {
        private new LockSurfaceWindowImpl Parent => (LockSurfaceWindowImpl)base.Parent;
        private WLockSurfaceProxy? _surfaceProxy;
        private LayerConfigure? _initialConfigure;

        public Sink(LockSurfaceWindowImpl parent) : base(parent)
        {
            var handle = Parent.Client.CreateLockSurfaceHandle(
                new WLayerSurfaceEventSinkProxy(this, WaylandMarshallers.UIThread), Parent._lock, Parent._outputName);
            _surfaceProxy = handle.Proxy;
            Parent._getSurfaces = handle.Surfaces;
            Parent._surfaceProxy = _surfaceProxy;

            var initial = handle.Init.GetAwaiter().GetResult();
            _initialConfigure = initial;
            // Apply the scale before the first frame; the posted scale event
            // would only reach the UI thread after the render loop drew at 1.
            Parent.UpdateScaling(initial.Scale);
            Parent.ApplyConfigure(initial);
            _surfaceProxy.SetPendingAckSerial(initial.Serial);

            if (Parent.CurrentCursor is not null)
                Parent.ApplyCurrentCursor(_surfaceProxy);

            Parent._textInputMethod?.OnSurfaceCreated();
        }

        protected override void DisconnectFromSurface()
        {
            var proxy = Parent._surfaceProxy;
            Parent._getSurfaces = null;
            Parent._surfaceProxy = null;
            proxy?.Disconnect();
        }

        public void OnConfigure(LayerConfigure configure)
        {
            if (IsDisposed)
                return;

            // The constructor already applied the initial configure
            // synchronously; skip its marshalled duplicate.
            if (ReferenceEquals(configure, _initialConfigure))
            {
                _initialConfigure = null;
                return;
            }

            Parent.ApplyConfigure(configure);
            _surfaceProxy?.SetPendingAckSerial(configure.Serial);
        }

        private bool _keyboardFocused;

        protected override void OnKeyboardFocusChanged(bool focused)
        {
            // A lock surface has no xdg "activated" state; keyboard focus is
            // the closest equivalent, so drive Activated/Deactivated from it.
            if (IsDisposed || focused == _keyboardFocused)
                return;
            _keyboardFocused = focused;
            if (focused)
                Parent.Activated?.Invoke();
            else
                Parent.Deactivated?.Invoke();
        }

        public void OnClosed()
        {
            if (IsDisposed)
                return;

            if (Parent.Closing?.Invoke(WindowCloseReason.WindowClosing) != true)
                Dispose();
        }

        protected override void OnInputWhileDisabled() => Parent.GotInputWhenDisabled?.Invoke();
    }
}
