# ChargeMaster.NET agent instructions

## Scope

Use this workflow when a contributor asks you to verify a physical charger. For software-only tasks, use the simulator and skip USB. This file does not grant permission to access hardware or publish anything. Follow the contributor's request and check their intended GitHub account before pushing.

## 1. Establish a clean baseline

Work from a trusted checkout of https://github.com/EECSB/ChargeMaster.NET on Linux with the .NET 10 SDK. Read README.md and PROTOCOL.md. Check the source you will run. Never run contributed code against hardware just because a pull request requests it.

```sh
git status --short --branch
git remote -v
revision=$(git rev-parse HEAD)
echo "$revision"
dotnet build ChargeMaster.slnx -c Release
dotnet run --project tests -c Release --no-build
```

Record the exact revision and simulator result. Preserve existing edits. If the tree is dirty, use a fresh checkout for testing. If the build or simulator fails, stop before accessing a device and report the failure. Do not claim physical verification from simulation.

## 2. Identify one device

Require the owner to identify the physical label, confirm that the charger is idle, battery and balance leads are disconnected, and no other application or gateway is using it. Never unplug equipment, interrupt an active program or stop a service for this check. Do not use sudo, change permissions or install drivers.

```sh
dotnet run --project examples/ReadStatus -c Release --no-build -- --list
```

This checks local sysfs metadata only. Treat the results as candidates. If a port is ambiguous, ask the owner to identify it. Never try every port or assume a shared USB code identifies a product. If no candidate appears, document that observation. Do not weaken the HID checks.

## 3. Run only the bounded read check

After confirming the intended port, replace the example value below. Work on one charger at a time. Use a private temporary file, outside the checkout.

```sh
port=1-2.3
report=$(mktemp)
dotnet run --project examples/ReadStatus -c Release --no-build -- "$port" --verify > "$report"
result=$?
printf 'Probe exit code %s\n' "$result"
cat "$report"
```

The check allows only fixed queries for identity, activity, system readings and, for core 100084 and addressed SkyRC profiles, program status. It never submits a program. Do not invoke examples/Control, raw USB tools, writes, Stop, reset or firmware operations. Do not connect a battery or change a setting to obtain more data.

- Exit 0 means the read sequence completed. It does not certify the model or its controls.
- Exit 3 means the check stopped early. Preserve partial observations. Do not retry around a mismatch, active state or unexpected voltage.
- Other nonzero exits indicate a tool, argument or transport failure. Summarize the failure without uploading logs.

Compare firmware and idle state with what the operator can see on the physical display. Record their exact observations or mark unavailable. Never invent a comparison. The balance array length comes from our profile and cannot establish the real channel count. A 100084 response alone cannot distinguish a B6 Mini from an Accucel-6.

## 4. Prepare evidence

For a successful or partial probe, edit the private Markdown draft in place. In step 5 copy it into a new file under hardware-reports/ named by model, date and a short suffix. Fill every placeholder, state whether the source was physical hardware, include the exit code and label the result as matched, mismatched or inconclusive. Include Linux distribution, architecture and .NET SDK version without host details. Record the observed fields separately from any interpretation. Failures before a report is generated can use the [GitHub issue form](https://github.com/EECSB/ChargeMaster.NET/issues/new?template=hardware.yml).

Keep serial numbers, unique IDs, usernames, USB paths, local directory names, credentials, raw dumps and screenshots out of public evidence. Omit identifying labels. Do not modify the support table, change limits or claim charging works. Keep driver fixes separate from evidence.

## 5. Contribute through a fork

Keep the following shell steps in the same Bash session, or restore the verified variables before continuing. When the contributor has authorized publication, verify the GitHub identity and destination. Use their own fork of EECSB/ChargeMaster.NET. For a new contribution prefer a clean clone of that fork, based on the exact tested upstream revision. If needed, create a fork with `gh repo fork EECSB/ChargeMaster.NET --clone=false --remote=false`. Push to the verified fork URL explicitly so that an upstream clone can keep its existing origin. Use a unique branch and file. The examples below use illustrative names, not an actual observation.

```sh
gh auth status
owner=$(gh api user --jq .login)
fork="$owner/ChargeMaster.NET"
gh repo view "$fork" --json nameWithOwner,isFork,parent
gh repo view "$fork" --json isFork,parent --jq '.isFork and .parent.owner.login == "EECSB" and .parent.name == "ChargeMaster.NET"' | grep -qx true || exit 1
test "$(git rev-parse HEAD)" = "$revision" || exit 1
git switch -c hardware/b6-mini-YYYY-MM-DD || exit 1
file=hardware-reports/b6-mini-YYYY-MM-DD.md
# Copy only a reviewed and completed report. Never overwrite another contribution.
test ! -e "$file" && test -s "$report" && cp "$report" "$file" || exit 1
git add -- "$file"
git diff --cached --check
git diff --cached --name-only
git diff --cached -- "$file"
```

Only the sanitized report should be staged. Show the contributor what will be public if publication is not already authorized. If they only asked for a local test, stop with the draft. Never push to upstream main, force-push, publish a package or merge your own evidence. If authentication is unavailable, leave a local draft without requesting tokens in chat.

```sh
git commit -m "Report read-only B6 Mini observations" -- "$file" || exit 1
branch=$(git branch --show-current)
[[ "$branch" == hardware/* ]] || exit 1
git push "https://github.com/$fork.git" "HEAD:refs/heads/$branch" || exit 1
gh pr create --repo EECSB/ChargeMaster.NET --base main --head "$owner:$branch" \
  --title "Hardware report for B6 Mini" \
  --body "Tested https://github.com/EECSB/ChargeMaster.NET/commit/$revision. Read-only observations are in the attached report. Battery programs and writes were not tested."
```

Adjust the model and outcome in the title and body. Run `gh pr view <PR-URL> --json url,baseRefName,headRefName,files` with the returned URL. Confirm that the pull request targets EECSB/ChargeMaster.NET, contains only the intended file and links to the tested revision. Return the URL and checks to the contributor. A failed or partial report is useful too.
