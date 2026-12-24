#!/usr/bin/env bash
#
# Development-only gateway bootstrap provisioning script.
#
# Idempotent: re-running reuses existing secrets from .env.local rather than
# generating new ones that would conflict with the API's stored fingerprint.
# Secrets are never printed to stdout or logs. .env.local is written only
# after every gateway is successfully provisioned.
#
# Usage:
#   1. Start the API (dotnet run --project src/BitWrite.OcelotConsole.Api)
#   2. ./scripts/provision-gateways.sh
#   3. source .env.local   (or set GATEWAY_NODE_N_BOOTSTRAP_SECRET env vars)
#   4. Launch the Gateway Nodes via VS Code or dotnet run
#
# Environment variables:
#   API_BASE            API base URL (default: http://127.0.0.1:5039)
#   ADMIN_USERNAME      Admin username for auth (default: admin)
#   ADMIN_PASSWORD      Admin password for auth
#   ENV_FILE            Path to .env.local (default: ${PWD}/.env.local)
#   PROVISION_FORCE_ROTATE If "1", skip prompt and generate new secrets
#

set -euo pipefail

API_BASE="${API_BASE:-http://127.0.0.1:5039}"
ADMIN_USERNAME="${ADMIN_USERNAME:-admin}"
ADMIN_PASSWORD="${ADMIN_PASSWORD:-development-admin-password-do-not-use-in-production}"
ENV_FILE="${ENV_FILE:-${PWD}/.env.local}"
FORCE_ROTATE="${PROVISION_FORCE_ROTATE:-}"

GATEWAYS=(
  "ocelot.gateway.node-1|0a1b2c3d-0000-4000-8000-000000000001"
  "ocelot.gateway.node-2|0a1b2c3d-0000-4000-8000-000000000002"
  "ocelot.gateway.node-3|0a1b2c3d-0000-4000-8000-000000000003"
)

echo "Provisioning gateway bootstrap secrets against ${API_BASE}"
echo

# Wait for the API to become available.
for i in $(seq 1 30); do
  if curl -fsS -H "X-Environment: Development" "${API_BASE}/api/v1/gateways?page=1&pageSize=1" -o /dev/null 2>/dev/null; then
    echo "API is reachable."
    break
  fi
  if [ "$i" -eq 30 ]; then
    echo "ERROR: API not reachable at ${API_BASE} after 30 attempts." >&2
    exit 1
  fi
  sleep 1
done

# Restrict existing .env.local to owner-only before reading any secrets from it.
if [ -f "$ENV_FILE" ]; then
  chmod 600 "$ENV_FILE" 2>/dev/null || true
fi

# Authenticate as the development administrator.
echo "Authenticating as ${ADMIN_USERNAME}..."
TOKEN_RESPONSE=$(curl -fsS -X POST "${API_BASE}/api/v1/auth/login" \
  -H "Content-Type: application/json" \
  -d "{\"username\":\"${ADMIN_USERNAME}\",\"password\":\"${ADMIN_PASSWORD}\"}") || {
  echo "ERROR: Failed to authenticate as ${ADMIN_USERNAME}." >&2
  exit 1
}

ACCESS_TOKEN=$(echo "$TOKEN_RESPONSE" | python3 -c "import sys,json; print(json.load(sys.stdin)['accessToken'])") || {
  echo "ERROR: Could not extract access token from login response." >&2
  exit 1
}

echo "Authenticated successfully."

# Read an existing secret securely from .env.local (chmod 600, owner-only).
read_secret_from_env_file() {
    local var_name="$1"
    if [ -f "$ENV_FILE" ]; then
        grep "^export ${var_name}=\"" "$ENV_FILE" 2>/dev/null | head -1 | sed "s/^export ${var_name}=\"//;s/\"$//" || true
    fi
}

generate_secret() {
    head -c 32 /dev/urandom | base64 | tr -d '=' | tr '/+' '_-' | tr -d '\n'
}

# Determine the secret for each gateway: reuse existing, or request rotation.
SECRETS=()
NEEDS_ROTATION=()

