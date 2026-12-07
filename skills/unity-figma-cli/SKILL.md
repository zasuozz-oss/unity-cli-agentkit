---
name: unity-figma-cli
description: Use when a Figma design has to become Unity uGUI — the FigmaImporter's Import Selected Node flow (`FigmaQuickImport.ImportForAgent`), or reading a frame's geometry, colors, text and auto-layout by hand, exporting sprites (9-slice, halos), building the RectTransform hierarchy through `utk`, or checking a built screen against the design across aspect ratios.
---

# Figma → Unity uGUI

`figma-cli` reads the file the user has open in Figma Desktop; `utk` writes the
Unity scene. This skill is **only the bridge**. CLI mechanics — preflight,
`--params`, trimming, `no_cdp`/`ambiguous_tab`/`boot_failed` — live in the
`figma-cli` skill; read it first and don't restate it here.

Start with `figma-cli status`. Every failure it reports needs a human
(relaunch Figma, close a tab, save work) — report and hand back, never loop.

- **`status` ok is not "the right file is open".** One open tab is not
  ambiguous, but it can be a different design than the one you were told about.
  An empty `list_nodes`, a `get_node` on a known id that finds nothing, or an
  importer reporting the frame "may have been deleted" almost always means the
  wrong file is in front — check the tab `status` names (or pass `--file <key>`)
  before concluding the frame is gone.
- **`figma-cli` is not the npm package of that name.** `npm i -g figma-cli`
  installs an unrelated style-guide exporter; the real one is installed from its
  own clone (`npm install -g .`, Node 22+). If `figma-cli status` does not
  answer with `{cdp, tab, boot, …}`, the wrong binary is on PATH.
- **Never guess a tool or param name.** `figma-cli list` / `figma-cli list <tool>`
  first — a guessed name costs a usage page per try.

## Two routes — prefer the importer when the project has one

| Project has | Route |
|---|---|
| the `FigmaImporter` package (`FigmaImporter.Live.FigmaQuickImport.ImportForAgent` resolves) | `ImportForAgent` — the **Import Selected Node** flow, blocking and dialog-free: runs figma-cli itself, builds the node (anchors from `constraints`, 9-slice, TMP font matching, sprite dedup) and records it (scene-map, import record, node folder, prefab reuse) |
| no importer | the manual route: read geometry (below), export sprites, build with one `run_script` |

**Importer route → the `figma-build` skill** — the full recipe: API (`ImportForAgent`,
`SaveAsPrefab`, `nodes[]`), temp-scene flow, in-place cleanup, the node checklist, and what
to do after a Figma change. Never `FigmaHeadlessImporter` (or a temp prefab + flattened/copied
wrapper): it records nothing and ignores the project's sprite/font folders.

The rest of this skill is the manual route, and the mapping/verification rules
apply to both.

## Read with two tools, not one

`list_nodes` gives one flat row per node; `get_node` gives the full property
set of a subtree. Both report geometry in **page-absolute** coordinates under
different names — no tool hands back a parent-relative box called `rect`.

| You need | Tool | Coordinates |
|---|---|---|
| tree shape, `fontName`, `letterSpacing`, `hasImage` (this node needs a PNG), `renderRect` (ink bounds incl. shadow) | `list_nodes --node <frame> --depth 6` | `rect` — **page-absolute** |
| `fills`/gradients, `cornerRadius`/`cornerRadii`, `constraints`, `effects`, auto-layout (`layoutMode` `itemSpacing` `padding*`), INSTANCE `mainComponentId`, full text metrics (`fontName` `lineHeight` `letterSpacing` `textAlignHorizontal/Vertical` `textAutoResize`, `styledSegments` for mixed runs) | `get_node --node <id> --depth 4` | `x`/`y` (trimmed: `box [x,y,w,h]`) **parent-relative**; `absRect` page-absolute; `absRenderRect` only when ink spills past the box |

