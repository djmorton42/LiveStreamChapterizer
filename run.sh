#!/bin/bash
# Build and run the app with the installed .NET SDK. Arguments are passed to the app.
set -e
cd "$(dirname "$0")"
exec dotnet run --project src/LiveStreamChapterizer -- "$@"
