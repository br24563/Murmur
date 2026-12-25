# Murmur

Hold a key, say what you want, let go. Murmur does it in the apps on your Windows PC, using Claude, ChatGPT or Gemini.

> **Early version.** It uses your real mouse and keyboard and can make mistakes. Watch it, and start with harmless things.

## Get it
1. Open the latest green run of [Make the packages](../../actions/workflows/package.yml?query=branch%3Amain), and download **Murmur-win-x64.zip** at the bottom, or **Murmur-win-arm64.zip** for a PC with an ARM processor (Windows Settings, System, About says which). You need to be signed in to GitHub.
2. Unpack it anywhere (right-click, **Extract all**) and run `Murmur.exe`. Windows may warn that it does not know the app, because it is not signed.
3. Settings open. Press **Set up speech** (one download, 482 MB) and pick an AI.

Needs Windows 10 (2004) or 11.

| AI | What you need |
|---|---|
| Claude | [Claude Code](https://code.claude.com/docs/en/setup), signed in with your plan: `claude auth login` |
| ChatGPT | Codex 0.179 or 0.180, signed in with ChatGPT: `codex login` |
| Gemini | A [Google API key](https://aistudio.google.com/apikey). Google bills you; a Gemini subscription does not count |

## Use it
- **Talk:** hold right Ctrl (you can change it), speak, let go. "Open Notepad", "scroll down", "reply to Anna that I'm late". English for now.
- **Stop:** press any key, click, or move the mouse firmly. Holding the talk key also stops it.
- **Yes or No:** sending, paying, deleting, running commands and pressing Enter in most places wait for your click on Yes. This cannot be turned off. It goes by names and by what the window says. A button or menu item that Murmur does not know asks too, also when you said its name. What can still slip through: a harmless name that does something else, and links, tabs and list entries that do something but do not sound like it.
- **Follow up:** "no, the other one" works. It remembers the last six requests until you quit.
- **Type instead:** right-click the icon by the clock, then "Type a request".
- **Start with Windows:** off until you tick it in Settings. It then opens no window and waits by the clock.

Something does not work? See [Troubleshooting](docs/TROUBLESHOOTING.md). It also says how to remove Murmur completely.

It cannot use apps that run as administrator, and it cannot see pictures, only named buttons and text.

## What leaves your PC
Simple commands such as "scroll down" need no AI. For the rest, the AI you chose gets your words, recent requests, the names of your installed apps, the names of buttons and fields on screen, and the window's text when a request needs reading. Your voice stays on this PC. Murmur itself collects nothing. A log of errors, never your words, is in `%LOCALAPPDATA%\Murmur\logs`.

With Claude, one very small request goes out when Murmur starts, also when Windows starts it, so the first real one is quick. It counts toward your plan.

## For developers
```
dotnet build src/Murmur.App
dotnet test tests/Murmur.Core.Tests
```
Both work on Windows, Linux and Mac with the .NET 10 SDK; the app only runs on Windows. `Murmur.exe --check out` drives real Notepad with scripted answers and writes what happened. See [docs/DESIGN.md](docs/DESIGN.md).

Murmur contains code from OsmoDive and four other MIT projects. See [NOTICES.md](NOTICES.md).
