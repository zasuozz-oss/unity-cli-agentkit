---
name: unity-webgl-playtest
description: Use in any Unity game when the user wants a browser/phone build to try — "build bản web", "up lên web để test", "cho link test", "deploy web như game trước", "gửi link cho tester chơi thử", a WebGL build, a playable link on a phone — or when a WebGL batch build hangs the shared Editor, a tunnel link is dead/expired, saves vanish on reload, or the page shows the product name. Ships a batch WebGL build method, a build script (git worktree or rsync copy), a portrait WebGL template and a free cloudflared-tunnel host script (scripts/).
---

# Web build of a Unity game for playtest

Every game that needed "a link to test on my phone" rediscovered the same
recipe (three games so far). The costly mistake is switching
the live shared Editor to WebGL: it reimports everything and blocks every
other agent. Copy the files in `scripts/` (next to this file), edit the marked
lines, run the fixed recipe below. This is a private playtest build, never a
store release.

## 1. Files and where they go

| File in `scripts/` | Goes to (in the game repo) | Edit |
|---|---|---|
| `WebGLBuild.cs` | `Assets/<Game>/Scripts/Editor/WebGLBuild.cs` | `__GAME_NAMESPACE__`, `__TEMPLATE_NAME__` |
| `index.html` | `Assets/WebGLTemplates/<TemplateName>/index.html` | portrait 9:16 `fit()` if the game is not portrait |
| `build_webgl.sh` | `Tools/build_webgl.sh` | `METHOD`, `SDK_DIRS`, `UNITY` |
| `playtest.sh` | `Tools/playtest_web.sh` | `GAME`, `PORT` |

- `WebGLBuild.Build` sets only `PlayerSettings.WebGL.*`: Brotli +
  `decompressionFallback` (the page decompresses, so **any static host works
  with no `Content-Encoding` header**), `dataCaching`, the project template.
  Android/iOS settings are never read or written. Exit codes: 0 built, 2
  failed, 3 missing `-webglOut`.
- The template is Unity's Default WebGL template plus: canvas fitted to the
  window at 9:16 on desktop, `config.autoSyncPersistentDataPath = true` (saves
  reach IndexedDB), `<title>Playtest</title>` and `noindex, nofollow` so the
  link does not reveal the product.
- **TemplateData PNGs are not shipped.** Copy the folder
  `<Unity install>/PlaybackEngines/WebGLSupport/BuildTools/WebGLTemplates/Default/TemplateData/`
  (favicon, logos, progress bars, `style.css`, `webmemd-icon.png`) next to
  `index.html`, plus `thumbnail.png`. Only `index.html` is customized.
- **Copying a template between projects needs fresh GUIDs** in every `.meta`
  (folder, `index.html`, each TemplateData file), or Unity sees duplicate GUIDs.
  Simplest: copy files without their `.meta` and let Unity generate them.

## 2. The recipe

1. **Guard the code for WebGL** (once per game).
   - `#if !UNITY_WEBGL` around `Application.targetFrameRate` / `vSyncCount`:
     the browser's `requestAnimationFrame` paces the loop.
   - `Microphone` does not exist on WebGL: compile it out
     (`#if UNITY_WEBGL` → `DeviceCount => 0`, `Start => null`, no-op `End`) so
     the game takes its existing "no device" path.
   - SDKs without WebGL support (Firebase) are dropped from the build copy by
     `build_webgl.sh`; make the code that calls them compile without them
     (the batch log shows `error CS` lines if not).
2. **Add** `WebGLBuild.cs`, the template and the two scripts (table above).
3. **Pick the copy variant** — never build in the live Editor's project:
   - **Work is committed** → `worktree`:
     `git worktree add <scratch>/<game>-webgl HEAD`, then
     `Tools/build_webgl.sh worktree <scratch>/<game>-webgl ~/.cache/<game>-webgl/$(date +%F) <log>`.
     A fresh worktree lacks git-ignored SDK folders (`SDK_DIRS`); the script
     copies them from the main repo.
   - **Uncommitted work must be in the build** → `rsync`:
     `Tools/build_webgl.sh rsync <scratch>/<game>-webgl-copy ~/.cache/<game>-webgl/$(date +%F) <log>`.
     Copies `Assets Packages ProjectSettings Library` (the Library copy avoids
     a full reimport; `Library/Bee` is excluded, lock files removed).
   Both drop `Assets/Firebase` in the copy only. The game repo is untouched.
