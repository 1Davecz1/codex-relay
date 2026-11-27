// HomeServer: watches Data\in for request_<ID>.json from RelayClient, runs Claude Code or Codex,
// streams the answer into Data\out\response_<ID>.stream, then writes Data\out\response_<ID>.json.
// Requests, streams, answers and pictures are AES-256-GCM encrypted when a RELAY_KEY is set (lib/crypto.js).
// Also writes Data\heartbeat.json (every 3 s) and Data\usage.json.
const fs = require("fs");
const path = require("path");
const { buildPrompt, imageNames } = require("./lib/prompt");
const { findExecutable, runClaude, runCodex } = require("./lib/cli");
const { checkProcesses } = require("./lib/processes");
const { UsageTracker } = require("./lib/usage");
const { writeJsonAtomic, writeTextAtomic, withRetry } = require("./lib/files");
const { createCrypto, MAGIC } = require("./lib/crypto");
const { checkLogin } = require("./lib/diagnostics");

// ---- setup ---------------------------------------------------------------------------------------

let config;
try {
  config = JSON.parse(fs.readFileSync(path.join(__dirname, "config.json"), "utf8").replace(/^\uFEFF/, ""));
} catch (err) {
  console.error("config.json can't be read:", err.message);
  process.exit(1);
}

// Data folder: CODEX_RELAY_DATA, else config.dataDir, else the mapped X: drive. If the chosen drive
// isn't mounted, fall back to the local project folder and say so.
const HOME_DATA = "C:\\ClaudeCode\\Codex\\Data";
const mappedData = "X:\\Codex\\Data";
const configuredData = path.resolve(__dirname, config.dataDir || "../Data");
let DATA = process.env.CODEX_RELAY_DATA ? path.resolve(process.env.CODEX_RELAY_DATA)
  : config.dataDir === "../Data" && !fs.existsSync(configuredData) && fs.existsSync(mappedData) ? mappedData : configuredData;
if (!fs.existsSync(path.parse(DATA).root)) {
  const fallback = fs.existsSync(HOME_DATA) ? HOME_DATA : path.resolve(__dirname, "../Data");
  console.log(`WARNING: ${path.parse(DATA).root} is not reachable. Using ${fallback} instead.`);
  DATA = fallback;
}
const IN = path.join(DATA, "in");
const OUT = path.join(DATA, "out");
const PROCESSING = path.join(DATA, "processing");
const WORK = path.resolve(__dirname, config.workDir);
function ensureFolders() {
  for (const dir of [DATA, IN, OUT, PROCESSING, WORK]) fs.mkdirSync(dir, { recursive: true });
}
ensureFolders();

const ENGINES = {
  claude: { exe: findExecutable("claude", config.claudePath), run: runClaude, label: "Claude Code" },
  codex: { exe: findExecutable("codex", config.codexPath), run: runCodex, label: "ChatGPT Codex" },
};

// Only one HomeServer may watch a Data folder, or two copies would race for the same requests.
const LOCK = path.join(DATA, "homeserver.lock");
try {
  const other = Number(fs.readFileSync(LOCK, "utf8"));
  // Windows reuses process ids, so the lock only counts while its owner still writes the heartbeat.
  let beat = 0;
  try { beat = JSON.parse(fs.readFileSync(path.join(DATA, "heartbeat.json"), "utf8")).timestamp; } catch { beat = Date.now(); }
  if (other && other !== process.pid && Date.now() - beat < 30000) {
    process.kill(other, 0); // throws if that process is gone
    console.error(`HomeServer is already running (process ${other}). Close it first.`);
    process.exit(1);
  }
} catch { /* no lock, or a stale one from a crash */ }
fs.writeFileSync(LOCK, String(process.pid));
try { writeJsonAtomic(path.join(DATA, "heartbeat.json"), { status: "online", timestamp: Date.now(), processes: {} }); }
catch { /* the first regular heartbeat follows */ }

const usage = new UsageTracker(path.join(DATA, "usage.json"));
for (const [name, engine] of Object.entries(ENGINES)) usage.setCli(name, engine.exe);
usage.save();

