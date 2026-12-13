#!/usr/bin/env bash

source="${BASH_SOURCE[0]}"

# resolve $SOURCE until the file is no longer a symlink
while [[ -h $source ]]; do
  scriptroot="$( cd -P "$( dirname "$source" )" && pwd )"
  source="$(readlink "$source")"

  # if $source was a relative symlink, we need to resolve it relative to the path where the
  # symlink file was located
  [[ $source != /* ]] && source="$scriptroot/$source"
done

scriptroot="$( cd -P "$( dirname "$source" )" && pwd )"

# Headless Linux containers can inherit a session runtime directory that is not mounted.
# Let .NET use its home-directory fallback for first-use mutexes in that case.
if [[ "$OSTYPE" == linux* && -n "${XDG_RUNTIME_DIR:-}" && ! -d "$XDG_RUNTIME_DIR" ]]; then
  unset XDG_RUNTIME_DIR
fi

"$scriptroot/eng/common/build.sh" --build --restore $@
