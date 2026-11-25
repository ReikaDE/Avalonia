using System;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.Wayland.Server;
using Avalonia.Wayland.Server.Persistent;

namespace Avalonia.Wayland;

/// <summary>
/// A session lock (<c>ext_session_lock_v1</c>). <see cref="Lock"/> asks the
/// compositor to lock; create one lock surface per output with
/// <see cref="CreateSurfaceImpl"/> and show it as a <c>Window</c>. The
/// compositor confirms with <see cref="Locked"/> once nothing of the session
/// is visible, or refuses with <see cref="Finished"/>. Call <see cref="Unlock"/>
/// after authentication, then close the lock windows.
/// </summary>
public sealed class WaylandSessionLock : IWSessionLockEventSink
{
    private readonly WaylandWorkerClient _client;
    private readonly WSessionLockProxy _proxy;

    /// <summary>Whether the compositor offers <c>ext_session_lock_manager_v1</c>.</summary>
    public static bool IsSupported { get; internal set; }

    private WaylandSessionLock(WaylandWorkerClient client)
    {
        _client = client;
        _proxy = client.CreateSessionLock(new WSessionLockEventSinkProxy(this, WaylandMarshallers.UIThread));
    }

    /// <summary>Raised when the compositor confirms the session is locked.</summary>
    public event Action? Locked;

    /// <summary>Raised when the compositor ends or refuses the lock.</summary>
    public event Action? Finished;

    public bool IsLocked { get; private set; }

    /// <summary>Requests a session lock. UI thread, after <c>UseWayland()</c>.</summary>
    public static WaylandSessionLock Lock()
    {
        Dispatcher.UIThread.VerifyAccess();
        if (AvaloniaLocator.Current.GetService<IWindowingPlatform>() is not WaylandTopLevelFactory factory)
            throw new InvalidOperationException("The Wayland platform is not initialized.");
        if (!IsSupported)
            throw new AvaloniaWaylandException("ext_session_lock_manager_v1 is not available on this compositor");
        return new WaylandSessionLock(factory.Client);
    }

    /// <summary>
    /// A lock surface for the output named <paramref name="outputName"/>
    /// (<c>wl_output.name</c>, i.e. <c>Screen.DisplayName</c>); the first
    /// output if <c>null</c> or not found.
    /// </summary>
    public IWindowImpl CreateSurfaceImpl(string? outputName) => new LockSurfaceWindowImpl(_client, _proxy, outputName);

    /// <summary>Unlocks the session (or abandons a lock that was never confirmed).</summary>
    public void Unlock()
    {
        Dispatcher.UIThread.VerifyAccess();
        IsLocked = false;
        _proxy.UnlockAndDestroy();
    }

    void IWSessionLockEventSink.OnLocked()
    {
        IsLocked = true;
        Locked?.Invoke();
    }

    void IWSessionLockEventSink.OnFinished()
    {
        IsLocked = false;
        Finished?.Invoke();
    }
}
