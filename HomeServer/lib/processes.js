// Checks which AI CLI processes are running on this PC (Windows "tasklist").
const { execFile } = require("child_process");

function runningImageNames() {
  return new Promise((resolve) => {
    execFile("tasklist", ["/FO", "CSV", "/NH"], { windowsHide: true, maxBuffer: 4 * 1024 * 1024 }, (err, stdout) => {
      if (err) return resolve(null);
      const names = new Set();
      for (const line of stdout.split(/\r?\n/)) {
        const m = line.match(/^"([^"]+)"/); // first CSV column = image name, e.g. "claude.exe"
        if (m) names.add(m[1].toLowerCase());
      }
      resolve(names);
    });
  });
}

// jobs = { claude: <running relay jobs>, codex: <running relay jobs> }
async function checkProcesses(jobs) {
  const names = await runningImageNames();
  const has = (n) => (names ? names.has(n) : false);
  return {
    claude_active: has("claude.exe") || jobs.claude > 0,
    codex_active: has("codex.exe") || jobs.codex > 0,
    claude_jobs: jobs.claude,
    codex_jobs: jobs.codex,
    check_ok: names !== null,
  };
}

module.exports = { checkProcesses };
