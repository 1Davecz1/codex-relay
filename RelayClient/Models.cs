using System.Text.Json.Serialization;

namespace RelayClient;

// ---- What the app keeps in memory and in saved_chats\*.json ---------------------------------------

public class ChatMessage
{
    [JsonPropertyName("role")] public string Role { get; set; } = "user";        // "user" or "assistant"
    [JsonPropertyName("content")] public string Content { get; set; } = "";
    [JsonPropertyName("model")] public string? Model { get; set; }               // "claude" or "codex"
    [JsonPropertyName("images")] public List<string> Images { get; set; } = new(); // file names in Data\in
    [JsonPropertyName("file_attachments")] public List<FileAttachment> Files { get; set; } = new();
    [JsonPropertyName("is_error")] public bool IsError { get; set; }             // shown, but not sent back as context
    [JsonPropertyName("time")] public DateTime Time { get; set; } = DateTime.Now;
}

// A text or code file attached to a message. The content travels with it, so follow-up questions still see it.
public class FileAttachment
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("content")] public string Content { get; set; } = "";
}

public class ChatSession
{
    [JsonPropertyName("id")] public string Id { get; set; } = Guid.NewGuid().ToString();
    [JsonPropertyName("title")] public string Title { get; set; } = "New chat";
    [JsonPropertyName("is_pinned")] public bool IsPinned { get; set; }
    [JsonPropertyName("created_at")] public DateTime CreatedAt { get; set; } = DateTime.Now;
    [JsonPropertyName("updated_at")] public DateTime UpdatedAt { get; set; } = DateTime.Now; // last message
    [JsonPropertyName("model")] public string Model { get; set; } = "claude";
    [JsonPropertyName("messages")] public List<ChatMessage> Messages { get; set; } = new();

    // Used by the sidebar.
    [JsonIgnore] public string Subtitle => $"{(Model == "codex" ? "Codex" : "Claude")} · {UpdatedAt:dd.MM HH:mm}";
    [JsonIgnore] public string PinMark => IsPinned ? "📌 " : "";
    [JsonIgnore] public string PinMenuText => IsPinned ? "Unpin" : "Pin to Top";
}

// ---- Files exchanged with HomeServer (snake_case JSON) --------------------------------------------

public class RelayMessage
{
    [JsonPropertyName("role")] public string Role { get; set; } = "";
    [JsonPropertyName("content")] public string Content { get; set; } = "";
    [JsonPropertyName("model")] public string? Model { get; set; }
    [JsonPropertyName("images")] public List<string> Images { get; set; } = new();
    [JsonPropertyName("file_attachments")] public List<FileAttachment> Files { get; set; } = new();
}

public class RelayRequest
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("model")] public string Model { get; set; } = "claude";
    [JsonPropertyName("conversation_id")] public string ConversationId { get; set; } = "";
    [JsonPropertyName("messages")] public List<RelayMessage> Messages { get; set; } = new();
    [JsonPropertyName("images")] public List<string> Images { get; set; } = new();
    [JsonPropertyName("created")] public long Created { get; set; } // unix ms, so old requests can't be replayed
}

public class RelayUsage
{
    [JsonPropertyName("input_tokens")] public long InputTokens { get; set; }
    [JsonPropertyName("output_tokens")] public long OutputTokens { get; set; }
    [JsonPropertyName("cost_usd")] public double CostUsd { get; set; }
}

public class RelayResponse
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("model")] public string Model { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = "";   // "done" or "error"
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("error")] public string? Error { get; set; }
    [JsonPropertyName("engine_status")] public string? EngineStatus { get; set; }
    [JsonPropertyName("usage")] public RelayUsage? Usage { get; set; }
    [JsonPropertyName("duration_ms")] public long DurationMs { get; set; }
}

public class ProcessStatus
{
    [JsonPropertyName("claude_active")] public bool ClaudeActive { get; set; }
    [JsonPropertyName("codex_active")] public bool CodexActive { get; set; }
    [JsonPropertyName("claude_jobs")] public int ClaudeJobs { get; set; }
    [JsonPropertyName("codex_jobs")] public int CodexJobs { get; set; }
    [JsonPropertyName("check_ok")] public bool CheckOk { get; set; } = true; // false = the process list couldn't be read
}

public class Heartbeat
{
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("timestamp")] public long Timestamp { get; set; }
    [JsonPropertyName("processes")] public ProcessStatus Processes { get; set; } = new();
    [JsonPropertyName("is_processing")] public bool IsProcessing { get; set; }
    [JsonPropertyName("encrypted")] public bool? Encrypted { get; set; }
    [JsonPropertyName("key_id")] public string? KeyId { get; set; }
    [JsonPropertyName("diagnostics")] public ServerDiagnostics? Diagnostics { get; set; }
}

public class EngineDiagnostic
{
    [JsonPropertyName("ok")] public bool Ok { get; set; } = true;
    [JsonPropertyName("message")] public string Message { get; set; } = "";
}

public class ServerDiagnostics
{
    [JsonPropertyName("claude")] public EngineDiagnostic? Claude { get; set; }
    [JsonPropertyName("codex")] public EngineDiagnostic? Codex { get; set; }
}

public class EngineUsage
{
    [JsonPropertyName("usage_today")] public string UsageToday { get; set; } = "-";
    [JsonPropertyName("status")] public string Status { get; set; } = "Unknown";
    [JsonPropertyName("requests")] public int Requests { get; set; }
    [JsonPropertyName("errors")] public int Errors { get; set; }
    [JsonPropertyName("input_tokens")] public long InputTokens { get; set; }
    [JsonPropertyName("output_tokens")] public long OutputTokens { get; set; }
    [JsonPropertyName("cost_usd")] public double CostUsd { get; set; }
    [JsonPropertyName("last_used")] public long? LastUsed { get; set; }
    [JsonPropertyName("last_error")] public string? LastError { get; set; }
    [JsonPropertyName("cli_found")] public bool CliFound { get; set; }
}

public class UsageFile
{
    [JsonPropertyName("date")] public string Date { get; set; } = "";
    [JsonPropertyName("claude")] public EngineUsage Claude { get; set; } = new();
    [JsonPropertyName("codex")] public EngineUsage Codex { get; set; } = new();
}