for idx in "${!GATEWAYS[@]}"; do
    IFS='|' read -r node_name gateway_id <<< "${GATEWAYS[$idx]}"
    var_name="GATEWAY_NODE_$((idx + 1))_BOOTSTRAP_SECRET"

    existing_secret=$(read_secret_from_env_file "$var_name")

    if [ -n "$existing_secret" ] && [ "$FORCE_ROTATE" != "1" ]; then
        # Reuse existing secret securely from .env.local.
        SECRETS+=("$existing_secret")
        echo "  ${node_name}: reusing existing bootstrap secret from ${ENV_FILE}."
    else
        # No existing secret: controlled rotation required.
        if [ "$FORCE_ROTATE" = "1" ]; then
            echo "  ${node_name}: generating new bootstrap secret (forced rotation)."
        elif [ -t 0 ]; then
            echo "  ${node_name}: no existing bootstrap secret found."
            read -p "  Generate a new bootstrap secret and rotate? (yes/no): " answer
            if [ "$answer" != "yes" ]; then
                echo "ERROR: Provisioning aborted by user for ${node_name}." >&2
                exit 1
            fi
        else
            echo "ERROR: ${node_name} has no existing bootstrap secret and non-interactive mode does not allow rotation." >&2
            echo "  Set GATEWAY_NODE_$((idx + 1))_BOOTSTRAP_SECRET or run with PROVISION_FORCE_ROTATE=1." >&2
            exit 1
        fi
        new_secret=$(generate_secret)
        SECRETS+=("$new_secret")
        NEEDS_ROTATION+=("$idx")
    fi
done

# Register gateways and bootstrap secrets. Any failure aborts with non-zero exit.
# .env.local is NOT written until every gateway succeeds, so on partial failure
# the previous file (if any) remains untouched and is not presented as success.
for idx in "${!GATEWAYS[@]}"; do
    IFS='|' read -r node_name gateway_id <<< "${GATEWAYS[$idx]}"
    secret="${SECRETS[$idx]}"

    echo "Provisioning ${node_name}..."

    # Register or reuse the gateway (idempotent anonymous endpoint).
    GW_RESPONSE=$(curl -fsS -X POST "${API_BASE}/api/v1/gateways" \
        -H "Content-Type: application/json" \
        -H "X-Environment: Development" \
        -d "{\"name\":\"${node_name}\",\"description\":\"Registered by development provisioning, serving Development\",\"gatewayId\":\"${gateway_id}\"}") || {
        echo "ERROR: Failed to register gateway ${node_name}." >&2
        exit 1
    }

    RESPONSE_GW_ID=$(echo "$GW_RESPONSE" | python3 -c "import sys,json; d=json.load(sys.stdin); print(d.get('id',''))" 2>/dev/null || echo "$gateway_id")
    if [ -z "$RESPONSE_GW_ID" ]; then
        RESPONSE_GW_ID="$gateway_id"
    fi

    # Determine rotation: rotate=true only when we generated a new secret.
    rotate="false"
    for r in "${NEEDS_ROTATION[@]}"; do
        if [ "$r" = "$idx" ]; then
            rotate="true"
            break
        fi
    done

    # Register the bootstrap fingerprint.
    curl -fsS -X PUT "${API_BASE}/api/v1/gateways/${RESPONSE_GW_ID}/bootstrap-secret" \
        -H "Content-Type: application/json" \
        -H "Authorization: Bearer ${ACCESS_TOKEN}" \
        -H "X-Environment: Development" \
        -d "{\"secret\":\"${secret}\",\"rotate\":${rotate}}" || {
        echo "ERROR: Failed to register bootstrap secret for ${node_name}." >&2
        exit 1
    }

    echo "  ${node_name}: provisioned successfully."
done

# Write .env.local ONLY after ALL gateways are successfully provisioned.
# Write to a temp file first, then atomically replace.
TMP_FILE="${ENV_FILE}.tmp.$$"
cat > "$TMP_FILE" <<EOF
# Development gateway bootstrap secrets.
# Generated by scripts/provision-gateways.sh
# DO NOT COMMIT THIS FILE.
export GATEWAY_NODE_1_BOOTSTRAP_SECRET="${SECRETS[0]}"
export GATEWAY_NODE_2_BOOTSTRAP_SECRET="${SECRETS[1]}"
export GATEWAY_NODE_3_BOOTSTRAP_SECRET="${SECRETS[2]}"
EOF

chmod 600 "$TMP_FILE"
mv "$TMP_FILE" "$ENV_FILE"

echo
echo "Provisioning complete."
echo "Secrets written to ${ENV_FILE} (chmod 600, gitignored)."
echo
echo "Next steps:"
echo "  1. source ${ENV_FILE}"
echo "  2. Launch the API, Gateway Nodes, and Dashboard via VS Code."
echo "  3. Each Gateway Node will acquire its fenced session using its provisioned bootstrap secret."
echo

exit 0
