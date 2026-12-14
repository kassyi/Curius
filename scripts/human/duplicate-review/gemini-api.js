'use strict';

// The Gemini Batch API calls of the weekly review, as raw HTTP (Node's fetch; no SDK, no package). `fetchFn` is
// injected so that the self-test never reaches the network.
//   POST /v1beta/models/{model}:batchGenerateContent   create inline batch; returns an LRO {name: "batches/..."}
//   GET  /v1beta/{name}                                status and inline results when done === true
// A batch belongs to the project of the key that created it: status and results are read with that key only.

const { ApiError, DeadlineReached } = require('./api');

const BaseUrl = 'https://generativelanguage.googleapis.com';
const DefaultModel = 'gemini-4-neon';
const DefaultThinkingLevel = 'HIGH';
const MaxOutputTokens = 16000;

const TerminalStates = new Set([
  'JOB_STATE_SUCCEEDED',
  'JOB_STATE_FAILED',
  'JOB_STATE_CANCELLED',
  'JOB_STATE_EXPIRED',
  'JOB_STATE_PARTIALLY_SUCCEEDED',
]);

const ValidThinkingLevels = new Set(['LOW', 'MEDIUM', 'HIGH', 'XHIGH']);

/**
 * Normalizes a thinking level option, falling back to `DefaultThinkingLevel` when omitted.
 * @param {string | undefined} raw
 * @returns {string}
 */
function normalizeThinkingLevel(raw) {
  const value = (raw ?? '').trim().toUpperCase();
  if (!value) {
    return DefaultThinkingLevel;
  }
  if (!ValidThinkingLevels.has(value)) {
    throw new ApiError(`Unsupported GEMINI_THINKING_LEVEL "${raw}": expected LOW, MEDIUM, HIGH or XHIGH`);
  }
  return value;
}

/**
 * @param {typeof fetch} fetchFn
 * @param {string} key
 * @param {string} method
 * @param {string} urlPath
 * @param {unknown} [body]
 * @param {{deadline: number, now: () => number, timers?: {setTimeout: Function, clearTimeout: Function}}} [clock]
 * @returns {Promise<{status: number, text: string, json: any}>}
 */
async function send(fetchFn, key, method, urlPath, body, clock) {
  const controller = new AbortController();
  const timers = clock && clock.timers ? clock.timers : { setTimeout, clearTimeout };
  const timer = clock ? timers.setTimeout(() => controller.abort(), Math.max(0, clock.deadline - clock.now())) : null;
  let response;
  let text;
  try {
    response = await fetchFn(BaseUrl + urlPath, {
      method,
      headers: { 'x-goog-api-key': key, 'content-type': 'application/json' },
      body: body === undefined ? undefined : JSON.stringify(body),
      signal: controller.signal,
    });
    text = await response.text();
  } catch (error) {
    if (controller.signal.aborted) {
      throw new DeadlineReached('a request was still going on at the deadline');
    }
    throw error;
  } finally {
    if (timer !== null) {
      timers.clearTimeout(timer);
    }
  }
  let json = null;
  try {
    json = JSON.parse(text);
  } catch (error) {
    json = null;
  }
  return { status: response.status, text, json };
}

/** The error status and message of a Gemini API response, empty strings when the body has none. */
function errorOf(response) {
  const error = response.json && response.json.error ? response.json.error : {};
  return { status: String(error.status ?? ''), message: String(error.message ?? '') };
}

/**
 * Why a Gemini API key cannot be used for the review, or '' when the response is not a key/credit failure.
 * Transient 429 rate-limit / per-minute quota errors are intentionally NOT classified as 'no-credit' so callers retry them.
 */
function keyFailureOf(response) {
  const { status, message } = errorOf(response);
  if (response.status === 401) {
    return 'unauthorized';
  }
  if (response.status === 402) {
    return 'no-credit';
  }
  if ((response.status === 400 || response.status === 403) && /api[_ ]key|not valid|unauthenticated/i.test(message)) {
    return 'unauthorized';
  }
  if (response.status === 403 && /billing|credit|budget|paid tier/i.test(message)) {
    return 'no-credit';
  }
  if (response.status === 403 && status === 'PERMISSION_DENIED') {
    return 'unauthorized';
  }
  return '';
}

/** One inline request of a Gemini batch for pull request `number`. */
function batchRequest(number, context, prompt, { thinkingLevel = DefaultThinkingLevel } = {}) {
  return {
    metadata: { key: `pr-${number}` },
    request: {
      contents: [{ role: 'user', parts: [{ text: `${context}\n\n---\n\n${prompt}` }] }],
      generationConfig: {
        maxOutputTokens: MaxOutputTokens,
        thinkingConfig: { thinkingLevel },
      },
    },
  };
}

/**
 * Creates a Gemini inline batch with the first key that can.
 * @returns {Promise<{index: number, key: string, id: string} | {tried: number}>}
 */
