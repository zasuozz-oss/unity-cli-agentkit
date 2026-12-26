package official

import (
	"encoding/json"
	"os"
	"path/filepath"
	"strings"
	"testing"
)

// fakeProject makes a Unity project whose packages-lock.json pins pipeline v.
func fakeProject(t *testing.T, v string) string {
	t.Helper()
	dir := t.TempDir()
	for _, d := range []string{"Assets", "ProjectSettings", "Packages"} {
		os.MkdirAll(filepath.Join(dir, d), 0o755)
	}
	lock := `{"dependencies":{"com.unity.pipeline":{"version":"` + v + `","depth":0}}}`
	os.WriteFile(filepath.Join(dir, "Packages", "packages-lock.json"), []byte(lock), 0o644)
	return dir
}

func TestTranslateGroupedPipeline(t *testing.T) {
	p := fakeProject(t, "1.0.1")
	got := strings.Join(translate([]string{"command", "run_tests", "--async_tests", "true",
		"--filter=My_Test", "--project-path", p, "--json"}), " ")
	want := "command test run --async-tests true --filter=My_Test --project-path " + p + " --json"
	if got != want {
		t.Fatalf("got  %q\nwant %q", got, want)
	}
	// eval_file has no grouped twin: script eval --file replaced it.
	if got := translate([]string{"command", "eval_file", "--file", "a_b.cs", "--project-path", p}); strings.Join(got[:4], " ") != "command script eval --file" || got[4] != "a_b.cs" {
		t.Fatalf("eval_file: %q", got)
	}
	// A call already written with new names passes unchanged.
	in := []string{"command", "scene", "open", "--path", "x", "--project-path", p}
	if got := translate(in); strings.Join(got, " ") != strings.Join(in, " ") {
		t.Fatalf("new names rewritten: %q", got)
	}
}

// Parameters renamed in the regrouping (not only re-cased) and 0.8's camelCase
// names reach a grouped pipeline under the names it lists; the skills and the
// users still write the old ones.
func TestTranslateRenamedParameters(t *testing.T) {
	p := fakeProject(t, "1.1.0")
	for _, tc := range []struct{ in, want string }{
		{"set_autotick --enable true", "editor set_auto_tick --enabled true"},
		{"set_autotick --enable=false --interval_ms 0", "editor set_auto_tick --enabled=false --interval-ms 0"},
		{"wait_for --timeout_s 60 --tolerate_missing true", "job wait --timeout 60 --tolerate-missing true"},
		{"build --outputPath out/x --profileName Android --confirm true", "build run --output-path out/x --profile-name Android --confirm true"},
	} {
		got := translate(append(append([]string{"command"}, strings.Fields(tc.in)...), "--project-path", p))
		if want := "command " + tc.want + " --project-path " + p; strings.Join(got, " ") != want {
			t.Errorf("%s:\n got  %q\n want %q", tc.in, strings.Join(got, " "), want)
		}
	}
}

func TestTranslateLeavesOldPipelineAlone(t *testing.T) {
	p := fakeProject(t, "0.8.0-exp.1")
	in := []string{"command", "run_tests", "--async_tests", "true", "--project-path", p}
	if got := translate(in); strings.Join(got, " ") != strings.Join(in, " ") {
		t.Fatalf("pre-0.9 pipeline translated: %q", got)
	}
}

func TestTranslateScreenshot(t *testing.T) {
	p := fakeProject(t, "1.0.1")
	got := translate([]string{"command", "screenshot", "--view", "scene", "--output", "o.png", "--project-path", p})
	if s := strings.Join(got, " "); !strings.HasPrefix(s, "command capture scene_view --project-path "+p) || !strings.HasSuffix(s, "--output-path o.png") {
		t.Fatalf("got %q", s)
	}
	// Without --output the capture would only come back inline: a path is chosen.
	got = translate([]string{"command", "screenshot", "--project-path", p})
	if s := strings.Join(got, " "); !strings.HasPrefix(s, "command capture game_view") || !strings.Contains(s, "--output-path "+filepath.Join(p, "Temp", "pipeline-screenshots")) {
		t.Fatalf("got %q", s)
	}
}

