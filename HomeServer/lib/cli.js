// Runs Claude Code CLI or ChatGPT Codex CLI for one request and returns { ok, text, usage, status, error }.
const { spawn, execFileSync } = require("child_process");
const fs = require("fs");
const path = require("path");
const os = require("os");

// ---- finding the executables ------------------------------------------------------------------

function whereExe(name) {
  try {
    const out = execFileSync("where", [name], { encoding: "utf8", stdio: ["ignore", "pipe", "ignore"] });
    const hit = out.split(/\r?\n/).map((s) => s.trim()).find((s) => s.toLowerCase().endsWith(".exe"));
    return hit || null;
  } catch {
    return null;
  }
}

function newestCodexExe() {
  // The Codex desktop app keeps its CLI in %LOCALAPPDATA%\OpenAI\Codex\bin\<hash>\codex.exe
  const root = path.join(process.env.LOCALAPPDATA || "", "OpenAI", "Codex", "bin");
  if (!fs.existsSync(root)) return null;
  const hits = fs.readdirSync(root)
    .map((d) => path.join(root, d, "codex.exe"))
    .filter((p) => fs.existsSync(p))
    .sort((a, b) => fs.statSync(b).mtimeMs - fs.statSync(a).mtimeMs);
  return hits[0] || null;
}

// Config path wins; then PATH; then the usual install folders.
function findExecutable(engine, configured) {
  if (configured && fs.existsSync(configured)) return configured;
  if (engine === "claude") {
    return whereExe("claude") || [path.join(os.homedir(), ".local", "bin", "claude.exe")].find((p) => fs.existsSync(p)) || null;
  }
  return whereExe("codex") || newestCodexExe();
}

// ---- running a process -------------------------------------------------------------------------

function run(exe, args, input, cwd, timeoutMs) {
  return new Promise((resolve) => {
    let stdout = "";
    let stderr = "";
    let timedOut = false;
    const child = spawn(exe, args, { cwd, windowsHide: true });
    const timer = setTimeout(() => { timedOut = true; child.kill(); }, timeoutMs);
    child.stdout.setEncoding("utf8"); // decode UTF-8 safely even when a character is split across chunks
    child.stderr.setEncoding("utf8");
    child.stdout.on("data", (d) => { stdout += d; });
    child.stderr.on("data", (d) => { stderr += d; });
    child.on("error", (err) => { clearTimeout(timer); resolve({ code: -1, stdout, stderr: String(err), timedOut }); });
    child.on("close", (code) => { clearTimeout(timer); resolve({ code, stdout, stderr, timedOut }); });
    child.stdin.on("error", (err) => { stderr += err.message; }); // CLI may exit before reading stdin
    child.stdin.end(input, "utf8"); // prompt goes in through stdin: no command-line length or quoting limits
  });
}

// Turns an error text into the short status shown in the Usage panel.
function statusFromError(text) {
  const t = (text || "").toLowerCase();
  if (t.includes("not logged in") || t.includes("/login") || t.includes("please log in")) return "Not logged in";
  if (t.includes("usage limit") || t.includes("rate limit") || t.includes("quota")) return "Limit reached";
  if (t.includes("timed out")) return "Timed out";
  return "Error";
}

function failure(error) {
  return { ok: false, text: "", usage: null, status: statusFromError(error), error };
}

// ---- Claude Code -------------------------------------------------------------------------------
// claude -p --output-format json  -> one JSON object: { result, is_error, usage, total_cost_usd, ... }

async function runClaude(exe, prompt, images, ctx) {
  const args = ["-p", "--output-format", "json"];
  if (images.length > 0) args.push("--add-dir", ctx.inDir, "--allowedTools", "Read");
  const r = await run(exe, args, prompt, ctx.workDir, ctx.timeoutMs);
  if (r.timedOut) return failure("Claude Code timed out.");

  let json;
  try {
    json = JSON.parse(r.stdout.trim());
  } catch {
    return failure((r.stderr || r.stdout || `claude exited with code ${r.code}`).trim().slice(0, 800));
  }
  const u = json.usage || {};
  const usage = {
    input_tokens: (u.input_tokens || 0) + (u.cache_creation_input_tokens || 0) + (u.cache_read_input_tokens || 0),
    output_tokens: u.output_tokens || 0,
    cost_usd: json.total_cost_usd || 0,
  };
  if (r.code !== 0 || json.is_error || !json.result) return { ...failure(String(json.result || "Claude Code returned an error.")), usage };
  return { ok: true, text: String(json.result || ""), usage, status: "OK", error: null };
}

// ---- ChatGPT Codex -----------------------------------------------------------------------------
// codex exec --json -  -> JSON Lines: item.completed (agent_message), turn.completed (usage), error, turn.failed

async function runCodex(exe, prompt, images, ctx) {
  const args = ["exec", "--json", "--skip-git-repo-check", "--sandbox", "read-only", "--color", "never", "-C", ctx.workDir];
  for (const img of images) args.push("-i", img);
  args.push("-"); // read the prompt from stdin
  const r = await run(exe, args, prompt, ctx.workDir, ctx.timeoutMs);
  if (r.timedOut) return failure("Codex timed out.");

  const texts = [];
  let usage = null;
  let error = null;
  for (const line of r.stdout.split(/\r?\n/)) {
    if (!line.startsWith("{")) continue;
    let ev;
    try { ev = JSON.parse(line); } catch { continue; }
    if (ev.type === "item.completed" && ev.item && ev.item.type === "agent_message" && ev.item.text) texts.push(ev.item.text);
    if (ev.type === "turn.completed" && ev.usage) {
      usage = {
        input_tokens: ev.usage.input_tokens || 0,
        output_tokens: ev.usage.output_tokens || 0,
        cost_usd: 0,
      };
    }
    if (ev.type === "error" && ev.message) error = ev.message;
    if (ev.type === "turn.failed" && ev.error && ev.error.message) error = ev.error.message;
  }
  if (r.code === 0 && texts.length > 0 && !error) return { ok: true, text: texts.join("\n\n"), usage, status: "OK", error: null };
  const why = error || r.stderr.split(/\r?\n/).filter((l) => l.trim() && !l.includes("Reading additional input")).slice(-3).join("\n")
    || `codex exited with code ${r.code}`;
  return { ...failure(why.slice(0, 800)), usage };
}

module.exports = { findExecutable, runClaude, runCodex, statusFromError };
