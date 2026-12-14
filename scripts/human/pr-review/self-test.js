'use strict';

// `node scripts/human/pr-review.js --self-test`: offline unit tests for diff packing, Gemini API calls,
// key fallback/redaction, and sticky PR comment creation/updates.

const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { isSkippedPath, packDiff } = require('./diff');
const { runPrReview, CommentMarker, SkipNoCredit, selectOwnedStickyCommentId } = require('./flow');
const { BaseUrl } = require('./api');

const KeyOne = 'AIzaSyFakePrKeyOne0123456789abcdefgh-p1Q2';
const KeyTwo = 'AIzaSyFakePrKeyTwo9876543210zyxwvuts-r3S4';

const tests = [];
function test(name, body) {
  tests.push({ name, body });
}

test('snapshot and binary files are skipped while C# and script files are kept', () => {
  assert.equal(isSkippedPath('tests/Snapshots/Foo.verified.cs'), true);
  assert.equal(isSkippedPath('tests/Snapshots/Foo.received.cu'), true);
  assert.equal(isSkippedPath('docs/img/diagram.png'), true);
  assert.equal(isSkippedPath('src/Compiler/Lowering/Foo.cs'), false);
  assert.equal(isSkippedPath('scripts/human/pr-review.js'), false);
});

test('packDiff prioritizes src/Compiler/ over docs/ when hitting the character budget', () => {
  const files = [
    { filename: 'docs/spec/guide.md', status: 'modified', additions: 50, deletions: 0, patch: 'a'.repeat(300) },
    { filename: 'tests/Foo.verified.cs', status: 'modified', additions: 100, deletions: 0, patch: 'v'.repeat(100) },
    { filename: 'src/Compiler/Emitter.cs', status: 'modified', additions: 10, deletions: 2, patch: 'c'.repeat(150) },
  ];
  const packed = packDiff(files, 320);
  assert.deepEqual(packed.included, ['src/Compiler/Emitter.cs']);
  assert.deepEqual(packed.skipped, ['tests/Foo.verified.cs']);
  assert.deepEqual(packed.omitted, ['docs/spec/guide.md']);
  assert.equal(packed.truncated, true);
});

function fakeGemini({ creditless = [], reviewText = 'No Curius-specific issues found.', expectedModel = 'gemini-4-neon', expectedThinking = 'MEDIUM' }) {
  const calls = [];
  const reply = (status, body) => ({ status, text: async () => JSON.stringify(body) });
  const fetchFn = async (url, init) => {
    const key = init.headers['x-goog-api-key'];
    const route = `${init.method} ${url.replace(BaseUrl, '')}`;
    calls.push({ route, key });
    assert.equal(route, `POST /v1beta/models/${expectedModel}:generateContent`);
    const body = JSON.parse(init.body);
    assert.equal(body.generationConfig.thinkingConfig.thinkingLevel, expectedThinking);
    if (creditless.includes(key)) {
      return reply(403, { error: { status: 'PERMISSION_DENIED', message: `Billing account has no credit (${key})` } });
    }
    return reply(200, {
      candidates: [{
        content: {
          parts: [
            { thought: true, text: 'Internal thought that must not appear in comment.' },
            { text: reviewText },
          ],
        },
        finishReason: 'STOP',
      }],
      usageMetadata: { promptTokenCount: 1200, candidatesTokenCount: 150, thoughtsTokenCount: 400 },
    });
  };
  return { fetchFn, calls };
}

function makeDeps({ fetchFn, files, existingCommentId = null }) {
  const log = [];
  const summary = [];
  const created = [];
  const updated = [];
  return {
    log,
    summary,
    created,
    updated,
    deps: {
      prompt: 'SYSTEM PROMPT',
      getPullRequest: (n) => ({ number: n, title: 'fix: sample', body: 'PR body', headSha: 'abcdef1234567890' }),
      getPullRequestFiles: () => files,
      findExistingCommentId: () => existingCommentId,
      createComment: (prNumber, body) => created.push({ prNumber, body }),
      updateComment: (commentId, body) => updated.push({ commentId, body }),
      fetchFn,
      sleep: async () => {},
      log: (line) => log.push(line),
      appendSummary: (text) => summary.push(text),
    },
  };
}

