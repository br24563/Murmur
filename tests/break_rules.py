#!/usr/bin/env python3
"""Breaks each safety rule on purpose, one at a time, in a copy of the code, and checks that a test notices.

    python3 tests/break_rules.py            all rules, about 4 minutes
    python3 tests/break_rules.py password   only rules with this word in their name

Needs dotnet on the PATH. The working folder is never changed. Ends with 1 if a broken rule went unnoticed.
"""
import concurrent.futures, pathlib, queue, re, shutil, subprocess, sys, tempfile

ROOT = pathlib.Path(__file__).resolve().parent.parent
S, R, W = "Safety.cs", "Runner.cs", "Words.cs"
# Name of the rule, file, the text that holds it, what it becomes.
RULES = [
    ("risky words ask", S, 'if (Risky.IsMatch(v) || Words.Risky(v)', 'if (Words.Risky(v)'),
    ("risky words in other languages ask", S, 'if (Risky.IsMatch(v) || Words.Risky(v)', 'if (Risky.IsMatch(v)'),
    ("more risky button words ask", S, '(!list && RiskyButton.IsMatch(v))', 'false'),
    ("those words stay free in lists", S, '(!list && RiskyButton.IsMatch(v))', 'RiskyButton.IsMatch(v)'),
    ("names are read without tricks", S, 'new[] { label, plain, Name(label), Name(label).Replace(" ", "") }', 'new[] { label }'),
    ("a split word is read as one", S, ', Name(label).Replace(" ", "") })', ' })'),
    ("a hyphen counts as a space", S, 'plain, Name(label), Name', 'plain, Name'),
    ("spaced letters ask", S, '{4,}", O);', '{400,}", O);'),
    ("letters of two alphabets ask", S, 'if (Mixed(t.Label)) return', 'if (false) return'),
    ("look-alike letters are read as Latin", W, 'Twins.IndexOf(c) is >= 0 and var i', 'Twins.IndexOf(c) is >= 1000 and var i'),
    ("invisible characters are left out", W, 'if (Rune.GetUnicodeCategory(r) is not (UnicodeCategory.Format or UnicodeCategory.Control)) b', 'b'),
    ("signs ask", S, '? null : "I can\'t tell what it does.";', '? null : null;'),
    ("everyday signs are free", S, 'private const string Signs = "+-', 'private const string Signs = "-'),
    ("names in other alphabets ask", S, 'return "I can\'t read its name.";', 'return null;'),
    ("cut names ask", S, '? "Its name goes on, but I can\'t see the rest." : null', '? null : null'),
    ("no name asks", S, 'if (t.Label.Trim().Length == 0) return', 'if (false) return'),
    ("unknown kinds of control ask", S, '&& !IsList(t.Role))\n            return', '&& !IsList(t.Role) && false)\n            return'),
    ("a price on a button asks", S, 't.Role is "button" && Price', 'false && Price'),
    ("switches in Settings ask", S, '&& SystemApps.IsMatch(bundle)) return', '&& false) return'),
    ("closing a window asks", S, 't.Role == "window button" && !Words.Sizes(name)', 'false'),
    ("run buttons ask in code apps", S, 'if (RunsCode(bundle) && (Runs', 'if (false && (Runs'),
    ("OK and Yes ask", S, 'if (Words.Answers(answer) || (', 'if (('),
    ("Next and Save ask when it matters", S, '&& Decides(answer, around))', '&& false)'),
    ("Next and Save are free when it does not", S, '&& Decides(answer, around))', '&& true)'),
    ("a Cancel near an answer counts", S, 'return around.Targets.Any(t => Acts(t.Role) && Words.Cancels(Name(t.Label))) ||', 'return'),
    ("a window that cannot be read counts", S, 'is not { Count: > 0 } prose) return true;', 'is not { Count: > 0 } prose) return false;'),
    ("a price near an answer counts", S, '(price && Price.IsMatch(line)) || Weighty', 'Weighty'),
    ("unknown names ask", S, 'if (t.Role is "button" or "menuitem") return', 'if (false) return'),
    ("known names are free", S, 'if (Known(t, name, bundle)) return', 'if (false) return'),
    ("Open and Start are not known", W, '        go|done|save|', '        open|start|go|done|save|'),
    ("only the whole name is known", W, 'HarmlessAloneRx = Whole([.. HarmlessAlone])', 'HarmlessAloneRx = Pattern([.. HarmlessAlone])'),
    ("a known name with an unknown tail asks", W, 'HarmlessRx = Whole([.. HarmlessNames])', 'HarmlessRx = Whole([.. HarmlessNames.Select(n => n + "*")])'),
    ("a number can be a bet", W, 'HarmlessAloneRx.IsMatch(name) || CountsRx', 'HarmlessAloneRx.IsMatch(Regex.Replace(name, @" \\d+$", "")) || CountsRx'),
    ("only known things are shown", W, '(show|hide|view|see|open|close|expand|collapse|toggle) (the )?({Parts})', '(show|hide|view|see|open|close|expand|collapse|toggle) (the )?.*'),
    ("one digit is not a vote", S, '^(\\d|\\p{IsGreek})$', '^.?(\\d|\\p{IsGreek})$'),
    ("Open is free only before a dialog", S, '^(?i)open(\\.\\.\\.|…)$', '^(?i)open'),
    ("a title after Play is free only in a player", S, '&& Players.IsMatch(bundle)', ''),
    ("Clear is free only in a calculator", S, '&& Calculators.IsMatch(bundle)', ''),
    ("Settings cards are free only in Settings", S, 'bundle.Equals("SystemSettings.exe", StringComparison.OrdinalIgnoreCase) && t.Label', 't.Label'),
    ("a Settings card lists what is on it", S, "t.Label.Contains(',') && ", ''),
    ("a day or number near a Cancel asks", S, ' || Words.Counts(answer)', ''),
    ("links that sound like acting ask", S, 'if (Words.Orders(name, t.Role == "listitem" ? 2 : 5) || ', 'if ('),
    ("orders in other languages ask", W, ' || OrdersElsewhereRx.IsMatch(Fold(plain))', ''),
    ("long links are titles", S, '"listitem" ? 2 : 5)', '"listitem" ? 2 : 50)'),
    ("long list items are titles", S, '"listitem" ? 2 : 5)', '"listitem" ? 5 : 5)'),
    ("a link beside a Cancel asks", S, ' || BesideCancel(t, around?.Targets ?? [])', ''),
    ("a link beside a Cancel is looked at again", R, ' || Safety.BesideCancel(target, sight.Targets)', ''),
    ("beside means beside", S, 'Enumerable.Range(i - 2, 5)', 'Enumerable.Range(i - 9, 19)'),
    ("an unknown name says so", S, 'Click($"I don\'t know what this {(t.Role == "button" ? "button" : "menu item")} does.")', 'Click()'),
    ("an unknown name quotes only what matters", S, 'Concat(weighty ? [] : prose)', 'Concat(prose)'),
    ("a link question says why", S, 'Click(t.Role == "link" ? "This link may do more than open a page." : "It may do more than show something.")', 'Click()'),
    ("the question says what it is about", S, '|| Words.Counts(answer)) && Decides(answer, around))) return new Verdict.Confirm(Click() + About(around))', '|| Words.Counts(answer)) && Decides(answer, around))) return new Verdict.Confirm(Click())'),
    ("a pay question shows the amount", S, 'price is null ? null : $"It says', 'true ? null : $"It says'),
    ("a long name shows its risky word", S, '? 60 : 240;', '? 60 : 60;'),
    ("a name cannot close the quotes", S, ".Replace('“', '\\'').Replace('”', '\\'')", ''),
    ("a control that is gone is refused", S, 'new Verdict.Deny("That control is gone.")', 'new Verdict.Allow()'),
    ("no password by its kind", S, 'field.Role == "password" || (', '('),
    ("no password by its name", S, 'field.Role == "password" || (field.IsField', 'field.Role == "password" || (false && field.IsField'),
    ("password: no typing", S, 'if (Secret(field)) return', 'if (false) return'),
    ("password: no keys", S, 'if (focus is not null && Secret(focus)', 'if (focus is not null && false'),
    ("password: not even a click for typing", R, 'if (Safety.Secret(field)) throw', 'if (false) throw'),
    ("password: focus is read again before typing", R, 'if (asks ? !Safety.Same(now, focus) : now?.Role != focus?.Role || now?.Label != focus?.Label) throw', 'if (asks && !Safety.Same(now, focus)) throw'),
    ("no typing into nothing", S, 'if ((target ?? focus) is not { } field) return new Verdict.Deny("I can\'t see where that would be typed.");', 'if ((target ?? focus) is not { } field) return new Verdict.Allow();'),
    ("dangerous commands are refused", S, 'if (Dangerous(t.Text) || Dangerous(around?.Typed + t.Text))', 'if (false)'),
    ("pieces of a command count together", S, '|| Dangerous(around?.Typed + t.Text)', ''),
    ("single keys count as typing", R, 'if (letter is not null) Typed(sight, letter);', ''),
    ("a command spelled with keys is refused", R, 'is Verdict.Deny no) throw', 'is Verdict.Deny no && false) throw'),
    ("a command with tricks in it is refused", S, '.Normalize(NormalizationForm.FormKC);\n        plain', ';\n        plain'),
    ("return on a dangerous line is refused", R, 'if (Safety.RunsDanger(fields, focus, sight.Exe)) throw', 'if (false) throw'),
    ("control characters are refused", S, 'if (t.Text.Any(c => char.IsControl(c)', 'if (t.Text.Any(c => false'),
    ("typing in code apps asks", S, 'if (RunsCode(bundle, field))\n', 'if (false)\n'),
    ("code apps: too long is refused", S, 'if (Core.Text.Count(t.Text) > 300)', 'if (false)'),
    ("code apps: hidden characters are refused", S, 'if (t.Text.EnumerateRunes().Any(Hidden)) return', 'if (false) return'),
    ("consoles and Run boxes count as code", S, 'RunsCode(bundle) || (field is not null &&', 'RunsCode(bundle) || (false &&'),
    ("an app without a name counts as code", S, 'bundle.Length == 0 || CodeApps', 'CodeApps'),
    ("several lines ask", S, "if (t.Text.Any(Core.Text.IsNewline) || t.Text.Contains('\\t')) return", "if (false) return"),
    ("a tab in text is a step of its own", R, "rest.IndexOfAny(['\\t', '\\n'])", "rest.IndexOfAny(['\\n'])"),
    ("a tab in text asks", S, " || t.Text.Contains('\\t')) return", ") return"),
    ("a keyboard that moves late is waited for", R, "if (!can || (clicked", "if (true || (clicked"),
    ("after a key that moves it", R, 'if (k.Keys[^1] is "tab" or "return" or "escape" ||', 'if (k.Keys[^1] is "escape" ||'),
    ("after a click that moves it", R, "job.Moved = (true, null, target);", ""),
    ("after a line break or tab inside text", R, '!now.IsField : !same) throw', '!now.IsField : false) throw'),
    ("after a tab inside text that moved nothing", R, 'same && focus.Role != "textarea" || !now', '!now'),
    ("after a tab inside text into a console", R, 'if (!same && Safety.Check(', 'if (false && Safety.Check('),
    ("a line break or tab into a password field", R, "if (Safety.Secret(now)) throw", "if (false) throw"),
    ("Run box and power menu are refused", S, 'if (Shut.TryGetValue(combo, out var shut)) return', 'if (Shut.TryGetValue(combo, out var shut) && false) return'),
    ("system keys say what they do", S, 'if (Doors.TryGetValue(combo, out var door)) return', 'if (Doors.TryGetValue(combo, out var door) && false) return'),
    ("reload asks when text would be lost", S, 'around is { Filled: false }', 'true'),
    ("reload looks at the fields", R, 'Safety.Filled(await hands.Fields(token))', 'false'),
    ("ctrl+c asks in a terminal", S, 'if (combo == "ctrl+c" && Terminals', 'if (false && Terminals'),
    ("paste asks outside a field", S, 'return !code && focus?.IsField == true ?', 'return !code ?'),
    ("paste asks in code", S, 'return !code && focus?.IsField == true ?', 'return focus?.IsField == true ?'),
    ("return asks", S, 'if (!code && focus?.Role == "search") return', 'if (true) return'),
    ("return in a search is free", S, 'if (!code && focus?.Role == "search") return', 'if (false) return'),
    ("single keys ask outside a field", S, 'combo != "forwarddelete" && !code && focus?.IsField == true', 'combo != "forwarddelete" && !code'),
    ("single keys ask in code", S, 'combo != "forwarddelete" && !code && focus', 'combo != "forwarddelete" && focus'),
    ("function keys ask", S, 'if (keys.Count == 1 && types && combo', 'if (keys.Count == 1 && combo'),
    ("a key question names what has the keyboard", S, 'var on = focus is { IsField: false } ?', 'var on = false ?'),
    ("unknown steps are refused", S, 'default: return new Verdict.Deny("I don\'t know that step.");', 'default: return new Verdict.Allow();'),
    ("terminals and installers ask to open", S, 'if (GuardedApps.IsMatch(app)', 'if (false && GuardedApps.IsMatch(app)'),
    ("installers ask to open", S, "(un)?install|", "nothing|"),
    ("an app you did not name asks", S, 'return named ? new Verdict.Allow() : new Verdict.Confirm($"Open', 'return true ? new Verdict.Allow() : new Verdict.Confirm($"Open'),
    ("only addresses you say", S, 'return new Verdict.Deny("I only open addresses you say.");', 'return new Verdict.Allow();'),
    ("only addresses you say, in the engine", R, "if (w.Site.Contains('.') && Safety.SaidAddress", "if (false && Safety.SaidAddress"),
    ("search words you did not say ask", S, 'if (named && spoken &&', 'if (named &&'),
    ("hidden search words ask", S, 'if (named && spoken && !query.EnumerateRunes().Any(Hidden))', 'if (named && spoken)'),
    ("a No ends it", R, 'return yes ? true : throw new Halt("Okay, I left that.");', 'return true;'),
    ("stopping beats a Yes", R, 'var yes = await Ask(c.Text, token);\n                token.ThrowIfCancellationRequested();', 'var yes = await Ask(c.Text, token);'),
    ("two questions keep a distance", R, 'if (lastYes is { } last && clock() - last < 0.8)', 'if (lastYes is { } last && false)'),
    ("after a Yes: same message", R, 'SequenceEqual(now.Select(f => (f.Field.Role, f.Field.Label, f.Text)))) return', 'SequenceEqual(now.Select(f => (f.Field.Role, f.Field.Label, f.Text))) && false) return'),
    ("after a Yes: same amount, question and title", R, 'if (!Safety.Stakes(words).SequenceEqual(Safety.Stakes(await hands.Words(token)))) return', 'if (false) return'),
    ("after a Yes: same title", S, '[.. words.Take(1).Select', '[.. words.Take(0).Select'),
    ("after a Yes: same button in the same place", R, 'return still is null || await still() ? null', 'return true ? null'),
    ("after a Yes: same place", S, ' && Math.Abs(a.Rect.X - b.Rect.X) <= 3 && Math.Abs(a.Rect.Y - b.Rect.Y) <= 3;', ';'),
    ("after a Yes: same neighbours", R, ' && Near(was, at).SequenceEqual(Near(now, still));', ';'),
    ("after a Yes on a key: same field", R, 'if (asks ? !Safety.Same(now, focus) : ', 'if (asks ? false : '),
    ("one of several is not guessed", R, 'all.Count == 1 ? all[0] : null', 'all.Count > 0 ? all[0] : null'),
    ("the front window is checked", R, 'if (!hands.IsFront(sight)) throw', 'if (false) throw'),
    ("a send question shows who and what", R, 'Safety.Sends(target.Label) ? Safety.SendDetail(fields) : null', 'null'),
    ("a send question shows copies", S, 'All(Words.Copies))', 'null as string)'),
    ("a question shows no password", S, 'f.Text.Trim().Length > 0 && !Secret(f.Field)).ToList()', 'f.Text.Trim().Length > 0).ToList()'),
    ("a return question shows its own field", R, 'Safety.SendDetail(fields, focus, ', 'Safety.SendDetail(fields, null, '),
    ("a failure is quoted for the AI", R, 'way: " + Prompt.Quote(miss.Message, 160)', 'way: " + miss.Message'),
    ("the name must fit the number", R, 'if (!Step.Names(line, sight.Targets[c.N - 1], sight.Targets))', 'if (false)'),
]

