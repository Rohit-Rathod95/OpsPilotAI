#!/usr/bin/env bash
set -Eeuo pipefail

api_base_url="${1:-${OPSPILOT_API_BASE_URL:-http://localhost:5222}}"
api_base_url="${api_base_url%/}"
python - "$api_base_url" <<'PY'
import sys
from urllib.parse import urlsplit

parts = urlsplit(sys.argv[1])
if (
    parts.scheme not in {"http", "https"}
    or not parts.netloc
    or parts.username is not None
    or parts.password is not None
    or parts.query
    or parts.fragment
):
    print(
        "API base URL must be HTTP(S) without credentials, query, or fragment.",
        file=sys.stderr,
    )
    raise SystemExit(2)
PY
script_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
repo_root="$(cd -- "${script_dir}/.." && pwd)"
request_file="$(mktemp)"
response_file="$(mktemp)"
trap 'rm -f -- "$request_file" "$response_file"' EXIT

runbooks=(
  database-connection-failure.md
  http-500-503-errors.md
  connection-pool-exhaustion.md
  service-unreachable.md
  service-recovery-verification.md
)

for filename in "${runbooks[@]}"; do
  source="runbooks/${filename}"
  document_path="${repo_root}/knowledge/runbooks/${filename}"

  python - "$source" "$document_path" >"$request_file" <<'PY'
import json
import pathlib
import sys

source, document_path = sys.argv[1:]
with pathlib.Path(document_path).open("r", encoding="utf-8") as document:
    content = document.read()
json.dump({"source": source, "content": content}, sys.stdout, ensure_ascii=False)
PY

  http_status="$(
    curl --silent --show-error \
      --connect-timeout 5 \
      --max-time 120 \
      --output "$response_file" \
      --write-out '%{http_code}' \
      --request POST \
      --header 'Content-Type: application/json' \
      --data-binary "@${request_file}" \
      "${api_base_url}/api/knowledge/documents/ingest"
  )"

  if [[ ! "$http_status" =~ ^2[0-9]{2}$ ]]; then
    title="$(
      python - "$response_file" <<'PY'
import json
import pathlib
import sys

try:
    payload = json.loads(pathlib.Path(sys.argv[1]).read_text(encoding="utf-8"))
    print(payload.get("title", "Request failed"))
except (OSError, json.JSONDecodeError):
    print("Request failed")
PY
    )"
    printf '%s: HTTP %s (%s)\n' "$source" "$http_status" "$title" >&2
    exit 1
  fi

  python - "$source" "$response_file" <<'PY'
import json
import pathlib
import sys

source, response_path = sys.argv[1:]
payload = json.loads(pathlib.Path(response_path).read_text(encoding="utf-8"))
print(
    f"{source}: {payload['status']}; chunks={payload['chunkCount']}; "
    f"embeddings={payload['embeddingsGenerated']}; "
    f"model={payload['embeddingModel']}"
)
PY
done
