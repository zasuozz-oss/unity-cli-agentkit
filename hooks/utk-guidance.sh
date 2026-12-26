#!/usr/bin/env bash
# session-start.sh gives the kit's guidance only when the session opens inside a
# Unity project. A session opened elsewhere (a management repo that drives game
# repos by path) gets it here instead, with its first `utk` call, once.
# PreToolUse(Bash): add the guidance, never block. SessionStart(clear|compact):
# the context that held it is gone, so forget that it was given.
set -u
input=$(cat)
case "$input" in *utk*|*SessionStart*) ;; *) exit 0 ;; esac
command -v jq >/dev/null 2>&1 || exit 0
dir="${CLAUDE_PROJECT_DIR:-$PWD}"
[ -d "$dir/Assets" ] && [ -d "$dir/ProjectSettings" ] && exit 0
sid=$(jq -r '.session_id // empty' <<<"$input" | tr -cd 'A-Za-z0-9-')
[ -n "$sid" ] || exit 0
seen="${UNITY_CLI_AGENTKIT_HOME:-$HOME/.unity-cli-agentkit}/guided/$sid"
if [ "$(jq -r '.hook_event_name // empty' <<<"$input")" = SessionStart ]; then rm -f "$seen"; exit 0; fi
[ -e "$seen" ] && exit 0
cmd=$(jq -r '.tool_input.command // empty' <<<"$input")
# utk as the command itself: at the start of a segment, after env assignments or a path.
re=$'(^|[;&|(\n])[[:space:]]*([A-Za-z_][A-Za-z0-9_]*=[^[:space:]]*[[:space:]]+)*([^[:space:];&|]*/)?utk[[:space:]]'
[[ $cmd =~ $re ]] || exit 0
root="${CLAUDE_PLUGIN_ROOT:-$(cd "$(dirname "$0")/.." && pwd)}"
[ -f "$root/internal/initcmd/agents-block.md" ] || exit 0
mkdir -p "${seen%/*}" && : > "$seen" || exit 0
# Claude Code cuts a hook's context at 10,000 characters: only the hard rules go
# inline, the rest is named by path.
block="$root/internal/initcmd/agents-block.md"
rules=$(sed -n '/^Hard rules/,/^Common tasks:/p' "$block" | sed '$d')
jq -n --arg rules "$rules" --arg block "$block" '{hookSpecificOutput: {hookEventName: "PreToolUse", additionalContext:
  ("Unity CLI Agent Kit guidance (once per session). This session is not open inside the Unity project it drives: pass `--project-path \"<game repo>\"` on every utk call; `utk queue submit` has no such flag, run it from inside the game repo. Where the instructions or docs of the folder you are in differ, they win. Command list, the skill to load per UI bug and the Button wiring rule: read \($block) from \"Common tasks\" on before UI work or an unfamiliar command.\n\n" + $rules)}}'
