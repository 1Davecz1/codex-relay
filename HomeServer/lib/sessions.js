// Conversation memory per chat session: Data\history\<sessionId>.json
// Holds the turns of the chat and, per engine, the CLI session that already knows them,
// so the next message can continue that session instead of replaying the whole transcript.
const fs = require("fs");
const path = require("path");
const crypto = require("crypto");
const { writeTextAtomic, withRetry } = require("./files");

const MAX_TURNS = 200;
const KEEP_DAYS = 30;

// Short fingerprint of a message, to notice when the client's chat no longer matches the stored one.
function fingerprint(text) {
  // the client trims messages and collapses blank lines before sending them back, so compare in that form
  const normal = String(text || "").replace(/\r\n/g, "\n").replace(/\n{3,}/g, "\n\n").trim();
  return crypto.createHash("sha256").update(normal).digest("hex").slice(0, 16);
}

class Sessions {
  // secure: from lib/crypto.js. History is sealed with the same key as the other shared files.
  constructor(dir, secure) {
    this.dir = dir;
    this.secure = secure;
    fs.mkdirSync(dir, { recursive: true });
  }

  file(id) { return path.join(this.dir, `${id}.json`); }

  load(id) {
    const empty = { session_id: id, turns: [], cli: {}, updated: 0 };
    try {
      let text = withRetry(() => fs.readFileSync(this.file(id), "utf8")).replace(/^﻿/, "");
      if (this.secure.enabled) text = this.secure.open(text, `his:${id}`);
      const data = JSON.parse(text);
      return { ...empty, ...data, turns: Array.isArray(data.turns) ? data.turns : [], cli: data.cli || {} };
    } catch { return empty; } // missing, damaged or from another key: start the memory again
  }

  save(history) {
    history.updated = Date.now();
    history.turns = history.turns.slice(-MAX_TURNS);
    const text = JSON.stringify(history, null, 2);
    writeTextAtomic(this.file(history.session_id), this.secure.enabled ? this.secure.seal(text, `his:${history.session_id}`) : text);
  }

  // Removes memories nobody has used for a while.
  prune() {
    try {
      for (const f of fs.readdirSync(this.dir)) {
        const file = path.join(this.dir, f);
        if (Date.now() - fs.statSync(file).mtimeMs > KEEP_DAYS * 24 * 3600 * 1000) fs.rmSync(file, { force: true });
      }
    } catch { /* folder unreachable: try again at the next start */ }
  }
}

module.exports = { Sessions, fingerprint };
