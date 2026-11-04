#!/usr/bin/env python3
"""Apply / verify dev vs prod critical config for any Unity game, driven by app-config-checklist.md.

Run from the Unity project root:
  release_config.py init                 create the checklist table by probing common SDK files (Dev column = now)
  release_config.py check dev|prod [P]   verify every row on disk matches that env; exit 1 on mismatch
  release_config.py apply dev|prod [P]   write that env's values (kind regex/file) into the project
  release_config.py next-version [P]     suggest next version name/code from tags + prod branch
  release_config.py set-version NAME CODE [P]
  release_config.py tidy                 undo GUID-only churn on .meta files of checklist targets
  release_config.py setting KEY [P]      print a setting (dev_branch, prod_branch, tag; with P: that platform's)
  P = android|ios, only for split release (see below).

Checklist table (after the <!-- release-config:table --> marker), one row per critical value:
  | Key | Kind | Target | Pattern | Dev | Prod |
  Key     platform.name, e.g. android.admob.app_id / ios.admob.app_id (prefix drives the cross-platform check)
  Kind    regex  = Pattern (exactly one capture group) is read AND written in Target
                   (single-line pattern with the other env kept as `// ` lines → apply toggles comments, values untouched)
          verify = same, read-only (files the editor regenerates, e.g. google-services.xml)
          file   = Target must be byte-identical to the source file named in Dev/Prod
  Dev == Prod on every row of a Target → that file is presence-checked only (skipped by the leak scan).
  —       value must be empty (regex/verify) / Target must not exist (file). Escape | in a pattern as \\|.
  Two rows on the same Target+Pattern (one slot) -> FAIL: a value both platforms read must be split per
  platform in code (#if UNITY_IOS) so each platform owns its own line.
Settings (after <!-- release-config:settings -->): "- key: value" lines. Defaults below.

Split release (settings prod_branch_android / prod_branch_ios, tag_android / tag_ios): one prod branch per
platform. On platform P's prod branch, P's rows and unprefixed rows hold Prod, the other platform's rows
stay at Dev, and the other platform's Prod values must not appear anywhere (comments ignored). P defaults
to the platform whose prod branch is checked out; running for the other platform there fails.
History guard: a `release(<platform>): ...` commit of another platform (or any, on dev) -> FAIL.
"""
import re, shutil, subprocess, sys
from pathlib import Path

ROOT = Path.cwd()
CHECKLIST = ROOT / "app-config-checklist.md"
PROJECT_SETTINGS = ROOT / "ProjectSettings/ProjectSettings.asset"
TABLE_MARKER = "<!-- release-config:table -->"
SETTINGS_MARKER = "<!-- release-config:settings -->"
NONE = "—"
DEFAULT_SETTINGS = {"dev_branch": "main", "prod_branch": "production", "tag": "v{name}-{code}"}
PLATFORMS = ("android", "ios")