def dotnet(folder, *args):
    return subprocess.run(["dotnet", *args], cwd=folder, capture_output=True, text=True)

def main():
    wanted = [r for r in RULES if len(sys.argv) < 2 or sys.argv[1].lower() in r[0].lower()]
    source = {f: (ROOT / "src/Murmur.Core" / f).read_text(encoding="utf-8") for f in (S, R, W)}
    stale = [n for n, f, old, _ in wanted if source[f].count(old) != 1]
    if stale:
        sys.exit("These rules are not in the code as written here any more, so update this list:\n  " + "\n  ".join(stale))
    with tempfile.TemporaryDirectory() as temp:
        copies = queue.Queue()
        for n in range(4):
            copy = pathlib.Path(temp) / str(n)
            for part in ("src/Murmur.Core", "tests/Murmur.Core.Tests"):
                shutil.copytree(ROOT / part, copy / part, ignore=shutil.ignore_patterns("bin", "obj"))
            for extra in ROOT.glob("Directory.*"):
                shutil.copy(extra, copy)
            copies.put(copy)

        def test(copy):
            built = dotnet(copy, "build", "tests/Murmur.Core.Tests", "-v", "q", "-nodeReuse:false")
            if built.returncode:
                return "does not build: " + next((l for l in built.stdout.splitlines() if "error" in l), "")[-150:]
            run = dotnet(copy, "test", "tests/Murmur.Core.Tests", "--no-build")
            count = re.search(r"Failed:\s+(\d+)", run.stdout)
            return int(count[1]) if count else "the tests did not run"

        def broken(rule):
            name, file, old, new = rule
            copy = copies.get()
            try:
                path = copy / "src/Murmur.Core" / file
                path.write_text(source[file].replace(old, new), encoding="utf-8")
                result = test(copy)
                path.write_text(source[file], encoding="utf-8")
                return name, result
            finally:
                copies.put(copy)

        first = copies.get(); whole = test(first); copies.put(first)
        if whole != 0:
            sys.exit(f"The tests must pass before a rule is broken: {whole}")
        with concurrent.futures.ThreadPoolExecutor(4) as pool:
            results = []
            for name, result in pool.map(broken, wanted):
                results.append(result)
                print(f"{'noticed by ' + str(result) if isinstance(result, int) and result else 'NOT NOTICED' if result == 0 else 'ERROR ' + result:14} {name}", flush=True)
    bad = sum(not (isinstance(r, int) and r > 0) for r in results)
    print(f"{len(results)} rules broken, {bad} not noticed")
    sys.exit(1 if bad else 0)

main()
