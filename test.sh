#!/bin/bash
# Run all tests. Arguments are passed to dotnet test, e.g. ./test.sh --filter-method "*Correction*"
set -e
cd "$(dirname "$0")"
dotnet test "$@"