# Standard Unity SDK locations probed by `init`. Rows whose Target doesn't exist are dropped.
# Game-specific places (keys hardcoded in C#, custom configs) must be added by hand.
TEMPLATE = [
    ("android.package", "regex", "ProjectSettings/ProjectSettings.asset", r"applicationIdentifier:\n(?:    .*\n)*?    Android: (\S+)"),
    ("ios.bundle", "regex", "ProjectSettings/ProjectSettings.asset", r"applicationIdentifier:\n(?:    .*\n)*?    iPhone: (\S+)"),
    ("android.levelplay.app_key", "regex", "Assets/LevelPlay/Resources/LevelPlayMediationSettings.asset", r"^  AndroidAppKey: ?(.*)$"),
    ("ios.levelplay.app_key", "regex", "Assets/LevelPlay/Resources/LevelPlayMediationSettings.asset", r"^  IOSAppKey: ?(.*)$"),
    ("android.admob.app_id", "regex", "Assets/GoogleMobileAds/Resources/GoogleMobileAdsSettings.asset", r"^  adMobAndroidAppId: ?(.*)$"),
    ("ios.admob.app_id", "regex", "Assets/GoogleMobileAds/Resources/GoogleMobileAdsSettings.asset", r"^  adMobIOSAppId: ?(.*)$"),
    ("android.admob.manifest", "verify", "Assets/Plugins/Android/GoogleMobileAdsPlugin.androidlib/AndroidManifest.xml", r'gms\.ads\.APPLICATION_ID" android:value="([^"]*)"'),
    ("android.gpgs.app_id", "verify", "Assets/Plugins/Android/GooglePlayGamesManifest.androidlib/AndroidManifest.xml", r'games\.APP_ID"\s+android:value="\\u003(\d+)"'),
    ("android.gpgs.setup_app_id", "verify", "ProjectSettings/GooglePlayGameSettings.txt", r"^proj\.AppId=(.*)$"),
    ("android.gpgs.setup_client_id", "verify", "ProjectSettings/GooglePlayGameSettings.txt", r"^and\.ClientId=(.*)$"),
    ("android.firebase.config", "file", "Assets/google-services.json", ""),
    ("android.firebase.project_id", "verify", "Assets/google-services.json", r'"project_id": "([^"]*)"'),
    ("android.firebase.package", "verify", "Assets/google-services.json", r'"package_name": "([^"]*)"'),
    ("android.firebase.xml", "verify", "Assets/Plugins/Android/FirebaseApp.androidlib/res/values/google-services.xml", r'name="project_id"[^>]*>([^<]*)<'),
    ("android.firebase.desktop", "verify", "Assets/StreamingAssets/google-services-desktop.json", r'"project_id": "([^"]*)"'),
    ("ios.firebase.config", "file", "Assets/GoogleService-Info.plist", ""),
    ("ios.firebase.desktop", "verify", "Assets/StreamingAssets/GoogleService-Info-desktop.json", r'"project_id": "([^"]*)"'),
]


def fail(msg):
    print(f"ERROR: {msg}", file=sys.stderr)
    sys.exit(1)


def read(p):
    return Path(p).read_text(encoding="utf-8")


def git(*args):
    return subprocess.run(["git", *args], capture_output=True, text=True).stdout.strip()


# ---------- checklist ----------

def checklist_text():
    if not CHECKLIST.exists():
        fail(f"{CHECKLIST.name} not found — run `init` first")
    return read(CHECKLIST)


def cell(c):
    c = c.strip().replace("\\|", "|")
    return c[1:-1] if len(c) >= 2 and c[0] == c[-1] == "`" else c


def load_rows():
    text = checklist_text()
    if TABLE_MARKER not in text:
        fail(f"{CHECKLIST.name} has no {TABLE_MARKER} table — run `init`")
    rows = []
    for line in text.split(TABLE_MARKER, 1)[1].splitlines():
        if not line.strip().startswith("|"):
            if rows:
                break
            continue
        cells = [cell(c) for c in re.split(r"(?<!\\)\|", line.strip().strip("|"))]
        if len(cells) != 6 or cells[1] not in ("regex", "verify", "file"):
            continue  # header / separator
        key, kind, target, pattern, dev, prod = cells
        if kind != "file" and re.compile(pattern).groups != 1:
            fail(f"{key}: pattern must have exactly one capture group")
        rows.append({"key": key, "kind": kind, "target": ROOT / target, "pattern": pattern, "dev": dev, "prod": prod})
    if not rows:
        fail("checklist table has no rows")
    return rows


def settings():
    s = dict(DEFAULT_SETTINGS)
    text = checklist_text()
    if SETTINGS_MARKER in text:
        for m in re.finditer(r"^- (\w+): `?([^`\n]+)`?$", text.split(SETTINGS_MARKER, 1)[1].split(TABLE_MARKER, 1)[0], re.M):
            s[m.group(1)] = m.group(2).strip()
    return s