- Older figma-cli builds returned no font or alignment from `get_node`. If a
  TEXT node comes back with only `characters`/`fontSize`, the CLI is stale —
  update it rather than guessing the face or alignment.
- Parent-relative from `list_nodes` = child `rect` − parent `rect`. Don't mix
  `list_nodes.rect` with `get_node.x/y` in one computation.
- Dump both to files and let the build script read them:

```sh
figma-cli list_nodes --node <frame-id> --depth 6 > /tmp/fig/tree.json
figma-cli get_node   --node <frame-id> --depth 4 > /tmp/fig/geo.json
```

Do not retype coordinates node by node into your context.

## The mapping

Figma measures Y **down** from the parent's top-left. Putting both anchor and
pivot at the parent's top-left is the only mapping with no per-node math:

```csharp
rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
rt.anchoredPosition = new Vector2(x, -y);   // box[0], -box[1]
rt.sizeDelta        = new Vector2(w, h);    // box[2], box[3]
```

It breaks on a rotated node — pivot (0,1) and Figma's rotation origin no longer
agree. Handle those one at a time, or carry `rotation` and a `localScale` with
them.

| Figma | Unity |
|---|---|
| `fill: "#RRGGBB"` (lone opaque SOLID, collapsed) | `ColorUtility.TryParseHtmlString` |
| `fills[0].color {r,g,b}` 0–1 + `fills[0].opacity` | `new Color(r, g, b, opacity)` — same 0–1 sRGB convention, no conversion, in either color space |
| node `opacity` < 1 on a parent | `CanvasGroup.alpha`, not a tint on each child `Image` |
| `clipsContent: true` **on a frame that scrolls** | `RectMask2D` — without it a list spills past its viewport. Figma sets `clipsContent` on plain panels too; masking every one of them (a shipped importer bug) adds a mask and a rebuild cost for nothing |
| `characters`, `fontSize` | TMP text, `fontSize` 1:1 (only while the reference resolution matches the frame) |
| `letterSpacing {value, unit}` | TMP `characterSpacing` is 1/100 em — measured, not inferred (`fontSize 40` + spacing `10` = +4px per gap): `PERCENT` → value as-is, `PIXELS` → `value / fontSize * 100` |
| `constraints` (absent = `MIN/MIN`) | re-anchor after placing — table below |
| `layoutMode` + `itemSpacing` + `padding*` | Horizontal/VerticalLayoutGroup, `spacing`, `padding` |
| INSTANCE `mainComponentId` | one prefab per component id; every instance is an instance of it |
| INSTANCE `variantProperties` | prefab variant or a `Selectable` sprite state — never a fresh prefab per instance |

A `Color` is sRGB in both color spaces, so the numbers above need no conversion.
What Linear space *does* break is elsewhere: a texture imported without its sRGB
flag, and several stacked alpha layers, which composite differently than Figma
flattened them.

**Constraints → anchors** (parent `W × H`, child `x,y,w,h`):

| Figma | anchorMin.x / anchorMax.x (H axis; vertical is the same flipped) |
|---|---|
| `MIN` | 0 / 0 — left edge (vertical `MIN` = **top**, so 1 / 1) |
| `MAX` | 1 / 1 (vertical `MAX` = bottom, 0 / 0) |
| `CENTER` | 0.5 / 0.5 |
| `STRETCH` | 0 / 1, offsets = the two margins |

**Figma grouping is visual, not behavioral.** Two traps from real imports:

- A corner button grouped with a centered title imports centered with it; on a
  narrower phone it drifts off the corner. Anchor it to the screen edge on its
  own, whatever group it came from.
- A static child (progress bar, label) nested under a group that animates at
  runtime moves with the animation. Before parenting a child where Figma put
  it, ask whether that parent moves independently; if so, make the child a
  sibling of it.

