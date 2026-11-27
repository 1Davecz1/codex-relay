# Codex relay: RelayClient + HomeServer

Chat with **Claude Code** or **ChatGPT Codex** from the school PC. The two PCs share a folder (`Data`).
RelayClient writes a request file, HomeServer (on the home PC) runs the CLI and writes the answer back.

```
Codex\
  Data\                  shared folder (both PCs must see it)
    in\                  request_<ID>.json and image_<ID>.png   (RelayClient -> HomeServer)
    out\                 response_<ID>.json                     (HomeServer -> RelayClient)
    processing\          requests HomeServer is working on right now
    heartbeat.json       written by HomeServer every 3 s
    usage.json           today's token / request counts per engine
  HomeServer\            Node.js watcher (home PC)
  RelayClient\          WPF .NET 8 app (school PC)
    bin\RelayClient.exe published app
    saved_chats\         one JSON file per conversation
```

The layout is relative, so the whole `Codex` folder can be moved to `X:\Codex` as it is.

## HomeServer (home PC)

1. Node.js 18 or newer.
2. Log both CLIs in once, in a normal terminal:
   - Claude Code: run `claude` and type `/login` (the CLI is `%USERPROFILE%\.local\bin\claude.exe`).
   - Codex: the Codex app's CLI is found automatically in `%LOCALAPPDATA%\OpenAI\Codex\bin\`.
3. Double-click `HomeServer\start.bat`. It prints which CLI paths it found.

`HomeServer\config.json`:

| Key | Meaning |
|---|---|
| `dataDir` | Shared folder, relative to HomeServer (default `../Data`). Use an absolute path such as `X:/Codex/Data` if needed. |
| `claudePath`, `codexPath` | Full path to a CLI. Empty = find it automatically. |
| `workDir` | Folder the CLIs run in (default `./workspace`). Codex runs with a read-only sandbox. |
| `timeoutMs` | Stop a CLI after this long (default 10 minutes). |
| `maxHistoryMessages`, `maxHistoryChars` | How much of the conversation is replayed to the CLI. |

Only one HomeServer can run per `Data` folder (`Data\homeserver.lock`).

## RelayClient (school PC)

Needs the .NET 8 Desktop Runtime. Run `RelayClient\bin\RelayClient.exe`.

It finds `Data` by walking up from the `.exe` to the folder that holds `RelayClient` and `Data`.
To use another folder, put it in `RelayClient\bin\settings.json`: `{ "DataDir": "X:\\Codex\\Data" }`.

Rebuild:

```
dotnet publish RelayClient\RelayClient.csproj -c Release -r win-x64 --self-contained false -o RelayClient\bin\
```

For a shared queue on another drive, both processes also accept the same absolute folder in the CODEX_RELAY_DATA environment variable.

### Desktop controls

Workspace opens the C# scratch editor (Ctrl+Shift+H), IDE title, tray and click-through controls.
The tray icon restores the full window and turns off click-through. The slider sets transparency.
Auto-Clipboard is opt-in: copied text fills an empty composer, and additional clips wait in memory for review.
Press Send to submit each draft. Turning capture off clears the queue. Capture also switches off in the editor,
mini-widget, tray and click-through HUD. Scratch text remains available when switching views in the same session.

### Streaming and encryption

- Answers appear while they are written. HomeServer appends pieces to `Data\out\response_<ID>.stream` and writes
  `response_<ID>.json` once at the end. Claude streams word by word; Codex usually delivers whole messages.
- Requests, streams, answers and pictures are AES-256-GCM encrypted when both sides have the same 32-byte key (base64):
  - home PC: `HomeServer\.env` → `RELAY_KEY=...` (restart HomeServer after changing it)
  - client PC: `%LOCALAPPDATA%\RelayClient\appsettings.json` → `{ "RelayKey": "..." }` (preferred), or
    `appsettings.json` next to `RelayClient.exe`.
  Never keep the key on the shared drive: if the `.exe` runs from there, use the `%LOCALAPPDATA%` file.
  Both key files are listed in `.gitignore`.
- With a key, plain, changed, renamed, replayed or day-old requests are refused (`.bad`), and the client refuses
  answers it can't decrypt. Without a key everything works unencrypted. The legacy SchoolClient can't talk to an
  encrypting HomeServer.
- Not encrypted: `heartbeat.json`, `usage.json`, and files each PC keeps locally (saved chats, history cache).

- **Model switch** (top right): Claude Code or ChatGPT Codex. A chat can switch engines; the history goes along.
- **Memory**: every request sends the whole conversation in `messages`. **New Chat** starts a new `conversation_id`.
  Error replies are shown but not sent back as context.
- **Watcher status** (sidebar): green *Watcher Online* (heartbeat updating), amber *Drive Only* (folder reachable,
  HomeServer not running), red *Offline* (folder not reachable).
- **CLI badges**: *Running* only while HomeServer is executing a request with that CLI (`is_processing`).
- **Server warnings**: HomeServer checks both CLI logins at start and every 5 minutes. A missing login, a used-up
  quota or different encryption keys show as an amber banner. Remaining quota can't be queried in advance.