def value(row, env):
    v = row[env]
    if not v or v == "?":
        fail(f"{row['key']}: no {env} value in checklist")
    return "" if v == NONE else v


# ---------- platforms (split release) ----------

def row_platform(r):
    p = r["key"].split(".", 1)[0]
    return p if p in PLATFORMS else None


def split_mode(s):
    return any(f"prod_branch_{p}" in s for p in PLATFORMS)


def platform_setting(s, key, platform):
    return s.get(f"{key}_{platform}", s[key]) if platform else s[key]


def resolve_platform(env, arg):
    s = settings()
    if not split_mode(s):
        if arg:
            fail("platform argument needs split release settings (prod_branch_android / prod_branch_ios)")
        return None
    if env != "prod":
        if arg:
            fail("platform argument only applies to prod")
        return None
    branch = git("rev-parse", "--abbrev-ref", "HEAD")
    on = next((p for p in PLATFORMS if s.get(f"prod_branch_{p}") == branch), None)
    platform = arg or on
    if not platform:
        fail("split release: say which platform - `prod android` / `prod ios` (or run on its prod branch)")
    if on and on != platform:
        fail(f"{branch} is the {on} prod branch - refusing to use {platform} values here")
    return platform


def side(r, env, platform):
    """Column row r must hold: on platform P's prod branch the other platform's rows stay at Dev."""
    if env == "prod" and platform and row_platform(r) not in (None, platform):
        return "dev"
    return env


def expected(r, env, platform):
    return value(r, side(r, env, platform))


def forbidden(r, env, platform):
    """The value of r that must not appear on disk: the other column of whatever side r is on."""
    v = r["dev" if side(r, env, platform) == "prod" else "prod"]
    return "" if not v or v in ("?", NONE) else v


# ---------- check ----------

def matches(row):
    return re.findall(row["pattern"], read(row["target"]), re.M) if row["target"].exists() else None


def strip_comments(text):
    return "\n".join(l for l in text.splitlines() if not l.lstrip().startswith(("//", "#")))


