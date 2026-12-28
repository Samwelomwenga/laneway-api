#!/bin/bash
set -euo pipefail

state=/var/lib/laneway
images=$state/ui-images.env
previous=$state/ui-previous.env
ui_repo=ghcr.io/samwelomwenga/laneway-ui
result=

say() {
  printf '%s\n' "$1"
  printf '%s\n' "$1" | systemd-cat -t laneway-ui-deploy
}

finish() {
  local code=$1
  result=$2
  say "result=$result"
  exit "$code"
}

trap '[ -n "$result" ] || say "result=failed"' EXIT

abort() {
  say "error=$1"
  exit 1
}

output() {
  systemd-cat -t laneway-ui-deploy-output "$@"
}

[ $# -eq 1 ] || abort "usage expected=<ui>"
[[ $1 =~ ^sha256:[0-9a-f]{64}$ ]] || abort invalid-digest
new=$1

exec 9>/run/laneway-deploy.lock
flock --wait 900 9 || abort locked

[ -f "$state/images.env" ] || abort api-not-deployed
oci_cli=$(sed -n 's/^OCI_CLI_DIGEST=//p' "$state/images.env")
[ -n "$oci_cli" ] || abort api-not-deployed

say "step=secrets"
rendered=$(/usr/local/sbin/laneway-secrets ui "$oci_cli") || finish 11 secrets-failed
say "$rendered"

say "step=pull"
output docker pull --quiet "$ui_repo@$new" || abort pull-failed

old=
if [ -f "$images" ]; then
  old=$(sed -n 's/^UI_DIGEST=//p' "$images")
fi

write_images() {
  local temp
  temp=$(mktemp "$state/.ui-images.env.XXXXXX") || return 1
  if ! printf 'UI_DIGEST=%s\n' "$1" >"$temp" || ! chmod 0644 "$temp" || ! mv -f "$temp" "$images"; then
    rm -f "$temp"
    return 1
  fi
}

swap() {
  write_images "$1" || return 1
  output docker compose --project-name laneway-ui --file /etc/laneway/compose.ui.yaml --env-file "$images" \
    up --detach --wait --wait-timeout 120 ui
}

say "step=swap"
if swap "$new"; then
  if [ -n "$old" ] && [ "$old" != "$new" ]; then
    printf 'UI_DIGEST=%s\n' "$old" >"$previous"
  fi

  keep=("$new")
  if [ -f "$previous" ]; then
    keep+=("$(sed -n 's/^UI_DIGEST=//p' "$previous")")
  fi
  docker image ls --digests --format '{{.Digest}} {{.ID}}' "$ui_repo" |
    while read -r digest id; do
      [[ " ${keep[*]} " == *" $digest "* ]] || output docker image rm "$id" || true
    done || say "warning=image-cleanup-failed"

  finish 0 deployed
fi

say "step=health-failed"
if [ -z "$old" ]; then
  finish 30 rollback-failed
fi

say "step=rollback"
if swap "$old"; then
  finish 20 rolled-back
fi
finish 30 rollback-failed
