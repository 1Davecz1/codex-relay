using System.IO;

namespace SchoolClient.Services;

// Decides what a dropped or picked file is, and reads text/code files.
public static class AttachmentReader
{
    private const int MaxTextBytes = 200 * 1024;

    public static readonly string[] TextExtensions =
        { ".txt", ".json", ".cs", ".lua", ".md", ".js", ".ts", ".py", ".xaml", ".xml", ".html", ".css", ".csv", ".log" };
    public static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".bmp", ".gif" };

    public static bool IsText(string path) => TextExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());
    public static bool IsImage(string path) => ImageExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    public static FileAttachment ReadText(string path)
    {
        var info = new FileInfo(path);
        if (info.Length > MaxTextBytes) throw new IOException($"{info.Name} is larger than {MaxTextBytes / 1024} KB.");
        string content = File.ReadAllText(path); // detects UTF-8 / UTF-16 byte order marks
        if (content.Contains('\0')) throw new IOException($"{info.Name} isn't a text file.");
        return new FileAttachment { Name = info.Name, Content = content };
    }
}