def cmd_check(env, platform_arg=None):
    platform = resolve_platform(env, platform_arg)
    rows = load_rows()
    errors = []

    slots = {}
    for r in rows:
        if r["kind"] != "file":
            slots.setdefault((r["target"], r["pattern"]), []).append(r["key"])
    for (t, _), keys in slots.items():
        if len(keys) > 1:
            errors.append(f"SLOT: {', '.join(keys)} share one place in {t.relative_to(ROOT)} - split it per platform in code")

    for subj in git("log", "--format=%s", "HEAD").splitlines():
        m = re.match(r"release\((\w+)\): ", subj)
        if m and (env == "dev" or m.group(1) != platform):
            errors.append(f"HISTORY: '{subj}' is in this branch - a prod branch was merged into it")
            break

    for r in rows:
        exp = expected(r, env, platform)
        rel = r["target"].relative_to(ROOT)
        if r["kind"] == "file":
            if not exp:
                if r["target"].exists():
                    errors.append(f"{r['key']}: {rel} must not exist for {env}")
            elif not (ROOT / exp).exists():
                errors.append(f"{r['key']}: source {exp} missing")
            elif not r["target"].exists() or read(r["target"]) != read(ROOT / exp):
                errors.append(f"{r['key']}: {rel} differs from {exp}")
            continue
        found = matches(r)
        if found is None:
            if exp:
                errors.append(f"{r['key']}: {rel} missing")
        elif not found and exp:
            errors.append(f"{r['key']}: pattern not found in {rel}")
        elif any(f.strip() != exp for f in found):
            errors.append(f"{r['key']}: {rel} has {sorted(set(found))}, {side(r, env, platform)} expects '{exp or NONE}'")

    # Leak: a value that belongs only to the other env must not appear in any target (comments ignored)
    mine = {expected(r, env, platform) for r in rows if r["kind"] != "file"}
    # Files whose rows all hold one shared value (dev == prod, e.g. Play Games ids tied to the release
    # package) are presence-checked only: they may legitimately contain the other env's values.
    scanned = {r["target"] for r in rows if r["kind"] == "file" or r["dev"] != r["prod"]}
    corpus = {t: strip_comments(read(t)) for t in scanned if t.exists()}
    owners = {}
    for r in rows:
        owners.setdefault(r["target"], set()).add(row_platform(r))
    leaked = set()
    for r in rows:
        v = forbidden(r, env, platform)
        if r["kind"] == "file" or len(v) < 6 or v in mine:
            continue
        other = "prod" if side(r, env, platform) == "dev" else "dev"
        for path, text in corpus.items():
            # A platform's dev value inside a file only the other platform uses (kept at dev on a split
            # prod branch) is that platform's business, e.g. both dev apps on one Firebase project.
            mine_only = other == "dev" and row_platform(r) and None not in owners[path] and row_platform(r) not in owners[path]
            if v in text and not mine_only and (v, path) not in leaked:
                leaked.add((v, path))
                errors.append(f"LEAK: {other} value of {r['key']} ('{v}') found in {path.relative_to(ROOT)}")

    # Cross-platform: android.X and ios.X must differ, and neither may sit in the other's own file
    by_key = {r["key"]: r for r in rows}
    for k, a in by_key.items():
        if not k.startswith("android.") or a["kind"] == "file":
            continue
        i = by_key.get("ios." + k[len("android."):])
        if not i or i["kind"] == "file":
            continue
        va, vi = expected(a, env, platform), expected(i, env, platform)
        if va and va == vi:
            errors.append(f"PLATFORM: {k} and {i['key']} have the same value '{va}'")
        for v, src, dst in ((va, a, i), (vi, i, a)):
            if v and len(v) >= 6 and dst["target"] != src["target"] and dst["target"] in corpus and v in corpus[dst["target"]]:
                errors.append(f"PLATFORM: {src['key']} value '{v}' found in {dst['target'].relative_to(ROOT)}")

    name, code = get_version(platform=platform)
    print(f"env={env}{' platform=' + platform if platform else ''} version={name} ({code}) rows={len(rows)}")
    if errors:
        print("\n".join(f"  FAIL {e}" for e in dict.fromkeys(errors)))
        sys.exit(1)
    print(f"  OK all critical config matches {env}{' ' + platform if platform else ''}")


# ---------- apply ----------

COMMENTED = re.compile(r"^(\s*)//\s?(.*)$")


def toggle_comments(text, pattern, v):
    """Code keeps both envs as `// ...` blocks (e.g. //Test + //Release): switch by commenting the
    active line and uncommenting the one holding v. Returns None when no line holds v (fall back to
    replacing the value) or the pattern spans lines."""
    if "\n" in pattern:
        return None
    rx = re.compile(pattern)
    lines = text.splitlines(keepends=True)
    active, commented = [], []
    for i, line in enumerate(lines):
        body = line.rstrip("\r\n")
        m = COMMENTED.match(body)
        if m and (h := rx.search(m.group(1) + m.group(2))):
            commented.append((i, h.group(1).strip()))
        elif not m and (h := rx.search(body)):
            active.append((i, h.group(1).strip()))
    if not any(val == v for _, val in active + commented):
        return None
    for i, val in active:
        if val != v:
            indent = re.match(r"\s*", lines[i]).group(0)
            lines[i] = indent + "// " + lines[i][len(indent):]
    if not any(val == v for _, val in active):
        i = next(i for i, val in commented if val == v)
        m = COMMENTED.match(lines[i].rstrip("\r\n"))
        lines[i] = m.group(1) + m.group(2) + lines[i][len(lines[i].rstrip("\r\n")):]
    return "".join(lines)

