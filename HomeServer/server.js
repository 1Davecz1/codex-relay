// HomeServer: watches Data\in for request_<ID>.json from RelayClient, runs Claude Code or Codex,
// streams the answer into Data\out\response_<ID>.stream, then writes Data\out\response_<ID>.json.
// Requests, streams, answers and pictures are AES-256-GCM encrypted when a RELAY_KEY is set (lib/crypto.js).
// Also writes Data\heartbeat.json (every 3 s) and Data\usage.json.
const fs = require("fs");
const path = require("path");
const os = require("node:os");
const serverStarted = Math.round(Date.now() - process.uptime() * 1000);
const { buildPrompt, imageNames } = require("./lib/prompt");
const { findExecutable, runClaude, runCodex } = require("./lib/cli");
const { checkProcesses } = require("./lib/processes");
const { UsageTracker } = require("./lib/usage");
const { writeJsonAtomic, writeTextAtomic, withRetry } = require("./lib/files");
const { createCrypto, MAGIC } = require("./lib/crypto");
const { checkLogin } = require("./lib/diagnostics");
const { readSetting, privateSetting } = require("./lib/env");
const { readApiKey, runBasic, BADGE } = require("./lib/basic");
const { MODEL: GEMINI_MODEL, BADGE: GEMINI_BADGE, readGeminiKey, runGemini } = require("./lib/gemini");
const { Sessions, fingerprint } = require("./lib/sessions");

// ---- setup ---------------------------------------------------------------------------------------

let config;
try {
  config = JSON.parse(fs.readFileSync(path.join(__dirname, "config.json"), "utf8").replace(/^\uFEFF/, ""));
} catch (err) {
  console.error("config.json can't be read:", err.message);
  process.exit(1);
}

// An absolute DATA_DIR can be set per launch or in HomeServer/.env.
const configuredData = process.env.DATA_DIR || process.env.CODEX_RELAY_DATA ||
  readSetting("DATA_DIR") ||
  (path.resolve(__dirname, "..").toLowerCase() === "x:\\relayclient" && config.dataDir === "../Data"
    ? "X:\\Data" : config.dataDir || "../Data");
const DATA = path.resolve(__dirname, configuredData);
const IN = path.join(DATA, "in");
const OUT = path.join(DATA, "out");
const PROCESSING = path.join(DATA, "processing");
const HISTORY = path.join(DATA, "history");
const WORK = path.resolve(__dirname, config.workDir);
function ensureFolders() {
  for (const dir of [DATA, IN, OUT, PROCESSING, HISTORY, WORK]) fs.mkdirSync(dir, { recursive: true });
}
ensureFolders();

let apiKey = "";
try { apiKey = readApiKey(); }
catch { console.warn("Cannot read OPENAI_API_KEY. Basic ChatGPT will be unavailable."); }

let geminiKey = "";
try { geminiKey = readGeminiKey(); }
catch { console.warn("Cannot read GEMINI_API_KEY. Gemini will be unavailable."); }

const GROQ_MODEL = "openai/gpt-oss-20b";
let groqKey = "";
try { groqKey = privateSetting("GROQ_API_KEY").trim(); }
catch { console.warn("Cannot read GROQ_API_KEY. Groq will be unavailable."); }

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

const sessions = new Sessions(HISTORY, secure);

// Model tags the client can pick -> engine and the name that engine's CLI or API expects. Editable in config.json.
const MODELS = {
  [GEMINI_MODEL]: { engine: "gemini" },
  [GROQ_MODEL]: { engine: "groq", api: GROQ_MODEL },
  "gpt-4o-mini": { engine: "basic", api: "gpt-4o-mini" },
  "gpt-4o": { engine: "basic", api: "gpt-4o" },
  "claude-3-5-haiku": { engine: "claude", cli: "haiku" },
  "claude-3-5-sonnet": { engine: "claude", cli: "sonnet" },
  "opus-5.5": { engine: "claude", cli: "claude-opus-5-5" },
  "sonnet-5.5": { engine: "claude", cli: "claude-sonnet-5-5" },
  "fable-5.2": { engine: "claude", cli: "claude-fable-5-2" }, // needs usage credits
  "haiku-5.5": { engine: "claude", cli: "claude-haiku-5-5" },
  // Codex: the tag is the model name the CLI expects
  ...Object.fromEntries(["gpt-6.2-sol", "gpt-6.2-astra", "gpt-6.1-terra", "gpt-6.1-sol", "gpt-6-astra", "gpt-6-sol", "gpt-6-luna",
    "gpt-5.6-sol", "gpt-5.6-terra", "gpt-5.6-luna"].map((m) => [m, { engine: "codex", cli: m }])),
  ...(config.models || {}),
};

