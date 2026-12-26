#!/bin/bash
# Unity compile check + test runner. ALWAYS run `offline` first: it needs no Unity Editor at all.
# Editor/batchmode modes only for what offline cannot cover (PlayMode, scenes/assets, runtime tests).
# CLI args verified against official Unity 6 docs on 2026-08-21 — sources and
# gotchas in references/headless-testing.md.
#
# Usage:
#   <this skill>/scripts/unity-test.sh offline  <game-repo-path> [--tests [<filter>]]   (no Editor, ~3-10 s)
#   <this skill>/scripts/unity-test.sh compile  <game-repo-path>
#   <this skill>/scripts/unity-test.sh editmode <game-repo-path> [results.xml]
#   <this skill>/scripts/unity-test.sh playmode <game-repo-path> [results.xml]
#   <this skill>/scripts/unity-test.sh --selftest
#
# offline: `dotnet build` on the solution/csproj files Unity generated (~3 s, catches CS errors).
#   Prints CS errors (deduplicated) and "COMPILE OK" / "COMPILE FAILED"; exit 0 / 1.
#   --tests then runs the built EditMode test assemblies with NUnitLite on plain .NET (no Unity):
#   tests that touch native UnityEngine/UnityEditor code fail with an ECall SecurityException and
#   are reported as SKIPPED-NEEDS-EDITOR, not FAIL; only real assertion failures exit 1.
#   <filter> keeps only tests whose full name matches it (NUnit `test =~`, a regex; a class name
#   or fragment is enough), same idea as `utk run_tests --filter`.
#   Tests run with the repo as cwd (some read project files): do not use it on a repo whose tests write
#   tracked files. First use builds the runner into $UTK_OFFLINE_RUNNER (default
#   ~/.unity-cli-agentkit/offline-runner; needs NUnitLite 3.14 from NuGet).
#   One build at a time per repo (mkdir lock): msbuild writes Temp/obj. Unity itself compiles in
#   Library/Bee, so an open Editor is fine.
#   csproj files only list the .cs files the Editor knew at its last project sync: a new .cs is added to the csproj of its
#   assembly for this build (NEW-CS <assembly> <file>, nearest .asmdef, else Assembly-CSharp[-Editor]); one whose assembly has
#   no csproj is reported NOT-IN-CSPROJ and is compiled only by the next Editor job (utk editor refresh). A .cs deleted since
#   the sync is dropped from this build (GONE-CS <assembly> <file>; its csproj still lists it, no refresh needed).
# Unity binary: $UNITY_BIN if set, else the project's pinned version under
# /Applications/Unity/Hub/Editor (macOS Hub default), else any installed.
# Timeout: $UNITY_TIMEOUT seconds (default 1200) via timeout/gtimeout if present.
set -u

MODE="${1:-}"

parse_results() { # <nunit3-xml> — prints summary; exit 0 only if all passed
    python3 - "$1" <<'PY'
import sys, xml.etree.ElementTree as ET
a = ET.parse(sys.argv[1]).getroot().attrib
print(f"result={a.get('result')} total={a.get('total')} "
      f"passed={a.get('passed')} failed={a.get('failed')} skipped={a.get('skipped')}")
sys.exit(0 if str(a.get('result', '')).startswith('Passed') else 1)
PY
}

RUNNER_CS='using System.Reflection; using System.Runtime.Loader; using NUnitLite;
var dirs = (Environment.GetEnvironmentVariable("UTK_PROBE_DIRS") ?? "").Split(":", StringSplitOptions.RemoveEmptyEntries);
AssemblyLoadContext.Default.Resolving += (ctx, n) => {
  foreach (var d in dirs) { var p = Path.Combine(d, n.Name + ".dll"); if (File.Exists(p)) return ctx.LoadFromAssemblyPath(p); }
  return null; };
return new AutoRun(Assembly.LoadFrom(args[0])).Execute(args.Skip(1).ToArray());'
RUNNER_PROJ='<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings></PropertyGroup><ItemGroup><PackageReference Include="NUnitLite" Version="3.14.0" /></ItemGroup></Project>'

