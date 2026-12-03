#!/bin/bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
OPENAPI_FILE="Okidoki.Api.json"
CONFIG_FILE="config.json"

cd "$SCRIPT_DIR"
dotnet build ../src/Okidoki.Api/Okidoki.Api.csproj -c Debug --tl:off

rm -rf ./Okidoki.Client

docker run --rm \
  --user "$(id -u):$(id -g)" \
  -v "$SCRIPT_DIR":/local \
  openapitools/openapi-generator-cli \
  generate \
    -i /local/$OPENAPI_FILE \
    -g csharp \
    -o /local/Okidoki.Client \
    -c /local/$CONFIG_FILE
