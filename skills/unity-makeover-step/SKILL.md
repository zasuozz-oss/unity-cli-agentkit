---
name: unity-makeover-step
description: Use in a Unity makeover, ASMR, salon, clinic or dress-up game when building or changing a step the player works with a finger or a tool - wipe, rub, scrub, spray, pour, pluck, peel, blow, spread cream, drag into a bin or jar - or its target circle, hand hint, tool pose, tool FX, loading bar or resting place. Also for "vùng target", "khoanh vùng", "bỏ target", "hint tay", "tool chưa xoay", "FX không khớp miệng tool", "chà qua chà lại", "gạt qua là xong", "giống màn/level kia", "tay chạm banner".
---

# Makeover steps: one feel, taken from a level that already works

Players and the user compare every step with the best one already in the game. So a step is assembled from tools, FX
and mechanics that exist, and a fault is fixed where all levels share it. Source: 80 sessions on one game, 2026-12,
where the same corrections came back level after level.

## 1. Before editing

1. **Say which step you will change**: its name in the scene, the gesture now, the gesture asked for. A screenshot
   without a step name fits several steps; when it does, ask. When the request is about an area or about pieces to
   remove, draw your reading on the screenshot and send that first.
2. **Find the donor.** List the finished steps with the same gesture, and the tool and FX prefabs. "Like level X"
   means use X's prefab and step component with the same values, not a lookalike.
3. **Find the owner of the value**: tool prefab, step class or shared rule. Edit there. A scene holds only what is
   true of that one step.

## 2. What points the player to the work

| Step | Show |
|---|---|
| Separate spots (pimples, bugs, stains) | A small circle on each spot's centre, one fixed radius for all, not wrapped round the object. All spots at once; each goes off when done. Not merged |
| One feature (lips, one eye) | One circle for the feature, never two on one eye |
| Whole face or body rubbed | No circle |
| Drag off, unwrap, pull, blow, single tap | No circle; a hand miming the gesture, after the game's own idle delay (none set: 4 s) |

One frame round a whole cluster, or spots one after another, only when the user asks for it on that step. State the
choice in the reply. A circle stays still while the finger works inside it.

## 3. Tool

- **Preparation is automatic, the work is the player's.** The tool slides in, its lid opens once and its tip loads
  itself, no tap needed. Placing, rubbing, pulling never starts or finishes without the finger.
- In the hand it turns to its working pose: bristles, pad or loaded side on the skin, tweezers closed on the thing
  they hold. A tool that paints flips back after dipping.
- Its reach covers what it visibly does: a spray works along the whole stream, not only at the nozzle.
- It waits on the right, the bin or jar on the left, and both stay on their screen spot when the camera moves.
- With a banner ad: at the end of the drag the **finger**, not the tool's tip, stays clear of the banner. Raise the
  container; one line for all levels.

## 4. FX

- Start point = the tool's mouth, FX sorted **under** the tool and overlapping it slightly. Never shrink the stream
  to hide a gap.
- Motion says what happens: cream spreads out from the tool, it does not fade in; blown petals leave along the wind,
  not as a round burst; plucked things drop a few bits from the spot they left.
- Few and small first. Build with `unity-vfx-particles`.

## 5. Rub and pull feel

- Rubbing needs back-and-forth strokes: count passes or seconds of movement, so one swipe cannot finish it and frame
  rate does not matter. Finish at a share cleared (about 80%), never the last pixel.
- A step that takes effort shows the game's existing loading bar and the same resistance as its pull steps.

## 6. Check

Fix the mechanism, then check **one step per way of working** it touches, by jumping to the step; not every level.
Name the levels not checked. Take one picture mid-gesture, with the tool held, and look for: right step, circle,
pose, FX at the mouth, finger clear of the banner.

## Common mistakes

| Mistake | Instead |
|---|---|
| New FX or tool made for a step another level already has | the donor's prefab |
| Circle fitted to the object's bounds | centre + fixed radius |
| Step made to run by itself to remove a tap | automate the preparation only |
| Same value fixed scene by scene | the owner in §1.3 |
| Tool pose checked only at rest | picture while held |