summarize_nunit() { # <nunit3-xml> <assembly> — counts; exit 1 only on real failures
    python3 - "$1" "$2" <<'PY'
import sys, xml.etree.ElementTree as ET
ran = ok = bad = ed = 0
for t in ET.parse(sys.argv[1]).getroot().iter("test-case"):
    ran += 1
    if t.get("result") == "Passed": ok += 1; continue
    m = " ".join((t.findtext(".//message") or "").split())
    if "ECall methods" in m or "No log scope" in m or "MissingMethodException" in m:
        ed += 1
    else:
        bad += 1; print("FAIL", t.get("fullname"), "-", m[:160])
if ran: print(f"TESTS {sys.argv[2]}: ran={ran} passed={ok} failed={bad} SKIPPED-NEEDS-EDITOR={ed}")
sys.exit(1 if bad else 0)
PY
}

offline_tests() { # [<filter>] — cwd = repo, after a good build
    local R=$PWD filter=${1:-} runner=${UTK_OFFLINE_RUNNER:-$HOME/.unity-cli-agentkit/offline-runner}
    if [ ! -f "$runner/bin/runner.dll" ]; then
        mkdir -p "$runner/src"; printf '%s\n' "$RUNNER_PROJ" > "$runner/src/runner.csproj"; printf '%s\n' "$RUNNER_CS" > "$runner/src/Program.cs"
        (cd "$runner/src" && dotnet build -nologo -v q -o "$runner/bin" >"$runner/build.log" 2>&1) \
            || { echo "offline tests: runner build failed (see $runner/build.log)"; return 2; }
    fi
    local contents; contents=$(grep -ho '/[^<"]*Unity.app/Contents' *.csproj 2>/dev/null | head -1)
    local probe="$R/Temp/bin/Debug:$R/Library/ScriptAssemblies"
    [ -n "$contents" ] && probe="$probe:$contents/Managed:$contents/Managed/UnityEngine:$contents/NetStandard/compat/2.1.0/shims/netstandard"
    local rc=0 proj name dll xml any=; xml=$(mktemp)
    local where=(); [ -n "$filter" ] && where=(--where "test =~ '$filter'")
    for proj in $(grep -l 'nunit.framework' *.csproj 2>/dev/null); do
        name=${proj%.csproj}; dll=Temp/bin/Debug/$name.dll
        [ -f "$dll" ] || { echo "$name: no built dll ($dll)"; continue; }
        UTK_PROBE_DIRS=$probe perl -e 'alarm shift; exec @ARGV' "${UNITY_TIMEOUT:-1200}" \
            dotnet "$runner/bin/runner.dll" "$dll" ${where[@]+"${where[@]}"} --result="$xml" --work="$(dirname "$xml")" >/dev/null 2>&1
        [ -s "$xml" ] || { echo "$name: runner wrote no results"; rc=1; continue; }
        local out; out=$(summarize_nunit "$xml" "$name") || rc=1
        [ -n "$out" ] && { echo "$out"; any=1; }
        : > "$xml"
    done
    rm -f "$xml"
    [ -n "$any$filter" ] && [ -z "$any" ] && echo "no test matched filter: $filter"
    return $rc
}

