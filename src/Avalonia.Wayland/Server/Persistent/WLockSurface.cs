using System;
using Avalonia.SourceGenerator;
using Avalonia.Wayland.Server;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Platform;
using Avalonia.Wayland.Protocols.ExtSessionLockV1;
using Avalonia.Wayland.Server.Interop;
using Avalonia.Wayland.Server.Transient;
using NWayland.Protocols.Wayland;

namespace Avalonia.Wayland.Server.Persistent;

/// <summary>UI→worker proxy interface for an <c>ext_session_lock_surface_v1</c>.</summary>
[GenerateCrossThreadProxy(
    typeof(WaylandDispatchPriority),
    "Avalonia.Wayland.Server.WaylandDispatchPriority.Normal",
    GeneratedClassName = "WLockSurfaceProxy")]
internal interface IWLockSurface : IWSurface
{
    void SetPendingAckSerial(uint serial);
}

/// <summary>
/// Worker-side lock surface: one per output, sized by the compositor, with no
/// popups. Events reuse the layer surface sink (configure, closed).
/// </summary>
internal sealed class WLockSurface : WSurface, IWLockSurface
{
    private readonly WLayerSurfaceEventSinkProxy _eventSink;
    private readonly WSessionLock _lock;
    private readonly string? _outputName;
    private ExtSessionLockSurfaceV1? _lockSurface;
    private uint? _pendingAckSerial;
    private bool _initialConfigureAcknowledged;
    private readonly TaskCompletionSource<LayerConfigure> _basicInitCompleted =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public WLockSurface(WaylandWorker worker, WLayerSurfaceEventSinkProxy eventSink, WSessionLock sessionLock, string? outputName)
        : base(worker)
    {
        _eventSink = eventSink;
        _lock = sessionLock;
        _outputName = outputName;
    }

    internal override WSurfaceEventSinkProxy EventSink => _eventSink;

    public Task<LayerConfigure> BasicInitCompleted => _basicInitCompleted.Task;

    protected override bool CanCommitOutOfBand => _initialConfigureAcknowledged;

    public override PlatformRenderTargetState State =>
        _initialConfigureAcknowledged ? base.State : PlatformRenderTargetState.NotReadyWillWakeupRenderLoop;

    public override void OnConnected(WaylandConnection connection, WaylandGlobals globals)
    {
        base.OnConnected(connection, globals);
        _lock.EnsureConnected(connection, globals);
        _pendingAckSerial = null;
        _initialConfigureAcknowledged = false;

        var outputs = globals.Outputs.Outputs;
        var output = (_outputName is null ? null : outputs.FirstOrDefault(o => o.OutputName == _outputName))
                     ?? outputs.FirstOrDefault();
        if (_lock.Native is not { } native || output is null)
        {
            _eventSink.OnClosed();
            return;
        }
        // No commit here: a lock surface must not have had a buffer before its
        // role is assigned, and the compositor configures it right away.
        _lockSurface = native.GetLockSurface(WlSurface!, output.WlOutput, new Listener(this), connection.Queue);
    }

    public override void OnDisconnected()
    {
        _eventSink.OnKeyboardLeave();
        _lockSurface?.Destroy();
        _lockSurface = null;
        _pendingAckSerial = null;
        _initialConfigureAcknowledged = false;
        _eventSink.OnSurfaceOutputsChanged(Array.Empty<object>());
        base.OnDisconnected();
    }

    public override void OnBeforeNewBufferAttached(IRenderTarget.RenderTargetSceneInfo sceneInfo)
    {
        if (_pendingAckSerial is { } serial)
        {
            _lockSurface!.AckConfigure(serial);
            _pendingAckSerial = null;
        }
        base.OnBeforeNewBufferAttached(sceneInfo);
    }

    public void SetPendingAckSerial(uint serial)
    {
        _initialConfigureAcknowledged = true;
        _pendingAckSerial = serial;
        Worker.WakeupRenderLoop();
    }

    protected override void OnScaleChanged(double scale) => _eventSink.OnScaleChanged(scale);

    protected override void OnOutputsChanged()
    {
        base.OnOutputsChanged();
        var ids = Outputs.Count == 0
            ? (IReadOnlyList<object>)Array.Empty<object>()
            : Outputs.Select(o => o.Id).ToList();
        _eventSink.OnSurfaceOutputsChanged(ids);
    }

    private sealed class Listener(WLockSurface p) : ExtSessionLockSurfaceV1.Listener
    {
        protected override void Configure(ExtSessionLockSurfaceV1 sender, uint serial, uint width, uint height)
        {
            var configure = new LayerConfigure(serial, (int)width, (int)height, p.CurrentScale);
            p._basicInitCompleted.TrySetResult(configure);
            p._eventSink.OnConfigure(configure);
            p.Worker.WakeupRenderLoop();
        }
    }
}
