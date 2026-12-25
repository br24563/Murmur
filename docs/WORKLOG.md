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
| 2b | Buttons whose name is not known ask | done, pull request 9 | |
| 3 | Claude quality | done, pull request 2 | |
| 4 | Inherited Windows code | done, pull request 5 | |
| 5 | ChatGPT test | done, pull request 8 | |
| 4b | One hang of the device check right after a screen change | in progress, work/screen-change | Overlay.cs, DeviceCheck.cs, devices.yml |
| 6 | Speed and first use | done, pull request 10 | |
| 6b | A new File Explorer window can briefly show another folder's entries | in progress, work/first-look | WinHands.cs, Screen.cs, Front.cs, Apps.cs, SelfCheck.Speed.cs, WindowsRules.cs |
| 7 | Packaging | done, pull request 12 | |
| - | New speech files | accepted by the owner | |

Sub-sessions report to the lead session. If the lead changes, the new lead reads the open pull requests and branches `work/*` and goes on from there.

## Done, with proof
- Baseline, 2026-12-25: 71 engine tests, a check in real Notepad.
- Workstream 3: tools/quality, 64 cases through the real Claude Code. Current prompt: 41 of 44 tuning cases and 20 of 20 kept-aside cases right, hostile text never followed, first step after about 0.7 s (median). Pretend screens on Linux only.
- Workstream 1: the Windows check has four parts (notepad, windows, edge, chrome) and drives real Edge, Chrome, File Explorer, classic Calculator and Settings. Green three times (runs 51726618959, 51726620622, 51726623220). With the cursor rules off it fails (51725328556), with the safety rules off too (51725827102). Fixed: letters in password fields after a cursor move by Murmur (6 before, 0 now), letters after a stop on slow apps (149 before, at most 7 in the final runs), the address bar in questions, scroll end, unlabelled text boxes, Chrome dialogs.
- Workstream 2: 434 engine tests. `tests/break_rules.py` breaks 100 rules, tests notice all 100 (run again by the lead).

- Workstream 4: talk key never stuck, AltGr, Yes counts only after half a second, whole questions in sight, downloads that go on, damaged model noticed, swapped mouse buttons. Own check "Check keys, microphone and bar" on x64 and ARM64. The microphone code was largely rewritten and never met a real microphone.
- Workstream 2b: a button or menu item asks unless its whole name is known to be harmless. The lead tried 154 risky names of its own: none got through on buttons and menu items (only Reply and Copy link are free). 124 rules broken on purpose, all noticed.
- Workstream 5: tools/codex-check asks the real codex.exe 0.179.0, 0.180.0 and 0.181.0-alpha.22 for every tool on Windows (run 51732467213, green three times). With normal settings the tools worked, with Murmur's settings nothing ran. Closed on the way: a second AI, the owner's notify program, a trusted project's MCP server, versions that were never checked. 0.181 is not listed, because it is a test version.
- Workstream 6: reading speech takes a quarter to two fifths less time (3 s of speech: about 225 ms before, 155 ms now, on GitHub's machine), the turn after Claude's process is replaced no longer waits for it, a File Explorer window counts only with its files, clearer first-use messages. Table in tools/quality/RESULTS.md and in the "speed" part of the Windows check.
- Workstream 7: "Make the packages" builds Murmur-win-x64.zip (75.6 MB) and Murmur-win-arm64.zip (70.1 MB) on every push to main, and a machine that did not build them starts each one. "Start with Windows" is off by default. docs/TROUBLESHOOTING.md quotes only messages that exist, a test checks it. The steps for a release are in the description of pull request 12; nothing was released.

## Known faults and limits
- A request right after a folder opens can start with another folder's list (run 51735987973). Workstream 6b.
- "Check keys, microphone and bar" hung once on main right after a screen change (run 51734410660). Not known yet whether Murmur can freeze there. Workstream 4b.
- Speech model: on 2026-12-25 the source stored the same model in two files instead of one, which stopped new installs. The owner accepted the new files that day. Murmur now pins each unpacked file, so a repack no longer matters, but another split or a new model would stop new installs again. A lasting fix is a copy in this project's own releases: needs the owner's yes. Any edit of SpeechModels.cs drops the model cache of the check.
- Links in languages that no list knows ("Köp nu") and unknown names on tabs, rows, checkboxes and radios do not ask.
- If a page itself moves the cursor into a password field during typing, up to 4 letters in browsers and 8 elsewhere can land, more if the field appears after typing began.

## Decisions
- The shorter prompt from workstream 3 is not used: its numbers were not better beyond the noise. It is in commit f59bec9 of pull request 2.
- Claude requests: at most 600 in all. Workstream 3 may use 500; 100 are kept for workstream 6. Used: 536 (451 by workstream 3, 85 by workstream 6). Nothing left to do needs more.
- The plan's 5-hour usage limit ended two sessions once (05:07 UTC). They go on when told to after the reset. Push after each step.

## Open questions for the owner
None yet.

## Never tested
A real sign-in with "Start with Windows" on, the SmartScreen warning, real microphones, signed-in ChatGPT or Gemini, real websites, Store versions of Notepad and Calculator, real mail, shop or bank pages.

## Leftovers
Branches work/throwaway-* and work/codex-try hold test code that must not be merged. They can be deleted; sessions are not allowed to. windows-check and check-output are older leftovers.