async function createBatch(fetchFn, keys, requests, label, log, clock, { model = DefaultModel } = {}) {
  const payload = {
    batch: {
      display_name: 'duplicate-review',
      input_config: {
        requests: { requests },
      },
    },
  };
  const urlPath = `/v1beta/models/${encodeURIComponent(model)}:batchGenerateContent`;
  for (let index = 0; index < keys.length; index++) {
    const name = label(index);
    let response;
    try {
      response = await send(fetchFn, keys[index], 'POST', urlPath, payload, clock);
    } catch (error) {
      if (error instanceof DeadlineReached) {
        throw new ApiError(`${name}: the batch was not created before the time limit of this run`);
      }
      throw new ApiError(`${name}: the request could not be sent (${error.message})`);
    }
    if (response.status >= 200 && response.status < 300 && response.json && response.json.name) {
      return { index, key: keys[index], id: String(response.json.name) };
    }
    const failure = keyFailureOf(response);
    if (failure) {
      log(`${name}: skipped (${failure})`);
      continue;
    }
    const { status, message } = errorOf(response);
    throw new ApiError(`${name}: creating the batch failed with HTTP ${response.status} ${status} ${message}`.trim());
  }
  return { tried: keys.length };
}

/** Retrieves the batch LRO, retrying transient failures (429, 5xx, network). */
async function retrieveBatch(fetchFn, key, id, clock, attempts = 5) {
  const urlPath = `/v1beta/${id}`;
  for (let attempt = 1; ; attempt++) {
    let response = null;
    let problem = '';
    try {
      response = await send(fetchFn, key, 'GET', urlPath, undefined, clock);
    } catch (error) {
      if (error instanceof DeadlineReached) {
        throw error;
      }
      problem = `the request could not be sent (${error.message})`;
    }
    if (response && response.status === 200 && response.json) {
      return response.json;
    }
    if (response) {
      const { status, message } = errorOf(response);
      problem = `HTTP ${response.status} ${status} ${message}`.trim();
    }
    const retryable = !response || response.status === 429 || response.status >= 500;
    if (!retryable || attempt >= attempts) {
      throw new ApiError(`reading the batch failed: ${problem}`);
    }
    const pause = attempt * 5000;
    if (clock.now() + pause >= clock.deadline) {
      throw new DeadlineReached(problem);
    }
    await clock.sleep(pause);
  }
}

/**
 * Waits until the Gemini batch LRO finishes, polling every `pollMs`.
 * @returns {Promise<{ended: true, batch: any} | {ended: false}>}
 */
async function waitForBatch(fetchFn, key, id, { pollMs, deadline, sleep, now, timers }) {
  for (;;) {
    let batch;
    try {
      batch = await retrieveBatch(fetchFn, key, id, { sleep, now, deadline, timers });
    } catch (error) {
      if (error instanceof DeadlineReached) {
        return { ended: false };
      }
      throw error;
    }
    const state = String(batch.metadata?.state ?? batch.state ?? '');
    if (batch.done === true || TerminalStates.has(state)) {
      return { ended: true, batch };
    }
    if (now() + pollMs >= deadline) {
      return { ended: false };
    }
    await sleep(pollMs);
  }
}

/**
 * Extracts and validates the non-thought text of a GenerateContentResponse.
 * Rejects incomplete finish reasons (anything other than STOP) and empty/whitespace-only output.
 * @returns {{text: string} | {error: string}}
 */
function extractCandidateResult(response) {
  const candidates = response && Array.isArray(response.candidates) ? response.candidates : [];
  if (candidates.length === 0) {
    return { error: 'empty' };
  }
  const candidate = candidates[0];
  const finishReason = candidate && candidate.finishReason ? String(candidate.finishReason) : '';
  if (finishReason && finishReason !== 'STOP') {
    return { error: `incomplete:${finishReason}` };
  }
  const parts = candidate?.content?.parts;
  if (!Array.isArray(parts)) {
    return { error: finishReason || 'empty' };
  }
  const text = parts
    .filter((part) => !part.thought && typeof part.text === 'string')
    .map((part) => part.text)
    .join('\n')
    .trim();
  if (text.length === 0) {
    return { error: 'empty' };
  }
  return { text };
}

/** Extracts the non-thought text parts of a GenerateContentResponse, or null when empty/incomplete. */
function extractResponseText(response) {
  const outcome = extractCandidateResult(response);
  return 'text' in outcome ? outcome.text : null;
}

/**
 * Reads the inline results of an ended Gemini batch, returning the same Map shape as Anthropic's `fetchResults`.
 * @returns {Promise<Map<string, {text: string} | {error: string}>>}
 */
async function fetchResults(fetchFn, key, id, clock, completedBatch) {
  const batch = completedBatch ?? await retrieveBatch(fetchFn, key, id, clock);
  if (batch.error && !batch.response) {
    throw new ApiError(`batch failed: ${batch.error.status ?? ''} ${batch.error.message ?? 'unknown error'}`.trim());
  }
  const container = batch.response?.inlinedResponses;
  const items = Array.isArray(container?.inlinedResponses)
    ? container.inlinedResponses
    : (Array.isArray(container) ? container : null);
  if (!items) {
    const state = String(batch.metadata?.state ?? batch.state ?? 'unknown');
    throw new ApiError(`batch ended without inline responses (state: ${state})`);
  }
  const results = new Map();
  for (const entry of items) {
    const customId = String(entry.metadata?.key ?? '');
    if (!customId) {
      continue;
    }
    if (entry.error) {
      results.set(customId, { error: String(entry.error.status || entry.error.message || 'error') });
      continue;
    }
    results.set(customId, extractCandidateResult(entry.response));
  }
  return results;
}

module.exports = {
  ApiError,
  DeadlineReached,
  BaseUrl,
  DefaultModel,
  DefaultThinkingLevel,
  MaxOutputTokens,
  normalizeThinkingLevel,
  keyFailureOf,
  batchRequest,
  createBatch,
  waitForBatch,
  fetchResults,
  extractCandidateResult,
  extractResponseText,
};
