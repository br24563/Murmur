# When something does not work

Words in “curly quotes” are what Murmur itself says. Three dots stand for a part that changes. **Settings** means a left click on the Murmur icon by the clock. If you do not see it, press the small arrow next to the clock.

## Windows warns about the app
Murmur is not signed, because a certificate costs money, so Windows does not know who made it. Only go on if you downloaded it from this project's own page. In the blue window choose **More info**, then **Run anyway**. On a work or school PC this may be blocked, and then only the people who manage it can allow it.

## The talk key does nothing
- Is the Murmur icon by the clock? If not, start `Murmur.exe`.
- Hold the key alone, without another key, for longer than a short tap. Start speaking as you press it.
- Another app may use the same key. Pick another key in Settings.
- “The talk key does not work: Windows did not let Murmur see it (error ...). Quit Murmur and open it again.” Do that: right-click the icon, **Quit Murmur**, start it again.
- Nothing reaches Murmur while the lock screen or a Windows question about administrator rights is open, or while an app that runs as administrator is in front.

You can always right-click the icon and choose **Type a request**.

## It does not hear me
- “No microphone found. Connect one, or turn it on in Windows Settings, and try again.”
- “Windows did not open the microphone. In Windows Settings, Privacy & security, Microphone, let desktop apps use it.” Both switches there must be on: the one for the microphone and the one for desktop apps.
- “I did not catch that. Try again.” It heard something, but no words. Check in Settings that the right microphone is picked, and look at its volume in Windows Settings, System, Sound.
- “That was longer than two minutes, so I stopped listening. Let go of the key and try again.”

## Speech does not set up
- “Could not download the speech model. Check the internet connection and try again; it goes on where it stopped.”
- “This network sent a web page instead of the speech model. If it wants you to sign in to use the internet, do that in a browser and try again.”
- “Not enough free disk space for the speech model. It needs about ... MB on ... Make room and try again.”
- “The speech download was replaced at its source since this Murmur was made, so I did not use it. Get the newest Murmur and try again.” Murmur only takes the exact file it was tested with. The file it downloads from has changed since. Trying again does not help, only a newer Murmur does. Until then you can type requests.
- “The speech model could not load. Set it up again in Murmur's settings.”

## Claude, ChatGPT or Gemini is not ready
Settings shows the state of each one, and what to do. The commands go into PowerShell: press Start and type `PowerShell`.

| AI | What Murmur says | What to do |
|---|---|---|
| Claude | “Claude Code is not installed. Settings shows how to get it, or choose another AI there.” | Copy the command from Settings |
| Claude | “Claude is not signed in. In PowerShell run  claude auth login  and try again.” | Run it and sign in with your Claude plan |
| Claude | “Your Claude Code does not fit this Murmur. In PowerShell run  claude update  and try again.” | Run it |
| ChatGPT | “Codex is not installed. Install it and sign in with ChatGPT, or choose another AI in Settings.” | Install one of the versions Settings names, then run `codex login` |
| ChatGPT | “Codex is not signed in with ChatGPT. Open PowerShell and run: codex login” | Run it and choose ChatGPT, not an API key |
| ChatGPT | “Murmur is checked with Codex ..., so I did not start it.” | Install one of the versions it names. Codex can run commands on your PC, and Murmur only starts versions where it is known how to switch that off |
| Gemini | “Add your Google API key in Settings, or choose another AI there.” | Get a key with the link in Settings |
| Gemini | “Google did not accept the API key. Check it in Settings.” | Copy the key again, all of it |
| Gemini | “Your Google account reached its limit for ... Wait a little. Some models need billing turned on.” | Wait, or turn on billing at Google |

## “That app runs as administrator, so Windows blocks Murmur from controlling it.”
Windows protects such apps from all others. Close the app and start it the normal way, without **Run as administrator**. Do not start Murmur as administrator to get around it.

## It asks a lot of questions
That is on purpose, and it cannot be turned off. Sending, paying, deleting, running commands and pressing Enter in most places wait for your Yes. So does every button Murmur does not know: “I don't know what this ... does.” It cannot tell a harmless unknown button from one that sends money. Read the question, and choose No when it is not what you wanted.

A question without an answer counts as No after one minute. The Escape key is No too.

## A request stopped by itself
- “Stopped”: a key, a click or a firm mouse move stops it. That can be a bumped desk or a mouse that drifts. Take your hands off while it works.
- “The window changed while I was asking.” or something like it: the screen was not the same any more after your Yes, so Murmur did nothing. Ask again.
- “I was not getting any further, so I stopped.” Ask for a smaller part of the job.
- “I never type into password fields.” Type passwords yourself.
- It also stops when the PC locks or goes to sleep.

## It typed or clicked wrong
Press any key to stop it. Then use Undo in that app (Ctrl+Z). Murmur sees names of buttons and text, not pictures, so it can pick the wrong one of two that are named alike. Say the name that is on the button, or say which window you mean. Before you talk, click into the app it is about.

## The bar is on the wrong screen
The bar shows at the bottom of the screen with the app you used last, not of your main screen. Click into an app on the screen you want, then hold the talk key. It does not move while a request runs.

## Reporting a problem
The log is `app.log` in `%LOCALAPPDATA%\Murmur\logs`. Paste that into the address line of File Explorer. An older part may be next to it as `app.1.log`.

It holds the time, the Murmur and Windows version, and what failed and where in the program. Murmur never writes into it what you said, what it typed, or what was on the screen. Two things to look for before you send it: file paths can hold your Windows user name, and when Claude Code stops, its last error lines are copied as it wrote them.

Send the log, what you wanted, what happened instead, which app it was in, and the AI you use. Do not send your Google key or anything private from the screen.

## Remove Murmur completely
1. In Settings, turn off **Start with Windows**, and press **Remove key** if you saved a Google key.
2. Right-click the icon by the clock and choose **Quit Murmur**.
3. Delete the folder with `Murmur.exe`.
4. Delete the folder `%LOCALAPPDATA%\Murmur`. It holds your settings, the log and the speech model.

If Murmur is already gone and you skipped step 1:
- **Start with Windows:** press Windows+R, type `regedit`, go to `HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run` and delete only the entry `Murmur`.
- **Google key:** open **Credential Manager** from the Start menu, then **Windows Credentials**, and remove `Murmur: Gemini API key`. You can also delete the key at Google.
- **Screen reader flag:** while Murmur runs, it tells Windows that a screen reader is present, so that browsers show it their buttons. It takes that back when it quits. If it was ended by force, sign out of Windows once.

Claude Code and Codex are programs of their own. Remove them in Windows Settings, or keep them.
