#!/usr/bin/env bash
# Сборка и тесты в песочнице без доступа к NuGet: восстановление идёт из пустой локальной папки.
# На своём компьютере и в CI достаточно `dotnet run --project tests/LiveryCatalog.Tests`.
set -euo pipefail
cd "$(dirname "$0")"
mkdir -p /tmp/emptyfeed
dotnet restore --source /tmp/emptyfeed tests/LiveryCatalog.Tests -v q
dotnet run --no-restore --project tests/LiveryCatalog.Tests -- "$@"
