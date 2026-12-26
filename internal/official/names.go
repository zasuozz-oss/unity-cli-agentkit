package official

import (
	"bytes"
	"encoding/json"
	"fmt"
	"io"
	"os"
	"path/filepath"
	"strconv"
	"strings"
	"time"
)

// com.unity.pipeline 0.9.0 regrouped every tool under a "<group> <name>"
// command (eval -> script eval, open_scene -> scene open) and renamed every
// parameter to kebab-case (--async_tests -> --async-tests); 1.0 then dropped
// the old names outright, so on 1.0+ `unity command eval_file` is "No command
// named". utk, its skills and its users still speak the old names, and older
// projects still need them, so the translation happens here — the one place
// every `unity` call passes — and only for a project whose pipeline groups.

// renamed maps each old tool name to its grouped command, as embedded in the
// official CLI 1.0.0 (`unity command --obsolete-command-names`). eval_file has
// no grouped twin: `script eval --file` replaced it.
var renamed = map[string]string{
	"add_animator_layer":             "animation.animator add_layer",
	"add_animator_parameter":         "animation.animator add_parameter",
	"add_animator_state":             "animation.animator add_state",
	"add_animator_transition":        "animation.animator add_transition",
	"add_component":                  "component add",
	"add_scene_to_build":             "scene add_to_build",
	"add_timeline_clip":              "animation.timeline add_clip",
	"add_timeline_track":             "animation.timeline add_track",
	"apply_prefab_overrides":         "prefab apply_overrides",
	"attach_script":                  "script attach",
	"audit":                          "diagnostics run_audit",
	"audit_status":                   "diagnostics audit_status",
	"bake_lighting":                  "lighting bake",
	"bake_navmesh":                   "navmesh bake",
	"bake_navmesh_surfaces":          "navmesh bake_surfaces",
	"bake_occlusion_culling":         "occlusion bake",
	"batch":                          "job batch",
	"build":                          "build run",
	"build_status":                   "build status",
	"cancel_lighting_bake":           "lighting cancel_bake",
	"cancel_navmesh_bake":            "navmesh cancel_bake",
	"cancel_occlusion_bake":          "occlusion cancel_bake",
	"cancel_tests":                   "test cancel",
	"capture_editor_element":         "capture editor_element",
	"capture_game_view":              "capture game_view",
	"capture_runtime_element":        "capture runtime_element",
	"capture_scene_view":             "capture scene_view",
	"cleanup_codereload":             "script.methodreload cleanup",
	"cleanup_methodreload":           "script.methodreload cleanup",
	"clear_baked_lighting":           "lighting clear_bake",
	"clear_console":                  "console clear",
	"clear_navmesh":                  "navmesh clear_bake",
	"clear_occlusion_culling":        "occlusion clear_bake",
	"codereload_status":              "script.methodreload status",
	"console":                        "console get",
	"console_status":                 "console status",
	"copy_asset":                     "asset copy",
	"create_animation_clip":          "animation.clip create",
	"create_animator_controller":     "animation.animator create_controller",
	"create_asset":                   "asset create",
	"create_build_profile":           "build create_profile",
	"create_folder":                  "asset create_folder",
	"create_gameobject":              "gameobject create",
	"create_gameobjects":             "gameobject create_many",
	"create_prefab":                  "prefab create",
	"create_prefab_variant":          "prefab create_variant",
	"create_scene":                   "scene create",
	"create_script":                  "script create",
	"create_timeline":                "animation.timeline create",
	"delete_asset":                   "asset delete",
	"delete_gameobject":              "gameobject delete",
	"edit_build_profile":             "build set_profile",
	"editor_focus":                   "editor focus",
	"editor_pause":                   "editor.playmode pause",
	"editor_play":                    "editor.playmode start",
	"editor_status":                  "editor status",
	"editor_stop":                    "editor.playmode stop",
	"eval":                           "script eval",
	"eval_file":                      "script eval",
	"find_assets":                    "asset find",
	"find_gameobjects":               "gameobject find",
	"generate_codereload_linkxml":    "script.methodreload generate_link_xml",
	"generate_methodreload_linkxml":  "script.methodreload generate_link_xml",
	"get_animation_clip":             "animation.clip get",
	"get_animator_controller":        "animation.animator get_controller",
	"get_audio_settings":             "settings.audio get",
	"get_authoring_root":             "authoring get_root",
	"get_build_settings":             "build get_settings",
	"get_component_properties":       "component get_properties",
	"get_graphics_settings":          "settings.graphics get",
	"get_import_settings":            "asset get_import_settings",
	"get_input_settings":             "settings.input get",
	"get_lighting_settings":          "lighting get_settings",
	"get_material_properties":        "material get_properties",
	"get_navmesh_settings":           "navmesh get_settings",
	"get_performance_stats":          "diagnostics get_performance",
	"get_physics_settings":           "settings.physics get",
	"get_player_settings":            "settings.player get",
	"get_quality_settings":           "settings.quality get",
	"get_runtime_pipeline_settings":  "settings.runtime_pipeline get",
	"get_scene_hierarchy":            "scene get_hierarchy",
	"get_selection":                  "gameobject get_selection",
	"get_serialized_fields":          "component get_fields",
	"get_shader_properties":          "material get_shader_properties",
	"get_tags_layers":                "settings.tags_layers get",
	"get_time_settings":              "settings.time get",
	"get_timeline":                   "animation.timeline get",
	"import_asset":                   "asset import",
	"instantiate_prefab":             "prefab instantiate",
	"lighting_bake_status":           "lighting bake_status",
	"list_build_platforms":           "build list_platforms",
	"list_build_profiles":            "build list_profiles",
	"list_build_targets":             "build.target list",
	"list_open_scenes":               "scene list_open",
	"list_shaders":                   "material list_shaders",
	"list_tests":                     "test list",
	"log":                            "console write",
	"menu":                           "editor invoke_menu",
	"methodreload_status":            "script.methodreload status",
	"move_asset":                     "asset move",
	"navmesh_bake_status":            "navmesh bake_status",
	"occlusion_bake_status":          "occlusion bake_status",
	"open_scene":                     "scene open",
	"package_add":                    "package add",
	"package_list":                   "package list",
	"package_remove":                 "package remove",
	"package_resolve":                "package resolve",
	"package_search":                 "package search",
	"package_status":                 "package status",
	"quit":                           "runtime quit",
	"read_text_file":                 "asset read_text",
	"recompile":                      "script recompile",
	"recompile_status":               "script recompile_status",
	"reload_file":                    "script.methodreload reload",
	"reload_file_editor_interpreter": "script.methodreload reload_editor",
	"reload_file_player_interpreter": "script.methodreload reload_player",
	"remove_animation_curve":         "animation.clip remove_curve",
	"remove_component":               "component remove",
	"remove_scene_from_build":        "scene remove_from_build",
	"rename_asset":                   "asset rename",
	"rename_gameobject":              "gameobject rename",
	"report_evals":                   "diagnostics report_evals",
	"revert_prefab_overrides":        "prefab revert_overrides",
	"run_script":                     "script run",
	"run_tests":                      "test run",
	"runtime_status":                 "runtime status",
	"save_all":                       "editor save_all",
	"save_prefab_contents":           "prefab save_contents",
	"save_scene":                     "scene save",
	"screenshot":                     "capture screenshot",
	"search":                         "editor search",
	"set_active":                     "gameobject set_active",
	"set_active_scene":               "scene set_active",
	"set_animation_curve":            "animation.clip set_curve",
	"set_audio_settings":             "settings.audio set",
	"set_authoring_root":             "authoring set_root",
	"set_autotick":                   "editor set_auto_tick",
	"set_build_settings":             "build set_settings",
	"set_component_properties":       "component set_properties",
	"set_graphics_settings":          "settings.graphics set",
	"set_import_settings":            "asset set_import_settings",
	"set_input_settings":             "settings.input set",
	"set_layer":                      "gameobject set_layer",
	"set_lighting_settings":          "lighting set_settings",
	"set_material_properties":        "material set_properties",
	"set_navmesh_settings":           "navmesh set_settings",
	"set_parent":                     "gameobject set_parent",
	"set_physics_settings":           "settings.physics set",
	"set_player_settings":            "settings.player set",
	"set_quality_settings":           "settings.quality set",
	"set_runtime_pipeline_settings":  "settings.runtime_pipeline set",
	"set_selection":                  "gameobject set_selection",
	"set_serialized_field":           "component set_field",
	"set_tag":                        "gameobject set_tag",
	"set_tags_layers":                "settings.tags_layers set",
	"set_target_framerate":           "runtime set_target_frame_rate",
	"set_time_settings":              "settings.time set",
	"set_timescale":                  "runtime set_time_scale",
	"set_transform":                  "gameobject set_transform",
	"simulate_key":                   "runtime simulate_key",
	"simulate_pointer":               "runtime simulate_pointer",
	"switch_build_target":            "build.target switch",
	"switch_build_target_status":     "build.target switch_status",
	"test_status":                    "test status",
	"unpack_prefab":                  "prefab unpack",
	"wait_cancel":                    "job wait_cancel",
	"wait_for":                       "job wait",
	"wait_status":                    "job wait_status",
	"write_text_file":                "asset write_text",
}

