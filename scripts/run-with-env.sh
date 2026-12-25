#!/usr/bin/env bash
#
# Loads variables from .env.local (if present) into the current shell,
# then execs the provided command.
#
# .env.local is resolved relative to this script's location (the repository
# root), so it works regardless of the task's working directory.
#
# GATEWAY_BOOTSTRAP_SECRET_ENV names the variable in .env.local that holds
# this node's bootstrap secret. The script exports it as Gateway__BootstrapSecret.
#
# .env.local is gitignored and kept at chmod 600 (owner-only).
#
# Usage:
#   GATEWAY_BOOTSTRAP_SECRET_ENV=GATEWAY_NODE_1_BOOTSTRAP_SECRET \
#     ./scripts/run-with-env.sh dotnet run --project ocelot.gateway.node-1.csproj
#

set -euo pipefail

# Resolve .env.local from the repository root (parent of scripts/), independent
# of the task's working directory.
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ENV_FILE="${ENV_FILE:-${SCRIPT_DIR}/../.env.local}"

# Restrict existing .env.local to owner-only before reading any secrets.
if [ -f "$ENV_FILE" ]; then
  chmod 600 "$ENV_FILE" 2>/dev/null || true
fi

# The variable name that holds this node's secret in .env.local.
SECRET_ENV_NAME="${GATEWAY_BOOTSTRAP_SECRET_ENV:-}"

if [ -z "$SECRET_ENV_NAME" ]; then
  echo "ERROR: GATEWAY_BOOTSTRAP_SECRET_ENV is not set. Specify which bootstrap secret to load (e.g. GATEWAY_NODE_1_BOOTSTRAP_SECRET)." >&2
  exit 1
fi

# Load variables from .env.local if it exists.
if [ -f "$ENV_FILE" ]; then
  set -a
  . "$ENV_FILE"
  set +a
else
  echo "ERROR: ${ENV_FILE} not found. Run scripts/provision-gateways.sh first." >&2
  exit 1
fi

# Resolve the secret value indirectly through SECRET_ENV_NAME.
SECRET_VALUE="${!SECRET_ENV_NAME:-}"

if [ -z "$SECRET_VALUE" ]; then
  echo "ERROR: ${SECRET_ENV_NAME} is empty in ${ENV_FILE}. Provision the gateway first." >&2
  exit 1
fi

export Gateway__BootstrapSecret="$SECRET_VALUE"

exec "$@"
