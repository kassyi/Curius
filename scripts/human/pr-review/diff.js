'use strict';

// Filters and packs pull request file diffs for the Curius-specific review prompt.
// Snapshot files (*.verified.*, *.received.*) and binaries are skipped so a generator change does not crowd out code.

const DefaultInputLimitChars = 240000;

const SkippedPatterns = [
  /\.verified\.[^/]+$/i,
  /\.received\.[^/]+$/i,
  /\.(png|jpe?g|gif|webp|ico|svg|pdf|zip|gz|tar|nupkg|dll|exe|pdb|bin|wasm|ttf|woff2?)$/i,
  /(^|\/)(package-lock\.json|yarn\.lock|pnpm-lock\.yaml)$/i,
];

/** Whether a changed file path should be excluded from the LLM diff payload. */
function isSkippedPath(filePath) {
  const normalized = String(filePath ?? '').replace(/\\/g, '/');
  return SkippedPatterns.some((pattern) => pattern.test(normalized));
}

/** Priority bucket for packing when the diff exceeds the character budget (smaller number = higher priority). */
function priorityOf(filePath) {
  const normalized = String(filePath ?? '').replace(/\\/g, '/');
  if (normalized.startsWith('src/Compiler/')) return 0;
  if (normalized.startsWith('src/')) return 1;
  if (normalized.startsWith('tests/')) return 2;
  if (normalized.startsWith('scripts/') || normalized.startsWith('.github/')) return 3;
  return 4;
}

/**
 * Selects and formats pull request file patches within `limitChars`.
 * @param {{filename: string, status?: string, additions?: number, deletions?: number, patch?: string}[]} files
 * @param {number} [limitChars]
 * @returns {{text: string, included: string[], skipped: string[], omitted: string[], truncated: boolean}}
 */
function packDiff(files, limitChars = DefaultInputLimitChars) {
  const skipped = [];
  const omitted = [];
  const candidates = [];
  for (const file of files) {
    if (isSkippedPath(file.filename)) {
      skipped.push(file.filename);
      continue;
    }
    if (!file.patch) {
      // Text file whose patch GitHub omitted (e.g. oversized diff) must be disclosed as omitted, not skipped
      omitted.push(file.filename);
      continue;
    }
    candidates.push(file);
  }

  // Stable sort by priority, preserving original order within the same bucket
  const ordered = candidates
    .map((file, index) => ({ file, index, priority: priorityOf(file.filename) }))
    .sort((a, b) => (a.priority - b.priority) || (a.index - b.index))
    .map((entry) => entry.file);

  const sections = [];
  const included = [];
  let used = 0;

  for (const file of ordered) {
    const header = `### ${file.filename} (${file.status ?? 'modified'}, +${file.additions ?? 0}/-${file.deletions ?? 0})\n\`\`\`diff\n`;
    const footer = '\n```\n';
    const block = `${header}${file.patch}${footer}`;
    if (used + block.length <= limitChars) {
      sections.push(block);
      included.push(file.filename);
      used += block.length;
    } else {
      omitted.push(file.filename);
    }
  }

  return {
    text: sections.join('\n'),
    included,
    skipped,
    omitted,
    truncated: omitted.length > 0,
  };
}

module.exports = { DefaultInputLimitChars, isSkippedPath, priorityOf, packDiff };
