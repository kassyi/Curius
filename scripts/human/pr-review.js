#!/usr/bin/env node
'use strict';

// Curius-specific first-pass pull request reviewer using Gemini API (default: gemini-4-neon, thinkingLevel=MEDIUM).
// Focuses on Curius invariants (Semantics Charter, Cross-Path Parity, Fail-Closed form coverage, C#/CUDA divergence,
// and compiler guardrails) rather than generic nits already covered by CodeRabbit / Qodo.
//
// Usage: node scripts/human/pr-review.js --pr <number> [--repo <owner/name>] [--dry-run] [--max-chars <n>]
//        node scripts/human/pr-review.js --self-test
//   --pr <number>       Pull request number to review.
//   --repo <owner/name> Repository (defaults to GITHUB_REPOSITORY or current `gh` repo).
//   --dry-run           Fetch PR metadata/diff and print size summary without calling Gemini or posting a comment.
//   --max-chars <n>     Maximum diff characters sent to the model (default: 240000).
// Environment:
//   GEMINI_API_KEYS     One Gemini API key per line (blank lines and `#` comments ignored); falls back to GEMINI_API_KEY.
//   GEMINI_MODEL        Optional model override (default: gemini-4-neon).
//   GEMINI_THINKING_LEVEL Optional thinkingLevel override: LOW, MEDIUM (default), HIGH, or XHIGH.
//   GH_TOKEN            GitHub token for `gh api`.
//   GITHUB_STEP_SUMMARY Optional path for step summary output.
// Exit code: 0 on success or graceful skip (no key/credit or no reviewable diff); 1 on error.

const fs = require('fs');
const os = require('os');
const path = require('path');
const { spawnSync } = require('child_process');
const { runPrReview, selectOwnedStickyCommentId } = require('./pr-review/flow');
const { DefaultInputLimitChars } = require('./pr-review/diff');

const root = path.resolve(__dirname, '..', '..');

function helpText() {
  const lines = fs.readFileSync(__filename, 'utf8').split('\n').slice(3);
  const header = [];
  for (const line of lines) {
    if (!line.startsWith('//')) {
      break;
    }
    header.push(line.replace(/^\/\/ ?/, ''));
  }
  return header.join('\n') + '\n';
}

function gh(args, input) {
  const result = spawnSync('gh', args, {
    cwd: root,
    encoding: 'utf8',
    input,
    maxBuffer: 1 << 28,
  });
  if (result.status !== 0) {
    throw new Error(`gh ${args[0]} failed: ${(result.stderr || result.stdout).trim()}`);
  }
  return result.stdout;
}

function resolveAuthorLogin() {
  if (process.env.GITHUB_ACTIONS === 'true') {
    return 'github-actions[bot]';
  }
  return gh(['api', 'user', '--jq', '.login']).trim();
}
function resolveRepo(explicit) {
  if (explicit) {
    return explicit;
  }
  if (process.env.GITHUB_REPOSITORY) {
    return process.env.GITHUB_REPOSITORY;
  }
  return gh(['repo', 'view', '--json', 'nameWithOwner', '--jq', '.nameWithOwner']).trim();
}

function main(argv) {
  const options = { pr: 0, repo: '', dryRun: false, maxChars: DefaultInputLimitChars };
  for (let i = 0; i < argv.length; i++) {
    const take = () => {
      if (i + 1 >= argv.length) {
        throw new Error(`${argv[i]} needs a value`);
      }
      return argv[++i];
    };
    switch (argv[i]) {
      case '--help': case '-h':
        process.stdout.write(helpText());
        return 0;
      case '--pr': options.pr = Number(take()); break;
      case '--repo': options.repo = take(); break;
      case '--dry-run': options.dryRun = true; break;
      case '--max-chars': options.maxChars = Number(take()); break;
      default:
        process.stderr.write(`Unknown argument: ${argv[i]}\n`);
        return 2;
    }
  }
  if (!Number.isInteger(options.pr) || options.pr <= 0) {
    process.stderr.write('pr-review: --pr <positive integer> is required\n');
    return 2;
  }
  const repo = resolveRepo(options.repo);
  const prompt = fs.readFileSync(path.join(__dirname, 'pr-review', 'prompt.md'), 'utf8').trim();

  const deps = {
    prompt,
    getPullRequest: (prNumber) => {
      const data = JSON.parse(gh(['api', `repos/${repo}/pulls/${prNumber}`]));
      return {
        number: data.number,
        title: data.title ?? '',
        body: data.body ?? '',
        baseSha: data.base?.sha ?? '',
        headSha: data.head?.sha ?? '',
        changedFiles: Number(data.changed_files ?? 0),
      };
    },
    getPullRequestFiles: (pr) => {
      // Pin the diff to the exact baseSha...headSha snapshot that the comment cites.
      const compare = JSON.parse(gh(['api', `repos/${repo}/compare/${pr.baseSha}...${pr.headSha}`]));
      return Array.isArray(compare.files) ? compare.files : [];
    },
    findExistingCommentId: (prNumber, marker) => {
      const raw = gh(['api', '--paginate', '--slurp', `repos/${repo}/issues/${prNumber}/comments?per_page=100`]);
      const comments = JSON.parse(raw).flat();
      return selectOwnedStickyCommentId(comments, marker, resolveAuthorLogin());
    },
    createComment: (prNumber, body) => {
      const tmpFile = path.join(os.tmpdir(), `curius-pr-review-${prNumber}-${process.pid}.json`);
      try {
        fs.writeFileSync(tmpFile, JSON.stringify({ body }));
        gh(['api', '-X', 'POST', `repos/${repo}/issues/${prNumber}/comments`, '--input', tmpFile]);
      } finally {
        if (fs.existsSync(tmpFile)) {
          fs.unlinkSync(tmpFile);
        }
      }
    },
    updateComment: (commentId, body) => {
      const tmpFile = path.join(os.tmpdir(), `curius-pr-review-edit-${commentId}-${process.pid}.json`);
      try {
        fs.writeFileSync(tmpFile, JSON.stringify({ body }));
        gh(['api', '-X', 'PATCH', `repos/${repo}/issues/comments/${commentId}`, '--input', tmpFile]);
      } finally {
        if (fs.existsSync(tmpFile)) {
          fs.unlinkSync(tmpFile);
        }
      }
    },
    fetchFn: fetch,
    sleep: (ms) => new Promise((resolve) => setTimeout(resolve, ms)),
    log: (line) => process.stdout.write(line + '\n'),
    appendSummary: (text) => {
      if (process.env.GITHUB_STEP_SUMMARY) {
        fs.appendFileSync(process.env.GITHUB_STEP_SUMMARY, text);
      }
    },
  };

  return runPrReview({
    prNumber: options.pr,
    dryRun: options.dryRun,
    env: process.env,
    limitChars: options.maxChars,
  }, deps);
}

if (process.argv.includes('--self-test')) {
  require('./pr-review/self-test').runSelfTest().then((failed) => process.exit(failed === 0 ? 0 : 1));
} else {
  Promise.resolve().then(() => main(process.argv.slice(2))).then(
    (code) => process.exit(code),
    (error) => {
      process.stderr.write(`pr-review: ${error.message}\n`);
      process.exit(1);
    });
}
