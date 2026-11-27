using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace SchoolClient.Services;

// Saved conversations: one JSON file per chat, saved_chats\chat_<GUID>.json
public static class ChatStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // keeps Czech letters and quotes readable in the file
    };

    public static string Folder { get; set; } = AppPaths.SavedChatsDir;

    public static List<ChatSession> LoadAll()
    {
        var list = new List<ChatSession>();
        if (!Directory.Exists(Folder)) return list;
        foreach (string file in Directory.GetFiles(Folder, "chat_*.json"))
        {
            try
            {
                var chat = JsonSerializer.Deserialize<ChatSession>(FileRetry.Run(() => File.ReadAllText(file)));
                // The id becomes part of a file name, so only a real GUID is accepted.
                if (chat != null && Guid.TryParse(chat.Id, out _)) list.Add(Repair(chat));
            }
            catch (Exception)
            {
                // Skip a damaged file instead of failing to start.
            }
        }
        return Sort(list);
    }

    // Fields written as null are replaced, so the rest of the app can rely on them.
    private static ChatSession Repair(ChatSession chat)
    {
        chat.Title ??= "New chat";
        chat.Model ??= "claude";
        chat.Messages = (chat.Messages ?? new()).Where(m => m != null).ToList();
        foreach (var m in chat.Messages)
        {
            m.Role ??= "user";
            m.Content ??= "";
            m.Images ??= new();
            m.Files ??= new();
        }
        return chat;
    }

    // Pinned chats first, then the rest; inside each group the most recently used chat is on top.
    public static List<ChatSession> Sort(IEnumerable<ChatSession> chats) =>
        chats.OrderByDescending(c => c.IsPinned).ThenByDescending(c => c.UpdatedAt).ToList();

    public static void Save(ChatSession chat)
    {
        Directory.CreateDirectory(Folder);
        string temp = FileFor(chat) + ".tmp";
        string json = JsonSerializer.Serialize(chat, Json);
        FileRetry.Run(() =>
        {
            File.WriteAllText(temp, json);
            File.Move(temp, FileFor(chat), overwrite: true);
        });
    }

    public static void Delete(ChatSession chat)
    {
        FileRetry.Run(() => File.Delete(FileFor(chat))); // does nothing if it's already gone
    }

    public static string FileFor(ChatSession chat) => Path.Combine(Folder, $"chat_{chat.Id}.json");
}
