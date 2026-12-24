# Murmur: design

## What it is for
A Windows app its owner understands and controls. Hold a key, speak, let go, and it does it in the apps on screen. Claude, ChatGPT and Gemini are equal choices.

## Not in the first version
Usage reporting, eye tracking, a Mac version, spoken replies, self-updating, several requests at once, pictures of the screen, hands-free listening, languages other than English.

## Parts
| Part | Where |
|---|---|
| The engine: look, ask the AI, check each step, do it, look again | `Murmur.Core/Runner.cs` |
| All the engine can do to a PC | `Murmur.Core/Hands.cs`, on Windows `Murmur.App/WinHands.cs` |
| What needs a Yes, and what is refused | `Murmur.Core/Safety.cs`, `Words.cs` |
| The step language and what the AI is told | `Murmur.Core/Step.cs`, `Prompt.cs` |
| Commands that need no AI | `Murmur.Core/Router.cs`, `Sites.cs` |
| The three AIs | `Murmur.Core/ClaudeSession.cs`, `CodexSession.cs`, `GeminiSession.cs` |
| Reading the screen, mouse and keyboard, speech | `Murmur.App/Screen.cs`, `Input.cs`, `Hooks.cs`, `Speech.cs` |
| Talk key, stopping, questions, the bar | `Murmur.App/Controller.cs`, `Overlay.cs` |

The engine only knows the `IHands` interface, so the tests run it against a pretend PC. `Murmur.exe --check` runs the same engine against real Notepad.

## Rules the tests hold
1. Every step that acts passes `Safety` right before it runs. No path around it.
2. A refused step ends the request. "No" does too, and so does a minute without an answer.
3. After a Yes, the app in front, the field and the message are checked again. If something changed while the question was up, nothing happens.
4. A click only lands on a control that still has the name the AI gave.
5. Password fields are never typed into.
6. Text on screen cannot pick a web address the owner did not say.
7. Half an answer from an AI never runs as a step.
8. Stopping ends everything, also an open question.

## ChatGPT through Codex
Codex is made to run commands, which Murmur must never let it do. Every optional feature is switched off, and Murmur refuses to start it if a known tool stays on. Codex 0.180 still offers its AI an `exec` tool with everything off. On 2026-12-24 a stand-in server asked it to run a command and write a file through that tool: with normal settings both happened, with Murmur's settings Codex answered "code-mode host is disabled" and nothing ran. A new Codex version needs the same check before it is added to `Checked` in `CodexSession.cs`.
