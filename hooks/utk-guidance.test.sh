#!/usr/bin/env bash
# Self-check for utk-guidance.sh: bash hooks/utk-guidance.test.sh
cd "$(dirname "$0")"
t=$(mktemp -d); trap 'rm -rf "$t"' EXIT
export UNITY_CLI_AGENTKIT_HOME="$t/kit" CLAUDE_PROJECT_DIR="$t/office"
mkdir -p "$t/office" "$t/game/Assets" "$t/game/ProjectSettings"
fail=0; n=0
ev() { jq -n --arg s "$1" --arg e "$2" --arg c "${3:-}" '{session_id:$s,hook_event_name:$e,tool_input:{command:$c}}' | bash utk-guidance.sh; }
check() { # <want: yes|no> <session> <command>
  got=no; ev "$2" PreToolUse "$3" | jq -e '.hookSpecificOutput.additionalContext | length > 3000 and length < 9800 and contains("Round-trips are the cost") and contains("Common tasks")' >/dev/null 2>&1 && got=yes
  [ "$got" = "$1" ] || { echo "FAIL want $1: [$2] $3"; fail=1; }
}
for c in 'utk console' 'cd /g && utk queue submit compile' '~/.unity-cli-agentkit/bin/utk status' "UTK_FULL_SUITE='x' utk run_tests" 'A=1 utk exec "x"' $'cd /g\nutk status'; do n=$((n+1)); check yes "s$n" "$c"; done
for c in 'ls' 'grep -n "utk exec" f.md' 'cat .claude/docs/utk-facts.md' 'which utk' 'echo utk status'; do n=$((n+1)); check no "s$n" "$c"; done
check no s1 'utk console'
ev s1 SessionStart; check yes s1 'utk console'
CLAUDE_PROJECT_DIR="$t/game" check no s99 'utk console'
[ $fail = 0 ] && echo "utk-guidance: ok"
exit $fail
