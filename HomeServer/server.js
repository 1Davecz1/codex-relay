// HomeServer: watches Data\in for request_<ID>.json from RelayClient, runs Claude Code or Codex,
// and writes Data\out\response_<ID>.json. Also writes Data\heartbeat.json (every 3 s) and Data\usage.json.
const fs = require("fs");
const path = require("path");
const { buildPrompt } = require("./lib/prompt");
const { findExecutable, runClaude, runCodex } = require("./lib/cli");
const { checkProcesses } = require("./lib/processes");
const { UsageTracker } = require("./lib/usage");

// ---- setup ---------------------------------------------------------------------------------------

const config = JSON.parse(fs.readFileSync(path.join(__dirname, "config.json"), "utf8"));
const configuredData = path.resolve(__dirname, config.dataDir);
const mappedData = 'X:\\Codex\\Data';
const DATA = process.env.CODEX_RELAY_DATA ? path.resolve(process.env.CODEX_RELAY_DATA) : config.dataDir === '../Data' && !fs.existsSync(configuredData) && fs.existsSync(mappedData)
  ? mappedData : configuredData;
const IN = path.join(DATA, "in");
const OUT = path.join(DATA, "out");
const PROCESSING = path.join(DATA, "processing");
const WORK = path.resolve(__dirname, config.workDir);
for (const dir of [DATA, IN, OUT, PROCESSING, WORK]) fs.mkdirSync(dir, { recursive: true });

const ENGINES = {
  claude: { exe: findExecutable("claude", config.claudePath), run: runClaude, label: "Claude Code" },
  codex: { exe: findExecutable("codex", config.codexPath), run: runCodex, label: "ChatGPT Codex" },
};

// Only one HomeServer may watch a Data folder, or two copies would race for the same requests.
const LOCK = path.join(DATA, "homeserver.lock");
try {
  const other = Number(fs.readFileSync(LOCK, "utf8"));
  if (other && other !== process.pid) {
    process.kill(other, 0); // throws if that process is gone
    console.error(`HomeServer is already running (process ${other}). Close it first.`);
    process.exit(1);
  }
} catch { /* no lock, or a stale one from a crash */ }
fs.writeFileSync(LOCK, String(process.pid));

const usage = new UsageTracker(path.join(DATA, "usage.json"));
for (const [name, engine] of Object.entries(ENGINES)) usage.setCli(name, engine.exe);
usage.save();

const ID_PATTERN = /^[A-Za-z0-9_-]{1,64}$/;
const IMAGE_PATTERN = /^image_[A-Za-z0-9_-]{1,80}\.png$/;

function log(...args) {
  console.log(new Date().toLocaleTimeString(), ...args);
}

// Write to a .tmp file first, then rename, so the client never reads a half-written file.
function writeJsonAtomic(file, data) {
  const tmp = file + ".tmp";
  fs.writeFileSync(tmp, JSON.stringify(data, null, 2));
  fs.renameSync(tmp, file);
}

// ---- job queue: one job at a time per engine ------------------------------------------------------

const queues = { claude: [], codex: [] };
const busy = { claude: 0, codex: 0 };
const known = new Set(); // request ids already picked up

function respond(job, result, startedAt) {
  const response = {
    id: job.id,
    conversation_id: job.conversation_id,
    model: job.model,
    status: result.ok ? "done" : "error",
    text: result.text,
    error: result.ok ? null : result.error,
    engine_status: result.status,
    usage: result.usage,
    duration_ms: Date.now() - startedAt,
    finished_at: Date.now(),
  };
  writeJsonAtomic(path.join(OUT, `response_${job.id}.json`), response);
  fs.rmSync(job.processingFile, { force: true });
  known.delete(job.id);
}

