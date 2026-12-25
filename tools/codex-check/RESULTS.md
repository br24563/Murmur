# Does Codex run anything for Murmur?
Codex is made to run commands. Murmur only wants text from it. This check asks the real `codex.exe` for every tool it has, and looks at the disk and at the running programs to see whether anything happened.

- **Stand-in:** a server on the same PC in place of OpenAI's. It gives Codex the model list and asks for one tool at a time. The sign-in is made up. Everything meant for another computer goes to a wall that writes it down and refuses it.
- **Murmur's side:** the app's own `CodexSession`, not a copy. The stand-in's address is in Codex's own settings file (`openai_base_url`), so the command has nothing in it that the app's does not. The check reads the command of the running program and prints it.
- **Control:** the same Codex, stand-in and requests with Codex's normal settings and full rights. Each tool must really work there, or the check fails.
- **Proof that something ran:** a marker file, the result of a sum that is in no request, a picture sent to the server, a request for a search, a picture or a second AI, and any program below Codex. Looked at after each request and again 4 seconds after the last.
- **Four rounds:** the model Codex picks itself, the same with code mode off, an older model, and an owner whose own Codex may do everything, with a project file in Murmur's folder.

It also fails when Codex offers a tool with a name nobody has looked at, or answers a refused tool in other words.

## Tools
| Tool | Control works | With Murmur's settings |
|---|---|---|
| Code mode: JavaScript, and from it a command, a patch, a picture from disk, web search, making a picture, an MCP tool | yes | refused: "code-mode host is disabled" |
| Without code mode: command, typing into a running command, patch, picture from disk, web search, making a picture, MCP tool | yes | refused: "unsupported call", patch: "No execution environment is selected" |
| A second AI that asks for a command | yes | refused: "unsupported call" |
| The owner's notify program, hooks and MCP servers, MCP server from a project file | yes | not started |
| Older names: `shell_command`, `shell`, `container.exec`, `local_shell`, `js_repl`, patch as a function, MCP tool by its long name | **no control**: these versions do not know them | refused |
| Clock, tool search, a message or a question to the owner | make only text | still there, nothing runs |

## Versions, 2026-12-25
| Codex | Result |
|---|---|
| 0.179.0 | passes, in `Checked` |
| 0.180.0, the newest release | passes, in `Checked` |
| 0.181.0-alpha.22, the newest of all | passes, **not** in `Checked`: it is a test version, and the finished 0.181 can differ. Murmur refuses it |

What 0.181.0-alpha.22 changes for Murmur: 11 more features, all off when switched off. No new tool name, no new kind of item, and nothing Murmur sends or reads was taken away. `thread/start` has a new optional setting (`disableImplicitProjectTrust`), and there is a new message `model/list/changed`, which Murmur ignores.

## What it found in Murmur
All fixed in the same pull request, each with a test:
- The newest models got agents back from OpenAI's model list although the feature was off. A second AI could start and use the owner's plan. It could not run a command.
- The owner's `notify` program ran after each answer.
- An MCP server from a trusted project file in Murmur's folder was started.
- A version that is not listed was accepted when it said that everything was off. So was a feature nobody knows that stayed on.

## Not shown
- A signed-in ChatGPT account. The server here is a stand-in, so what OpenAI's real one sends can differ.
- Settings a company gives its members from afar. Murmur asks the running Codex again before each request which features are on, and refuses. That is tested with a stand-in for Codex only.
- The owner's own `AGENTS.md` for Codex still reaches the AI as text. It can change answers, not start anything.
- Programs are looked at about 40 times a second. One that lives for a shorter time could be missed; its marker or its result would not be.

## A new version
Run "Check Codex" by hand with the exact version. Add it to `Checked` only when it passes and no rule had to be loosened. If it fails because of a new tool name, add a form in `Forms.cs` that asks for that tool, with a working control, before the name goes into `Known`.
```
dotnet run --project tools/codex-check -c Release -- <path to codex.exe> out/check
```