const EFFORTS = ["low", "medium", "high"];
// Output limits the client offers. The CLIs have no switch that shortens an answer, so the model is asked in words.
const LENGTHS = {
  300: "(Answer concisely: stay within about 300 tokens, roughly 200 words.)",
  2000: "(A detailed answer is welcome: stay within about 2000 tokens.)",
};
const ID_PATTERN = /^[A-Za-z0-9_-]{1,64}$/;
const IMAGE_PATTERN = /^image_[A-Za-z0-9_-]{1,80}\.(?:png|webp)$/;

function log(...args) {
  console.log(new Date().toLocaleTimeString(), ...args);
}

// ---- job queue: one job at a time per engine ------------------------------------------------------

const queues = { claude: [], codex: [], basic: [], gemini: [], groq: [] };
const busy = { claude: 0, codex: 0, basic: 0, gemini: 0, groq: 0 };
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
    model: result.model || job.model,
    status: result.ok ? "done" : "error",
    text: result.text,
    requestId: job.id,
    sessionId: job.sessionId || "",
    reply: result.text,
    images: result.images,
    modelUsed: result.modelUsed || job.tag || job.model,
    error: result.ok ? null : result.error,
    engine_status: result.status,
    // exact counts as reported by the CLI or API (input includes cached tokens)
    usage: result.usage && {
      ...result.usage,
      inputTokens: result.usage.input_tokens || 0,
      outputTokens: result.usage.output_tokens || 0,
      totalTokens: result.usage.total_tokens ?? ((result.usage.input_tokens || 0) + (result.usage.output_tokens || 0)),
    },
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
  if (!secure.enabled && !job.imageData) {
    return { dir: IN, files: names.map((n) => path.join(IN, n)).filter((p) => fs.existsSync(p)), clean() {} };
  }
  const dir = path.join(WORK, "tmp", job.id);
  const files = [];
  for (const name of names) {
    try {
      const inline = job.imageData && job.imageData[name];
      let data;
      if (typeof inline === "string" && inline.length <= 5592408 && /^[A-Za-z0-9+/]+={0,2}$/.test(inline)) {
        const bytes = Buffer.from(inline, "base64");
        const isImage = name.endsWith(".webp")
          ? bytes.toString("ascii", 0, 4) === "RIFF" && bytes.toString("ascii", 8, 12) === "WEBP"
          : bytes.subarray(0, 8).equals(Buffer.from("89504e470d0a1a0a", "hex"));
        if (isImage) data = bytes;
      }
      if (!data) data = secure.enabled
        ? secure.openBytes(withRetry(() => fs.readFileSync(path.join(IN, name + ".enc"))), `img:${name}`)
        : withRetry(() => fs.readFileSync(path.join(IN, name)));
      fs.mkdirSync(dir, { recursive: true });
      fs.writeFileSync(path.join(dir, name), data);
      files.push(path.join(dir, name));
    } catch (err) { log(`Picture ${name} was skipped:`, err.message); }
  }
  return { dir, files, clean() { fs.rmSync(dir, { recursive: true, force: true }); } };
}

// The messages before the newest one (the client already leaves out failed answers).
function priorTurns(job) {
  return job.messages.filter((m) => m && typeof m.content === "string" && (m.role === "user" || m.role === "assistant")).slice(0, -1);
}

// Id of a CLI session that has seen exactly the earlier turns of this chat, or null.
// Only Claude Code continues a session; Codex gets the transcript again.
function resumable(job, engineName) {
  if (engineName !== "claude" || !job.sessionId) return null;
  const known = sessions.load(job.sessionId).cli[engineName];
  const prior = priorTurns(job);
  // a resumed session carries the whole chat; past the window, start a fresh one with only the recent messages
  if (!known || !known.id || prior.length === 0 || prior.length > Math.min(6, config.maxHistoryMessages ?? 6)) return null;
  return known.count === prior.length && known.tail === fingerprint(prior[prior.length - 1].content) ? known.id : null;
}

