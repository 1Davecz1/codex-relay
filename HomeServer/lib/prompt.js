// Turns the chat history sent by SchoolClient into one prompt text for a CLI.
// Both CLIs run one-shot (claude -p / codex exec), so earlier turns are replayed as a transcript.
// This also lets a conversation switch between Claude and Codex and keep its context.

const ENGINE_NAMES = { claude: "Claude Code", codex: "ChatGPT Codex", basic: "ChatGPT (Basic)", gemini: "Gemini", groq: "Groq" };

function speaker(message) {
  if (message.role === "user") return "User";
  const engine = ENGINE_NAMES[message.model] || "Assistant";
  return `Assistant (${engine})`;
}

// The text of one message, followed by the contents of any files attached to it.
function body(message) {
  const files = Array.isArray(message.file_attachments) ? message.file_attachments : [];
  const blocks = files
    .filter((f) => f && typeof f.name === "string")
    .map((f) => {
      const name = f.name.replace(/["\r\n]/g, "_");
      if (f.metadata_only) {
        const size = Number.isSafeInteger(f.size_bytes) && f.size_bytes >= 0 ? f.size_bytes + " bytes" : "size unknown";
        const source = typeof f.path === "string" ? `, path "${f.path.replace(/["\r\n]/g, "_")}"` : "";
        return `[Attachment reference: "${name}", ${size}${source}. Contents were not uploaded.]`;
      }
      const text = typeof f.content === "string" ? f.content : "";
      let fenceSize = 3;
      for (const hit of text.matchAll(/`+/g)) fenceSize = Math.max(fenceSize, hit[0].length + 1);
      const fence = "`".repeat(fenceSize);
      const extension = name.split(".").pop().toLowerCase();
      const language = /^(sql|cs|json|md|py|js|ts|html|css|xml|csv|yaml|yml)$/.test(extension) ? extension : "text";
      return `--- Attached File: ${name} ---\n${fence}${language}\n${text}\n${fence}\n--------------------------------------------------`;
    });
  return [message.content, ...blocks].join("\n\n");
}

// messages: [{ role: "user" | "assistant", content: "...", model?: "claude" | "codex", file_attachments?: [{ name, content }] }]
// imagePaths: absolute paths of images attached to the newest user message
function buildPrompt(messages, imagePaths, config, appContext = "") {
  const turns = messages.filter((m) => m && typeof m.content === "string" && (m.role === "user" || m.role === "assistant"));
  if (turns.length === 0 || turns[turns.length - 1].role !== "user") {
    throw new Error("The last message must be from the user.");
  }

  const latest = turns[turns.length - 1];
  const historyLimit = Math.max(0, Math.min(6, config.maxHistoryMessages ?? 6));
  let history = historyLimit ? turns.slice(0, -1).slice(-historyLimit) : [];

  // Drop the oldest turns until the transcript fits the character budget.
  const size = () => history.reduce((n, m) => n + body(m).length, 0);
  while (history.length > 0 && size() > config.maxHistoryChars) history.shift();

  const parts = ["Answer the newest user message directly. Mention DevRelay or its tools only if the user asks about them. Omit unrelated suggestions, feature lists, and notes about the host app."];
  if (appContext) parts.push(`DevRelay client reference (for help with the app):\n${appContext}`);
  if (history.length > 0) {
    parts.push("You are continuing a chat conversation. Here is the conversation so far:");
    for (const m of history) parts.push(`[${speaker(m)}]:\n${body(m)}`);
    parts.push("Now answer the user's newest message. Use the conversation above as context.");
  }
  parts.push(`[User]:\n${body(latest)}`);
  if (imagePaths.length > 0) {
    parts.push("Image files attached in this conversation (oldest first). Open and look at them before answering:\n" + imagePaths.join("\n"));
  }
  return parts.join("\n\n");
}

// The newest `limit` picture names used anywhere in the conversation (newest message last).
function imageNames(job, limit) {
  const recent = (job.messages || []).slice(-7);
  const all = [...recent.flatMap((m) => (m && Array.isArray(m.images) ? m.images : [])), ...(job.images || [])];
  return [...new Set(all.filter((n) => typeof n === "string"))].slice(-limit);
}

module.exports = { buildPrompt, imageNames, ENGINE_NAMES };
