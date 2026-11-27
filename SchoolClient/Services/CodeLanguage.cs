namespace SchoolClient.Services;

// The language written after ``` , normalised ("csharp" and "c#" are the same) and as a label.
public static class CodeLanguage
{
    public static string Key(string language) => language.Trim().ToLowerInvariant() switch
    {
        "cs" or "csharp" or "c#" => "cs",
        "lua" or "luau" => "lua",
        "js" or "javascript" or "node" => "js",
        "ts" or "typescript" => "ts",
        "py" or "python" => "py",
        "ps1" or "powershell" or "pwsh" => "ps1",
        "xml" or "xaml" or "html" => "xml",
        "sql" => "sql",
        "json" => "json",
        "" or "text" or "txt" => "text",
        var other => other,
    };

    public static string Label(string language) => Key(language) switch
    {
        "cs" => "C#",
        "lua" => "Lua",
        "js" => "JavaScript",
        "ts" => "TypeScript",
        "py" => "Python",
        "ps1" => "PowerShell",
        "xml" => language.Trim().ToUpperInvariant(),
        "sql" => "SQL",
        "json" => "JSON",
        "text" => "Code",
        _ => language.Trim(),
    };
}
