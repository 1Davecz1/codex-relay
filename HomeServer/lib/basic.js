const fs = require("node:fs");
const { privateSetting } = require("./env");

const MODEL = "gpt-4o-mini";
const ENDPOINT = "https://api.openai.com/v1/chat/completions";
const BADGE = "> ⚠️ **Quota Limit Reached:** Automatically fell back to ChatGPT (Basic).";

function readApiKey() { return privateSetting("OPENAI_API_KEY").trim(); }

function failure(error, status = "Error") {
  return { ok: false, text: "", error, status, usage: null };
}

async function runBasic(key, prompt, images, timeoutMs, model = MODEL, maxTokens) {
  if (!key) return failure("Set OPENAI_API_KEY in HomeServer/.env, then restart HomeServer.");
  try {
    const content = [{ type: "text", text: prompt }];
    let size = 0;
    for (const file of images) {
      size += (await fs.promises.stat(file)).size;
      if (size > 20 * 1024 * 1024) return failure("Basic ChatGPT accepts up to 20 MB of images per request in DevRelay.");
      const data = (await fs.promises.readFile(file)).toString("base64");
      const mime = file.endsWith(".webp") ? "image/webp" : "image/png";
      content.push({ type: "image_url", image_url: { url: `data:${mime};base64,${data}` } });
    }

    const response = await fetch(ENDPOINT, {
      method: "POST",
      headers: { Authorization: "Bearer " + key, "Content-Type": "application/json" },
      body: JSON.stringify({ model, messages: [{ role: "user", content }], max_completion_tokens: maxTokens }),
      signal: AbortSignal.timeout(Math.min(timeoutMs || 60000, 60000)),
    });
    // Use fixed messages for failures. API errors can include parts of a secret.
    if (response.status === 401 || response.status === 403) return failure("Check the OpenAI API key and project permissions.");
    if (response.status === 429) return failure("OpenAI API rate limit or billing quota reached.", "Limit reached");
    if (!response.ok) return failure("OpenAI API request failed (HTTP " + response.status + ").");
    const data = await response.json();
    const text = data.choices?.[0]?.message?.content?.trim();
    if (!text) return failure("OpenAI API returned no answer.");
    const usage = data.usage && {
      input_tokens: data.usage.prompt_tokens,
      output_tokens: data.usage.completion_tokens,
      total_tokens: data.usage.total_tokens,
    };
    return { ok: true, model: "basic", modelUsed: data.model || model, text, status: "OK", error: null, usage };
  } catch (error) {
    if (error.name === "TimeoutError" || error.name === "AbortError") return failure("OpenAI API request timed out.", "Timed out");
    return failure("Could not complete the Basic ChatGPT request. Check the server connection and attachments.");
  }
}

module.exports = { readApiKey, runBasic, BADGE };