func TestWrapBare(t *testing.T) {
	p := fakeProject(t, "1.0.1")
	args := []string{"command", "script", "eval", "return 1;", "--project-path", p, "--json"}
	result := func(b []byte) string {
		env, err := Parse(b)
		if err != nil || !env.Success {
			t.Fatalf("not a success envelope: %s", b)
		}
		return string(env.Payload(true))
	}
	if got := result(wrapBare(args, []byte("2\n"), "", 0)); got != "2" {
		t.Fatalf("bare scalar: %s", got)
	}
	// A list result arrives one value per line.
	if got := result(wrapBare(args, []byte("{\"a\":1}\n{\"a\":2}\n"), "", 0)); got != `[{"a":1},{"a":2}]` {
		t.Fatalf("ndjson: %s", got)
	}
	// A failure is text on stderr.
	env, err := Parse(wrapBare(args, nil, "error: COMPILATION_ERROR: Compilation Failed: 1 error(s)\nerror: line 1\n", 6))
	if err != nil || env.Success || env.Errors[0].Code != "COMPILATION_ERROR" || !strings.HasPrefix(env.Errors[0].Message, "Compilation Failed") {
		t.Fatalf("failure: %+v %v", env, err)
	}
	// A CLI-side failure is still an envelope and passes unchanged.
	cli := []byte(`{"success":false,"command":"command","data":null,"errors":[{"code":"EDITOR_NOT_RUNNING","message":"x"}],"warnings":[]}`)
	if got := wrapBare(args, cli, "", 12); string(got) != string(cli) {
		t.Fatalf("envelope rewrapped: %s", got)
	}
	// The listing keeps its payload at data.
	listing := []string{"command", "--detail", "full", "--project-path", p, "--json"}
	env, _ = Parse(wrapBare(listing, []byte(`{"commands":[],"count":0}`), "", 0))
	var d map[string]json.RawMessage
	if json.Unmarshal(env.Payload(false), &d); d["count"] == nil {
		t.Fatalf("listing payload: %s", env.Payload(false))
	}
}

// 0.9 turned the eval/run_script budgets from milliseconds into seconds. The
// CLI's own --timeout (before `--`) always counted seconds and stays as is.
func TestTranslateTimeoutUnits(t *testing.T) {
	p, old := fakeProject(t, "0.9.0-exp.1"), fakeProject(t, "0.8.0-exp.1")
	for _, tc := range []struct{ in, want string }{
		{"eval X --timeout 70 -- --timeout 60000", "script eval X --timeout 70 -- --timeout 60"},
		{"eval_file --file a.cs --timeout 12 -- --timeout=2500", "script eval --file a.cs --timeout 12 -- --timeout=2.5"},
		{"run_script --file a.cs --timeout_ms 300000", "script run --file a.cs --timeout 300"},
		{"run_script --file a.cs --timeout_ms=1500", "script run --file a.cs --timeout=1.5"},
		{"run_script --file a.cs --timeout 300", "script run --file a.cs --timeout 300"},
		{"run_script --file a.cs --timeout_ms soon", "script run --file a.cs --timeout soon"},
		{"run_tests --timeout 300", "test run --timeout 300"},
	} {
		in := append([]string{"command"}, strings.Fields(tc.in)...)
		t.Setenv("UNITY_PROJECT_PATH", p)
		if got := strings.Join(translate(in), " "); got != "command "+tc.want {
			t.Errorf("%s:\n got  %q\n want %q", tc.in, got, "command "+tc.want)
		}
		t.Setenv("UNITY_PROJECT_PATH", old)
		if got := strings.Join(translate(in), " "); got != "command "+tc.in {
			t.Errorf("0.8 rewritten: %q", got)
		}
	}
}
