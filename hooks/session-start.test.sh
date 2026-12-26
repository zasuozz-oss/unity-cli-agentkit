#!/usr/bin/env bash
# Self-check for session-start.sh: bash hooks/session-start.test.sh
cd "$(dirname "$0")"
t=$(mktemp -d); trap 'rm -rf "$t"' EXIT
fail=0
mkdir -p "$t/office" "$t"/{ready,bare,old}/{Assets,ProjectSettings,Packages}
echo '{"dependencies":{"com.unity.pipeline":"1.1.0"}}' > "$t/ready/Packages/manifest.json"
echo '{"dependencies":{}}' | tee "$t/bare/Packages/manifest.json" > "$t/old/Packages/manifest.json"
echo '<!-- BEGIN unity-cli-agentkit -->' > "$t/old/CLAUDE.md"
ctx() { CLAUDE_PROJECT_DIR="$t/$1" bash session-start.sh | jq -r '.hookSpecificOutput.additionalContext // empty'; }
# Claude Code cuts the context at 10,000 characters; all hard rules must fit below that.
last=$(sed -n '/^Hard rules/,/^Common tasks:/p' ../internal/initcmd/agents-block.md | sed '$d' | grep . | tail -1)
for p in ready bare; do
  c=$(ctx $p); n=$(printf %s "$c" | jq -Rs length)
  [ "$n" -gt 3000 ] && [ "$n" -lt 9800 ] || { echo "FAIL $p: $n characters"; fail=1; }
  for want in "never call \`unity\` directly" "Hard rules" "Round-trips are the cost" "$last" "agents-block.md" "before UI work"; do
    case "$c" in *"$want"*) ;; *) echo "FAIL $p: missing: $want"; fail=1 ;; esac
  done
  echo "$p: $n characters"
done
case "$(ctx ready)" in *"Setup needed"*) echo "FAIL ready: setup note"; fail=1 ;; esac
case "$(ctx bare)" in *"Setup needed"*"unity pipeline install"*) ;; *) echo "FAIL bare: no setup note"; fail=1 ;; esac
for p in office old; do [ -z "$(ctx $p)" ] || { echo "FAIL $p: must stay silent"; fail=1; }; done
[ $fail = 0 ] && echo "session-start: ok"
exit $fail
