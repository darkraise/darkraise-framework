#!/usr/bin/env bash
# Lays the draft (commit 8f044c1f5) over the current branch, without what this part leaves out, and commits nothing.
#
#   bash docs/dforge/work/2026-12-26-0713-remote-net/evidence/take_draft.sh
#
# It needs a clean tree. What is left out: the rewrites of routes, watches, pings, names and proxies with their tests (phases 10 and 11 mend today's
# files instead), the public constructor's tests, and the texts that later phases write themselves (CHANGELOG.md, the guides, the register,
# the documentation of a Telegram option that belongs to rule H22a). The guard of the awaits goes to Net/Http.
# Exit 0 with the list of what is staged, 1 when something does not merge, 2 when the tree is not clean or the commit is not here.
set -uo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../../../../.." || exit 1
DRAFT=8f044c1f5
[ -z "$(git status --porcelain --untracked-files=no)" ] || { echo "the tree is not clean" >&2; exit 2; }
git cat-file -e "$DRAFT^{commit}" 2>/dev/null || { echo "$DRAFT is not here: git fetch origin feat/remote-drafts" >&2; exit 2; }

git cherry-pick --no-commit "$DRAFT" >/dev/null 2>&1
NET="^(src/Darkraise|tests/Darkraise[.]Core[.]Tests)/Net/"
left_out() {
  git diff --name-only --diff-filter="$1" "$DRAFT~1" "$DRAFT" | awk -v net="$NET" '
    $0 ~ net && $0 !~ /\/Net\/(Http|JsonRpc|Mcp|Sse)\// && $0 !~ /LibraryAwaitTests\.cs$/ { print; next }
    /\/RestRequestBuilderConstructorTests\.cs$/ || /^(CHANGELOG|CLAUDE)\.md$/ || /^docs\/dforge\/registers\// || /^src\/Darkraise\/(README\.md|Telegram\/)/ { print }'
}
left_out M | xargs -r git restore --source=HEAD --staged --worktree --
git show "$DRAFT:src/Darkraise/Net/.editorconfig" >src/Darkraise/Net/Http/.editorconfig
git add src/Darkraise/Net/Http/.editorconfig
left_out A | xargs -r git rm -q -f --ignore-unmatch --
git cherry-pick --quit 2>/dev/null

if [ -n "$(git diff --name-only --diff-filter=U)" ]; then
  echo "does not merge:"; git diff --name-only --diff-filter=U; exit 1
fi
git diff --cached --stat | tail -1
git diff --cached --name-status | grep -v "tests/assets/verification/fuzz/net-"