// groupedSince is the first pipeline version with grouped command names.
const groupedMajor, groupedMinor = 0, 9

// projectOf resolves the project a `unity` call targets the way the CLI does:
// --project-path, then UNITY_PROJECT_PATH, then the nearest ancestor of cwd
// holding Assets/ and ProjectSettings/. "" when none answers.
func projectOf(args []string) string {
	for i, a := range args {
		if a == "--project-path" && i+1 < len(args) {
			return args[i+1]
		}
		if v, ok := strings.CutPrefix(a, "--project-path="); ok {
			return v
		}
	}
	if p := os.Getenv("UNITY_PROJECT_PATH"); p != "" {
		return p
	}
	dir, err := os.Getwd()
	if err != nil {
		return ""
	}
	for {
		if isDir(filepath.Join(dir, "Assets")) && isDir(filepath.Join(dir, "ProjectSettings")) {
			return dir
		}
		parent := filepath.Dir(dir)
		if parent == dir {
			return ""
		}
		dir = parent
	}
}

func isDir(p string) bool {
	st, err := os.Stat(p)
	return err == nil && st.IsDir()
}

// pipelineVersion reads the com.unity.pipeline version a project resolved,
// from packages-lock.json, else the manifest. "" when neither names one.
func pipelineVersion(project string) string {
	for _, f := range []string{"packages-lock.json", "manifest.json"} {
		b, err := os.ReadFile(filepath.Join(project, "Packages", f))
		if err != nil {
			continue
		}
		var d struct {
			Dependencies map[string]json.RawMessage `json:"dependencies"`
		}
		if json.Unmarshal(b, &d) != nil {
			continue
		}
		raw, ok := d.Dependencies["com.unity.pipeline"]
		if !ok {
			continue
		}
		var v string
		if json.Unmarshal(raw, &v) == nil {
			return v // manifest: "1.0.1"
		}
		var lock struct {
			Version string `json:"version"`
		}
		if json.Unmarshal(raw, &lock) == nil && lock.Version != "" {
			return lock.Version
		}
	}
	return ""
}

