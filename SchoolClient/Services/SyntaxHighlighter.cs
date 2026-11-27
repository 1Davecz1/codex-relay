using System.Text.RegularExpressions;

namespace SchoolClient.Services;

public enum TokenKind { Plain, Keyword, String, Comment, Number }

// Basic highlighting: comments, strings, numbers and keywords. Not a real parser.
public static class SyntaxHighlighter
{
    private const string CKeywords = "abstract async await bool break case catch char class const continue decimal default do double else enum export extends false final finally float for foreach from function get if import in int interface internal is let long namespace new null object out override private protected public readonly record ref return sealed set short static string struct super switch this throw true try typeof undefined using var virtual void while yield";
    private const string LuaKeywords = "and break continue do else elseif end false for function goto if in local nil not or repeat return then true until while";
    private const string PyKeywords = "and as assert async await break class continue def del elif else except False finally for from global if import in is lambda None nonlocal not or pass raise return True try while with yield";
    private const string SqlKeywords = "select from where insert into update delete join left right inner outer on group by order having and or not null as create table values set limit distinct count";

    public static List<(string Text, TokenKind Kind)> Tokenize(string code, string language)
    {
        string lang = CodeLanguage.Key(language);
        var keywords = new HashSet<string>(
            (lang switch { "lua" => LuaKeywords, "py" => PyKeywords, "sql" => SqlKeywords, "json" => "true false null", _ => CKeywords }).Split(' '),
            lang == "sql" ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        string comment = lang switch
        {
            "lua" => @"--\[\[[\s\S]*?(?:\]\]|$)|--[^\n]*",
            "py" or "ps1" or "sh" or "bash" or "shell" or "yaml" or "yml" or "toml" or "ruby" or "rb" => @"#[^\n]*",
            "sql" => @"--[^\n]*|/\*[\s\S]*?(?:\*/|$)",
            "xml" => @"<!--[\s\S]*?(?:-->|$)",
            "json" or "text" => @"(?!)", // no comments
            _ => @"//[^\n]*|/\*[\s\S]*?(?:\*/|$)",
        };
        var pattern = new Regex(
            $@"(?<comment>{comment})|(?<string>""(?:\\.|[^""\\\n])*""?|'(?:\\.|[^'\\\n])*'?|`[^`]*`?)|(?<number>\b\d+(?:\.\d+)?\b)|(?<word>[A-Za-z_]\w*)");

        var tokens = new List<(string, TokenKind)>();
        if (lang == "text") { tokens.Add((code, TokenKind.Plain)); return tokens; }

        int last = 0;
        foreach (Match m in pattern.Matches(code))
        {
            var kind = m.Groups["comment"].Success ? TokenKind.Comment
                     : m.Groups["string"].Success ? TokenKind.String
                     : m.Groups["number"].Success ? TokenKind.Number
                     : keywords.Contains(m.Value) ? TokenKind.Keyword : TokenKind.Plain;
            if (kind == TokenKind.Plain) continue;
            if (m.Index > last) tokens.Add((code[last..m.Index], TokenKind.Plain));
            tokens.Add((m.Value, kind));
            last = m.Index + m.Length;
        }
        if (last < code.Length) tokens.Add((code[last..], TokenKind.Plain));
        return tokens;
    }
}