def cmd_apply(env, platform_arg=None):
    platform = resolve_platform(env, platform_arg)
    for r in load_rows():
        v = expected(r, env, platform)
        if r["kind"] == "verify":
            continue
        if r["kind"] == "file":
            if v:
                shutil.copyfile(ROOT / v, r["target"])
            elif r["target"].exists():
                fail(f"{r['key']}: {r['target'].relative_to(ROOT)} must not exist for {env} — remove it (and its .meta) by hand")
            continue
        text = read(r["target"])
        toggled = toggle_comments(text, r["pattern"], v)
        if toggled is not None:
            r["target"].write_text(toggled, encoding="utf-8")
            continue
        new, n = re.subn(r["pattern"], lambda m: text[m.start():m.start(1)] + v + text[m.end(1):m.end()], text, flags=re.M)
        if n == 0:
            fail(f"{r['key']}: pattern not found in {r['target'].relative_to(ROOT)}")
        r["target"].write_text(new, encoding="utf-8")
    env = f"{env} {platform}" if platform else env
    print(f"applied {env}. Next: `utk editor refresh` (editor regenerates verify-rows), `tidy`, then `check {env}`")


# ---------- version ----------

IOS_BUILD = r"(\n  buildNumber:\n(?:    .*\n)*?    iPhone: )(\S+)"


def get_version(text=None, platform=None):
    text = text if text is not None else read(PROJECT_SETTINGS)
    n = re.search(r"^  bundleVersion: (.*)$", text, re.M)
    if platform == "ios":
        c = re.search(IOS_BUILD, text)
        return (n.group(1).strip() if n else "?", int(c.group(2)) if c and c.group(2).isdigit() else -1)
    c = re.search(r"^  AndroidBundleVersionCode: (\d+)$", text, re.M)
    return (n.group(1).strip() if n else "?", int(c.group(1)) if c else -1)


def cmd_set_version(name, code, platform=None):
    if not re.fullmatch(r"\d+\.\d+\.\d+", name) or not code.isdigit():
        fail("usage: set-version 1.2.3 130 [android|ios]")
    text = read(PROJECT_SETTINGS)
    text, a = re.subn(r"^(  bundleVersion: ).*$", lambda m: m.group(1) + name, text, flags=re.M)
    b = c = 1
    if platform != "ios":
        text, b = re.subn(r"^(  AndroidBundleVersionCode: )\d+$", lambda m: m.group(1) + code, text, flags=re.M)
    if platform != "android":
        text, c = re.subn(IOS_BUILD, lambda m: m.group(1) + code, text)
        c = c or platform is None  # legacy: iOS buildNumber is optional
    if not (a and b and c):
        fail("bundleVersion / version code not found in ProjectSettings.asset")
    PROJECT_SETTINGS.write_text(text, encoding="utf-8")
    which = {"android": "Android versionCode", "ios": "iOS buildNumber"}.get(platform, "Android versionCode + iOS buildNumber")
    print(f"version set to {name} ({code}) — {which}")


def cmd_next_version(platform=None):
    s = settings()
    if platform and not split_mode(s):
        fail("platform argument needs split release settings")
    if split_mode(s) and not platform:
        fail("split release: next-version android|ios")
    tag_re = re.escape(platform_setting(s, "tag", platform)).replace(r"\{name\}", r"(\d+\.\d+\.\d+)").replace(r"\{code\}", r"(\d+)")
    seen = []
    for tag in git("tag", "-l").split():
        m = re.fullmatch(tag_re, tag)
        if m:
            seen.append((m.group(1), int(m.group(2))))
    branch = platform_setting(s, "prod_branch", platform)
    for ref in (branch, f"origin/{branch}"):
        t = git("show", f"{ref}:ProjectSettings/ProjectSettings.asset")
        if t:
            seen.append(get_version(t, platform))
    seen = [(n, c) for n, c in seen if re.fullmatch(r"\d+\.\d+\.\d+", n) and c >= 0]
    if not seen:
        fail("no previous release (no matching tag, no prod branch) — ask the user for version")
    last = max(tuple(map(int, n.split("."))) for n, _ in seen)
    code = max(c for _, c in seen)
    print(f"last={'.'.join(map(str, last))} ({code})  suggested={last[0]}.{last[1]}.{last[2] + 1} ({code + 1})")