let secure;
try { secure = createCrypto(); }
catch (err) { console.error("Encryption key problem:", err.message); process.exit(1); }

// Ids already answered, kept on this PC only, so an old request file can't be dropped in again.
const SEEN_FILE = path.join(__dirname, "state", "seen.json");
let seen = [];
try { seen = JSON.parse(fs.readFileSync(SEEN_FILE, "utf8")); } catch { /* first run */ }
function remember(id) {
  seen.push(id);
  seen = seen.slice(-2000);
  try {
    fs.mkdirSync(path.dirname(SEEN_FILE), { recursive: true });
    writeTextAtomic(SEEN_FILE, JSON.stringify(seen));
  } catch (err) { log("Could not save the answered-id list:", err.message); }
}

const ID_PATTERN = /^[A-Za-z0-9_-]{1,64}$/;
const IMAGE_PATTERN = /^image_[A-Za-z0-9_-]{1,80}\.png$/;

function log(...args) {
  console.log(new Date().toLocaleTimeString(), ...args);
}

// ---- job queue: one job at a time per engine ------------------------------------------------------

const queues = { claude: [], codex: [] };
const busy = { claude: 0, codex: 0 };
const known = new Set(); // request ids already picked up

// The answer file: encrypted when a key is set, plain JSON otherwise.
function writeResponse(id, response) {
  const text = JSON.stringify(response, null, 2);
  writeTextAtomic(path.join(OUT, `response_${id}.json`), secure.enabled ? secure.seal(text, `res:${id}`) : text);
}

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
  try {
    writeResponse(job.id, response);
    remember(job.id);
    withRetry(() => fs.rmSync(job.processingFile, { force: true }));
  } catch (err) {
    log(`Could not write the answer for ${job.id}:`, err.message);
  } finally {
    known.delete(job.id);
  }
}

// Appends pieces of the answer to response_<ID>.stream while the CLI is still writing it.
// One line per piece: {"seq": n, "text": "..."}, encrypted with its position when a key is set.
function openStream(id) {
  const file = path.join(OUT, `response_${id}.stream`);
  fs.rmSync(file, { force: true });
  let pendingText = "";
  let seq = 0;
  let timer = null;
  function flush() {
    clearTimeout(timer);
    timer = null;
    if (!pendingText) return;
    const line = JSON.stringify({ seq, text: pendingText });
    try {
      withRetry(() => fs.appendFileSync(file, (secure.enabled ? secure.seal(line, `stm:${id}:${seq}`) : line) + "\n"));
      seq += 1;
      pendingText = "";
    } catch { /* locked right now: the next flush sends it */ }
  }
  return {
    write(text) {
      pendingText += text;
      if (!timer) timer = setTimeout(flush, 120); // group tiny pieces: fewer writes on a shared drive
    },
    close: flush,
  };
}

// Pictures arrive encrypted as <name>.enc; they are decrypted on this PC only, for the CLI to read.
function pictures(job) {
  const names = imageNames(job, 4).filter((n) => IMAGE_PATTERN.test(n));
  if (!secure.enabled) return { dir: IN, files: names.map((n) => path.join(IN, n)).filter((p) => fs.existsSync(p)), clean() {} };
  const dir = path.join(WORK, "tmp", job.id);
  const files = [];
  for (const name of names) {
    try {
      const data = secure.openBytes(withRetry(() => fs.readFileSync(path.join(IN, name + ".enc"))), `img:${name}`);
      fs.mkdirSync(dir, { recursive: true });
      fs.writeFileSync(path.join(dir, name), data);
      files.push(path.join(dir, name));
    } catch (err) { log(`Picture ${name} was skipped:`, err.message); }
  }
  return { dir, files, clean() { fs.rmSync(dir, { recursive: true, force: true }); } };
}

