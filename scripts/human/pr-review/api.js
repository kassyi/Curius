'use strict';

// Single-request Gemini API client for the G#-specific pull request review, as raw HTTP (Node's fetch; no SDK).
// Reuses error classification and thinking-level validation from `duplicate-review/gemini-api.js`.

const geminiBatch = require('../duplicate-review/gemini-api');

const BaseUrl = geminiBatch.BaseUrl;
const DefaultModel = 'gemini-4-neon';
const DefaultThinkingLevel = 'MEDIUM';
const MaxOutputTokens = 8192;

class ApiError extends Error {}

/**
 * Normalizes thinking level with `DefaultThinkingLevel` fallback.
 * @param {string | undefined} raw
 * @returns {string}
 */
function normalizeThinkingLevel(raw) {
  const value = (raw ?? '').trim().toUpperCase();
  if (!value) {
    return DefaultThinkingLevel;
  }
  return geminiBatch.normalizeThinkingLevel(value);
}

/** Builds the `generateContent` request body. */
function buildRequest(systemPrompt, userContent, { thinkingLevel = DefaultThinkingLevel } = {}) {
  return {
    systemInstruction: {
      parts: [{ text: systemPrompt }],
    },
    contents: [
      { role: 'user', parts: [{ text: userContent }] },
    ],
    generationConfig: {
      maxOutputTokens: MaxOutputTokens,
      thinkingConfig: { thinkingLevel },
    },
  };
}

/**
 * Sends one `generateContent` request with retry on transient 429/5xx/network errors.
 * @returns {Promise<{status: number, text: string, json: any}>}
 */
async function sendWithRetry(fetchFn, key, model, body, { sleep, attempts = 3 }) {
  const url = `${BaseUrl}/v1beta/models/${encodeURIComponent(model)}:generateContent`;
  for (let attempt = 1; ; attempt++) {
    let response = null;
    let problem = '';
    try {
      const raw = await fetchFn(url, {
        method: 'POST',
        headers: { 'x-goog-api-key': key, 'content-type': 'application/json' },
        body: JSON.stringify(body),
      });
      const text = await raw.text();
      let json = null;
      try {
        json = JSON.parse(text);
      } catch (error) {
        json = null;
      }
      response = { status: raw.status, text, json };
    } catch (error) {
      problem = `the request could not be sent (${error.message})`;
    }
    if (response) {
      if (response.status >= 200 && response.status < 300 && response.json) {
        return response;
      }
      if (geminiBatch.keyFailureOf(response)) {
        return response;
      }
      const err = response.json && response.json.error ? response.json.error : {};
      problem = `HTTP ${response.status} ${err.status ?? ''} ${err.message ?? ''}`.trim();
    }
    const retryable = !response || response.status === 429 || response.status >= 500;
    if (!retryable || attempt >= attempts) {
      throw new ApiError(`Gemini request failed: ${problem}`);
    }
    await sleep(attempt * 5000);
  }
}

/**
 * Calls Gemini `generateContent` trying `keys` in order, skipping unauthorized / no-credit keys.
 * @returns {Promise<{index: number, text: string, usage: any} | {tried: number}>}
 */
async function generateReview(fetchFn, keys, systemPrompt, userContent, label, log, {
  model = DefaultModel,
  thinkingLevel = DefaultThinkingLevel,
  sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms)),
} = {}) {
  const body = buildRequest(systemPrompt, userContent, { thinkingLevel });
  for (let index = 0; index < keys.length; index++) {
    const name = label(index);
    const response = await sendWithRetry(fetchFn, keys[index], model, body, { sleep });
    if (response.status >= 200 && response.status < 300 && response.json) {
      const text = geminiBatch.extractResponseText(response.json);
      if (text === null) {
        const reason = response.json.candidates?.[0]?.finishReason ?? 'empty';
        throw new ApiError(`${name}: Gemini returned no text (finishReason: ${reason})`);
      }
      return { index, text: text.trim(), usage: response.json.usageMetadata ?? null };
    }
    const failure = geminiBatch.keyFailureOf(response);
    if (failure) {
      log(`${name}: skipped (${failure})`);
      continue;
    }
    const err = response.json && response.json.error ? response.json.error : {};
    throw new ApiError(`${name}: Gemini request failed with HTTP ${response.status} ${err.status ?? ''} ${err.message ?? ''}`.trim());
  }
  return { tried: keys.length };
}

module.exports = {
  ApiError,
  BaseUrl,
  DefaultModel,
  DefaultThinkingLevel,
  MaxOutputTokens,
  normalizeThinkingLevel,
  buildRequest,
  generateReview,
};
