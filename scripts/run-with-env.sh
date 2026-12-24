#!/usr/bin/env bash
#
# Loads variables from .env.local (if present) into the current shell,
# then execs the provided command.
#
# Used by VS Code tasks/launch configurations so that Gateway bootstrap
# secrets provisioned by scripts/provision-gateways.sh into .env.local are
# automatically available to dotnet run without duplicating secrets in
# tracked files or requiring manual `source .env.local` in a terminal.
#
# .env.local is gitignored and kept at chmod 600 (owner-only).
#
# Usage:
#   ./scripts/run-with-env.sh dotnet run --project nodes/ocelot.gateway.node-1/ocelot.gateway.node-1.csproj
#

set -euo pipefail

ENV_FILE="${ENV_FILE:-${PWD}/.env.local}"

# Restrict existing .env.local to owner-only before reading any secrets.
if [ -f "$ENV_FILE" ]; then
  chmod 600 "$ENV_FILE" 2>/dev/null || true
fi

# Load variables from .env.local if it exists.
# If the file doesn't exist (provisioning hasn't run yet), continue without
# it — the Gateway will fail closed as designed.
if [ -f "$ENV_FILE" ]; then
  set -a
  . "$ENV_FILE"
  set +a
fi

exec "$@"