**Children of an auto-layout frame ignore `anchoredPosition`.** Inside a Layout
Group, apply only the size (via `LayoutElement.preferred*`) and drop the
position mapping — a Figma frame that hugs its content needs a
`ContentSizeFitter` on the Unity side, which uGUI does not infer.

## Text fails silently — check it first

- **A `TMP_FontAsset` for `fontName` must already exist in the project.** Figma
  hands you `{family, style}`; TMP needs an SDF asset someone generated. When it
  is missing, TMP falls back to the default face, the text still renders, and
  **the build reports success** — nothing anywhere says the design's font never
  loaded. Resolve every distinct `fontName` to an asset *before* building and
  stop if one is unresolved; a missing font is a question for the user, not a
  thing to substitute.
- **TMP does not wrap where Figma wrapped.** Identical width and `fontSize`
  still break the line somewhere else. It is the most common visible difference
  in a screenshot diff — check multi-line text explicitly.

## What uGUI cannot draw — export the pixels

A `GRADIENT_*` fill, an `IMAGE` fill (`hasImage: true`), `cornerRadius > 0`, a
`drop-shadow` effect, and every `VECTOR`/`BOOLEAN_OPERATION` node have no
runtime equivalent. Export them instead of rebuilding them:

```sh
figma-cli save_screenshots --params '{"items":[
  {"nodeId":"<bg-id>","outputPath":"/tmp/fig/bg.png","scale":3},
  {"nodeId":"<icon-id>","outputPath":"/tmp/fig/icon.png","scale":3}]}'
```

- Paths resolve from the CLI's cwd — **pass absolute paths**.
- Pick `scale` so the PNG is at least the pixel size it occupies on the
  highest-res target device (3 for a 360-wide phone frame). `--max` trims
  `get_screenshot` only; it does nothing for `save_screenshots`.
- **A node with a shadow exports bigger than its layout rect.** That is what
  `renderRect` in `list_nodes` is for — when it differs from `rect`, size the
  RectTransform from `renderRect` or the art lands offset by the blur.
- A rounded rect or a stretched panel wants a 9-sliced sprite: export it once
  and set the border in the importer, don't export one PNG per size. **The
  border is in the PNG's pixels, the `box` is in design units** — at `scale: 3`
  a 12-unit corner radius is a 36px border. Forget the multiply and the corners
  come out visibly wrong.
- **Measure the border from the pixels, not from `cornerRadius`.** A stroke or
  shadow moves the real edge; scan each side inward until the pixels change. A
  shape with no straight run (diamond, blob) has no valid border — use `Simple`,
  don't invent one.
- **The on-screen corner size also needs `pixelsPerUnitMultiplier`.** A sliced
  `Image` draws its border at sprite-pixel size, so a 3× export draws its
  corners 3× too big on a 1:1 canvas. Set `Image.pixelsPerUnitMultiplier =
  exportScale / canvasScale` (canvas units per design unit).
- **One shared pill/card sprite for many sizes → a multiplier per size.** Swapping
  Figma renders for a single tinted 9-slice (`pill_white` 64×64, border 32) is
  fine, but its caps are 64 canvas units tall at multiplier 1; any box shorter
  than that squashes them. Set `pixelsPerUnitMultiplier = capPx×2 / boxHeight`
  (64/56, 64/40 …) on **each** Image — including the ones inside layout groups
  and list-item prefabs — and run the distortion audit in Play.
- **Effects live on the parent too.** A card's `DROP_SHADOW` is often on the
  `INSTANCE`/frame around the rectangle, not on the rectangle you export or
  replace with a clean 9-slice. Before substituting, read `effects` on the node
  **and its parents up to the frame**; carry a shadow over as its own sliced
  sprite (blur → σ = radius/2, × exportScale) on an `Image` behind the card.
- **An `IMAGE` fill keeps its picture's aspect** (`scaleMode` FILL/FIT); the node box
  may not. Import such an icon as `Simple` + `preserveAspect`, never stretched to the box.
