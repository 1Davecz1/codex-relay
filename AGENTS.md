# Relay developer guide

## Layout and ownership

Work on RelayClient (C# WPF on .NET 8) and HomeServer (Node.js 18+).
SchoolClient is the legacy client. Do not edit it for new features.
RelayClient owns the window, saved conversations, clipboard drafts, image
attachments, and the searchable 500-exchange offline cache. HomeServer owns
queue processing, its heartbeat, engine execution, and diagnostics.

The primary installation is C:\ClaudeCode\Codex. Both programs can run from
X:\Codex. Both must resolve the same Data folder. CODEX_RELAY_DATA can set
an explicit absolute queue path. The client also accepts DataDir in settings.json
beside its executable. HomeServer reads dataDir from config.json.

## Request and response contract

Write complete JSON to a temporary file on the same volume, close it, then
rename it to Data\in\request_<ID>.json. Generate a new ID for each request.
A minimal request looks like this:

    {"id":"demo_1","conversation_id":"example","model":"codex","messages":[{"role":"user","content":"Hello"}],"images":[]}

The messages array carries conversation context. Images are intake filenames,
not arbitrary paths. New Chat creates a separate conversation. The watcher
claims work in Data\processing and publishes Data\out\response_<ID>.json.
The client polls for its ID and removes the consumed reply. Example:

    {"id":"demo_1","conversation_id":"example","model":"codex","status":"done","text":"Hello!","error":null,"engine_status":"OK"}

Workers can also return status "error", a diagnostic in error, engine_status,
usage and timing metadata. Surface failures in the alert banner. A reachable
drive and a live watcher are separate states; use Data\heartbeat.json.

## Model routing

Route model "claude" to Claude Code print mode and "codex" to codex exec.
Reject unknown models. Pass prompts on stdin, use fixed argument arrays,
and never interpolate copied text or prompts into a shell command.
HomeServer/lib/cli.js handles discovery and result parsing. Login is performed
on the home machine. Do not write credentials into the share.

## Client conventions

Keep C# straightforward: event handlers for UI, small services for storage and
relay I/O, and async work for waits. Keep WPF styling in XAML. Avoid interface
hierarchies and dependency injection for simple features. Preserve existing
chats, cache and user settings when publishing. Desktop options live in
RelayClient\cache\desktop.json. Clipboard monitoring is opt-in per launch;
drafts stay in memory until Send. Dispose native listeners, hooks and tray icons.
Keep an explicit Exit route when the close button hides the window.

## Build and verify

From PowerShell at the project root:

    dotnet publish .\RelayClient\RelayClient.csproj -c Release -r win-x64 --self-contained false -o .\RelayClient\bin
    .\RelayClient\bin\RelayClient.exe
    .\HomeServer\start.bat

The client requires the x64 .NET 8 Desktop Runtime. Start only one watcher per
queue. For tests, set CODEX_RELAY_DATA to an isolated directory before starting
both processes. Exercise a successful request and an engine error. For desktop
changes, check title edits, minimize and close to tray, restore, explicit Exit,
and opt-in clipboard capture while another application has focus.

## Project map

graphify_map.json contains Graphify's structural extraction plus file topology
for application sources, including the legacy client. Exclude build output,
dependencies, queues, workspace contents, saved chats, caches and credentials.
Rerun tools\map_project.py with a Python environment containing graphifyy
after structural changes.
