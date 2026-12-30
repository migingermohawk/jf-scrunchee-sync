#!/usr/bin/env bash
# Fails when a tracked file names a private network address, a .local host
# or a personal e-mail address. Examples in this repository use example.com
# hosts or the documentation ranges (192.0.2.x, 198.51.100.x, 203.0.113.x).
# Files to skip can be given in EXCLUDE (space-separated paths).
set -euo pipefail
cd "$(dirname "$0")/.."

ip='[0-9]{1,3}\.[0-9]{1,3}'
pattern="(^|[^0-9.])(192\.168\.$ip|172\.(1[6-9]|2[0-9]|3[01])\.$ip)([^0-9]|$)"
# 10.x also matches version numbers (10.11.0.0), so only as a host or with a port.
pattern+="|(//|@)10\.$ip\.[0-9]{1,3}|(^|[^0-9.])10\.$ip\.[0-9]{1,3}:[0-9]+"
pattern+='|[A-Za-z0-9-]+\.local\b|@gmail\.com'

pathspec=(. ':!scripts/check_private_addresses.sh')
for f in ${EXCLUDE:-}; do pathspec+=(":!$f"); done

if git grep -n -I -E "$pattern" -- "${pathspec[@]}"; then
  echo "Private addresses or personal e-mail addresses found (above). Use example.com or 192.0.2.x in examples." >&2
  exit 1
fi
echo "No private addresses found."
