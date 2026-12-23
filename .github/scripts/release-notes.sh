#!/usr/bin/env bash
# Prints the notes of a release: its section of CHANGELOG.md, and where to get it.
#   .github/scripts/release-notes.sh 0.8.1
set -euo pipefail

version=$1
repository=https://github.com/motorkiran/kimlik

# Links in the changelog are relative to the repository; on the release's page they have to be whole.
awk -v heading="## [$version]" 'index($0, "## [") == 1 { found = index($0, heading) == 1; next } found' "$(dirname "$0")/../../CHANGELOG.md" \
  | sed -E "s#\]\((docs|charts|samples|sdk)/#](${repository}/blob/v${version}/\1/#g"

cat <<EOF
### Get it

- Container image: \`ghcr.io/motorkiran/kimlik:$version\`
- .NET packages on NuGet: [Kimlik.AspNetCore](https://www.nuget.org/packages/Kimlik.AspNetCore/$version) and [Kimlik.Client](https://www.nuget.org/packages/Kimlik.Client/$version)
- Below: the Helm chart (\`kimlik-$version.tgz\`) and the JavaScript packages (\`kimlik-node-$version.tgz\`, \`kimlik-elements-$version.tgz\`)

EOF
