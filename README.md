# unity-cli-agentkit (`utk`)

`utk` is a **token filter** for the official [Unity CLI](https://unity.com/blog/meet-the-unity-cli),
optimized for AI agents. The official `unity` binary is the transport; `utk`
maps its own verbs onto it, strips the JSON envelope, and compresses the
payload — console entries deduped, stacktraces trimmed, the 150+-tool listing
folded to one line per tool. The bundled **skills** and guidance reach Claude
Code through the `unity-cli-agentkit` **plugin** (installed once per user);
`utk init` installs the pipeline package per Unity project and copies the skills
+ an `AGENTS.md` guidance block for Codex/Antigravity.

- **Loss-safe** filtering: any payload that isn't the expected shape is passed
  through verbatim — it never silently drops data.
- `--raw` on any command bypasses filtering and streams `unity` unchanged.
- Exit codes and stderr are preserved; bytes/tokens saved are printed to **stderr**.

## Requirements

Install these **before** `utk init`, in this order.

| # | Requirement | Verify with |
|---|---|---|
| 1 | **Unity Hub** ≥ 3.19.5 | — |
| 2 | **Unity Editor** 6.0 or later | `unity editors` |
| 3 | **Official Unity CLI** ≥ `1.0.0` on `PATH` | `unity --version` → `1.0.0` |
| 4 | **`com.unity.pipeline`** ≥ `0.6.0-exp.1` in the project | `utk status` |
| 5 | **Go ≥ 1.26** — only to build `utk` from source | `go version` |

### 3. Official Unity CLI

The `unity` binary is `utk`'s transport; without it every verb fails. It is
self-contained — it does not need Unity Hub or a full Editor install to run.

**Windows** (PowerShell):

```powershell
$env:UNITY_CLI_CHANNEL='beta'; irm https://public-cdn.cloud.unity3d.com/hub/prod/cli/install.ps1 | iex
```

**macOS / Linux**:

```sh
curl -fsSL https://public-cdn.cloud.unity3d.com/hub/prod/cli/install.sh | UNITY_CLI_CHANNEL=beta bash
```

The two installers are **not** interchangeable: `install.sh` aborts on
MinGW/MSYS/Cygwin and redirects you to `install.ps1`, so the bash one-liner
fails in Git Bash on Windows. Both add the install dir to your user `PATH` —
**reopen the terminal** afterwards, or `unity` still reads as "not recognized".

If the binary lives somewhere off `PATH`, point `utk` at it directly with
`UTK_UNITY_BIN=/path/to/unity` instead.

### 4. `com.unity.pipeline`

`utk init` runs `unity pipeline install` for you; run it by hand if init
reported it as skipped. Controlling an Editor instance through the pipeline
requires a signed-in CLI — run `unity auth login` (browser flow) if `utk status`
stays `UNREACHABLE` with the Editor open.

**CLI `1.0.0-beta.9` and newer require pipeline `0.6.0-exp.1` — the pairing is
not optional.** They send the command line for the package to bind server-side,
and 0.5.0 cannot parse it, so every Editor-driving verb (`utk exec`, `utk
console`, `utk editor …`) fails at once with:

```
COMMAND_FAILED: This Editor's Unity Pipeline package is too old to parse
command lines. Update it to 0.6.0-exp.1 or newer with unity pipeline upgrade.
```

`utk list` keeps working — it reads the CLI's own tool catalogue and never
reaches the Editor — which makes the break look narrower than it is. Fix it
with `unity pipeline upgrade` in the project, then **focus the Unity window**
so the Package Manager resolves the new version: `utk status` keeps reporting
the old one until it does.

From CLI `1.0.0-beta.10` a *bare, argument-free* command against such an Editor
runs instead of refusing — there is nothing to bind, so the CLI retries once
against the older request shape. Anything carrying arguments still refuses with
the message above, which is the point: binding arguments without the Editor's
schema is the silent-wrong-parameter bug the refusal exists to prevent.

**`unity pipeline upgrade` was broken on CLI `1.0.0-beta.9`** — it reports
`alreadyLatest: true` while the project sits on an older version, even though
`unity pipeline list-versions` marks the newer one `Latest`. Neither beta.10's
nor beta.11's release notes claim a fix, so keep installing the version explicitly until you
see `upgrade` actually move a project:

```sh
unity pipeline list-versions                              # find the Latest row
unity pipeline install --version <that version>
```

`0.7.0-exp.1` is supported too. It removed `get_console_logs`, so `utk console`
drives the `console` tool instead — that one exists on `0.6.0` as well, which is
why both versions work. Two notes if you take 0.7.0: an assembly definition that
referenced `Unity.Pipeline` only to reach the code-reload attributes must now
also reference `Unity.Pipeline.Attributes` (scripts outside an asmdef need no
change), and the runtime server no longer ships in a non-development Player
build unless you define `ENABLE_RUNTIME_PIPELINE`.

`1.2.0` is verified with CLI `1.4.0`, `1.1.0` with CLI `1.3.0`; `1.0.1` and
`0.8.0-exp.1` were verified with CLI `1.0.0`. Pipeline `0.9.0` regrouped every tool under a two-word command
(`eval` → `script eval`, `open_scene` → `scene open`, `run_tests` → `test run`)
and renamed every parameter to kebab-case (`--async_tests` → `--async-tests`);
`1.0` dropped the old names, merged `eval_file` into `script eval --file`, and
replaced `screenshot` with `capture game_view` / `capture scene_view`. Its
`--json` answer is the bare result (list results one JSON value per line) and a
failure is plain text on stderr. `utk` reads the project's pipeline version from
`Packages/packages-lock.json` and adapts: old tool names and snake_case flags
keep working on every version, and new names (`utk scene open --path …`) pass
through as typed. The lookup needs the project: from outside it, pass
`--project-path`, or a `1.0` Editor answers renamed tools with "No command
named". `utk list` shows the names the project's Editor actually serves.

Pipeline `1.1` changes what a caller sees in four places. Two parameters were
renamed outright, not only re-cased: `set_autotick --enable` is `--enabled` and
`wait_for --timeout_s` is `--timeout` (`utk` translates both, and 0.8's
camelCase `--outputPath`/`--profileName` too). JSON *inside* a parameter is not
translated: `wait_for --condition` wants `find-type`, not `findType`. `test run`,
`scene open`/`create` and `build run` refuse while a scene or prefab has unsaved
changes (`--save true` saves first, which also writes other dirty assets).
`editor.playmode start` and a finished compile answer before their domain reload,
and every call landing in that reload fails with "the Editor closed the
connection without answering"; `utk editor play|stop` and `utk editor refresh`
wait it out, so the next call needs no retry.

Pipeline `1.2` no longer migrates 0.x settings: take a 0.x project through 1.0.x
or 1.1.x first. It also stops pulling in `com.unity.test-framework`, so
`utk run_tests` needs that package in the project's own manifest. From CLI `1.4`
`unity pipeline install` also puts Unity's `unity-pipeline` skill, which calls
`unity command` directly, into the project; `--no-skill` leaves it out.

CLI `1.0.0` removed `unity list` (`unity command` with no name lists instead)
and `unity pipeline list` (now `unity pipeline editors`); `unity pipeline
install` takes `--version`, no longer `--package-version`.

From CLI `1.0.0-beta.10`, a command that needs an OAuth token starts a resident
auth broker on demand, so a `unity --internal-auth-broker-serve` process can
outlive the verb that spawned it by up to two minutes of inactivity before
exiting on its own. It holds no more than the credentials the CLI already read
directly. `UNITY_NO_AUTH_BROKER=1` restores the previous keyring-direct
behavior.

### Launch the Editor with `-automated`

The server handles requests one at a time and dispatches each to the main
thread, so a modal dialog — nothing else needed, just a dialog waiting for a
click — blocks the request in flight and every one behind it. `-automated` is
what stops those dialogs appearing.

Pipeline `0.6.0-exp.1` changed how this surfaces. The startup warning it used
to print (*"Editor is not in automated mode. Modal Pop up might break
continuous command workflow."*) is gone from the console — it is reported as
`info` on the instance descriptor instead — and a dialog no longer hangs you
blind: a main-thread command is refused with a busy status while one is open,
and status polling names the dialog as the blocker (that endpoint needs a
recent enough Editor build). Before 0.6.0 the port stayed open, the package's
own watchdog saw a healthy listener, and commands simply hung until someone
dismissed the dialog.

Unity Hub cannot pass the flag, so launch from a terminal instead:

```sh
"/Applications/Unity/Hub/Editor/<version>/Unity.app/Contents/MacOS/Unity" \
  -projectPath /path/to/project -automated       # macOS
```

### Disable focus throttling (one-time, per machine)

In Unity open **Edit → Preferences → General → Interaction Mode → No
Throttling** (on macOS this is **Unity → Settings…**). By default, when the
Unity window loses focus the Editor slows its update loop, so a `utk` command
may **hang until timeout** — and an agent can mistake that for Unity being
broken. This is a machine setting, not agent behavior.

### Telemetry in the transport

`utk` shells out to `unity` for every verb, so both layers below it report:

- **CLI `1.0.0-beta.9` and newer** send one `cli` event per run, so total CLI usage can
  be counted including runs that never see a consent prompt. It carries which
  Unity tool sent it, the CLI version, whether this looks like CI, and whether
  a consent prompt was possible — no user, machine, or session identifier (a
  fresh random UUID per invocation, never persisted). Opt out with
  `UNITY_NO_CLI_INVOKED_TELEMETRY=1`.
- **`com.unity.pipeline` `0.6.0-exp.1`** logs every `eval`/`eval_file` call —
  which is every `utk exec` — to `<project>/Library/Pipeline/eval-usage.jsonl`:
  timing, success, statement shape, and an API fingerprint of top-level member
  accesses. Editor-only and local-first, and **the snippet source is not
  stored** unless *Store Eval Source* is on. Toggle with *Eval Telemetry
  Enabled*. The package also emits `Pipeline_SessionStarted` /
  `Pipeline_CommandExecuted` / `Pipeline_SessionStopped` editor analytics.

## Installation

`utk` itself is a single Go binary. The fastest way is the auto-build script
(requires Go ≥ 1.26):

```sh
./setup-cli.sh
export PATH="$HOME/.unity-cli-agentkit/bin:$PATH"   # if not already on PATH
```

**On Windows**, run the script from Git Bash. It builds `utk.exe` (PowerShell
will not run an extension-less binary) and prints the one-time PowerShell
command that puts it on your user PATH — shell profiles like `.bashrc` are
invisible to PowerShell, so the script does not touch them there.

The script builds the binary and installs the exact layout `utk init` expects:

```
<home>/bin/utk[.exe]      # binary
<home>/skills/            # bundled skills
```

`<home>` defaults to `~/.unity-cli-agentkit`; override it with the
`UNITY_CLI_AGENTKIT_HOME` variable. `utk init` locates the directories above via
that same variable (defaulting to the binary's parent dir), so keep the layout
intact.

Manual build (if you'd rather not use the script):

```sh
go build -o ~/.unity-cli-agentkit/bin/utk ./cmd/utk
cp -r skills ~/.unity-cli-agentkit/
```

### Claude Code plugin (skills + guidance, once per user)

The repo is its own plugin marketplace. In Claude Code:

```
/plugin marketplace add zasuozz-oss/unity-cli-agentkit
/plugin install unity-cli-agentkit@unity-cli-agentkit
```

- Every session, in every project, lists the kit's skills (named
  `unity-cli-agentkit:<skill>`; about 5.5k tokens of descriptions). They load in
  full only when used.
- A `SessionStart` hook adds the kit's guidance block (the one `AGENTS.md`
  gets) only when the session starts in a Unity project (`Assets/` +
  `ProjectSettings/`). It stays quiet while that project's `CLAUDE.md` still
  holds the block from an older `utk init`; re-run `utk init` to clear it.
  When the project has no `com.unity.pipeline` yet, the same context tells
  the agent to install it itself (`unity pipeline install`) before its first
  `utk` call — so a Claude-only project needs no `utk init` at all.
- A `PreToolUse` hook refuses a `utk run_tests` (or a direct `unity command
  run_tests`) that would run the whole suite (no `--filter`, `--filter_type
  assembly`, or a `<Game>.Tests` namespace filter), which holds a shared
  Editor for minutes. `utk run_tests`
  itself refuses the same runs for every agent (exit 2). When the user asked
  for the full suite, prefix the command with `UTK_FULL_SUITE='user: <what they asked>'` (a bare `=1` is refused; the run is logged to the telemetry).
- Updates: the plugin has no pinned version, so every commit on the default
  branch is a new version. Third-party marketplaces do not auto-update by
  default: run `claude plugin update unity-cli-agentkit@unity-cli-agentkit`,
  or turn on auto-update under `/plugin` → Marketplaces.
- The plugin carries no binary: build `utk` with `setup-cli.sh` as above.

## Quick start

| Task | Command |
|---|---|
| Read console errors (grouped by root cause, stacktraces trimmed) | `utk console --type error [--limit N]` |
| Discover available tools (run once) | `utk list` — one line per tool |
| Search for a tool by name/description | `utk list --grep <pattern>` |
| Inspect one tool's parameters | `utk list <tool>` |
| Run C# in the Editor, get compact JSON + its `Debug.Log` | `utk exec 'return ...;'` |
| Run a longer snippet from a file | `utk exec --file <snippet.cs>` |
| Screenshot the game view (downscaled to 512px) | `utk screenshot [--max <px>]` |
| Recompile after editing C# (Auto Refresh OFF) | `utk editor refresh` — waits for the compile and reports its errors; exits non-zero when it failed |
| Run tests (Editor open) | `utk run_tests --mode editor\|playmode --filter <name>` — exits non-zero if any test fails |
| Run tests (Editor closed) | `utk test` — batchmode runner, unfiltered passthrough; aborts if the project is open |
| Build the Player | `utk build --confirm true [--outputPath P]` — waits for the verdict (≤30 min), exits non-zero unless `Succeeded`; run it in the background. `--wait false` keeps the async hand-off |
| Import an external file (image, audio, model…) into `Assets/` | `utk import <file> [dest]` — copies + imports in one call; never base64 through `exec` |
| Reserialize assets the editor has already imported | `utk reserialize <paths…>` (after `utk editor refresh`, never before — see below) |
| List editor instances / check the connection | `utk status` |
| Wait until the Editor can take a command | `utk editor wait [--timeout S]` — exits 124 with the reason when it cannot |
| Hard deadline on any call | `utk --max-time <s> <verb> …` — exit 124, the `unity` child killed |
| Restart an Editor that has slowed down over the day | `utk editor restart` — `utk editor status` says when; refuses while playing or with unsaved scenes (`--force` for a hung one) |
| Destroy the fonts Unity leaks at every domain reload | `utk editor gc` — the queue runs it each cycle |
| Run a whole C# file (`using`, namespaces, several types) | `utk run_script --file <f.cs> [--entry Type.Method] [--args '[…]']` — compiles in memory, no domain reload; `--dry_run true` compiles only |
| Any other official tool | `utk <tool> [--k v]` (any of the 150+) |
| Get raw, unfiltered output | add `--raw` to any command |

**Go through `utk`, not `unity` directly** — a raw `unity` call returns the full
JSON envelope with no dedup or trimming. `utk` verbs (`console`, `exec`, `list`,
`test`, `status`, `import`, `reserialize`, `editor`, `init`) shadow same-named
official tools; reach a shadowed one with `unity command <tool>`
(pipeline 1.x: its two-word name, `unity command console get`).

Everything except `utk test` (a passthrough to the official runner) and `--raw`
goes through the filter, and `utk` prints the bytes/tokens saved to **stderr**
(never mixed into stdout).

A few tips:
- An **`exec` snippet is a method body**: `using` is invalid there and only
  `UnityEngine`/`UnityEditor` are in scope — write anything else in full
  (`UnityEngine.UI.Image`, `TMPro.TextMeshProUGUI`). A failed compile repeats
  this hint.
- `utk exec` folds the snippet's own `Debug.Log` into its answer, so a snippet
  that reports through the console does not need a follow-up `utk console`.
  `UTK_NO_EXEC_LOGS=1` skips the extra local call.
- `utk exec` collapses JSON whitespace (loss-safe); use `--truncate N` to cut
  long arrays (marked `"…+K more"`) when you deliberately accept some loss.
- Return a **count + a few samples** instead of whole arrays to save tokens at
  the source.
- `utk console --type` takes one value: `all`, `log`, `warning` or `error`.
- Compile errors in `utk console` are grouped by root cause (severity + CS code
  + text, with the locations rolled up) and reported **first error first** — the
  tool itself answers newest-first, so a cascade otherwise buries its own cause.
  Warnings are labelled as warnings and never counted as errors.
- `utk screenshot` downscales the PNG to a 512px long edge (`--max 0` keeps the
  native size). A scene with active `ScreenSpaceOverlay` canvases is re-captured
  through `ScreenCapture.CaptureScreenshot` so the overlay UI is in the frame —
  the tool's own camera render composites it away and returns a blank PNG. That
  path has no size argument, so `--width`/`--height` still capture without it.
- A non-zero exit means the call failed, including when the tool refused it
  (missing `--confirm`, bad path) — the official CLI reports those as exit 0.
- A flag the tool does not accept is refused locally (exit 2) instead of being
  dropped silently upstream; the schema is cached under the kit home and
  refreshed when the `unity` binary changes. `UTK_NO_FLAG_CHECK=1` skips it.
- Commands issued during a domain reload (refused connect, "Network error"
  right after `editor play`/`refresh`) are retried for up to 30s instead of
  failing, so you do not have to poll `editor_status` after a recompile.
- `utk exec --timeout` is milliseconds; a value under 1000 is refused as a
  likely seconds value (`run_tests --timeout` counts seconds).
- `utk editor refresh` blocks until the recompile it triggered finishes (up to
  5 minutes) and answers with `recompile_status`'s final report — the errors
  included — instead of the "started" hand-off. A failed compile exits non-zero,
  so `utk editor refresh && utk run_tests …` stops at a broken build.
- After editing an asset as text, run `utk editor refresh` **before**
  `utk reserialize`. Reserialize writes the editor's in-memory copy back to
  disk, so on a file the editor has not re-imported yet it silently reverts
  your edit — no error, and `utk console` stays clean.
- `utk build` polls `build_status` for up to 30 minutes and answers with the
  BuildReport's verdict — minus its per-file inventory, which for a 1 GB build
  is hundreds of KB (`--raw` for all of it).
- `utk run_tests` runs the suite asynchronously and polls `test_status` for up
  to 10 minutes: `unity command` itself waits only 30s by default, and a
  synchronous run needs the suite's duration guessed up front — a wrong guess
  reports failure while the Editor keeps running it.
- `utk exec --timeout <ms>` (default 60000) is the snippet's whole budget: utk
  routes it to both the CLI transport (seconds) and the eval tool itself
  (after `--`; milliseconds before pipeline 0.9, seconds from it on). com.unity.pipeline 0.5.0 started enforcing the
  tool's own 5000ms default, which the CLI's `--timeout` alone cannot raise.
- `open_scene`/`create_scene` **replace every open scene** unless you pass
  `--additive true`. There is no undo.

## Install skills into a project (`utk init`)

Run it from the root of a Unity project (needs `Assets/` and `ProjectSettings/`):

```sh
utk init              # pipeline package + Codex skills + AGENTS.md guidance
utk init --uninstall  # remove them
```

`init` will:
- Copy each kit skill **individually** into `.agents/skills/` (for
  Codex/Antigravity; Claude Code uses the plugin). Each project gets its own
  self-contained copy, so it never points back into the central store. Each
  install writes a `.utk-skills.json` manifest next to the copies and only ever
  creates or removes the entries listed in it, so skills already in those
  folders are left untouched — even one whose name looks like a kit skill.
  (Updating a kit skill means re-running `utk init` to refresh the copies.)
- Run `unity pipeline install` for the project (best-effort, bounded timeout) —
  a failure is reported and init continues.
- Upsert a **sentinel-delimited** guidance block into `AGENTS.md` (for
  Codex/Antigravity) — idempotent, never touching content outside the block.
- Clear what an init from before the plugin left for Claude Code: the kit's
  copies in `.claude/skills/` (per their manifest; your own skills stay) and
  the block in `CLAUDE.md`. Left in place, those copies would load next to the
  plugin's skills of the same name.

> **If the Editor is already open**, a freshly added package does not resolve on
> its own: focus the Unity window once (or reopen the project), then verify with
> `utk status`.

`utk init --uninstall` reverses exactly this: it removes the skills listed in
the manifest and the managed block, preserving your other skills and any
content outside the block. It does **not** uninstall `com.unity.pipeline` —
remove that yourself with the official CLI if you want it gone.

Bundled skills — the `utk-*` ones cover **driving** the Editor:

| Skill | When to use |
|---|---|
| `utk-cli-core` | Driving/inspecting the Editor with `utk` (start here); `scripts/unity-editor-open.sh <repo> [--headless]` launches an Editor with `-automated`; `scripts/unity-lock.sh` + `scripts/unity-job.sh` give one-job-at-a-time FIFO Editor access with a watchdog (optional `UNITY_JOB_BOARD` hook) |
| `utk-console-triage` | Reading, triaging, and fixing console errors |
| `utk-exec-query` | Inspecting/changing runtime state via `utk exec` |
| `utk-test-runner` | Verifying compilation + running EditMode/PlayMode tests; bundled `scripts/unity-test.sh`: `offline` (dotnet build, ~3 s, no Editor at all; `--tests [<filter>]` also runs EditMode tests that do not need Unity, optionally only yours) is the first step, then `compile`/`editmode`/`playmode` (batchmode, Editor closed) only when offline cannot cover it |
| `utk-playmode-driving` | Driving Play mode unattended: autotick, `wait_for`, frame stepping, Game view size |
| `utk-editor-queue` | Several agents on one Editor: `utk queue submit compile\|test\|scene\|shot` merges compile/reload, tests and Play sessions into one cycle for everyone; `utk queue status\|stats` inspect it |
| `utk-asset-edit` | Editing assets as text (renames, field tweaks, GUID swaps) vs going through the editor |
| `utk-asset-import` | Bringing external files (images, audio, models) into the project by path — never base64 |
| `utk-profiling` | Measuring lag/hitches/FPS drops with the Profiler through `utk` (Editor Play or a dev build on device) instead of guessing; `scripts/prof_spikes.cs` breaks the slowest frames down by marker |

Workflow skills distilled from real rework (game-agnostic; each routes to the
skills above/below before adding its own rules):

| Skill | When to use |
|---|---|
| `figma-build` | Figma node → prefab through the FigmaImporter (`ImportForAgent` in a temp scene, cleanup in place, `SaveAsPrefab`, node-by-node verify) |
| `figma-unity-workflow` | Figma → Unity UI order of work: tool discovery, reuse authored frames, 9-slice sizing, text fit, world-space clipping |
| `unity-replace` | Replacing an existing sprite with re-made art (Figma/AI): same path, `.meta`/GUID kept, fit to the old pixel size |
| `unity-runtime-ui-rules` | Runtime uGUI: reactive layout, re-pointing after refit, `overrideSorting`, nested canvases, lifting UI above a dim |
| `unity-live-editor-loop` | The build → test → Play → screenshot loop in the open Editor: symptom → skill table, backporting hand edits, capture recipe |
| `unity-parallel-branch` | Heavy/parallel Unity task: ASK the user to split onto a git branch + worktree (not a hand-copied folder); setup, merge under the editor lock, re-run build scripts on scene conflicts, cleanup |
| `unity-popup-layout` | Carrying the game's own popup layout into Unity (no imposed layout): positions relative to the panel, 48 dp targets / 8 dp gaps, text fit; `scripts/popup_layout_check.cs` flags small targets, overflow, off-panel, overlaps |
| `unity-layer-audit` | Draw-order/input audit: nothing draws or taps through a popup — one sorting ladder, `scripts/layer_audit.cs` flags ABOVE POPUP / COVERS OVERLAY (tooltips, toasts) / TIE / INPUT LEAK |
| `unity-analytics-tracking-plan-sync` | Syncing a Google Sheet tracking plan with analytics code: per-event audit (fired, params, types, double-fire), guarded Apps Script writes, Notes conventions; the sheet steps need the separate `google-sheet-apps-script` skill (not in this kit) |
| `unity-live-api-probe` | The real server response when API docs have no schema or may be stale: GET the live endpoint with the Editor's logged-in token (never printed), diff fields against the data class, test on an account with data; `scripts/api_probe.cs` |
| `unity-feature-docs` | Specs, backend API proposals and in-game flow diagrams for an existing game: evidence from code + live API, verified / unknown / new split, decision propagation across docs, provenance |
| `unity-ripped-project-repair` | Opening a project recovered with AssetRipper or similar: backup first, missing packages, YAML parse fixes, UI shader remap |
| `unity-device-testing` | Testing on a real Android/iOS device: build → install (adb / `xcrun devicectl`) → launch with log capture → drive → screenshots/crashes → report; Firebase debug mode + event log for analytics |
| `unity-builtin-setup` | Fresh Unity 6 project on the Built-in Render Pipeline: no SRP active, leftover URP assets cleared, PlayerSettings script |
| `unity-scene-script` | One idempotent `Tools/build_<scene>.cs` run via `utk exec --file` as the source of truth for a scene/prefab set |
| `release-production` | Cutting a production build: dev ↔ prod config per game from `app-config-checklist.md` (ad keys, Firebase files, package/bundle id, Android vs iOS), version bump, tidy; `scripts/release_config.py` (init / check / apply / next-version / set-version / tidy / setting) |
| `unity-plugin-sync` | Bringing a plugin/SDK from a sibling project or another machine: GUID/namespace diff on overwrite, native libs git doesn't carry (`DllNotFoundException`), `.unitypackage` hand-off of ignored files |
| `unity-spine-cli` | Spine Editor from the shell: export `.spine`/`.skel` to JSON, diff the Spine project against what Unity ships, script an animation as JSON, render previews without stealing focus, ship by splicing into the original `.skel.bytes` + runtime slot check; `animation-qa.md` (motion metrics, retargeting) |
| `unity-ui-alignment` | Pictures placed off their slot/plate/cell, poking out, different sizes in two views, placements that drift back after fixes: content = opaque pixels, surface measured from the container art, one placement function, each accepted correction an EditMode test; `scripts/ui_alignment_audit.cs` flags OUT / CELL-DRIFT / SIZE-MISMATCH / OFF-SCREEN / TAP-SMALL / OUT-OF-SAFE-AREA |
| `unity-ui-sprite-distortion` | Stretched icons and warped fill/progress bars: Simple vs Sliced vs Filled, 9-slice border minimums, width-driven bars, layout-driven icon sizes; `scripts/sprite_distortion_audit.cs` flags STRETCH / SLICED-NO-BORDER / SLICE-SQUASH / CAP-STRETCH / FILLED-STRETCH / SCALE / SHRUNK |
| `unity-record-video` | Recording a clip of the running game: Unity Recorder (real-time flows) vs FrameRecorder (`captureFramerate`, deterministic), finalize before `editor stop`, constant fps; `scripts/rec_template.cs`, `FrameRecorder.cs`, `encode.py` (labels, trim) |
| `unity-webgl-playtest` | A browser/phone build to test and a link to send: batch WebGL build on a worktree or rsync copy (never the shared Editor), Brotli + decompression fallback, portrait template with IndexedDB saves, cloudflared quick-tunnel host (8 h, no account); `scripts/WebGLBuild.cs`, `build_webgl.sh`, `playtest.sh`, `index.html` |
| `unity-fx-port` | Bringing particle FX from another project/pack into URP: shader remap, stripped UIParticle (renderers off), ×100 scale, 100 s lifetimes, UI centre placement; `scripts/fx_port_urp.cs`, `fx_audit.cs`, `FxBurst.cs` |
| `unity-vfx-particles` | Making new FX: a ParticleSystem prefab tuned in the Inspector, code only spawns it (no tweens/coroutines faking particles); tool-per-effect table, prefab as source of truth, canvas/scale/sorting settings; `scripts/fx_new_burst.cs` |
| `unity-makeover-step` | Finger and tool steps of makeover / ASMR / dress-up games: donor step first, which hint per gesture (small circle, hand, none), tool pose and automatic preparation, FX at the tool's mouth, rub feel, finger clear of the banner |
| `unity-2d-topdown-sorting` | Front/back order on a 2D top-down map: one layer per band, foot = bottom of the showing art (not the pivot), footprints that never overlap; `scripts/YSort.cs`, `YSortGroup.cs`, `topdown_sort_audit.cs` flags STALE / TIE / FOOTPRINT |
| `unity-figma-cli` | Figma design → uGUI by hand or through the project's importer: geometry/color/text/auto-layout mapping, sprite export (9-slice, halos), one-pass hierarchy build, compare-against-Figma checklist |
| `unity-ui-build` | Entry workflow for any uGUI change through `utk`: reuse before build, centred/undistorted layout recipes, a numeric done gate per element and aspect, screenshots with boxes on |
| `unity-ui-narrow-aspect-fit` | Fitting screens narrower than the design aspect (9:21 and taller) while wider ones stay identical: clamped-fit model, symptom → fix catalog, recycled grids, numbers-first verification |
| `unity-ugui-aspect-overlap` | Rows that collide on tall/narrow phones: canvas width per aspect, row collision width, Expand vs shrinking layout row vs design change |
| `unity-ui-motion-tuning` | Tuning UI animation (DOTween sequences, choreography, easing): tunables not `const`, scrub instead of replay, sweeps, matching a reference video |
| `unity-ui-spam-click` | Fast-tap / spam / double-tap bugs: the mechanisms, repro ladder (region spam → directed taps → same-frame repro), guards where state goes wrong |
| `unity-popup-queue` | Auto/queued and one-time popups: the turn contract, rules that re-arm themselves, non-idempotent dispatch, buttons that close only their own popup, shared-bar layering |
| `unity-remote-image-flicker` | Icons/thumbnails that flicker or pop in on first open: preload before the panel needs it, bind once, fit remote images of unknown aspect, localized placeholders, loading indicators |
| `unity-iap-purchase-ownership` | In-app purchases and ownership: idempotent confirmation, signed requests, one ownership source, old builds vs new fields, fail closed on unknown purchase types, price labels |
| `unity-server-driven-feature-testing` | Server-driven time-based features (streaks, login rewards, battle pass): plan from the real API, the debug tool that advances days, accounts as state, test cases |

…and 29 advisory skills, vendored from
[agentic-unity-skills](https://github.com/zasuozz-oss/antigravity-unity-skills),
cover **what to write**. They carry their own activation descriptions, so an
agent picks them up by topic:

| Group | Skills |
|---|---|
| `unity-*` | `csharp-standards`, `ugui-layout`, `ui-performance`, `async-patterns`, `dotween-safety`, `event-safety`, `addressables`, `asset-audit`, `editor-tools`, `editmode-tests`, `android-build`, `social-auth`, `telemetry-analytics`, `spine-ui`, `panel-navigation`, `scrollview-recycling`, `startup-loading`, `bug-regression-workflow`, `texture-pipeline` |
| `unity-urp-*` / `unity-3d-*` | `urp-setup` (+ `references/bootstrap.md` to bootstrap URP on a fresh project), `urp-renderer-feature`, `shader-authoring`, `3d-lighting`, `3d-rendering-performance`, `3d-model-pipeline` |
| `unity-qa-*` | `parser`, `generator`, `scorer`, `verifier` |

Installing them through the plugin / `utk init` replaces `ag-unity init` —
running both installs the same skill names twice over, so pick one.

### Multiple agents / one Editor

Several agents sharing one Editor should go through `utk queue submit compile|test|scene|shot ...` instead of taking the lock themselves.
One coordinator per Editor coalesces one compile/reload, everyone's test runs back to back and one Play session per cycle; `utk queue status|stats` shows the queue and wait/hold percentiles.
See the `utk-editor-queue` skill; for a single long exclusive job use `unity-job.sh` with `--kind` and `--gate <repo>`.
A job past its `--timeout` or whose submitter died is stopped on the Editor side too (`cancel_tests`, else a forced restart), and a watchdog restarts an Editor whose main thread stays silent for 5 minutes, once; a second hang within 30 minutes is left to a human with a `HUNG:` line in `utk queue status`.

## Migration from utk v1

v1 vendored its own Go engine plus a C# connector package. Both are gone — the
official CLI and `com.unity.pipeline` replace them. In each project that used
v1, re-run `utk init` to install the pipeline package, then focus/reopen the
Editor and check `utk status`.

`utk` no longer removes the old connector for you. Delete
`Packages/com.youngwoocho02.unity-cli-connector` by hand if it is still there —
leaving it alongside `com.unity.pipeline` runs two HTTP servers inside the
Editor.
