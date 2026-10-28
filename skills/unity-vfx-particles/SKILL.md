---
name: unity-vfx-particles
description: Use in any Unity game when creating or changing a visual effect — sparkle, burst, glow, flash, pulse, ring, shine, confetti, explosion, smoke, dust, aura, trail, hit/reward/level-up/celebration FX, "thêm hiệu ứng", "làm FX", "lấp lánh", "vòng sáng nhấp nháy" — or when existing FX are written as code (coroutines, Update loops or tweens moving/fading sprites, ParticleSystem modules set from C#) and are hard to tweak.
---

# VFX = ParticleSystem prefab, code only spawns it

An effect is a **ParticleSystem prefab asset**. An artist (or the next agent)
tunes it in the Inspector, previews it in the Scene view without Play, and no
recompile is needed. Code holds a reference and plays it — nothing more.
Effects built from coroutines, tweens or `Update` loops bury every number in
C# and can only be changed by a programmer.

Bringing FX from a pack or another project instead → `unity-fx-port`.

## 1. Pick the tool

| Effect | Build it as |
|---|---|
| Sparkle, burst, confetti, smoke, dust, explosion, shine, aura loop | ParticleSystem prefab |
| Glow / ring / flash that pulses or blinks once or a few times | ParticleSystem prefab: 1 particle, speed 0, Size + Color over Lifetime; blinking = burst `cycleCount` 3, `repeatInterval` 0.2 |
| Trail behind something moving | ParticleSystem child (Trails module or emission over distance, `simulationSpace` World) |
| A few discrete UI objects that must land on a specific element and trigger logic (coin → counter, item → bag) | Tween, every duration/ease/count a `[SerializeField]` (`unity-ui-motion-tuning`); the sparkle/trail on them and the hit on arrival are particle prefabs |
| An element animating its own state (button press, panel open) | UI motion, not FX (`unity-ui-motion-tuning`) |

"It's only one glow, a tween is simpler" is the trap: the tween is simpler
for you, not for whoever has to make it softer, faster or bluer later.

## 2. Runtime code contract

Allowed in game code:

- `[SerializeField] GameObject fxPrefab` (or `ParticleSystem`);
- spawn and play at a world position — copy `unity-fx-port/scripts/FxBurst.cs`
  into the runtime scripts: `FxBurst.Play(prefab, parent, worldPos)`,
  `FxBurst.Center(rect)` = a UI element's centre in world space;
- `Stop(true, StopEmittingAndClear)` when the screen closes.

Not in game code: setting module values (`main.startColor`, emission,
shape, curves), `AddComponent<ParticleSystem>`, `new Material`, sprites
moved/scaled/faded per frame to fake particles. A variation (rarity colour,
big/small reward) is a **prefab variant**, chosen by a serialized reference.

## 3. Author the prefab through `utk`

You cannot click, so an editor script creates the prefab **once**:
copy `scripts/fx_new_burst.cs` to `Tools/`, set its params, run
`utk exec --file Tools/fx_new_burst.cs --timeout 60000`, delete the copy.
It replaces every `AddComponent` default (looping, 5 s life, cone along +Z
pointing away from a UI camera, no material), aborts on a missing texture or
sorting layer, and refuses to overwrite. It makes a circular burst; anything
else is the burst plus an edit pass (below).

After that **the prefab is the source of truth** — the exception to
`unity-scene-script`. Change it in place, never by regenerating:

```csharp
const string path = "Assets/Game/FX/FX_BalanceGlow.prefab";
var root = UnityEditor.PrefabUtility.LoadPrefabContents(path);
var ps = root.GetComponentInChildren<ParticleSystem>();
var main = ps.main;
main.startSize = 160f;
var burst = new ParticleSystem.Burst(0f, 1) { cycleCount = 3, repeatInterval = 0.2f }; // lifetime < interval
var emission = ps.emission;
emission.SetBursts(new[] { burst });
UnityEditor.PrefabUtility.SaveAsPrefabAsset(root, path);
UnityEditor.PrefabUtility.UnloadPrefabContents(root);
return "ok";
```

| Effect | Edit pass after the scaffold |
|---|---|
| Glow pulse / blink | Count 1, Speed 0, Radius 0; burst `cycleCount`; size curve 0.6 → 1.2 (grows), alpha 0 → 1 → 0 |
| Confetti / rain | alpha material; Box shape at the top edge, as wide as the widest supported aspect; `rateOverTime` instead of a burst; `gravityModifier`; random `startColor`; Rotation over Lifetime |
| Aura loop | `loop` on, `stopAction` None, `rateOverTime`; code stops it on close |

Multi-layer effects (glow + sparks + debris) = one root with a child system
per layer, **named by role**, so the artist finds "Sparks" in the hierarchy.
Before creating anything, look for FX prefabs the project already has
(`t:Prefab` with a `ParticleSystem`) and make a variant of the closest one.

## 4. Settings that decide whether it shows

- **Canvas**: a ParticleSystem cannot draw over a Screen Space - Overlay
  canvas. Check `renderMode` first; Screen Space - Camera works with sorting.
- **Scale**: `scalingMode` Hierarchy + `simulationSpace` Local under a
  Screen Space - Camera canvas → sizes, speeds and radius read as canvas px.
- **Sorting**: renderer `sortingLayer`/`sortingOrder` above what it plays
  over; run `unity-layer-audit` after adding it to a popup.
- **Masks**: particles ignore `Mask`/`RectMask2D` — FX inside a scroll list
  spill over its edges; keep them out of masked areas.
- **Material**: one shared material per blend mode (additive / alpha) on
  `Universal Render Pipeline/Particles/Unlit`, reusing the project's soft
  dot/star textures.
- **One-shot**: `loop` off, `stopAction` Destroy, emission rate 0 + a burst.

## 5. Verify

`unity-fx-port` §3 (`fx_audit.cs`: renderer off, null material, unintended
loop) and §5: measure `renderer.bounds` in screen px in Play mode, then
`utk screenshot` at a few moments (reaching the state and stepping frames:
`utk-playmode-driving`). Without Play, `ParticleSystem.Simulate`
in a preview scene.

## Common mistakes

| Mistake | Fix |
|---|---|
| Glow/pulse done with DOTween and magic numbers | 1-particle prefab, Size + Color over Lifetime |
| Particles look tiny/huge on another aspect | `scalingMode` Hierarchy, sizes in canvas px |
| Invisible: spray goes along +Z | Circle shape (XY plane) or rotate the shape |
| Generator re-run after the artist tweaked it | edit with `LoadPrefabContents`; the scaffold refuses existing paths |
| Colour/size per reward set in code | prefab variants |
| `new Material` per spawn | shared material asset |