4. **Run it with a bound**: the script ends with a perl `alarm` timeout
   (default 3600 s; macOS has no `timeout`). Run it with `run_in_background`
   and wait on the exit line. Exit 0 built, 2 failed, 3 bad args, 124 timeout.
   The tail prints `WEBGL BUILD:` and any `error CS` lines; the full log is
   the 4th argument. Do not retry a timeout silently: report it.
5. **Keep the finished build outside scratch/Temp**:
   `~/.cache/<game>-webgl/<yyyy-mm-dd>/` (contains `index.html`, `Build/`,
   `TemplateData/`). `playtest.sh` picks the newest `20*/` there. Delete the
   worktree/copy afterwards; keep only the output folder.
6. **Host it**: `Tools/playtest_web.sh start` (or `start <dir> <hours>`) →
   prints `https://<random>.trycloudflare.com`. `swap <dir>` serves a newer
   build and keeps the same URL; `status`; `stop`. It auto-stops after 8 h.
   Needs `cloudflared` (`brew install cloudflared`), no account.
   - `python3 -m http.server` binds `127.0.0.1` and serves only the build
     folder; the tunnel is the only way in.
   - One distinct `PORT` and run dir per game (e.g. one game 8780,
     another 8790) so two games can be up at once. Logs and `url.txt`:
     `~/.game-studio/webgl-playtest/<game>/`.
7. **Hand over the link** with three caveats: the Mac must stay on, anyone
   with the link can open it, and it dies after 8 h (a new `start` gives a
   new URL). First load downloads the whole build; later loads use the cache.
8. **Verify before sending**: `curl -sI <url>/index.html` returns 200 and
   `curl -s <url> | grep -c "<title>Playtest"` returns 1. You cannot see the
   game from the shell: ask the tester for a phone screenshot if it matters.

## 3. Gotchas

| Symptom | Cause → fix |
|---|---|
| Whole Editor reimports, other agents blocked | Built in the live project → use a worktree/rsync copy only |
| Copy build reimports everything for an hour | Worktree has no `Library` → use `rsync` mode, or accept the first-time cost |
| `error CS…` about Firebase/Facebook/Ads types in the copy | SDK dropped or not copied → add it to `SDK_DIRS` (worktree) or guard the code with `#if !UNITY_WEBGL` |
| Page loads but `Unable to parse Build/….br` | Host sent no/other `Content-Encoding` with a fallback build → this recipe builds with `decompressionFallback`; do not turn on a server-side encoding |
| Saves vanish on reload | `autoSyncPersistentDataPath` missing from the template, or the tester opened a different tunnel URL (IndexedDB is per origin) |
| Frame rate stuck low/high | `targetFrameRate` set on WebGL → guard it (step 1) |
| Link dead next day | Quick tunnels last until the process stops; 8 h timer, Mac asleep, or restart → `start` again, new URL |
| `tunnel gave no URL in 30 s` | `cloudflared` missing or offline → check `tunnel.log` in the run dir |
| Product name visible in tab/footer | Template still has `{{{ PRODUCT_NAME }}}` → use the shipped `index.html` |
| Cloudflare Pages/wrangler suggested | Rejected: needs `wrangler login` in a browser, permanent public URL, 25 MiB per-file limit |

## Rules

- ✅ Build only in a worktree/rsync copy, in batch mode, with a finite timeout.
- ✅ Keep finished builds in `~/.cache/<game>-webgl/<date>/`, one `PORT` per game.
- ✅ Tell the tester the link is public to anyone holding it.
- ❌ **NEVER** run `-buildTarget WebGL` or switch platform in the shared Editor.
- ❌ **NEVER** touch Android/iOS `PlayerSettings` from the build method.
- ❌ **NEVER** ship this build to a store or leave the tunnel running unattended
  past its purpose (`playtest.sh stop`).

## Related skills

- `unity-android-build` — the real device build; this skill never replaces it
- `unity-parallel-branch` — worktree setup, merge and cleanup in general
- `unity-plugin-sync` — SDK folders that are git-ignored and must be copied
- `unity-device-testing` — testing on a connected device instead of the browser