test('skips gracefully with exit 0 when no Gemini API key is configured', async () => {
  const { fetchFn, calls } = fakeGemini({});
  const h = makeDeps({ fetchFn, files: [{ filename: 'src/Compiler/A.cs', patch: '+int x;' }] });
  const code = await runPrReview({ prNumber: 42, dryRun: false, env: {} }, h.deps);
  assert.equal(code, 0);
  assert.equal(calls.length, 0);
  assert.ok(h.summary.join('\n').includes(SkipNoCredit(0)));
});

test('skips API call when PR only touches snapshot files, and discloses compare API truncation when changedFiles exceeds returned files', async () => {
  const { fetchFn, calls } = fakeGemini({});
  const h = makeDeps({ fetchFn, files: [{ filename: 'tests/A.verified.cs', patch: '+// snap' }] });
  const code = await runPrReview({ prNumber: 42, dryRun: false, env: { GEMINI_API_KEY: KeyOne } }, h.deps);
  assert.equal(code, 0);
  assert.equal(calls.length, 0);
  assert.equal(h.created.length, 0);
  assert.ok(h.summary.join('\n').includes('No reviewable code diff'));

  const hTrunc = makeDeps({ fetchFn, files: [{ filename: 'tests/A.verified.cs', patch: '+// snap' }] });
  hTrunc.deps.getPullRequest = (n) => ({ number: n, title: 'big pr', body: '', baseSha: '000', headSha: '111', changedFiles: 350 });
  assert.equal(await runPrReview({ prNumber: 43, dryRun: false, env: { GEMINI_API_KEY: KeyOne } }, hTrunc.deps), 0);
  assert.ok(hTrunc.summary.join('\n').includes('Partial coverage: 349 file(s)'));
  assert.ok(!hTrunc.summary.join('\n').includes('No reviewable code diff'));
});

test('falls back to second key, excludes thought parts, hides keys, and creates sticky comment', async () => {
  const { fetchFn } = fakeGemini({
    creditless: [KeyOne],
    reviewText: '- **[Parity] High** `src/Compiler/A.cs:10`: Native CPU path missing.',
  });
  const h = makeDeps({ fetchFn, files: [{ filename: 'src/Compiler/A.cs', patch: '+// change' }] });
  const code = await runPrReview({
    prNumber: 99,
    dryRun: false,
    env: { GEMINI_API_KEYS: `${KeyOne}\n${KeyTwo}` },
  }, h.deps);
  assert.equal(code, 0);
  assert.equal(h.created.length, 1);
  assert.equal(h.updated.length, 0);
  const body = h.created[0].body;
  assert.ok(body.startsWith(CommentMarker));
  assert.ok(body.includes('gemini-4-neon'));
  assert.ok(body.includes('MEDIUM'));
  assert.ok(body.includes('[Parity] High'));
  assert.ok(!body.includes('Internal thought'));
  const allOutput = [...h.log, ...h.summary, body].join('\n');
  for (const key of [KeyOne, KeyTwo]) {
    for (let i = 0; i + 5 <= key.length; i++) {
      assert.ok(!allOutput.includes(key.slice(i, i + 5)), `key leak: ${key.slice(i, i + 5)}`);
    }
  }
});

test('updates existing sticky comment instead of posting a duplicate', async () => {
  const { fetchFn } = fakeGemini({ expectedModel: 'gemini-3.8-flash', expectedThinking: 'HIGH' });
  const h = makeDeps({
    fetchFn,
    files: [{ filename: 'src/Compiler/A.cs', patch: '+// change' }],
    existingCommentId: 777,
  });
  const code = await runPrReview({
    prNumber: 99,
    dryRun: false,
    env: { GEMINI_API_KEY: KeyTwo, GEMINI_MODEL: 'gemini-3.8-flash', GEMINI_THINKING_LEVEL: 'high' },
  }, h.deps);
  assert.equal(code, 0);
  assert.equal(h.created.length, 0);
  assert.equal(h.updated.length, 1);
  assert.equal(h.updated[0].commentId, 777);
});