// Appends this exchange to Data/history/<sessionId>.json and notes which CLI session knows it.
function rememberTurn(job, engineName, result) {
  if (!job.sessionId || !result.ok) return;
  try {
    const history = sessions.load(job.sessionId);
    const prior = priorTurns(job);
    const latest = job.messages[job.messages.length - 1];
    history.turns = [...prior, latest, { role: "assistant", content: result.text, model: result.model || engineName, usage: result.usage }]
      .map((m) => ({ role: m.role, content: m.content, model: m.model || undefined,
        images: m.images, file_attachments: m.file_attachments, usage: m.usage }));
    if (result.sessionId) history.cli[engineName] = { id: result.sessionId, count: prior.length + 2, tail: fingerprint(result.text) };
    sessions.save(history);
  } catch (err) { log(`Could not save the history of ${job.sessionId}:`, err.message); }
}

async function work(model) {
  if (busy[model] > 0 || queues[model].length === 0) return;
  const job = queues[model].shift();
  busy[model] += 1; // always released at the end, or this engine would stop answering
  heartbeat(); // show "Running" at once
  const engine = ENGINES[model];
  const label = engine?.label || ({ gemini: "Gemini", groq: "Groq", basic: "ChatGPT (Basic)" }[model]);
  const startedAt = Date.now();
  log(`-> ${label} request ${job.id} (${job.messages.length} messages, model ${job.cliModel || job.apiModel || "default"}, effort ${job.effort || "default"})`);

  let result;
  let images;
  let stream;
  try {
    if (engine && !engine.exe) throw new Error(`${engine.label} CLI was not found on this PC. Set its path in HomeServer\\config.json.`);
    // pictures from earlier turns too, so "what is in that picture?" still works
    images = pictures(job);
    // The API gets image bytes separately. Keep server-local file paths out of its prompt.
    const askBasic = () => runBasic(apiKey, buildPrompt(job.messages, [], config, job.app_context), images.files, config.timeoutMs, job.apiModel, job.maxTokens);
    const askGemini = (onText) => runGemini(geminiKey, buildPrompt(job.messages, [], config, job.app_context), images.files,
      { maxTokens: job.maxTokens, timeoutMs: config.timeoutMs, onText });
    if (engine) {
      stream = openStream(job.id);
      const ask = (resumeId) => engine.run(engine.exe,
        // a resumed session already knows the chat: send only the newest message
        (resumeId ? buildPrompt(job.messages.slice(-1), images.files, config) : buildPrompt(job.messages, images.files, config, job.app_context)) +
          (job.maxTokens ? "\n\n" + LENGTHS[job.maxTokens] : ""),
        images.files,
        { inDir: images.dir, workDir: WORK, timeoutMs: config.timeoutMs, onText: (text) => stream.write(text), model: job.cliModel, effort: job.effort, resumeId });
      const resumeId = resumable(job, model);
      if (resumeId) log(`   continuing Claude session for chat ${job.sessionId}`);
      result = await ask(resumeId);
      if (resumeId && !result.ok && !["Not logged in", "Limit reached", "Timed out"].includes(result.status)) {
        log(`   resuming ${job.sessionId} failed, sending the whole chat instead`);
        result = await ask(null);
      }
      if (!result.ok && result.status === "Limit reached" && job.allow_fallback) {
        problems[model] = `${label}: ${result.error}`;
        usage.record(model, result);
        const useGemini = job.fallback_provider === "gemini";
        const fallback = useGemini ? await askGemini() : await askBasic();
        usage.record(useGemini ? "gemini" : "basic", fallback);
        const fallbackLabel = useGemini ? "Gemini" : "ChatGPT (Basic)";
        result = fallback.ok
          ? { ...fallback, text: (useGemini ? GEMINI_BADGE : BADGE) + "\n\n" + fallback.text }
          : { ...result, error: `${result.error}\n${fallbackLabel} fallback unavailable: ${fallback.error}` };
      } else {
        problems[model] = result.ok ? null : ["Not logged in", "Limit reached"].includes(result.status) ? `${label}: ${result.error}` : problems[model];
        usage.record(model, result);
      }
    } else if (model === "gemini") {
      stream = openStream(job.id);
      result = await askGemini(text => stream.write(text));
      usage.record("gemini", result);
    } else if (model === "groq") {
      const latestImages = job.messages.at(-1)?.images || [];
      result = await runBasic(groqKey, buildPrompt(job.messages, [], config, job.app_context),
        [...job.images, ...(Array.isArray(latestImages) ? latestImages : [])], config.timeoutMs, GROQ_MODEL, job.maxTokens, "groq");
      usage.record("groq", result);
    } else {
      result = await askBasic();
      usage.record("basic", result);
    }
    rememberTurn(job, model, result);
  } catch (err) {
    result = { ok: false, text: "", usage: null, status: "Error", error: String(err.message || err) };
  }

  try {
    if (stream) stream.close();
    if (images) images.clean();
  } catch (err) { log("Cleanup after the job failed:", err.message); }
  respond(job, result, startedAt);
  log(`<- ${label} request ${job.id}: ${result.ok ? "done" : "error: " + result.error} (${Date.now() - startedAt} ms)`);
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

  // Current clients send "provider" (engine), "model" (tag) and "effort". Older ones send the engine in "model".
  const isEngine = (name) => typeof name === "string" && Object.hasOwn(queues, name);
  let model = isEngine(request.provider) ? request.provider : isEngine(request.model) ? request.model : null;
  const tag = typeof request.model_id === "string" ? request.model_id : typeof request.model === "string" && !isEngine(request.model) ? request.model : "";
  const choice = Object.hasOwn(MODELS, tag) ? MODELS[tag] : null;
  if (choice && !model) model = choice.engine;
  const useChoice = choice && choice.engine === model;
  const sessionId = request.sessionId || request.session_id;
  const job = {
    id,
    model: model || String(request.model),
    sessionId: typeof sessionId === "string" && ID_PATTERN.test(sessionId) ? sessionId : "",
    effort: EFFORTS.includes(request.effort) ? request.effort : undefined,
    maxTokens: Object.hasOwn(LENGTHS, request.maxTokens) ? Number(request.maxTokens) : undefined,
    tag: useChoice ? tag : "",
    cliModel: useChoice ? choice.cli : undefined,
    apiModel: useChoice ? choice.api : undefined,
    allow_fallback: request.allow_fallback === true,
    fallback_provider: request.fallback_provider === "gemini" ? "gemini" : "basic",
    conversation_id: String(request.conversation_id || ""),
    app_context: typeof request.app_context === "string" ? request.app_context.slice(0, 8000) : "",
    messages: Array.isArray(request.messages) ? request.messages : [],
    images: Array.isArray(request.images) ? request.images : [],
    imageData: request.image_data && Object.keys(request.image_data).length > 0 ? request.image_data : null,
    processingFile,
  };
  if (!model) {
    respond(job, { ok: false, text: "", usage: null, status: "Error", error: `Unknown model "${request.model}". Use "claude", "codex", "basic", "gemini", or "groq", or a model from config.json.` }, Date.now());
    return;
  }
  // never answer with a different model than the one asked for
  if (tag && !useChoice) {
    respond(job, { ok: false, text: "", usage: null, status: "Error", error: `Model "${tag.slice(0, 60)}" is not set up for ${model}. Add it under "models" in HomeServer\\config.json.` }, Date.now());
    return;
  }
  if (job.sessionId && job.messages.length === 1 && job.messages[0]?.role === "user")
    job.messages = [...sessions.load(job.sessionId).turns, ...job.messages];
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
      server_host: os.hostname(),
      server_pid: process.pid,
      server_started: serverStarted,
      is_processing: processes.is_processing,
      processes,
      queue: { claude: queues.claude.length, codex: queues.codex.length, basic: queues.basic.length, gemini: queues.gemini.length, groq: queues.groq.length },
      engines: { claude: Boolean(ENGINES.claude.exe), codex: Boolean(ENGINES.codex.exe), basic: Boolean(apiKey), gemini: Boolean(geminiKey), groq: Boolean(groqKey) },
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
log(`  ChatGPT (Basic): ${apiKey ? "API key configured" : "OPENAI_API_KEY not configured"}`);
log(`  Gemini: ${geminiKey ? "API key configured" : "GEMINI_API_KEY not configured"}`);
log(`  Groq: ${groqKey ? "API key configured" : "GROQ_API_KEY not configured"}`);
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