// groupedNames reports whether the project a call targets speaks grouped
// command names. A version utk cannot read (a file: or git URL) is taken to be
// current; a call with no project to read gets the old names.
// ponytail: no project -> old names; a 1.0 Editor reached from outside its
// project without --project-path answers "No command named" for renamed tools.
func groupedNames(args []string) bool {
	p := projectOf(args)
	if p == "" {
		return false
	}
	v := pipelineVersion(p)
	major, rest, ok := strings.Cut(v, ".")
	maj, err1 := strconv.Atoi(major)
	minor, _, _ := strings.Cut(rest, ".")
	min, err2 := strconv.Atoi(minor)
	if !ok || err1 != nil || err2 != nil {
		return v != "" // a file: or git URL: take it to be current
	}
	return maj > groupedMajor || maj == groupedMajor && min >= groupedMinor
}

// ProjectOf and PipelineVersion expose the dialect lookup to the schema cache.
func ProjectOf(args []string) string { return projectOf(args) }
func PipelineVersion(project string) string {
	if project == "" {
		return ""
	}
	return pipelineVersion(project)
}

// GroupedNames is groupedNames for callers that adapt to the dialect.
func GroupedNames(args []string) bool { return groupedNames(args) }

// Translate is translate for callers that validate an argv before running it.
func Translate(args []string) []string { return translate(args) }