async function work(model) {
  if (busy[model] > 0 || queues[model].length === 0) return;
  const job = queues[model].shift();
  busy[model] += 1; // always released at the end, or this engine would stop answering
  heartbeat(); // show "Running" at once
  const engine = ENGINES[model];
  const startedAt = Date.now();
  log(`-> ${engine.label} request ${job.id} (${job.messages.length} messages)`);

  let result;
  let images;
  let stream;
  try {
    if (!engine.exe) throw new Error(`${engine.label} CLI was not found on this PC. Set its path in HomeServer\\config.json.`);
    // pictures from earlier turns too, so "what is in that picture?" still works
    images = pictures(job);
    const prompt = buildPrompt(job.messages, images.files, config);
    stream = openStream(job.id);
    result = await engine.run(engine.exe, prompt, images.files,
      { inDir: images.dir, workDir: WORK, timeoutMs: config.timeoutMs, onText: (text) => stream.write(text) });
  } catch (err) {
    result = { ok: false, text: "", usage: null, status: "Error", error: String(err.message || err) };
  }

  try {
    if (stream) stream.close();
    if (images) images.clean();
  } catch (err) { log("Cleanup after the job failed:", err.message); }
  // a failed login or used-up quota is shown to the client until a request succeeds again
  problems[model] = result.ok ? null : ["Not logged in", "Limit reached"].includes(result.status) ? `${engine.label}: ${result.error}` : problems[model];
  usage.record(model, result);
  respond(job, result, startedAt);
  log(`<- ${engine.label} request ${job.id}: ${result.ok ? "done" : "error: " + result.error} (${Date.now() - startedAt} ms)`);
  busy[model] -= 1;
  heartbeat();
  work(model);
}

// ---- picking up requests ------------------------------------------------------------------------

// A request that can never be processed is renamed, so it isn't re-read every second for ever.
function setAside(source, why) {
  try {
    fs.renameSync(source, source + ".bad");
    log(`Set aside ${path.basename(source)}: ${why}`);
  } catch { /* try again on the next poll */ }
}

function setAsideIfOld(source, why = "not readable JSON", ageMs = 60000) {
  try {
    if (Date.now() - fs.statSync(source).mtimeMs > ageMs) setAside(source, why);
  } catch { /* already gone */ }
}

// Reads a request file. Returns null (and deals with the file) when it must not be run.
function readRequest(source, id) {
  let text;
  try {
    text = withRetry(() => fs.readFileSync(source, "utf8")).replace(/^\uFEFF/, "").trim(); // tolerate a UTF-8 BOM
  } catch {
    return null; // locked: try again on the next poll
  }

  const encrypted = text.startsWith(MAGIC + ".");
  let request;
  try {
    if (secure.enabled && encrypted) request = JSON.parse(secure.open(text, `req:${id}`));
    else if (encrypted) { refuse(source, id, "This request is encrypted, but HomeServer has no key (HomeServer\\.env)."); return null; }
    else {
      request = JSON.parse(text);
      if (secure.enabled) { refuse(source, id, "HomeServer only accepts encrypted requests. Give the client the same key."); return null; }
    }
  } catch (err) {
    // never run; a few seconds' grace in case the drive sync has only copied part of it
    if (encrypted && secure.enabled) setAsideIfOld(source, "can't be decrypted (wrong key or changed file)", 10000);
    else setAsideIfOld(source); // probably still being written: try again on the next poll
    return null;
  }

  if (!request || String(request.id) !== id) { setAside(source, "id doesn't match the file name"); return null; }
  // replay protection for encrypted requests
  if (secure.enabled) {
    if (seen.includes(id)) { setAside(source, "this request was already answered"); return null; }
    if (typeof request.created !== "number" || Math.abs(Date.now() - request.created) > 24 * 3600 * 1000) {
      setAside(source, "too old (or the two PCs' clocks differ by more than a day)");
      return null;
    }
  }
  return request;
}

// Tells a client that is set up differently why it gets no answer.
function refuse(source, id, why) {
  try {
    writeTextAtomic(path.join(OUT, `response_${id}.json`),
      JSON.stringify({ id, status: "error", text: "", error: why, engine_status: "Encryption" }));
  } catch (err) { log("Could not write the refusal:", err.message); }
  setAside(source, why);
}

