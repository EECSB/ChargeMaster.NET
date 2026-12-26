#!/usr/bin/env bash
set -euo pipefail
base="artifacts/ChargeMaster.NET.$1"
unzip -tq "$base.nupkg"
unzip -tq "$base.snupkg"
for file in PACKAGE.md icon.png LICENSE THIRD-PARTY-NOTICES.txt PROTOCOL.md; do
  unzip -p "$base.nupkg" "$file" | cmp - "$file"
done
unzip -p "$base.nupkg" ChargeMaster.NET.nuspec > artifacts/manifest.xml
for item in "<version>$1</version>" '<icon>icon.png</icon>' '<readme>PACKAGE.md</readme>' 'https://github.com/EECSB/ChargeMaster.NET'; do
  grep -Fq "$item" artifacts/manifest.xml
done
grep -Fq '[GitHub source](https://github.com/EECSB/ChargeMaster.NET)' PACKAGE.md
unzip -Z1 "$base.nupkg" | grep -Fx lib/net10.0/ChargeMaster.dll
unzip -Z1 "$base.nupkg" | grep -Fx lib/net10.0/ChargeMaster.xml
unzip -Z1 "$base.snupkg" | grep -Fx lib/net10.0/ChargeMaster.pdb
