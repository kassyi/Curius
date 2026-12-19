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
// Thinking tokens count towards this limit, and an answer that reaches it is cut off but still billed: this is the
// documented maximum without long decode. To spend less, lower the thinking level, not this number.
const MaxOutputTokens = 65536;
// A batch creation refused with 429 is asked again after 5 s, 10 s and 15 s before the next key has its turn
const CreateAttempts = 4;
const CreateRetryPauseMs = 5000;

// The batch guide of Google writes JOB_STATE_*, its REST reference BATCH_STATE_*. A batch that succeeded is not in the
// list: it has ended when it is `done` or holds its answers.
const FailedState = /^(?:JOB|BATCH)_STATE_(?:FAILED|CANCELLED|EXPIRED)$/;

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
 * 'refused' is a 403 that names neither the key nor the billing: the project of this key may not use the API, the one
 * of the next key may. A 429 is a rate limit, not a lack of credit.
 */
function keyFailureOf(response) {
  const { message } = errorOf(response);
  if (response.status === 401) {
    return 'unauthorized';
  }
  if (response.status === 402) {
    return 'no-credit';
  }
  if ((response.status === 400 || response.status === 403) && /api[_ ]key|unauthenticated/i.test(message)) {
    return 'unauthorized';
  }
  if (response.status === 403 && /billing|credit|budget|paid tier/i.test(message)) {
    return 'no-credit';
  }
  if (response.status === 403) {
    return 'refused';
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
 * Creates a Gemini inline batch with the first key that can. A rate limit (429) is asked again after a pause, and when
 * it stays, the next key has its turn: a 429 is never a lack of credit. When no key can and one was refused or limited,
 * that is an error, which must not read like a lack of credit.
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
  let refusal = '';
  for (let index = 0; index < keys.length; index++) {
    const name = label(index);
    let response;
    // Only a 429 is asked again: it says that no batch was created. After a 5xx or a lost connection a batch may exist,
    // and a second one would be billed again
    for (let attempt = 1; ; attempt++) {
      try {
        response = await send(fetchFn, keys[index], 'POST', urlPath, payload, clock);
      } catch (error) {
        if (error instanceof DeadlineReached) {
          throw new ApiError(`${name}: the batch was not created before the time limit of this run`);
        }
        throw new ApiError(`${name}: the request could not be sent (${error.message})`);
      }
      const pause = attempt * CreateRetryPauseMs;
      if (response.status !== 429 || attempt >= CreateAttempts || clock.now() + pause >= clock.deadline) {
        break;
      }
      await clock.sleep(pause);
    }
    if (response.status >= 200 && response.status < 300 && response.json && response.json.name) {
      return { index, key: keys[index], id: String(response.json.name) };
    }
    const { status, message } = errorOf(response);
    const problem = `${name}: creating the batch failed with HTTP ${response.status} ${status} ${message}`.trim();
    if (response.status === 429) {
      log(`${name}: skipped (rate limited)`);
      refusal ||= problem;
      continue;
    }
    const failure = keyFailureOf(response);
    if (!failure) {
      throw new ApiError(problem);
    }
    log(`${name}: skipped (${failure})`);
    if (failure === 'refused') {
      refusal ||= problem;
    }
  }
  if (refusal) {
    throw new ApiError(refusal);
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
    if (batch.done === true || batch.response || FailedState.test(state)) {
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
 * Rejects a blocked prompt, every finish reason other than STOP (a missing one means the model had not stopped) and empty/whitespace-only output.
 * @returns {{text: string} | {error: string}}
 */
function extractCandidateResult(response) {
  const candidates = response && Array.isArray(response.candidates) ? response.candidates : [];
  if (candidates.length === 0) {
    const blocked = response?.promptFeedback?.blockReason;
    return { error: blocked ? `blocked:${blocked}` : 'empty' };
  }
  const candidate = candidates[0];
  const finishReason = candidate && candidate.finishReason ? String(candidate.finishReason) : '';
  if (finishReason !== 'STOP') {
    return { error: `incomplete:${finishReason || 'no finish reason'}` };
  }
  const parts = candidate?.content?.parts;
  if (!Array.isArray(parts)) {
    return { error: 'empty' };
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

/**
 * Reads the inline results of an ended Gemini batch, returning the same Map shape as Anthropic's `fetchResults`.
 * @returns {Promise<Map<string, {text: string} | {error: string}>>}
 */
async function fetchResults(fetchFn, key, id, clock, completedBatch) {
  const batch = completedBatch ?? await retrieveBatch(fetchFn, key, id, clock);
  if (batch.error && !batch.response) {
    throw new ApiError(`batch failed: ${batch.error.status ?? ''} ${batch.error.message ?? 'unknown error'}`.trim());
  }
  // The batch guide of Google shows the answers in response.inlinedResponses, its REST reference in response.output
  const container = batch.response?.inlinedResponses ?? batch.response?.output?.inlinedResponses;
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
  DefaultModel,
  DefaultThinkingLevel,
  normalizeThinkingLevel,
  keyFailureOf,
  batchRequest,
  createBatch,
  waitForBatch,
  fetchResults,
  extractCandidateResult,
};
