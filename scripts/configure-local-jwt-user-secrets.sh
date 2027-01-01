#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
api_project="$repo_root/src/BitWrite.OcelotConsole.Api/BitWrite.OcelotConsole.Api.csproj"
api_settings="$repo_root/src/BitWrite.OcelotConsole.Api/appsettings.Development.json"
expected_user_secrets_id="bitwrite-ocelot-console-shared-development"

if ! command -v dotnet >/dev/null 2>&1; then
  echo "The .NET SDK (dotnet) is required." >&2
  exit 1
fi

if ! command -v python3 >/dev/null 2>&1; then
  echo "python3 is required to read the development JSON-with-comments settings file." >&2
  exit 1
fi

projects=(
  "$api_project"
  "$repo_root/nodes/ocelot.gateway.node-1/ocelot.gateway.node-1.csproj"
  "$repo_root/nodes/ocelot.gateway.node-2/ocelot.gateway.node-2.csproj"
  "$repo_root/nodes/ocelot.gateway.node-3/ocelot.gateway.node-3.csproj"
)

for project in "${projects[@]}"; do
  if [[ ! -f "$project" ]] || ! grep -Fq "<UserSecretsId>$expected_user_secrets_id</UserSecretsId>" "$project"; then
    echo "Shared UserSecretsId is missing or inconsistent in: $project" >&2
    exit 1
  fi
done

if [[ ! -f "$api_settings" ]]; then
  echo "Development issuer settings were not found: $api_settings" >&2
  exit 1
fi

# The API settings file is JSON with full-line // comments. Extract only the
# three required values; never echo them to the terminal.
security_values="$(
  python3 - "$api_settings" <<'PY'
import json
import re
import sys

path = sys.argv[1]
with open(path, "r", encoding="utf-8") as source:
    content = source.read()

content = re.sub(r"(?m)^\s*//.*$", "", content)
configuration = json.loads(content)
security = configuration.get("Security") or {}

signing_key = security.get("SigningKey")
issuer = security.get("Issuer")
audience = security.get("Audience")

if not all(isinstance(value, str) and value.strip() for value in (signing_key, issuer, audience)):
    raise SystemExit("Security:SigningKey, Security:Issuer, and Security:Audience must all be configured.")

if len(signing_key.encode("utf-8")) < 32:
    raise SystemExit("Security:SigningKey must contain at least 32 UTF-8 bytes for HS256.")

print(signing_key)
print(issuer)
print(audience)
PY
)" || {
  echo "Could not read valid local JWT issuer settings." >&2
  exit 1
}

# read consumes one line at a time; mapfile is required to preserve all three
# newline-delimited values instead of silently leaving issuer/audience empty.
mapfile -t extracted_values <<< "$security_values"
unset security_values

if [[ ${#extracted_values[@]} -ne 3 ]] ||
   [[ -z "${extracted_values[0]}" ]] ||
   [[ -z "${extracted_values[1]}" ]] ||
   [[ -z "${extracted_values[2]}" ]]; then
  echo "Expected exactly three non-empty JWT settings; no secrets were written." >&2
  exit 1
fi

signing_key="${extracted_values[0]}"
issuer="${extracted_values[1]}"
audience="${extracted_values[2]}"
unset extracted_values

# The API project is the anchor for dotnet user-secrets. All four projects carry
# the same UserSecretsId, so the exact same values are loaded by each host.
dotnet user-secrets set "Security:SigningKey" "$signing_key" --project "$api_project" >/dev/null
dotnet user-secrets set "Security:Issuer" "$issuer" --project "$api_project" >/dev/null
dotnet user-secrets set "Security:Audience" "$audience" --project "$api_project" >/dev/null

unset signing_key issuer audience

echo "Shared local JWT User Secrets configured for the API and all three Gateway Nodes."
echo "Issuer, audience, and signing key were read from the API Development settings."
echo "Restart the API and Gateway processes to load the updated settings."