- **Usage & Quota**: tokens, requests, errors, cost estimate and the last status per engine for today
  (*OK*, *Limit reached*, *Not logged in*, *CLI not found*). The CLIs don't report remaining quota.
- **Saved chats** in the sidebar, one file per chat: `saved_chats\chat_<GUID>.json`
  (`id`, `title`, `is_pinned`, `created_at`, `updated_at`, `model`, `messages`). Pinned chats first, then most
  recently used. Right-click: *Pin to Top* / *Unpin*, *Rename Chat*, *Delete Chat*.
- **Auto title**: the first message's first words (up to 6 words, 30 characters). A renamed chat keeps its name.
- **Typewriter**: an answer that didn't stream appears word by word. Click it to show it all. The view follows
  the text unless you scroll up.
- **Code blocks** in a dark box with **Copy Code**. Right-click any message to copy it.
- **Attachments**: drag and drop, paste (Ctrl+V), or *Attach*. Images are saved as `Data\in\image_<ID>.png` and
  listed in `images`. Text/code files (`.txt .json .cs .lua .md .js .ts .py .xaml .xml .html .css .csv .log`, up to
  200 KB) travel inside the message as `file_attachments: [{ "name", "content" }]`. Restart HomeServer after updating.
- **Copy**: every message has *Copy* (raw text); every code block has *Copy Code* and a language header.
- **Chat search**: box above the sidebar list; matches title, date, message text and file names.
- **Context bar**: estimate (~4 characters per token, ~1,000 per image) against 128k. HomeServer itself replays at
  most `maxHistoryMessages` (20) and `maxHistoryChars` (40,000), so very long chats are trimmed before that.
- **Code Sandbox**: *Sandbox* or *Inspect in Sandbox*. Line numbers, basic highlighting, JSON and bracket checks and
  a log. **Run Snippet** (C# only) asks first, then runs the code with Roslyn in a separate process and shows its
  output or compile errors. It is stopped after 10 seconds. This is **not** a security sandbox: the code has your
  Windows permissions, so read AI-written code before running it.
- **Screen Snip OCR**: Alt+S or the *Snip* button. One overlay covers all monitors; Windows OCR puts it in the
  input box. Nothing is sent until you press Send.
- **Inject to X:\\**: on every code block. Saves to `X:\`, `X:\Roblox\`, `X:\Projects\` or a chosen folder, with the
  extension picked from the code language. An existing file is only replaced after a side-by-side comparison
  (red = removed, green = added) and *Confirm Overwrite*. When `X:` is offline, `Codex\Injected\`
  is offered and preselected.
- **Error banner**: failed requests show an amber (limit, timeout) or red (not logged in, other errors) banner.
- **Mini-widget**: the *Mini* button gives a small always-on-top bar with status, prompt box and latest answer.
- **History**: successful answers are cached in `RelayClient\cache\history.json` (last 500) and searchable offline.
- **Help**: the `?` button opens the Quick-Guide.

## File formats

Request `Data\in\request_<ID>.json`:

```json
{
  "id": "20261127_084848_678_2ad5f6",
  "model": "claude",
  "conversation_id": "f908ba69-196b-4a3a-9f9a-b8f196cc8bd4",
  "messages": [
    { "role": "user", "content": "Write hello world in Python", "model": "claude", "images": [] },
    { "role": "assistant", "content": "print('hi')", "model": "claude", "images": [] },
    { "role": "user", "content": "explain that code", "model": "claude", "images": ["image_20261127_085001_100_ab12cd.png"] }
  ],
  "images": ["image_20261127_085001_100_ab12cd.png"]
}
```

Response `Data\out\response_<ID>.json`:

```json
{ "id": "...", "conversation_id": "...", "model": "claude", "status": "done", "text": "...", "error": null,
  "engine_status": "OK", "usage": { "input_tokens": 1200, "output_tokens": 300, "cost_usd": 0.01 }, "duration_ms": 5400 }
```

With encryption on, request, response and stream lines are `RLY1.<nonce>.<ciphertext>.<tag>` (base64, AES-256-GCM,
bound to `req:<id>`, `res:<id>` or `stm:<id>:<line>`), requests carry `created` (unix ms), and pictures travel as
`Data\in\<name>.enc`. A stream line decrypts to `{"seq": 0, "text": "..."}`.

Heartbeat `Data\heartbeat.json`:

```json
{ "status": "online", "timestamp": 1795765844375, "is_processing": true,
  "processes": { "claude_active": true, "codex_active": false, "claude_jobs": 1, "codex_jobs": 0 },
  "encrypted": true, "key_id": "1a2b3c4d",
  "diagnostics": { "claude": { "ok": true, "message": "" }, "codex": { "ok": true, "message": "" } } }
```

## How each CLI is called

- Claude: `claude -p --output-format stream-json --verbose --include-partial-messages` with the prompt on stdin (`--add-dir <picture folder> --allowedTools Read` when images are attached).
- Codex: `codex exec --json --skip-git-repo-check --sandbox read-only -C workspace -` with the prompt on stdin (`-i <image>` per image).
