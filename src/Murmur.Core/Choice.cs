namespace Murmur.Core;

/// <summary>The AI the owner picked.</summary>
public enum Choice { Claude, ChatGPT, Gemini }

public enum Setup { Ready, SignedOut, Missing }

public static class Choices
{
    public static string Needs(this Choice c) => c switch
    {
        Choice.Claude => "Your Claude plan, through Claude Code",
        Choice.ChatGPT => "Your ChatGPT plan, through Codex",
        _ => "Your own Google API key, billed by Google",
    };

    /// <summary>What to do when it is not ready, or null when it is.</summary>
    public static string? Help(this Choice c, Setup s) => (c, s) switch
    {
        (_, Setup.Ready) => null,
        (Choice.Claude, Setup.Missing) => "Install it: in PowerShell run  irm https://claude.ai/install.ps1 | iex  and then, in a new PowerShell window,  claude auth login",
        (Choice.Claude, _) => "In PowerShell run  claude auth login",
        (Choice.ChatGPT, Setup.Missing) => "Install Codex 0.179 or 0.180 from OpenAI, then in PowerShell run  codex login  and sign in with ChatGPT",
        (Choice.ChatGPT, _) => "In PowerShell run  codex login  and sign in with ChatGPT, not an API key",
        _ => "Add your Google API key below",
    };

    /// <summary>Two brains: one for ordinary turns and a stronger one for hard ones.</summary>
    public static (IBrain Fast, IBrain Strong) Brains(this Choice c, string folder, IReadOnlyList<string> apps, string? key) => c switch
    {
        Choice.Claude => (new ClaudeSession(ClaudeSession.QuickModel, true, folder, apps), new ClaudeSession(ClaudeSession.StrongModel, false, folder, apps)),
        // Codex picks the model for the plan.
        Choice.ChatGPT => (new CodexSession("medium", folder, apps), new CodexSession("high", folder, apps)),
        _ when string.IsNullOrEmpty(key) => throw new BrainError("Add your Google API key in Settings, or choose another AI there."),
        _ => (new GeminiSession(GeminiSession.QuickModel, key, apps), new GeminiSession(GeminiSession.StrongModel, key, apps)),
    };

    /// <summary>Asks the installed programs whether they are signed in. Uses none of a plan.</summary>
    public static Task<Setup> Check(this Choice c, bool hasKey) => Task.Run(() =>
    {
        switch (c)
        {
            case Choice.Claude:
                string? claude;
                try { claude = ClaudeSession.Executable(); } catch (BrainError) { claude = null; }
                if (claude is null) return Setup.Missing;
                // An older Claude Code without this command counts as ready; a request then says what is wrong.
                return (CodexSession.Run(claude, ["auth", "status"], true) ?? "").Replace(" ", "").Contains("\"loggedIn\":false") ? Setup.SignedOut : Setup.Ready;
            case Choice.ChatGPT:
                if (CodexSession.Executable() is not { } codex) return Setup.Missing;
                // Only a ChatGPT login counts. An API key sign-in would bill each request.
                return (CodexSession.Run(codex, ["login", "status"], true) ?? "").Contains("ChatGPT") ? Setup.Ready : Setup.SignedOut;
            default: return hasKey ? Setup.Ready : Setup.Missing;
        }
    });
}
