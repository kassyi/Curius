// Checks of `--local=<reason>`: which words the option takes, from when a bare `--local` is refused, and the count.

import type * as Assert from "node:assert";
import * as fs from "node:fs";
import * as os from "node:os";
import * as path from "node:path";
import { parseArgs } from "./cli.ts";
import { UsageExitCode } from "./constants.ts";
import { LocalReasonRequiredFrom, LocalReasons, noteLocalRun } from "./local-reason.ts";
import { captureStderr } from "./remote/checks-support.ts";

type AssertModule = typeof Assert;

/** What `run <args>` is refused with at the time `now`; "" when it is accepted. */
async function refusalOf(args: string[], now: number): Promise<string> {
  const exit = process.exit;
  let code: unknown;
  process.exit = ((status?: unknown) => {
    code = status;
    throw new Error("exited");
  }) as typeof process.exit;
  try {
    return await captureStderr(() => {
      try {
        parseArgs(["run", ...args, "--", "x"], now);
      } catch (error) {
        if (code !== UsageExitCode) {
          throw error;
        }
      }
    });
  } finally {
    process.exit = exit;
  }
}

export const LocalReasonChecks: Record<string, (assert: AssertModule) => void | Promise<void>> = {
  async localReasonOption(assert: AssertModule): Promise<void> {
    const [before, after] = [LocalReasonRequiredFrom - 1, LocalReasonRequiredFrom];
    for (const now of [before, after]) {
      for (const reason of Object.keys(LocalReasons)) {
        const parsed = parseArgs(["run", `--local=${reason}`, "--weight", "2", "--", "x"], now);
        assert.deepStrictEqual([parsed.local, parsed.localReason, parsed.weight], [true, reason, 2]);
      }
      for (const word of ["", "Windows", "linux", "toString", "windows,msvc"]) {
        assert.match(await refusalOf([`--local=${word}`], now), /is not a known reason: --local=windows\|/, word);
      }
      assert.match(await refusalOf(["--local=files", "--remote"], now), /cannot be used together/);
      assert.strictEqual(parseArgs(["run", "--", "x"], now).local, undefined);
      assert.strictEqual(parseArgs(["run", "--exclusive", "--reason", "gcd", "--", "x"], now).local, true);
      // What follows `--` belongs to the command
      assert.strictEqual(parseArgs(["run", "--", "a", "--local"], now).local, undefined);
    }
    assert.strictEqual(parseArgs(["run", "--local", "--", "x"], before).local, true);
    assert.match(await refusalOf(["--local"], after), /--local needs a reason: --local=windows\|msvc\|timing\|files\|compare\./);
    // One reason is enough, wherever it stands, and --exclusive has its own
    for (const args of [
      ["--local", "--local=files"],
      ["--local=files", "--local"],
    ]) {
      assert.strictEqual(parseArgs(["run", ...args, "--", "x"], after).localReason, "files");
    }
    const alone = ["--exclusive", "--reason", "gcd"];
    assert.strictEqual(parseArgs(["run", ...alone, "--local", "--", "x"], after).local, true);
    assert.match(await refusalOf([...alone, "--local=gcd"], after), /is not a known reason/);
  },

  async localReasonCount(assert: AssertModule): Promise<void> {
    const top = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-local-"));
    try {
      const state = path.join(top, "state");
      const log = path.join(state, "local-runs.jsonl");
      const said = await captureStderr(() => noteLocalRun(state, { local: true }, path.join(top, "wt-a"), 0));
      assert.match(said, /warning: --local without a reason will be an error from \d{4}-\d\d-\d\d: write --local=/);
      const msvc = { local: true, localReason: "msvc" };
      assert.strictEqual(await captureStderr(() => noteLocalRun(state, msvc, path.join(top, "wt-b"), 1)), "");
      for (const other of [{}, { local: false }, { local: true, alone: true }]) {
        assert.strictEqual(await captureStderr(() => noteLocalRun(state, other, top, 1)), "", "no --local run");
      }
      const lines = fs.readFileSync(log, "utf8").trim().split("\n");
      assert.deepStrictEqual(
        lines.map((line) => JSON.parse(line) as unknown),
        [
          { at: "1970-01-01T00:00:00.000Z", reason: null, worktree: "wt-a" },
          { at: "1970-01-01T00:00:00.001Z", reason: "msvc", worktree: "wt-b" },
        ],
      );
      fs.writeFileSync(log, "x".repeat(1024 * 1024 + 1));
      noteLocalRun(state, msvc, top, 2);
      assert.strictEqual(fs.readFileSync(log, "utf8").trim().split("\n").length, 1, "a full log starts anew");
      assert.ok(fs.existsSync(`${log}.1`));
      const file = path.join(top, "a file");
      fs.writeFileSync(file, "");
      assert.match(await captureStderr(() => noteLocalRun(file, msvc, top, 3)), /cannot count this run/);
    } finally {
      fs.rmSync(top, { recursive: true, force: true });
    }
  },
};
