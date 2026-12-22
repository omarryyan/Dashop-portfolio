#!/bin/sh
# Starts as root so a new keys volume can be given to user app, then becomes that user.
set -eu

mkdir -p /app/keys
chown -R app:app /app/keys

# setpriv changes uid and then execs dotnet, so dotnet is PID 1 and receives SIGTERM.
exec setpriv --reuid=app --regid=app --init-groups --inh-caps=-all dotnet Dashop.Api.dll