test('workflow checks out default branch, scopes concurrency to review job, and never runs fork PR code with secrets', () => {
  const root = path.resolve(__dirname, '..', '..', '..');
  const workflow = fs.readFileSync(path.join(root, '.github', 'workflows', 'curius-pr-review.yml'), 'utf8');
  assert.ok(workflow.includes('head.repo.full_name == github.repository'), 'pull_request must skip forks');
  assert.ok(workflow.includes('/gemini-review'), 'issue_comment trigger must require /gemini-review');
  assert.ok(workflow.includes('scripts/human/pr-review.js'), 'workflow must invoke pr-review.js');
  assert.ok(!/^concurrency:/m.test(workflow), 'concurrency must be job-scoped so skipped runs do not cancel active reviews');
  assert.ok(/^    concurrency:/m.test(workflow), 'review job must own concurrency');
});

test('selectOwnedStickyCommentId ignores spoofed human comments and selects only bot-owned sticky comment', () => {
  const comments = [
    { id: 101, user: { login: 'someone' }, body: `${CommentMarker}\nspoofed` },
    { id: 102, user: { login: 'github-actions[bot]' }, body: `quoted ${CommentMarker}` },
    { id: 103, user: { login: 'github-actions[bot]' }, body: `${CommentMarker}\nreal review` },
  ];
  assert.equal(selectOwnedStickyCommentId(comments, CommentMarker, 'github-actions[bot]'), 103);
  assert.equal(selectOwnedStickyCommentId(comments.slice(0, 2), CommentMarker, 'github-actions[bot]'), null);
});

test('missing text patch is reported as omitted rather than skipped', () => {
  const packed = packDiff([
    { filename: 'src/Compiler/Huge.cs', status: 'modified', additions: 5000, deletions: 0 },
    { filename: 'tests/A.verified.cs', status: 'modified', additions: 10, deletions: 0, patch: '+x' },
  ]);
  assert.deepEqual(packed.omitted, ['src/Compiler/Huge.cs']);
  assert.deepEqual(packed.skipped, ['tests/A.verified.cs']);
});

test('empty or MAX_TOKENS Gemini response fails without overwriting existing comment', async () => {
  const emptyFetch = async () => ({
    status: 200,
    text: async () => JSON.stringify({
      candidates: [{ finishReason: 'STOP', content: { parts: [{ text: '   ' }] } }],
    }),
  });
  const h1 = makeDeps({ fetchFn: emptyFetch, files: [{ filename: 'src/Compiler/A.cs', patch: '+int x;' }], existingCommentId: 55 });
  assert.equal(await runPrReview({ prNumber: 99, dryRun: false, env: { GEMINI_API_KEY: KeyOne } }, h1.deps), 1);
  assert.equal(h1.updated.length, 0);

  const truncatedFetch = async () => ({
    status: 200,
    text: async () => JSON.stringify({
      candidates: [{ finishReason: 'MAX_TOKENS', content: { parts: [{ text: '- **[Parity]** partial' }] } }],
    }),
  });
  const h2 = makeDeps({ fetchFn: truncatedFetch, files: [{ filename: 'src/Compiler/A.cs', patch: '+int x;' }], existingCommentId: 55 });
  assert.equal(await runPrReview({ prNumber: 99, dryRun: false, env: { GEMINI_API_KEY: KeyOne } }, h2.deps), 1);
  assert.equal(h2.updated.length, 0);
});

async function runSelfTest() {
  let failed = 0;
  for (const { name, body } of tests) {
    try {
      await body();
      process.stdout.write(`ok   ${name}\n`);
    } catch (error) {
      failed++;
      process.stdout.write(`FAIL ${name}\n     ${String(error.message).split('\n').join('\n     ')}\n`);
    }
  }
  process.stdout.write(`${tests.length - failed} of ${tests.length} self-tests passed.\n`);
  return failed;
}

module.exports = { runSelfTest };
