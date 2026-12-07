#!/usr/bin/env bash
# Runs every time the codespace starts: wait for SQL Server, start SIMS on port 7100 and make the port public.
set -uo pipefail
cd "$(dirname "$0")/.."

export ASPNETCORE_ENVIRONMENT=Development
export ConnectionStrings__SimsDb="Server=localhost,1433;Database=SimsDb;User Id=sa;Password=SimsDemo#2026!;TrustServerCertificate=True;Encrypt=False"
export Database__CreateIfMissing=true          # create SimsDb in the private SQL Server container on first start
export DemoAccounts__Enabled=true              # create demo logins when the database has no accounts yet
export Jwt__Key="$(head -c 48 /dev/urandom | base64)"
export BankTransfer__QrImage="/images/demo-qr.png"  # sample QR, not a real bank account
export ForwardedHeaders__Enabled=true          # read the public https address from the Codespaces proxy
export Smtp__Host=""
# Google sign-in: add GOOGLE_CLIENT_ID and GOOGLE_CLIENT_SECRET as Codespaces secrets (never in this repository).
export Authentication__Google__ClientId="${GOOGLE_CLIENT_ID:-}"
export Authentication__Google__ClientSecret="${GOOGLE_CLIENT_SECRET:-}"

echo "Waiting for SQL Server..."
for _ in $(seq 1 90); do
  if (echo > /dev/tcp/127.0.0.1/1433) >/dev/null 2>&1; then break; fi
  sleep 2
done
sleep 5   # SQL Server accepts connections a little before it is ready for logins

if curl -fs -o /dev/null http://127.0.0.1:7100/Account/Login; then
  echo "SIMS is already running."
else
  cd "MANAGERMENT STUDENT-SIMS"
  nohup dotnet run --no-launch-profile --urls http://0.0.0.0:7100 > /tmp/sims.log 2>&1 &
fi

echo "Starting SIMS..."
for _ in $(seq 1 120); do
  if curl -fs -o /dev/null http://127.0.0.1:7100/Account/Login; then break; fi
  sleep 2
done

# Let other people open the link (needs the GitHub CLI that Codespaces signs in automatically).
if [ -n "${CODESPACE_NAME:-}" ]; then
  gh codespace ports visibility 7100:public -c "$CODESPACE_NAME" >/dev/null 2>&1 || true
  echo "SIMS is running: https://${CODESPACE_NAME}-7100.${GITHUB_CODESPACES_PORT_FORWARDING_DOMAIN:-app.github.dev}"
else
  echo "SIMS is running on http://localhost:7100"
fi
echo "Log: tail -f /tmp/sims.log"