- **A pill has a zero border on its short axis.** Size that axis from the
  sprite's native pixel size × `canvasScale / exportScale`, not from the
  bled render bounds, or the rounded ends squash.
- **Soft edges get a black halo.** Fully transparent texels just outside a
  shadow/feather usually carry black RGB, and bilinear filtering samples it at
  any non-1:1 scale. Dilate the opaque RGB outward into the transparent ring
  (alpha untouched) before import — changing the filter mode does not fix it.
- **Read sprite size from the PNG header, not the imported `Texture2D`.**
  A `maxTextureSize` below the source silently shrinks the texture, and sizing
  from it makes the element too small (a shipped importer bug).

Then it is an ordinary import (see utk-asset-import — path, never base64):

```sh
for f in /tmp/fig/*.png; do utk import "$f" "UI/Result/$(basename "$f")"; done
utk set_import_settings --asset Assets/UI/Result/bg.png --settings '{"textureType":"Sprite"}'
utk get_import_settings --asset Assets/UI/Result/bg.png   # verify, keys are not validated for you
```

### Swapping art that is already placed in Unity

Replacing one existing sprite with updated Figma art (not building a screen)
→ **unity-replace**: same path, `.meta` untouched, new pixels at the old size.

## Build the hierarchy in one pass

A screen is dozens of nodes. That is **one** `utk run_script --file build.cs`
that reads `/tmp/fig/*.json` and walks the tree — not one `utk exec` per node,
which pays a round-trip each and cannot hold a `Dictionary<string,GameObject>`
of figma-id → GameObject between calls. Keep the file outside `Assets/`
(`AgentScripts/`) and dry-run it first:

```sh
utk run_script --file AgentScripts/BuildResultScreen.cs --entry BuildResultScreen.Run --dry_run true
```

## Verify against the design, not against `ok: true`

Capture both and look:

```sh
figma-cli get_screenshot --node <frame-id> --max 0 -o /tmp/fig/design.png
utk screenshot --max 0
```

Take the Unity side **in Play mode** — that is the state that ships.

**Default state = the design.** Every element in the frame (model art, discount badge,
struck-through price, secondary button) shows by default with the design's content. Server
data only **overwrites** it; never hide an element because the server has no value yet.
Hide only on the user's explicit decision, and record that decision in the report.

**Node checklist before "done".** Walk `nodes[]` from the `ImportForAgent` result
(manual route: a `list_nodes` dump): every node needs a non-null `path` and `active: true`
unless the user decided to hide/delete it, and must look right — shape and position. "Done" only when no line is off; a line off because server data is
missing is named in the report, not hidden.

**Visuals follow the design, behaviour follows the project.** Popup show/hide animation,
dim/mask alpha and fit components use the project's helpers with their defaults, like the
game's other popups — don't pass a design alpha or tween. Seen: a 0.9 mask alpha copied from
Figma made one popup's dim differ from every other popup; the user had it reverted.

`Read` the two PNGs. For anything the eye cannot settle — a 4px gap, a
mis-anchored element — read the geometry back as numbers instead
(utk-exec-query → "UI layout") and diff it against `box`.

**One screenshot at the reference resolution only proves the design matches
itself.** The Figma frame is one aspect ratio; phones are many. Before calling
it done:

- Screenshot at least one aspect **narrower** and one **wider** than the frame
  (e.g. 9:20 and 3:4 against a 9:16 frame). Real failures from a single-frame
  extrapolation: a HUD too small on phones, a corner button off its corner.
- Check the **extreme content** case too — fewest items, longest string, an
  overlay/tutorial state — not a typical one. Two "average" checks passed while
  the smallest-content screen overlapped.
- Scan every `Image` as numbers, not pixels — the audit below. A screenshot
  review missed every one of these; the scan found them in one call.
- Colors uniformly washed out vs the Figma hex → post-processing / tonemapping
  is hitting the UI camera (URP template Global Volume), not a wrong import.

