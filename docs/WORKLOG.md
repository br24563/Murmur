# Work log
Shared state of the reliability and safety work. Only the lead session edits this file. A fresh lead can go on from here alone.

## How this runs
- `main` is tested by hand by the owner, so it must always work. Every change: branch `work/<topic>`, pull request, green "Check on Windows", diff reviewed by the lead, then merge.
- One sub-session per workstream, at most 3 at once, no two editing the same files. Hand over at about 300k tokens. Reports under 200 words: what changed, proof, what is unverified.
- Bug: failing test, fix, passing test. Safety rule: break it on purpose and see a test notice.
- Never weaken the Yes questions, the password rule or the refusal of dangerous commands. No analytics, new outside services, secrets or personal details. Keep NOTICES.md, licenses/ and credit lines.
- Not without asking the owner: releases, repository settings, spending, contacting anyone, uploading a copy of the speech model, screenshots to the AI, hands-free listening, more languages, several requests at once.
- A problem the owner reports from hand testing goes first.

## Tools in a cloud session
.NET 10 without Docker running all the time (the image is allowed, builds.dotnet.microsoft.com is not):
```
(dockerd >/tmp/dockerd.log 2>&1 &); sleep 8
docker pull -q mcr.microsoft.com/dotnet/sdk:10.0
mkdir -p /opt/dotnet; c=$(docker create mcr.microsoft.com/dotnet/sdk:10.0); docker cp -q $c:/usr/share/dotnet/. /opt/dotnet/; docker rm $c
export PATH=/opt/dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
dotnet test tests/Murmur.Core.Tests && dotnet build src/Murmur.App
```
Pull requests: `gh pr create` does not work here. Push, then `gh api repos/br24563/Murmur/pulls -f title=... -f head=work/<topic> -f base=main -f body=...`.

Windows results: `gh api repos/br24563/Murmur/actions/jobs/<job id>/logs`. Result files may not be downloadable, so everything that matters must be printed.

## Workstreams
| # | Topic | Files it owns | State |
|---|---|---|---|
| 1 | Real apps | SelfCheck.cs, Screen.cs, WinHands.cs, Front.cs, Apps.cs, WindowsRules.cs, check.yml, a test page | in progress |
| 2 | Safety review | Safety.cs, Words.cs, Runner.cs, Step.cs, Router.cs, Sites.cs, their tests | in progress |
| 3 | Claude quality | Prompt.cs, a new folder tools/quality | in progress |
| 4 | Inherited Windows code | after 1 | waiting |
| 5 | ChatGPT test | after 1 | waiting |
| 6 | Speed and first use | after 3 and 4 | waiting |
| 7 | Packaging | last | waiting |

## Done
- Baseline, 2026-12-25: 71 engine tests pass on Linux, the app builds without warnings, the last Windows check on main has 0 failures.

## Decisions
- Claude requests: at most 600 in all. Workstream 3 may use 500; 100 are kept for workstream 6. Used so far: 0.

## Open questions for the owner
None yet.

## Never tested
Real microphones, signed-in ChatGPT or Gemini, any app except Notepad.
