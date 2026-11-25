using System;
using Avalonia.SourceGenerator;
using Avalonia.Wayland.Server;
using Avalonia.Threading;
using Avalonia.Wayland.Protocols.ExtSessionLockV1;
using Avalonia.Wayland.Server.Interop;
using Avalonia.Wayland.Server.Transient;

namespace Avalonia.Wayland.Server.Persistent;

/// <summary>UI→worker proxy interface for an <c>ext_session_lock_v1</c>.</summary>
[GenerateCrossThreadProxy(
    typeof(WaylandDispatchPriority),
    "Avalonia.Wayland.Server.WaylandDispatchPriority.Normal",
    GeneratedClassName = "WSessionLockProxy")]
internal interface IWSessionLock
{
    /// <summary>Unlocks (after <c>locked</c>) or abandons the lock, then releases it.</summary>
    void UnlockAndDestroy();
}

/// <summary>Worker→UI events of a session lock.</summary>
[GenerateCrossThreadProxy(
    typeof(DispatcherPriority),
    "default",
    GeneratedClassName = "WSessionLockEventSinkProxy")]
internal interface IWSessionLockEventSink
{
    void OnLocked();
    void OnFinished();
}

/// <summary>
/// Worker-side <c>ext_session_lock_v1</c>. Lock surfaces (<see cref="WLockSurface"/>)
/// are created from it; they connect it first, since persistent objects connect
/// in no particular order.
/// </summary>
internal sealed class WSessionLock : IPersistentWaylandObject, IWSessionLock
{
    private readonly WaylandWorker _worker;
    private readonly WSessionLockEventSinkProxy _sink;
    private WaylandConnection? _connection;
    private bool _locked;
    private bool _done;

    public WSessionLock(WaylandWorker worker, WSessionLockEventSinkProxy sink)
    {
        _worker = worker;
        _sink = sink;
        worker.PostOob(() => worker.RegisterPersistentObject(this));
    }

    public ExtSessionLockV1? Native { get; private set; }

    public void OnConnected(WaylandConnection connection, WaylandGlobals globals) =>
        EnsureConnected(connection, globals);

    public void EnsureConnected(WaylandConnection connection, WaylandGlobals globals)
    {
        if (_done || ReferenceEquals(_connection, connection))
            return;
        _connection = connection;
        _locked = false;
        if (globals.SessionLockManager is null)
        {
            _done = true;
            _sink.OnFinished();
            return;
        }
        Native = globals.SessionLockManager.Lock(new Listener(this), connection.Queue);
    }

    public void OnDisconnected()
    {
        // The compositor went away; the lock went with it. A reconnect locks again.
        Native = null;
        _connection = null;
        _locked = false;
    }

    public void UnlockAndDestroy()
    {
        if (_done)
            return;
        _done = true;
        if (Native is { } native)
        {
            if (_locked)
                native.UnlockAndDestroy();
            else
                native.Destroy();
        }
        Native = null;
        _worker.UnregisterPersistentObject(this);
    }

    private sealed class Listener(WSessionLock p) : ExtSessionLockV1.Listener
    {
        protected override void Locked(ExtSessionLockV1 sender)
        {
            p._locked = true;
            p._sink.OnLocked();
        }

        protected override void Finished(ExtSessionLockV1 sender) => p._sink.OnFinished();
    }
}
