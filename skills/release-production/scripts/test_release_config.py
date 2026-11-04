#!/usr/bin/env python3
"""Self-check for release_config.py split release (one prod branch per platform). Run: python3 test_release_config.py"""
import subprocess, sys, tempfile
from pathlib import Path

SCRIPT = Path(__file__).with_name("release_config.py")

CHECKLIST = """<!-- release-config:settings -->
- dev_branch: `main`
- prod_branch_android: `production-android`
- prod_branch_ios: `production-ios`
- tag_android: `android-v{name}-{code}`
- tag_ios: `ios-v{name}-{code}`

<!-- release-config:table -->
| Key | Kind | Target | Pattern | Dev | Prod |
|---|---|---|---|---|---|
| `android.ads.key` | regex | `Config.cs` | `^\\s*public static string ANDROID_KEY = "([^"]*)";` | `anddevkey` | `andprodkey` |
| `ios.ads.key` | regex | `Config.cs` | `^\\s*public static string IOS_KEY = "([^"]*)";` | `iosdevkey` | `iosprodkey` |
"""
CONFIG = """//Test
public static string ANDROID_KEY = "anddevkey";
public static string IOS_KEY = "iosdevkey";
//Release
// public static string ANDROID_KEY = "andprodkey";
// public static string IOS_KEY = "iosprodkey";
"""
SETTINGS = "  bundleVersion: 1.0.0\n  buildNumber:\n    iPhone: 1\n  AndroidBundleVersionCode: 1\n"


def sh(cwd, *cmd):
    return subprocess.run(cmd, cwd=cwd, capture_output=True, text=True)


def rc(cwd, *args):
    r = sh(cwd, sys.executable, str(SCRIPT), *args)
    return r.returncode, r.stdout + r.stderr


def git(cwd, *args):
    r = sh(cwd, "git", "-c", "user.email=t@t", "-c", "user.name=t", *args)
    assert r.returncode == 0, r.stderr


def main():
    with tempfile.TemporaryDirectory() as d:
        root = Path(d)
        (root / "ProjectSettings").mkdir()
        (root / "ProjectSettings/ProjectSettings.asset").write_text(SETTINGS)
        (root / "app-config-checklist.md").write_text(CHECKLIST)
        (root / "Config.cs").write_text(CONFIG)
        git(d, "init", "-q", "-b", "main"); git(d, "add", "-A"); git(d, "commit", "-qm", "init")
        assert rc(d, "check", "dev")[0] == 0

        git(d, "checkout", "-qb", "production-android")
        code, out = rc(d, "apply", "prod", "ios")
        assert code == 1 and "refusing" in out, out                      # wrong platform on this branch
        assert rc(d, "apply", "prod")[0] == 0                            # platform inferred from branch
        cfg = (root / "Config.cs").read_text()
        assert 'public static string ANDROID_KEY = "andprodkey"' in cfg and '// public static string IOS_KEY = "iosprodkey"' in cfg, cfg
        assert rc(d, "check", "prod")[0] == 0
        git(d, "commit", "-qam", "release(android): v1.0.1 (2)")

        git(d, "checkout", "-q", "main"); git(d, "checkout", "-qb", "production-ios")
        assert rc(d, "apply", "prod")[0] == 0 and rc(d, "check", "prod")[0] == 0
        (root / "Config.cs").write_text((root / "Config.cs").read_text().replace('"anddevkey"', '"andprodkey"', 1))
        code, out = rc(d, "check", "prod")
        assert code == 1 and "LEAK: prod value of android.ads.key" in out, out   # android prod key on the iOS branch
        git(d, "checkout", "-q", "--", ".")
        git(d, "commit", "-qam", "release(ios): v1.0.1 (2)", "--allow-empty")

        git(d, "merge", "-q", "-s", "ours", "--no-edit", "production-android")
        code, out = rc(d, "check", "prod")
        assert code == 1 and "HISTORY" in out, out                       # android prod branch merged into iOS
        git(d, "reset", "-q", "--hard", "HEAD~1")

        git(d, "checkout", "-q", "main")
        (root / "app-config-checklist.md").write_text(CHECKLIST + CHECKLIST.splitlines()[-1].replace("ios.ads.key", "ios.ads.dup") + "\n")
        code, out = rc(d, "check", "dev")
        assert code == 1 and "SLOT" in out, out                          # two rows writing one place
    print("ok")


if __name__ == "__main__":
    main()
