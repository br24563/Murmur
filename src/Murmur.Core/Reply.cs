// Adapted from OsmoDive (MIT, Copyright (c) 2026 Shrey Vaughn). See NOTICES.md.
namespace Murmur.Core;

/// <summary>Turns pieces of a reply into whole lines and leaves out think blocks, whose words could look like steps.</summary>
internal sealed class Reply
{
    private string text = "";
    private bool thinking;

    public List<string> Add(string more)
    {
        text += more;
        var output = new List<string>();
        int cut;
        while ((cut = text.IndexOf('\n')) >= 0)
        {
            if (Keep(text[..cut]) is { } line) output.Add(line);
            text = text[(cut + 1)..];
        }
        return output;
    }

    public List<string> End()
    {
        var left = text; text = "";
        return left.Length == 0 ? new() : Keep(left) is { } l ? new() { l } : new();
    }

    private string? Keep(string line)
    {
        var rest = line; var said = ""; var hid = false;
        while (true)
        {
            if (thinking)
            {
                hid = true;
                var end = rest.IndexOf("</think>", StringComparison.Ordinal);
                if (end < 0) break;
                thinking = false; rest = rest[(end + 8)..];
            }
            else if (rest.IndexOf("<think>", StringComparison.Ordinal) is var start and >= 0)
            {
                said += rest[..start]; thinking = true; rest = rest[(start + 7)..];
            }
            else if (rest.IndexOf("</think>", StringComparison.Ordinal) is var close and >= 0)
            {
                // Some models leave out the opening mark.
                hid = true; said = ""; rest = rest[(close + 8)..];
            }
            else { said += rest; break; }
        }
        return hid && Text.TrimSpaces(said).Length == 0 ? null : said;
    }
}
