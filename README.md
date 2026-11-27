# 🚀 DevRelay AI – Quickstart Guide

DevRelay AI connects a Windows chat client to **Claude Code** and **ChatGPT Codex** through a shared folder. The client reads and writes files, and HomeServer connects to the AI services. Both can run on the same PC.

## 📋 Prerequisites

- **Server PC:** Windows, Node.js 18+, and internet access. Install the CLI tools you plan to use with `npm install -g @anthropic-ai/claude-code` and `npm install -g @openai/codex`.
- **Client PC:** Windows 10 or 11 (x64) and the .NET 8 Desktop Runtime (x64). Install the .NET 8 SDK to build from source.
- **Shared storage:** Both programs need read and write access to the same `Data` folder. For example, the server can use `C:\ClaudeCode\Codex\Data` while the client sees that same folder as `X:\Codex\Data`.

## ⚡ Quickstart

Download the source from GitHub using **Code → Download ZIP** and extract it. Run the PowerShell commands below from the extracted project root.

### 1. Sign in to the AI tools on the server PC

- Run `claude`, enter `/login`, and follow the browser prompts.
- Run `codex login`, then `codex login status` to confirm sign-in.

### 2. Start HomeServer on the server PC

```powershell
cd .\HomeServer
.\start.bat
# Or run: node server.js
```

Leave the server window open. HomeServer uses the project's `Data` folder by default. To use a different folder, set `dataDir` in `HomeServer\config.json` and restart the server.

### 3. Launch RelayClient on the client PC

If you downloaded the source ZIP, build the client first. If you already have a published build, keep all files in its `bin` folder together.

```powershell
dotnet publish .\RelayClient\RelayClient.csproj -c Release -r win-x64 --self-contained false -o .\RelayClient\bin
```

Set the shared folder in `RelayClient\bin\settings.json` beside the executable. For a mapped drive, use:

```json
{
  "DataDir": "X:\\Codex\\Data"
}
```

For a setup on one PC, you can keep the default settings if both programs use the project's `Data` folder. Launch `RelayClient\bin\RelayClient.exe` and check for the green **Watcher Online** indicator in the sidebar. Select a signed-in engine and send a short test message.

## 🔑 Core Features & Shortcuts

| Feature | What it does |
|---|---|
| **Engine toggle** | Switch between Claude Code and ChatGPT Codex in the header. |
| **Alt+S** | Select part of the screen and insert recognized text from slides, PDFs, or other windows into your draft. |
| **Ctrl+Shift+H** | Switch between chat and a Visual Studio–style C# editor view. |
| **Window Privacy Protection** | Excludes the main window from recordings and screen sharing that honor Windows display affinity. Enabled at launch. |
| **Inject to X:\** | Save a generated code block to a file. Review the side-by-side diff before overwriting an existing file. |

## 🛠️ Quick Troubleshooting

- **Amber (Drive Only):** The client can reach `Data`, but the watcher heartbeat is missing or stale. Run `HomeServer\start.bat` and check that both programs point to the same folder.
- **Red (Offline):** Open the configured `Data` path in File Explorer. Check the mapped drive and your access permissions, then restart the client.
- **CLI missing or signed out:** Check the server console, repeat the login on the server PC, and restart HomeServer. If the server cannot find an installed CLI, set `claudePath` or `codexPath` to its executable in `HomeServer\config.json`.
