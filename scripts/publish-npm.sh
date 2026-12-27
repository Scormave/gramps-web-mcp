#!/usr/bin/env bash
# Publish the npm packages that scripts/pack-npm.py made. The release assets
# workflow runs it on v* tags, where npm accepts the workflow itself as the
# publisher (see RELEASING.md), so there is no token.
#
# Usage:
#   ./scripts/publish-npm.sh <folder> <version>
#
# The packages with the binaries go first, and gramps-web-mcp, which users
# install, only once npm serves them all: npm processes a new version for some
# minutes. A version that npm already serves is skipped, so a failed run can be
# repeated.

set -euo pipefail

FOLDER="$(cd "${1:?Folder with the .tgz files required}" && pwd)"
VERSION="${2:?Version required, for example 3.1.1}"
SCOPED="scormave-gramps-web-mcp-"

served() {
  [[ "$(curl -s -o /dev/null -w '%{http_code}' "https://registry.npmjs.org/${1/\//%2f}/$VERSION")" == 200 ]]
}

publish() {
  if served "$1"; then
    echo "$1@$VERSION is on npm already"
  else
    npm publish "$2" --access public
  fi
}

wait_for() {
  local name
  for name in "$@"; do
    for ((i = 0; i < 120; i++)); do
      if served "$name"; then
        echo "npm serves $name@$VERSION"
        continue 2
      fi
      sleep 15
    done
    echo "error: npm does not serve $name@$VERSION after 30 minutes" >&2
    return 1
  done
}

FILES=("$FOLDER/$SCOPED"*"-$VERSION.tgz")
if ((${#FILES[@]} != 5)); then
  echo "error: expected 5 packages with binaries of $VERSION in $FOLDER, found: ${FILES[*]}" >&2
  exit 1
fi

BINARIES=()
for file in "${FILES[@]}"; do
  name="$(basename "$file" "-$VERSION.tgz")"
  name="@scormave/${name#scormave-}"
  publish "$name" "$file"
  BINARIES+=("$name")
done
wait_for "${BINARIES[@]}"

publish gramps-web-mcp "$FOLDER/gramps-web-mcp-$VERSION.tgz"
wait_for gramps-web-mcp
