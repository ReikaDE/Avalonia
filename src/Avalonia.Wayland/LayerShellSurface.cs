using System;
using Avalonia.Platform;
using Avalonia.Wayland.Server.Persistent;

namespace Avalonia.Wayland;

/// <summary>
/// Changes a layer surface's properties after it was created (for example an
/// auto-hiding panel's exclusive zone, or keyboard interactivity while one of
/// its menus is open). Changes take effect on the surface's next commit and are
/// kept across compositor restarts. Obtain it with
/// <see cref="WaylandLayerShell.GetSurface(IWindowImpl)"/>.
/// </summary>
public sealed class LayerShellSurface
{
    private readonly LayerShellWindowImpl _impl;

    internal LayerShellSurface(LayerShellWindowImpl impl) => _impl = impl;

    /// <summary>The surface's current options, including changes made here.</summary>
    public LayerShellOptions Options => _impl.Options;

    public void SetExclusiveZone(int zone) =>
        _impl.UpdateOptions(o => o with { ExclusiveZone = zone }, p => p.SetExclusiveZone(zone));

    public void SetMargin(Thickness margin) =>
        _impl.UpdateOptions(o => o with { Margin = margin }, p => p.SetMargin(
            (int)Math.Round(margin.Top), (int)Math.Round(margin.Right),
            (int)Math.Round(margin.Bottom), (int)Math.Round(margin.Left)));

    public void SetAnchor(LayerShellAnchor anchor) =>
        _impl.UpdateOptions(o => o with { Anchor = anchor }, p => p.SetAnchor(WLayerSurface.ToWayland(anchor)));

    public void SetKeyboardInteractivity(LayerShellKeyboardInteractivity mode) =>
        _impl.UpdateOptions(o => o with { KeyboardInteractivity = mode },
            p => p.SetKeyboardInteractivity(WLayerSurface.ToWayland(mode)));
}