// translate rewrites `command <old tool> …` for a grouped pipeline: the tool
// becomes its two-word command and every --snake_case or --camelCase flag turns
// kebab-case (no 1.0 parameter keeps an underscore), or takes the name
// renamedParams gives it. Anything else passes unchanged,
// including a call already written with new names.
func translate(args []string) []string {
	if len(args) < 2 || args[0] != "command" || !groupedNames(args) {
		return args
	}
	tool, rest := args[1], args[2:]
	cmd, ok := renamed[tool]
	if !ok {
		return args
	}
	if tool == "screenshot" {
		cmd, rest = screenshotArgs(rest, projectOf(args))
	}
	out := append([]string{"command"}, strings.Fields(cmd)...)
	toTool := false // past the `--` that ends the CLI's own flags
	for i := 0; i < len(rest); i++ {
		a, ms := rest[i], false
		if a == "--" {
			toTool = true
			out = append(out, a)
			continue
		}
		if strings.HasPrefix(a, "--") {
			name, val, hasVal := strings.Cut(a, "=")
			a = kebab(name)
			ms = tool == "run_script" && a == "--timeout-ms" ||
				toTool && a == "--timeout" && (tool == "eval" || tool == "eval_file")
			if ms {
				val = msToSeconds(val)
			}
			if n, ok := renamedParams[tool][a]; ok {
				a = n
			}
			if hasVal {
				a += "=" + val
			}
		}
		out = append(out, a)
		// A flag's value passes verbatim even when it starts with --.
		if strings.HasPrefix(rest[i], "--") && !strings.Contains(rest[i], "=") && i+1 < len(rest) && takesValue(rest[i]) {
			i++
			val := rest[i]
			if ms {
				val = msToSeconds(val)
			}
			out = append(out, val)
		}
	}
	return out
}

// msToSeconds converts a budget written for a pre-0.9 tool, which counted
// milliseconds. Anything that is not a number is left for the tool to refuse.
func msToSeconds(v string) string {
	n, err := strconv.Atoi(v)
	if err != nil {
		return v
	}
	return strconv.FormatFloat(float64(n)/1000, 'f', -1, 64)
}

// renamedParams maps, per old tool name, a parameter the regrouping renamed
// rather than only re-cased (kebab-cased old name -> the name 1.x lists).
var renamedParams = map[string]map[string]string{
	"set_autotick": {"--enable": "--enabled"},
	"wait_for":     {"--timeout-s": "--timeout"},
	"run_script":   {"--timeout-ms": "--timeout"},
}

// kebab turns an old --snake_case or --camelCase flag (0.8 named build's
// outputPath and profileName that way) into the kebab-case every 1.x
// parameter uses.
func kebab(flag string) string {
	var b strings.Builder
	for i, r := range flag {
		switch {
		case r == '_':
			b.WriteByte('-')
		case r >= 'A' && r <= 'Z':
			if i > 2 {
				b.WriteByte('-')
			}
			b.WriteRune(r + 'a' - 'A')
		default:
			b.WriteRune(r)
		}
	}
	return b.String()
}

// takesValue reports whether a flag is followed by its value. utk's own
// boolean-style CLI flags take none.
func takesValue(flag string) bool {
	switch flag {
	case "--json", "--no-banner", "--non-interactive", "--quiet", "--verbose",
		"--no-color", "--no-pager", "--proxy-disable", "--result-only", "--detach":
		return false
	}
	return true
}