offline_mode() { # <repo> [--tests [<filter>]]
    command -v dotnet >/dev/null || { echo "unity-test offline: dotnet not found (brew install dotnet)"; return 2; }
    cd "$1" || return 2
    local SLN; SLN=$(ls *.slnx *.sln 2>/dev/null | head -1)
    [ -n "$SLN" ] || { echo "no .sln/.slnx in $1: open the project in the Editor once to generate it"; return 2; }
    LOCK=Temp/unity-compile.lock.d
    mkdir -p Temp
    for i in $(seq 1 120); do mkdir "$LOCK" 2>/dev/null && break; sleep 1; done
    [ -d "$LOCK" ] || { echo "unity-test offline: lock busy for 120 s ($LOCK)"; return 2; }
    trap 'rmdir "$LOCK" 2>/dev/null' EXIT
    # .cs files under Assets that no csproj lists are new since the last Editor project sync (the Editor writes the csproj
    # files, and only on refresh). Compile them anyway: an MSBuild targets file adds each one to the csproj of its assembly
    # (nearest .asmdef, else Assembly-CSharp[-Editor]), so code that already uses a new file does not fail the gate.
    # A file whose assembly has no csproj stays NOT-IN-CSPROJ (compiled only by the next Editor job).
    local NEWT="$PWD/Temp/utk-new-cs.targets" NEWLINES
    rm -f "$NEWT"
    NEWLINES=$(git ls-files -co --exclude-standard -- 'Assets/*.cs' | python3 -c '
import sys, os, glob, re, json
listed = set(); gone = {}
for p in glob.glob("*.csproj"):
    for m in re.findall(r"<Compile Include=\"([^\"]+)\"", open(p, encoding="utf-8-sig").read()):
        listed.add(m.replace("\\", "/"))
        if m.endswith(".cs") and not os.path.exists(m.replace("\\", "/")): gone.setdefault(p[:-7], []).append(m)   # deleted since the Editor last synced the csproj
def project(f):
    d = os.path.dirname(f)
    while d.startswith("Assets"):
        for a in glob.glob(d + "/*.asmdef"):
            try: return json.load(open(a, encoding="utf-8-sig"))["name"]
            except Exception: return None
        d = os.path.dirname(d)
    return "Assembly-CSharp-Editor" if "/Editor/" in f else "Assembly-CSharp"
add = {}
for f in sys.stdin.read().split("\n"):
    if not f or not os.path.exists(f) or f in listed or "/Editor Default Resources/" in f: continue
    p = project(f)
    if p and os.path.exists(p + ".csproj"): add.setdefault(p, []).append(f)
    else: print("NOT-IN-CSPROJ", f)
if add or gone:
    with open("Temp/utk-new-cs.targets", "w") as t:
        t.write("<Project>\n")
        for p, fs in gone.items():
            t.write("  <ItemGroup Condition=\"\x27$(MSBuildProjectName)\x27==\x27%s\x27\">\n" % p)
            for f in fs:
                t.write("    <Compile Remove=\"%s\" />\n" % f.replace("&", "&amp;")); print("GONE-CS", p, f.replace("\\", "/"))
            t.write("  </ItemGroup>\n")
        for p, fs in add.items():
            t.write("  <ItemGroup Condition=\"\x27$(MSBuildProjectName)\x27==\x27%s\x27\">\n" % p)
            for f in fs:
                t.write("    <Compile Include=\"%s\" />\n" % f.replace("&", "&amp;")); print("NEW-CS", p, f)
            t.write("  </ItemGroup>\n")
        t.write("</Project>\n")')
    [ -n "$NEWLINES" ] && echo "$NEWLINES"
    local OUT rc XP=""
    [ -f "$NEWT" ] && XP="-p:CustomAfterMicrosoftCommonTargets=$NEWT"
    OUT=$(perl -e 'alarm 300; exec @ARGV' dotnet build "$SLN" -nologo -v q $XP 2>&1)
    rc=$?
    echo "$OUT" | grep -E "error CS|error NETSDK|error MSB" | sed -E 's/ \[[^]]*\]$//' | sort -u
    [ $rc = 0 ] || { echo "COMPILE FAILED (exit $rc)"; return 1; }
    echo "COMPILE OK"
    [ "${2:-}" = --tests ] && { offline_tests "${3:-}"; return $?; }
    return 0
}

offline_selftest() {
    command -v dotnet >/dev/null || { echo "offline selftest SKIP: dotnet not installed"; return 0; }
    local T; T=$(mktemp -d); trap 'rm -rf "$T"' RETURN
    mkdir -p "$T/Assets"; git -C "$T" init -q
    printf '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup><ItemGroup><Compile Include="Assets/A.cs" /></ItemGroup></Project>\n' > "$T/G.csproj"
    printf '<Solution><Project Path="G.csproj" /></Solution>\n' > "$T/G.slnx"
    echo 'class A { int F() => 1; }' > "$T/Assets/A.cs"
    "$0" offline "$T" | grep -q '^COMPILE OK$' || { echo "selftest FAIL: good build"; return 1; }
    echo 'class A { int F() => "s"; }' > "$T/Assets/A.cs"; touch "$T/Assets/B.cs"
    local O; O=$("$0" offline "$T"); [ $? = 1 ] || { echo "selftest FAIL: bad build exit"; return 1; }
    echo "$O" | grep -q 'error CS0029' && echo "$O" | grep -q 'NOT-IN-CSPROJ Assets/B.cs' || { echo "selftest FAIL: output"; echo "$O"; return 1; }
    [ ! -d "$T/Temp/unity-compile.lock.d" ] || { echo "selftest FAIL: lock left"; return 1; }
    # a new file in an assembly that has a csproj is compiled by the gate, not just reported
    mkdir -p "$T/Assets/Mod"; echo '{"name":"G"}' > "$T/Assets/Mod/G.asmdef"
    echo 'class A { int F() => 1; int H() => new C().V; }' > "$T/Assets/A.cs"; echo 'class C { public int V = 2; }' > "$T/Assets/Mod/C.cs"
    O=$("$0" offline "$T"); echo "$O" | grep -q '^COMPILE OK$' && echo "$O" | grep -q 'NEW-CS G Assets/Mod/C.cs' || { echo "selftest FAIL: a new .cs in a known assembly must compile in the gate"; echo "$O"; return 1; }
    rm -f "$T/Assets/Mod/C.cs" "$T/Assets/Mod/G.asmdef"; echo 'class A { int F() => 1; }' > "$T/Assets/A.cs"
    echo "offline selftest ok (4 checks)"
    # --tests: one pass, one fake native-Unity failure (needs Editor), one real failure
    local nu; nu=$(ls "$HOME"/.nuget/packages/nunit/3.14.0/lib/netstandard2.0/nunit.framework.dll 2>/dev/null)
    [ -n "$nu" ] || { echo "offline --tests selftest SKIP: NUnit 3.14 not in the NuGet cache"; return 0; }
    printf '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems><OutputPath>Temp/bin/Debug/</OutputPath><AppendTargetFrameworkToOutputPath>false</AppendTargetFrameworkToOutputPath></PropertyGroup><ItemGroup><Compile Include="Assets/T.cs" /><Reference Include="nunit.framework"><HintPath>%s</HintPath></Reference></ItemGroup></Project>\n' "$nu" > "$T/G.csproj"
    cat > "$T/Assets/T.cs" <<'CS'
using NUnit.Framework;
[TestFixture] public class T {
  [Test] public void Passes() => Assert.AreEqual(2, 1 + 1);
  [Test] public void NeedsEditor() => throw new System.Security.SecurityException("ECall methods must be packaged into a system module.");
  [Test] public void RealFail() => Assert.AreEqual(3, 1 + 1);
}
CS
    O=$(UTK_OFFLINE_RUNNER=${UTK_OFFLINE_RUNNER:-$T/runner} "$0" offline "$T" --tests); local rc=$?
    echo "$O" | grep -q 'TESTS G: ran=3 passed=1 failed=1 SKIPPED-NEEDS-EDITOR=1' && [ $rc = 1 ] || { echo "selftest FAIL: --tests ($rc)"; echo "$O"; return 1; }
    O=$(UTK_OFFLINE_RUNNER=${UTK_OFFLINE_RUNNER:-$T/runner} "$0" offline "$T" --tests 'T\.Pass'); rc=$?
    echo "$O" | grep -q 'TESTS G: ran=1 passed=1 failed=0' && [ $rc = 0 ] || { echo "selftest FAIL: --tests filter ($rc)"; echo "$O"; return 1; }
    O=$(UTK_OFFLINE_RUNNER=${UTK_OFFLINE_RUNNER:-$T/runner} "$0" offline "$T" --tests Nope)
    echo "$O" | grep -q 'no test matched filter: Nope' || { echo "selftest FAIL: --tests empty filter"; echo "$O"; return 1; }
    echo "offline --tests selftest ok (with filter)"
}

if [ "$MODE" = "--selftest" ]; then
    TMP=$(mktemp)
    echo '<test-run testcasecount="3" total="3" passed="3" failed="0" skipped="0" result="Passed(Success)"/>' > "$TMP"
    parse_results "$TMP" > /dev/null || { echo "selftest FAIL: passing XML not accepted"; rm -f "$TMP"; exit 1; }
    echo '<test-run testcasecount="3" total="3" passed="2" failed="1" skipped="0" result="Failed(Child)"/>' > "$TMP"
    if parse_results "$TMP" > /dev/null; then echo "selftest FAIL: failing XML accepted"; rm -f "$TMP"; exit 1; fi
    rm -f "$TMP"
    echo "selftest ok (2 checks)"
    offline_selftest; exit $?
fi

[ "$MODE" = offline ] && { [ -n "${2:-}" ] || { echo "usage: unity-test.sh offline <game-repo> [--tests [<filter>]]" >&2; exit 64; }; offline_mode "$2" "${3:-}" "${4:-}"; exit $?; }
PROJECT="${2:-}"
if [ -z "$MODE" ] || [ -z "$PROJECT" ]; then
    echo "usage: unity-test.sh offline|compile|editmode|playmode <game-repo-path> [results.xml]" >&2
    exit 64
fi
[ -d "$PROJECT" ] || { echo "not a directory: $PROJECT" >&2; exit 64; }

find_unity() {
    if [ -n "${UNITY_BIN:-}" ]; then echo "$UNITY_BIN"; return; fi
    local ver
    ver=$(awk '/m_EditorVersion:/{print $2}' "$PROJECT/ProjectSettings/ProjectVersion.txt" 2>/dev/null)
    local dir
    for dir in "/Applications/Unity/Hub/Editor/$ver" /Applications/Unity/Hub/Editor/*; do
        if [ -x "$dir/Unity.app/Contents/MacOS/Unity" ]; then
            echo "$dir/Unity.app/Contents/MacOS/Unity"
            return
        fi
    done
}
UNITY=$(find_unity)
[ -n "$UNITY" ] || { echo "Unity editor not found — set UNITY_BIN=/path/to/Unity" >&2; exit 69; }

TIMEOUT_S="${UNITY_TIMEOUT:-1200}"
TIMEOUT_CMD=""
command -v gtimeout > /dev/null && TIMEOUT_CMD="gtimeout $TIMEOUT_S"
command -v timeout  > /dev/null && TIMEOUT_CMD="timeout $TIMEOUT_S"
[ -z "$TIMEOUT_CMD" ] && echo "note: timeout(1) not found (brew install coreutils) — running unbounded" >&2

LOG=$(mktemp)
case "$MODE" in
    compile)
        # -quit is safe ONLY without -runTests. Unity exits 1 on compile errors.
        $TIMEOUT_CMD "$UNITY" -batchmode -nographics -quit \
            -projectPath "$PROJECT" -accept-apiupdate -logFile "$LOG"
        rc=$?
        if [ $rc -eq 0 ]; then
            echo "COMPILE OK"
        else
            echo "COMPILE FAILED (exit $rc) — errors:" >&2
            grep -E "error CS|Exception|Assets/.*\.cs" "$LOG" | head -30 >&2
        fi
        rm -f "$LOG"
        exit $rc
        ;;
    editmode|playmode)
        PLATFORM=EditMode
        [ "$MODE" = "playmode" ] && PLATFORM=PlayMode
        RESULTS="${3:-$PROJECT/test-results-$MODE.xml}"
        # NEVER add -quit here: it kills in-progress -runTests runs (Unity docs).
        $TIMEOUT_CMD "$UNITY" -batchmode -nographics -projectPath "$PROJECT" \
            -runTests -testPlatform "$PLATFORM" -testResults "$RESULTS" -logFile "$LOG"
        rc=$?
        if [ -f "$RESULTS" ]; then
            rm -f "$LOG"
            parse_results "$RESULTS"
            exit $?
        fi
        echo "no results file written (unity exit $rc) — last log lines:" >&2
        tail -30 "$LOG" >&2
        rm -f "$LOG"
        exit 1
        ;;
    *)
        echo "unknown mode: $MODE (offline|compile|editmode|playmode|--selftest)" >&2
        exit 64
        ;;
esac