async function work(model) {
  if (busy[model] > 0 || queues[model].length === 0) return;
  const job = queues[model].shift();
  busy[model] += 1;
  const engine = ENGINES[model];
  const startedAt = Date.now();
  log(`-> ${engine.label} request ${job.id} (${job.messages.length} messages)`);

  let result;
  try {
    if (!engine.exe) throw new Error(`${engine.label} CLI was not found on this PC. Set its path in HomeServer\\config.json.`);
    const images = (job.images || []).filter((n) => IMAGE_PATTERN.test(n)).map((n) => path.join(IN, n)).filter((p) => fs.existsSync(p));
    const prompt = buildPrompt(job.messages, images, config);
    result = await engine.run(engine.exe, prompt, images, { inDir: IN, workDir: WORK, timeoutMs: config.timeoutMs });
  } catch (err) {
    result = { ok: false, text: "", usage: null, status: "Error", error: String(err.message || err) };
  }

  usage.record(model, result);
  respond(job, result, startedAt);
  log(`<- ${engine.label} request ${job.id}: ${result.ok ? "done" : "error: " + result.error} (${Date.now() - startedAt} ms)`);
  busy[model] -= 1;
  work(model);
}

// ---- picking up requests ------------------------------------------------------------------------

function pickUp(file) {
  const source = path.join(IN, file);
  let request;
  try {
    request = JSON.parse(fs.readFileSync(source, "utf8").replace(/^﻿/, "")); // tolerate a UTF-8 BOM
  } catch {
    return; // still being written: try again on the next poll
  }

  const id = String(request.id || "");
  if (!ID_PATTERN.test(id) || known.has(id)) return;
  known.add(id);

  const processingFile = path.join(PROCESSING, file);
  try {
    fs.renameSync(source, processingFile);
  } catch {
    known.delete(id); // locked by the drive sync, or already taken: try again on the next poll
    return;
  }

  const model = request.model === "codex" ? "codex" : request.model === "claude" ? "claude" : null;
  const job = {
    id,
    model: model || String(request.model),
    conversation_id: String(request.conversation_id || ""),
    messages: Array.isArray(request.messages) ? request.messages : [],
    images: Array.isArray(request.images) ? request.images : [],
    processingFile,
  };
  if (!model) {
    respond(job, { ok: false, text: "", usage: null, status: "Error", error: `Unknown model "${request.model}". Use "claude" or "codex".` }, Date.now());
    return;
  }
  queues[model].push(job);
  work(model);
}

function poll() {
  let files;
  try {
    files = fs.readdirSync(IN);
  } catch (err) {
    log("Cannot read", IN, err.message);
    return;
  }
  for (const f of files) {
    if (/^request_.+\.json$/.test(f)) pickUp(f);
  }
}

// Requests that were running when the server stopped go back into the queue.
for (const f of fs.readdirSync(PROCESSING)) {
  if (/^request_.+\.json$/.test(f)) fs.renameSync(path.join(PROCESSING, f), path.join(IN, f));
}

// ---- heartbeat -----------------------------------------------------------------------------------

async function heartbeat() {
  try {
    const processes = await checkProcesses(busy);
    writeJsonAtomic(path.join(DATA, "heartbeat.json"), {
      status: "online",
      timestamp: Date.now(),
      processes,
      queue: { claude: queues.claude.length, codex: queues.codex.length },
      engines: { claude: Boolean(ENGINES.claude.exe), codex: Boolean(ENGINES.codex.exe) },
    });
    usage.save(); // also rolls the counters over at midnight
  } catch (err) {
    log("Heartbeat failed:", err.message);
  }
}

function shutdown() {
  try {
    writeJsonAtomic(path.join(DATA, "heartbeat.json"), { status: "offline", timestamp: Date.now(), processes: { claude_active: false, codex_active: false } });
    fs.rmSync(LOCK, { force: true });
  } catch { /* data folder gone */ }
  process.exit(0);
}
process.on("SIGINT", shutdown);
process.on("SIGTERM", shutdown);

log("HomeServer started. Data folder:", DATA);
for (const [name, e] of Object.entries(ENGINES)) log(`  ${e.label}: ${e.exe || "NOT FOUND"}`);
heartbeat();
setInterval(heartbeat, config.heartbeatMs);
setInterval(poll, config.pollMs);
poll();