// screenshotArgs maps the removed screenshot tool onto capture game_view /
// scene_view. --view picks the command and --output becomes --output-path;
// without one the capture only comes back inline, so a path under Temp/ is
// supplied the way the old tool chose one.
func screenshotArgs(rest []string, project string) (string, []string) {
	cmd, out, output := "capture game_view", []string{}, ""
	for i := 0; i < len(rest); i++ {
		name, val, hasVal := strings.Cut(rest[i], "=")
		if (name == "--view" || name == "--output") && !hasVal && i+1 < len(rest) {
			i++
			val, hasVal = rest[i], true
		}
		switch {
		case name == "--view" && hasVal:
			if val == "scene" {
				cmd = "capture scene_view"
			}
		case name == "--output" && hasVal:
			output = val
		default:
			out = append(out, rest[i])
		}
	}
	if output == "" {
		view := strings.TrimSuffix(strings.TrimPrefix(cmd, "capture "), "_view")
		output = filepath.Join("Temp", "pipeline-screenshots",
			fmt.Sprintf("screenshot_%s_%s.png", view, time.Now().Format("20060102_150405.000")))
		if project != "" {
			output = filepath.Join(project, output)
		}
	}
	return cmd, append(out, "--output-path", output)
}

// wrapBare restores the envelope a grouped pipeline no longer sends. Against
// 1.0 the CLI's --json prints the bare result on success and plain text on
// stderr on failure, while every utk filter reads {success, data.result}.
// Output that already is an envelope (an older pipeline, CLI-side failures)
// passes unchanged, so this needs no dialect lookup.
func wrapBare(args []string, stdout []byte, stderr string, code int) []byte {
	if len(args) < 2 || args[0] != "command" || !hasArg(args, "--json") {
		return stdout
	}
	trimmed := bytes.TrimSpace(stdout)
	var probe map[string]json.RawMessage
	if json.Unmarshal(trimmed, &probe) == nil {
		_, s := probe["success"]
		_, d := probe["data"]
		_, e := probe["errors"]
		if s && (d || e) {
			return stdout
		}
	}
	if code != 0 {
		msg := strings.TrimSpace(stderr)
		if msg == "" {
			msg = string(trimmed)
		}
		errCode := "COMMAND_FAILED"
		if rest, ok := strings.CutPrefix(msg, "error: "); ok {
			msg = rest
			if c, m, ok := strings.Cut(msg, ": "); ok && c == strings.ToUpper(c) && !strings.Contains(c, " ") {
				errCode, msg = c, m
			}
		} else {
			msg = strings.TrimPrefix(msg, "Error: ")
		}
		b, _ := json.Marshal(Envelope{Command: "command", Data: json.RawMessage("null"),
			Errors: []Item{{Code: errCode, Message: msg}}, Warnings: []Item{}})
		return b
	}
	result, ok := bareResult(trimmed)
	if !ok {
		return stdout
	}
	// The listing (`command` with no name) kept its payload at data; a
	// command's answer sits at data.result.
	data := result
	if !strings.HasPrefix(args[1], "--") {
		data, _ = json.Marshal(map[string]any{"result": result})
	}
	b, _ := json.Marshal(Envelope{Success: true, Command: "command", Data: data, Errors: []Item{}, Warnings: []Item{}})
	return b
}

// bareResult reads the answer a grouped pipeline printed. A list result comes
// one JSON value per line (its count/wrapper object is gone), so several values
// become an array; one stays itself — a one-item list is indistinguishable from
// a single object, and readers of list results accept both.
func bareResult(b []byte) (json.RawMessage, bool) {
	if len(b) == 0 {
		return nil, false
	}
	dec := json.NewDecoder(bytes.NewReader(b))
	var vals []json.RawMessage
	for {
		var v json.RawMessage
		if err := dec.Decode(&v); err == io.EOF {
			break
		} else if err != nil {
			return nil, false
		}
		vals = append(vals, v)
	}
	if len(vals) == 1 {
		return vals[0], true
	}
	arr, err := json.Marshal(vals)
	return arr, err == nil
}

func hasArg(args []string, name string) bool {
	for _, a := range args {
		if a == name {
			return true
		}
	}
	return false
}