# ---------- misc ----------

def cmd_tidy():
    # Editor plugins (e.g. Firebase) delete + recreate generated files, so Unity mints a new GUID in the
    # .meta — pure churn. Restore the committed GUID when that's the only change.
    restored = []
    for r in load_rows():
        meta = f"{r['target'].relative_to(ROOT)}.meta"
        diff = git("diff", "-U0", "--", meta)
        changed = [l for l in diff.splitlines() if l[:1] in "+-" and not l.startswith(("+++", "---"))]
        if changed and all(l[1:].startswith("guid:") for l in changed):
            git("checkout", "--", meta)
            restored.append(meta)
    print(f"restored GUID: {', '.join(restored)} — run `utk editor refresh` once more" if restored else "nothing to tidy")


def cmd_setting(key, platform=None):
    s = settings()
    if key not in s:
        fail(f"unknown setting {key}")
    print(platform_setting(s, key, platform))


def cmd_init():
    if CHECKLIST.exists() and TABLE_MARKER in read(CHECKLIST):
        fail(f"{CHECKLIST.name} already has the table")
    lines = []
    for key, kind, target, pattern in TEMPLATE:
        p = ROOT / target
        if kind == "file":
            dev = "?" if p.exists() else NONE
        else:
            if not p.exists():
                continue
            found = re.findall(pattern, read(p), re.M)
            dev = (found[0].strip() or NONE) if found else "?"
        pat = f"`{pattern.replace('|', chr(92) + '|')}`" if pattern else ""
        lines.append(f"| `{key}` | {kind} | `{target}` | {pat} | `{dev}` | ? |")
    body = (f"{SETTINGS_MARKER}\n" + "".join(f"- {k}: `{v}`\n" for k, v in DEFAULT_SETTINGS.items()) +
            f"\n{TABLE_MARKER}\n| Key | Kind | Target | Pattern | Dev | Prod |\n|---|---|---|---|---|---|\n" + "\n".join(lines) + "\n")
    head = "# 📋 CHECKLIST CẤU HÌNH GAME\n\n## 🔐 Mã quan trọng (skill release-production ghi & kiểm tra)\n\n"
    old = read(CHECKLIST) if CHECKLIST.exists() else ""
    CHECKLIST.write_text(head + body + ("\n---\n\n" + old if old else ""), encoding="utf-8")
    print(f"wrote {CHECKLIST.name} with {len(lines)} rows — fill every `?`, add game-specific rows (keys in code), then `check dev`")


if __name__ == "__main__":
    a = sys.argv[1:]
    # name: (fn, required args); commands in takes_platform accept one trailing android|ios
    cmds = {"check": (cmd_check, 1), "apply": (cmd_apply, 1), "set-version": (cmd_set_version, 2),
            "next-version": (cmd_next_version, 0), "init": (cmd_init, 0), "tidy": (cmd_tidy, 0),
            "setting": (cmd_setting, 1)}
    takes_platform = {"check", "apply", "set-version", "next-version", "setting"}
    ok = bool(a) and a[0] in cmds
    if ok:
        n = len(a) - 1 - cmds[a[0]][1]
        ok = n == 0 or (n == 1 and a[0] in takes_platform and a[-1] in PLATFORMS)
        ok = ok and not (a[0] in ("check", "apply") and a[1] not in ("dev", "prod"))
    if not ok:
        print(__doc__)
        sys.exit(2)
    cmds[a[0]][0](*a[1:])
