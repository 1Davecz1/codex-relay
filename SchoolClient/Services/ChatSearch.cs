namespace SchoolClient.Services;

// Sidebar search. Every word typed must appear in the title, a date, a message or an attached file name.
public static class ChatSearch
{
    public static bool Matches(ChatSession chat, string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.All(word => Contains(chat, word));
    }

    private static bool Contains(ChatSession chat, string word)
    {
        bool Has(string text) => text.Contains(word, StringComparison.CurrentCultureIgnoreCase);

        if (Has(chat.Title)) return true;
        foreach (var date in new[] { chat.CreatedAt, chat.UpdatedAt })
            if (Has(date.ToString("dd.MM.yyyy")) || Has(date.ToString("yyyy-MM-dd")) || Has(date.ToString("d.M.yyyy"))) return true;
        return chat.Messages.Any(m => Has(m.Content) || m.Files.Any(f => Has(f.Name)));
    }
}
