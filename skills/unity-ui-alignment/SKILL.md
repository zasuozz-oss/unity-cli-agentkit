---
name: unity-ui-alignment
description: "Use in any Unity game when UI pictures sit off-centre, too high or too low, poke out of their slot, cell, plate or card, look a different size in two places (a tool and a slot, a grid and an order), stacked layers hide each other, or a placement keeps drifting back after it was fixed — 'lệch', 'không thẳng hàng', 'tràn ô', 'nhô ra', 'to nhỏ khác nhau', 'căn giữa/căn dưới', 'UI/UX tệ' — and BEFORE placing, resizing or re-anchoring any picture inside a container. Ships a runnable audit (scripts/ui_alignment_audit.cs)."
---

# UI alignment: one anchor, measured, locked by tests

Placement drifts for the same reasons in every game: each request ("bigger 20%",
"centre it", "bottom-align it") is patched with a constant in whichever view the
user screenshotted, against whichever box was at hand, and checked on a
full-screen capture where 5–10 px is invisible. The next patch moves a different
box and undoes the last one. **Positions come from measured art, through one
function, and every accepted rule becomes a test.**

## 1. Measure the two boxes — never guess offsets

| Box | What it is | How to get it |
|---|---|---|
| **Content** | the picture's opaque pixels | alpha bbox of the sprite (Tight mesh vertices, or the pixels) — not its rect, not its frame |
| **Surface** | where content may stand inside a container: a plate's inner floor, a slot's frame, a pan's bowl, a card's picture area | measured once from the container's art (alpha/colour profile), stored as data next to the art key |

The rect of an `Image` is neither: transparent padding, `preserveAspect`,
a scaled container (`localScale`), a shifted backdrop ("drop the plate 4%")
all move what is drawn away from the rect. Three boxes that are "about the same"
(frame, plate, item box) is exactly how a cell ends up off by 4–10 px.

## 2. One placement function, every view

Write one function `Place(content, surface, mode, scale)` and route every view
through it: the cell, the tool/machine, the flying copy, the order card.

| Mode | Use | Rule |
|---|---|---|
| `Stand` | items on a plate/tray/slot, stacks | content bottom on surface bottom, centred in x; a stack taller than the surface shrinks to fit (uniform, about the bottom) |
| `Centre` | icons in a round/square badge, top-down pans | content centre on surface centre |
| `Fit` | pictures that must fill a frame | largest uniform scale inside the surface |

- A size request changes **one scale knob** (per item kind or global), never a position.
- "Same picture, same size everywhere" is a rule of the function (size from one
  shared edge), not a constant copied into each view.
- A container with no plate under the item (a cup, a fruit) uses the frame's
  surface — still `Place`, not a special case.
- Scaling a picture about its rect centre lifts or drops its bottom: scale about
  the surface bottom, or add the offset `h/2·(1 − 1/k)`.

## 3. Every accepted correction becomes a test

When the user corrects a placement, write the rule as an EditMode test **before**
reporting it fixed. Iterate every item key × every container, not the one case shown.

```csharp
[Test] public void Every_Item_Stands_On_The_Surface_Of_Every_Container()
{
    foreach (var container in Art.Containers)          // plate, slot frame, board, pan...
    foreach (var item in Art.Items)
    {
        var c = Placement.Place(Art.Content(item), Art.Surface(container), Mode.Stand, Placement.ItemScale);
        var s = Art.Surface(container);
        Assert.AreEqual(s.yMin, c.yMin, 1f, $"{item} on {container}: bottom");
        Assert.AreEqual(s.center.x, c.center.x, 1f, $"{item} on {container}: centre x");
        Assert.LessOrEqual(c.yMax, Art.Bounds(container).yMax + 1f, $"{item} on {container}: pokes out");
    }
}
```

Keep one test per accepted rule (bottom line, centre line, same size on tool and
cell, nothing out of the container). A later change that breaks a rule fails
here instead of reaching the user again.

## 4. Run the audit — numbers on the live layout

`scripts/ui_alignment_audit.cs`: copy it outside `Assets/`, set `ITEM` to the
name token of the pictures your cells hold, put the screen in the state you
fixed (Play mode), then `utk exec --file <path> --timeout 300000`. It measures
where each `Simple` image's opaque pixels are **drawn** (layout, preserveAspect,
scale and mesh modifiers included), in canvas units.

| Flag | Means | Fix |
|---|---|---|
| `OUT of <parent> top +N` | an item's pixels go N px past its cell | §2 `Stand`/`Fit` shrink; the surface is wrong |
| `CELL-DRIFT bottoms ±a centres ±b x ±c` | sibling cells of one kind hold their items at different spots | one `Place` for all cells; per-cell values listed |
| `SIZE-MISMATCH lo..hi` | one picture drawn at different heights | one shared edge (§2), unless a different size is the design |
| `OFF-SCREEN` | pixels cut by the screen edge | layout/safe area |
| `TAP-SMALL WxH` | a button under `MIN_TAP` | enlarge the hit rect, not the art |
| `OUT-OF-SAFE-AREA` | a button under the notch/home bar (Overlay canvas) | anchor inside `Screen.safeArea` |

Judge each line: a glow meant to spill out is fine; an item, number or button
is the bug. Run it **before** reporting any placement fix, on every screen state
the change touches. It covers pictures; run `unity-ui-build`'s `ui_audit.cs` for
text, rect overlap and layout, and `unity-ui-sprite-distortion` for shape.

## 5. Look at cells, not screens

- Crop each touched cell and zoom it ×3–4; a full-screen capture hides 10 px.
- Show every state the rule covers: empty, one item, a stack, the tallest
  stack, an item with no plate, a locked cell. Put the view in that state
  directly (call its `Set` with fixed data in an EditMode test or a preview
  scene) — do not wait for gameplay to happen to produce it.
- A state you could not capture is reported as not verified, never as
  "same rule, so fine".

## Red flags — stop and go back to §1

| Thought | Reality |
|---|---|
| "Nudge it 4 px to match the screenshot" | A constant fits one sprite at one size; the next sprite drifts. Measure the surface. |
| "Centre the rect, the art is roughly centred" | Padding is never symmetric; place the opaque box. |
| "Only this view was reported" | The same item is drawn in 3–4 views; fix `Place`, run the audit on all. |
| "Bigger 20% — scale the icon box" | Scaling the box moves the bottom and overflows the cell; change the scale knob and let `Place` refit. |
| "Couldn't capture the cup state, same rule applies" | Untested state = unverified. Render it directly (§5). |
| "Tests pass" (no placement test exists) | Write the rule's test first (§3). |

## Rules

- ✅ Content = opaque pixels; surface = measured from the container's art.
- ✅ One placement function for every view; size requests change one scale.
- ✅ Each accepted correction → an EditMode test over all items × containers.
- ✅ Audit clean (or every line judged) and zoomed cell crops before "done".
- ❌ **NEVER** fix a placement with a per-view pixel offset or a magic ratio.
- ❌ **NEVER** align a rect, frame or plate when the user means the picture.
- ❌ **NEVER** report a state as fixed that no test or capture showed.

## Related Skills

- `unity-ui-build` — `ui_audit.cs`: text centring/overflow, rect overlap, the aspect sweep
- `unity-ui-sprite-distortion` — shape: stretch, 9-slice, bars
- `unity-ugui-layout` — anchors, canvas scaler, layout groups
- `unity-ugui-aspect-overlap` / `unity-ui-narrow-aspect-fit` — safe area, aspect ratios
- `utk-playmode-driving` — putting the game in a state for the audit
- `unity-editmode-tests` — writing the §3 tests
