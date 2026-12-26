// What a worktree must hold before its jobs may run on a remote worker (config remoteRequires). The scheduler checks it
// and not the client: a client is the copy of its own worktree, so an old branch would not know the requirement.

import * as fs from "node:fs";
import * as path from "node:path";
import { errorMessage } from "../history.ts";
import { parseSafePosixSegments } from "./spec.ts";

/** A text that a file of the worktree must contain. */
export interface RemoteRequirement {
  /** Path below the root of the worktree, with `/`. */
  file: string;
  /** The file must contain this text as it is written (no pattern). */
  text: string;
}

/** How long an answer about a worktree is kept, in ms: one settle asks about every waiting job several times. */
const KeptAnswerMs = 1000;

const RequirementKeys = new Set(["file", "text"]);

/** Reads config remoteRequires. An unknown key is an error, unlike elsewhere: ignoring it would drop a condition. */
export function validateRemoteRequires(raw: unknown): RemoteRequirement[] {
  if (!Array.isArray(raw)) {
    throw new Error("config remoteRequires must be an array");
  }
  return raw.map((item: unknown, index) => {
    const scope = `config remoteRequires[${index}]`;
    if (item === null || typeof item !== "object" || Array.isArray(item)) {
      throw new Error(`${scope} must be an object`);
    }
    const unknown = Object.keys(item).find((key) => !RequirementKeys.has(key));
    if (unknown !== undefined) {
      throw new Error(`${scope} has the unknown key ${unknown}`);
    }
    const { file, text } = item as { file?: unknown; text?: unknown };
    if (typeof file !== "string" || parseSafePosixSegments(file) === null || file.endsWith("/")) {
      throw new Error(`${scope}.file must be a path below the worktree, with "/"`);
    }
    if (typeof text !== "string" || text.trim() === "") {
      throw new Error(`${scope}.text must be a non-empty string`);
    }
    return { file, text };
  });
}

/** Answers why the files of a worktree may not go to a remote worker. */
export class WorktreeRequirements {
  private readonly requirements: readonly RemoteRequirement[];
  private readonly now: () => number;
  private readonly answers = new Map<string, { at: number; problem: string | undefined }>();

  constructor(requirements: readonly RemoteRequirement[], now: () => number = Date.now) {
    this.requirements = requirements;
    this.now = now;
  }

  /** The first requirement that `worktree` does not meet, or undefined. A file that cannot be read is not met. */
  problemOf(worktree: string | undefined): string | undefined {
    if (this.requirements.length === 0) {
      return undefined;
    }
    if (worktree === undefined || worktree === "") {
      return "its client is too old to say which worktree it sends: merge main into the branch";
    }
    // The clock of the machine, not the scheduler's `now`: the forecast asks about times to come
    const at = this.now();
    const kept = this.answers.get(worktree);
    if (kept !== undefined && at >= kept.at && at - kept.at < KeptAnswerMs) {
      return kept.problem;
    }
    const problem = this.read(worktree);
    for (const [other, answer] of this.answers) {
      if (at < answer.at || at - answer.at >= KeptAnswerMs) {
        this.answers.delete(other);
      }
    }
    this.answers.set(worktree, { at, problem });
    return problem;
  }

  private read(worktree: string): string | undefined {
    for (const { file, text } of this.requirements) {
      let content: string;
      try {
        content = fs.readFileSync(path.join(worktree, file), "utf8");
      } catch (error) {
        return `${file} of ${worktree} cannot be read (${errorMessage(error)})`;
      }
      if (!content.includes(text)) {
        return `${file} of ${worktree} has no "${text}": merge main into the branch`;
      }
    }
    return undefined;
  }
}
