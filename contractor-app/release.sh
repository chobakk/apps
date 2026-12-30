#!/usr/bin/env bash
# Builds the installer and the update files into Releases/. With RELEASE_TOKEN set it also publishes them.
# Usage: ./release.sh 1.2.0
set -euo pipefail
cd "$(dirname "$0")"
[[ ${1:-} =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "Usage: $0 1.2.0" >&2; exit 1; }
grep -q "^$1 " App/changelog.txt || { echo "App/changelog.txt has no heading for $1." >&2; exit 1; }
[[ ${ADMIN_HASH:-} =~ ^0x0200[0-9A-Fa-f]{136}$ ]] || { echo "Set ADMIN_HASH to the output of ./admin-hash.py (the administrator's password, hashed)." >&2; exit 1; }
# The build reads it from the environment.
export ADMIN_HASH
repository=$(sed -n 's/.*Repository = "\(.*\)";/\1/p' Core/Updates.cs)
# Without the channel, download and upload look for files of the system this script runs on.
vpk() { dotnet tool exec --yes "vpk@$(sed -n 's/.*"Velopack" Version="\(.*\)".*/\1/p' App/App.csproj)" -- '[win]' "$@" --channel win; }

rm -rf out
# Loose files instead of the single .exe: an update then downloads only what changed.
dotnet publish App -c Release -r win-x64 -p:PublishSingleFile=false -p:Version="$1" -o out
rm -rf Releases
# The previous version, to build the small update from. Packing then also refuses a version that is not higher.
vpk download github --repoUrl "$repository" ${RELEASE_TOKEN:+--token "$RELEASE_TOKEN"}
# The id must never be "ContractorApp": that folder in LocalAppData holds the user's reports, and uninstalling deletes the id's folder.
vpk pack --packId ContractorApp.Desktop --packTitle "Contractor App" --packAuthors "Contractor App" --packVersion "$1" --packDir out --mainExe ContractorApp.exe --icon App/app.ico --runtime win-x64 --outputDir Releases
if [[ -n ${RELEASE_TOKEN:-} ]]; then
  vpk upload github --repoUrl "$repository" --token "$RELEASE_TOKEN" --publish --releaseName "$1" --tag "v$1" --outputDir Releases
fi
