# ReikaDE.Avalonia.Wayland

Avalonia's Wayland backend (`Avalonia.Wayland`) as used by
[Reika DE](https://github.com/ReikaDE), built on its own against the published
Avalonia packages.

## Contents

The `reika/main` branch is Avalonia 12.2.1, plus
[AvaloniaUI/Avalonia#22945](https://github.com/AvaloniaUI/Avalonia/pull/22945)
(wlr-layer-shell support), plus these patches, each also on its own topic
branch:

| Branch | Change |
| --- | --- |
| `reika/layer-stretch-and-text-input` | Size 0 stretches between anchored edges; text input on layer surfaces |
| `reika/text-input-any-role` | Text-input focus resolved for every surface role |
| `reika/layer-activation` | Layer surfaces activate and deactivate with keyboard focus |
| `reika/layer-output-and-setters` | `LayerShellOptions.OutputName` and run-time setters (`LayerShellSurface`) |
| `reika/session-lock` | `ext-session-lock-v1` (`WaylandSessionLock`) |

`pr/22945` holds the pull request alone. The intent is to contribute every
patch upstream.

## Building

Requires the .NET 10 SDK (`global.json` here, not the repository root's) and
[`just`](https://github.com/casey/just).

```sh
cd reika
just build      # bin/Release/net10.0/Avalonia.Wayland.dll
just install    # packs ReikaDE.Avalonia.Wayland into ../artifacts/reika-feed
```

Two details make the standalone build work:

- It compiles against the packages' `lib/` assemblies, not `ref/`: the
  reference assemblies hide internal members and add a member to every
  `[NotClientImplementable]` interface.
- The assembly keeps the name `Avalonia.Wayland` and is signed with
  Avalonia's key (`build/avalonia.snk`), because the core assemblies grant
  `InternalsVisibleTo` to exactly that name and key.

The result must be rebuilt for every Avalonia release, since it depends on
internals that can change between releases.

## Using it

Reference `ReikaDE.Avalonia.Wayland` in place of `Avalonia.Wayland` (and in
place of `Avalonia.Desktop`, which pulls the upstream backend in), together
with `Avalonia`, `Avalonia.Skia`, and `Avalonia.HarfBuzz` of the same version.

## License

MIT, as Avalonia (`../licence.md`).