function pickUp(file) {
  const source = path.join(IN, file);
  const id = file.slice("request_".length, -".json".length);
  if (!ID_PATTERN.test(id)) { setAside(source, "bad id"); return; }
  if (known.has(id)) return;
  const request = readRequest(source, id);
  if (!request) return;
  known.add(id);

  const processingFile = path.join(PROCESSING, file);
  try {
    withRetry(() => fs.renameSync(source, processingFile));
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
    if (!/^request_.+\.json$/.test(f)) continue;
    try { pickUp(f); }
    catch (err) { log(`Problem with ${f}:`, err.message); }
  }
}

// Requests that were running when the server stopped go back into the queue.
for (const f of fs.readdirSync(PROCESSING)) {
  if (!/^request_.+\.json$/.test(f)) continue;
  try {
    // already answered just before the stop: don't ask the AI a second time
    if (fs.existsSync(path.join(OUT, f.replace(/^request_/, "response_")))) fs.rmSync(path.join(PROCESSING, f), { force: true });
    else fs.renameSync(path.join(PROCESSING, f), path.join(IN, f));
  }
  catch (err) { log("Could not requeue", f, err.message); }
}

// Answers nobody collected and leftover temp files are removed after a day.
for (const [folder, pattern] of [[OUT, /^response_.+\.(json|stream)(\.tmp)?$/], [IN, /\.(tmp|bad|enc)$/]]) {
  try {
    for (const f of fs.readdirSync(folder)) {
      const file = path.join(folder, f);
      if (pattern.test(f) && Date.now() - fs.statSync(file).mtimeMs > 24 * 60 * 60 * 1000) fs.rmSync(file, { force: true });
    }
  } catch (err) { log("Cleanup skipped:", err.message); }
}

// ---- login diagnostics ---------------------------------------------------------------------------

const diagnostics = { claude: { ok: true, message: "" }, codex: { ok: true, message: "" } };
const problems = { claude: null, codex: null }; // from real requests: login or quota

async function diagnose() {
  for (const [name, engine] of Object.entries(ENGINES)) {
    try {
      const result = await checkLogin(name, engine.exe);
      if (result.ok !== diagnostics[name].ok || result.message !== diagnostics[name].message) {
        log(`${engine.label}: ${result.ok ? "logged in" : result.message}`);
      }
      diagnostics[name] = result;
      if (result.ok && problems[name] && /log ?in/i.test(problems[name])) problems[name] = null;
    } catch (err) { log("Login check failed:", err.message); }
  }
  heartbeat();
}

function currentDiagnostics() {
  const out = {};
  for (const name of ["claude", "codex"]) {
    const d = diagnostics[name];
    out[name] = !d.ok ? d : problems[name] ? { ok: false, message: problems[name] } : d;
  }
  return out;
}

// ---- heartbeat -----------------------------------------------------------------------------------

function heartbeat() {
  try {
    ensureFolders();
    const processes = checkProcesses(busy);
    writeJsonAtomic(path.join(DATA, "heartbeat.json"), {
      status: "online",
      timestamp: Date.now(),
      is_processing: processes.is_processing,
      processes,
      queue: { claude: queues.claude.length, codex: queues.codex.length },
      engines: { claude: Boolean(ENGINES.claude.exe), codex: Boolean(ENGINES.codex.exe) },
      encrypted: secure.enabled,
      key_id: secure.keyId,
      diagnostics: currentDiagnostics(),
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
process.on("SIGHUP", shutdown);
process.on("SIGBREAK", shutdown);

log("HomeServer started. Data folder:", DATA);
for (const [name, e] of Object.entries(ENGINES)) log(`  ${e.label}: ${e.exe || "NOT FOUND"}`);
log(secure.enabled ? `  Encryption: AES-256-GCM (key ${secure.keyId})` : "  WARNING: no RELAY_KEY in .env, files are NOT encrypted.");
// From here on, log an unexpected error instead of losing the watcher (each job's try/finally frees its engine).
// Not earlier: a failure while starting must stop with an error, so start.bat shows it.
process.on("uncaughtException", (err) => console.log("Unexpected error:", err.stack || err));
process.on("unhandledRejection", (err) => console.log("Unexpected rejection:", (err && err.stack) || err));
heartbeat();
diagnose();
setInterval(diagnose, 5 * 60 * 1000);
setInterval(heartbeat, config.heartbeatMs);
setInterval(poll, config.pollMs);
poll();
