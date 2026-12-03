#!/usr/bin/env bash
# One-time Node C installer/upgrader for the narrowly scoped CT130 deploy gate.
set -Eeuo pipefail
fail() { echo "INSTALL BLOCKED: $*" >&2; exit 1; }
[[ $EUID -eq 0 ]] || fail "run as root on Node C"
repo_root="$(cd "$(dirname "$0")" && pwd)"
wrapper="$repo_root/jns-netmon-deploy-v0.3.29.sh"
expected=4c07493745a68fb4f084bdc2bca508922d0aa164585bea2d12dabe3e296496b6
legacy_wrapper_sha=f296a23949440ae20c5365ee5b493ebe5e24dd12
[[ -f "$wrapper" ]] || fail "deploy wrapper is missing"
actual="$(sha256sum "$repo_root/../payloads/jns-netmon-web-repair-v0.3.29.sh" | cut -d ' ' -f1)"
[[ "$actual" == "$expected" ]] || fail "repository payload does not match pinned v0.3.29 SHA-256"
candidate="$(sha256sum "$wrapper" | cut -d ' ' -f1)"
if [[ -e /usr/local/sbin/jns-netmon-deploy ]]; then
  existing="$(sha256sum /usr/local/sbin/jns-netmon-deploy | cut -d ' ' -f1)"
  if [[ "$existing" == "$candidate" ]]; then
    echo "The v0.3.29 deploy wrapper is already installed."
  elif [[ "$existing" == "$legacy_wrapper_sha" ]]; then
    cp -a /usr/local/sbin/jns-netmon-deploy /usr/local/sbin/jns-netmon-deploy.v0.3.28
    install -o root -g root -m 0755 "$wrapper" /usr/local/sbin/jns-netmon-deploy
    echo "Upgraded the verified v0.3.28 wrapper; prior copy saved as jns-netmon-deploy.v0.3.28."
  else
    fail "/usr/local/sbin/jns-netmon-deploy has an unrecognized hash; refusing to replace it"
  fi
else
  install -o root -g root -m 0755 "$wrapper" /usr/local/sbin/jns-netmon-deploy
  echo "Installed root:root 0755 /usr/local/sbin/jns-netmon-deploy"
fi
echo "Pinned payload SHA-256: $expected"
echo "No sudoers or CT130 files were changed by this installer."