### Compare-against-Figma checklist

A "check only, don't fix" request still lists every property class checked: position, size,
rotation, font, color, effects.

| Check | How / tell |
|---|---|
| Whole frame | Sample N points of the Figma screenshot and the Unity render, print RGB deltas. Per-sprite comparison misses overlay layers (a background was image + 57% gradient overlay; Unity still had the old PNG) |
| Rotation | figma-cli returns none. Tell: absolute bbox size ≠ box size → derive the angle. Text inside a rotated badge needs the rotation too |
| Blend mode | A group with `blendMode` SCREEN etc. exported as a flat PNG loses the effect. Check `blendMode`/`opacity` of the offending layer; such an element can't be a plain `Image` |
| Fonts | Answer "font and size correct?" with a per-text table Figma \| Unity \| OK/fixed: face, size × canvas/frame scale (2× for 360→720), color, case |
| Font overrides | grep runtime code for `\.font =` (it overrides prefab fonts); read size on the live Play instance, not the prefab asset (autosize leftovers) |
| Font weight | Thin-looking → measure ink coverage and report; never silently swap weights. After an importer run, check every node's `fontName` against `figma-cli get_node --fields fontName` (wrong weights get assigned) |
| Missing font | Google Fonts may be auto-provisioned; a custom foundry font needs the .ttf from the designer |
| Card/frame auto-shrink | Render the prefab next to the Figma screenshot before commit (a card came out 27px short) |
| Hidden design row | On the user's decision (data not available yet), shift following siblings up by the row height in the same change and state how to restore |
| Inside a scroll view (decorative `Image` raycasts, full-width bar under a narrower mask) | `unity-scrollview-recycling` rules; verify by dragging from that spot |

### Distortion audit

Run `unity-ui-sprite-distortion` → `scripts/sprite_distortion_audit.cs` after
every import or UI build script. It checks prefabs under `ROOT` plus the scenes
already open, and flags `STRETCH`, `SLICED-NO-BORDER`, `SLICE-SQUASH`, `CAP-STRETCH`,
`FILLED-STRETCH`, non-uniform `SCALE` and `SHRUNK` textures (imported below
the PNG's size — raise `maxTextureSize`). `CANVAS` lines print the scaler
settings to check against the choice you pinned. The fix per flag is in that skill.

**Don't touch runtime state while the user is in Play mode.** Check
`EditorApplication.isPlaying` before writing PlayerPrefs, saves or scene
objects to "set up" a screenshot — it overwrote a user's live progress twice.

## Rules

- ✅ Set the CanvasScaler reference resolution from the frame **before** placing
  anything; every px number in the design is meaningless without it.
  `matchWidthOrHeight` defaults to `1` (`unity-ugui-layout` → "Match: default
  1"); never pick `0.5` yourself. Pin the value with an EditMode test.
- ✅ Re-anchor from `constraints` once the absolute layout is correct. Building
  responsive-first from a static design is how you get a screen that is wrong
  everywhere instead of wrong on one device.
- ❌ **NEVER** invent a font face, a text alignment, or a substitute for a
  missing TMP font asset. Those are the three things that render plausibly and
  wrong, with nothing failing. Ask.
- ❌ **NEVER** rebuild a gradient, a shadow or a rounded corner out of uGUI
  primitives when a 5KB sprite is one `save_screenshots` away.
- ❌ **NEVER** write to the Figma file while mapping a design into Unity. This
  direction is read-only; the user has that file open.

## Related Skills

- `figma-cli` (global) — the CLI itself: preflight, call forms, error codes
- `unity-ugui-layout` — canvas setup, anchors, TMP rules, the element spec table this skill fills in
- `utk-asset-import` — importing the exported PNGs and their importer settings
- `unity-texture-pipeline` — compression and atlas math once the sprites are in
- `utk-exec-query` — reading built UI geometry back as numbers
