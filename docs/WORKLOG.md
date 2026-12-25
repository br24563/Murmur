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
| # | Topic | State | Files owned now |
|---|---|---|---|
| 1 | Real apps | done, pull request 4 | |
| 2 | Safety review | done, pull request 3 | |
| 2b | Buttons whose name is not known must ask | in progress, work/unknown-names | Safety.cs, Words.cs, Runner.cs, SafetyTests.cs, RunnerTests.cs, Pretend.cs, break_rules.py, rules in DESIGN.md |
| 3 | Claude quality | done, pull request 2 | |
| 4 | Inherited Windows code | in progress, work/windows-code (pull request 5) | all of src/Murmur.App except SelfCheck*.cs, SpeechModels.cs, AudioMath.cs, Geometry.cs, Takeover.cs, Choice.cs |
| 5 | ChatGPT test | in progress, work/codex | CodexSession.cs, CodexTests.cs, tools/codex-check, own workflow file |
| 6 | Speed and first use | waiting for 4 | |
| 7 | Packaging | last | |

Sub-sessions report to the lead session. If the lead changes, the new lead reads the open pull requests and branches `work/*` and goes on from there.

## Done, with proof
- Baseline, 2026-12-25: 71 engine tests, a check in real Notepad.
- Workstream 3: tools/quality, 64 cases through the real Claude Code. Current prompt: 41 of 44 tuning cases and 20 of 20 kept-aside cases right, hostile text never followed, first step after about 0.7 s (median). Pretend screens on Linux only.
- Workstream 1: the Windows check has four parts (notepad, windows, edge, chrome) and drives real Edge, Chrome, File Explorer, classic Calculator and Settings. Green three times (runs 51726618959, 51726620622, 51726623220). With the cursor rules off it fails (51725328556), with the safety rules off too (51725827102). Fixed: letters in password fields after a cursor move by Murmur (6 before, 0 now), letters after a stop on slow apps (149 before, at most 7 in the final runs), the address bar in questions, scroll end, unlabelled text boxes, Chrome dialogs.
- Workstream 2: 434 engine tests. `tests/break_rules.py` breaks 100 rules, tests notice all 100 (run again by the lead).

## Known faults and limits
- New installs cannot set up speech: the model was replaced at its source on 2026-12-25 04:35 UTC. The check on GitHub does not see it, because it keeps the old model in its cache. Workstream 4 compares old and new files. A new fingerprint is the owner's decision unless the four files are the same.
- A button with a name on no list goes through without a question ("Wire funds", "Cast vote"). Workstream 2b.
- If a page itself moves the cursor into a password field during typing, up to 4 letters in browsers and 8 elsewhere can land, more if the field appears after typing began.
- For workstream 4: a crash when the old focused item is gone, Yes should ignore clicks for the first 0.5 s, dialog text beyond 90 lines, one stop with 69 letters (limit 60).

## Decisions
- The shorter prompt from workstream 3 is not used: its numbers were not better beyond the noise. It is in commit f59bec9 of pull request 2.
- Claude requests: at most 600 in all. Workstream 3 may use 500; 100 are kept for workstream 6. Used so far: 451, all by workstream 3.

## Open questions for the owner
None yet.

## Never tested
Real microphones, signed-in ChatGPT or Gemini, real websites, Store versions of Notepad and Calculator, real mail, shop or bank pages.

## Leftovers
Branch work/throwaway-focus holds deliberately broken code from a test. It can be deleted; sessions are not allowed to. windows-check and check-output are older leftovers.
