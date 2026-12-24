// Offline checks of the log write-back: which redirections may go to a worker, and what the local log says after a run
// that succeeded, failed, was cut off, was stopped or never started.

import * as fs from "node:fs";
import * as os from "node:os";
import * as path from "node:path";
import { EndOfArtifactsRecord, removeReadOnlyTree } from "./artifact-collector.ts";
import type { ShellName } from "../constants.ts";
import { captureStderr, FakeRemoteTransport, makeFrame, makeRemote, type AssertModule } from "./checks-support.ts";
import { translateForRemote, type RemoteCommandPlan } from "./command-translator.ts";
import { logFileFor } from "./log-writeback.ts";
import { EmptyRemoteRules } from "./rules.ts";
import { RemoteRunner, type RemoteRunResult } from "./runner.ts";

const OldText = "Passed! an earlier run\n";
const LogPath = "tmp/run.log";

interface Case {
  /** What the worker sends back; null is a failed transfer. */
  readonly payload?: Buffer | null;
  readonly exitCode?: number;
  readonly started?: boolean;
  readonly signaled?: boolean;
  readonly prepare?: (worktree: string) => void;
  readonly abort?: boolean;
}

interface Outcome {
  readonly result: RemoteRunResult;
  readonly log: string;
  readonly duringRun: string | null;
  readonly script: string;
}

function complete(...frames: Buffer[]): Buffer {
  return Buffer.concat([...frames, makeFrame(EndOfArtifactsRecord, "")]);
}

async function runCase(options: Case): Promise<Outcome> {
  const top = fs.realpathSync.native(fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-log-")));
  try {
    const worktree = path.join(top, "wt");
    const local = path.join(worktree, "tmp", "run.log");
    fs.mkdirSync(path.dirname(local), { recursive: true });
    fs.writeFileSync(local, OldText);
    options.prepare?.(worktree);
    const transport = new FakeRemoteTransport(makeRemote());
    const controller = new AbortController();
    let duringRun: string | null = null;
    transport.interactiveHandler = (script, callbacks) => {
      duringRun = fs.readFileSync(local, "utf8");
      if (options.started !== false) {
        callbacks.onStdout(Buffer.from(`${/__JQ_START_[0-9a-f]+__/.exec(script)?.[0]}\n`));
      }
      if (options.abort === true) {
        controller.abort();
      }
      return { code: options.exitCode ?? 0, signaled: options.signaled ?? false };
    };
    transport.binaryHandler = () => (options.payload === undefined ? null : options.payload);
    const plan: RemoteCommandPlan = {
      worktree,
      remoteCwdRel: "",
      bashCommand: `node scripts/a.js > ${LogPath}`,
      env: {},
      collectPaths: [{ path: LogPath, kind: "file" }],
      logs: [{ remote: LogPath, root: worktree, local: LogPath }],
    };
    let result: RemoteRunResult = { code: -1, signaled: false };
    await captureStderr(async () => {
      const runner = new RemoteRunner(transport, path.join(top, "state"));
      result = await runner.execute(plan, () => {}, { "scripts/a.js": "a".repeat(64) }, controller.signal, 18739);
    });
    return { result, log: fs.readFileSync(local, "utf8"), duringRun, script: transport.interactiveCalls[0] ?? "" };
  } finally {
    removeReadOnlyTree(top);
  }
}

export const RemoteLogWriteBackChecks: Record<string, (assert: AssertModule) => void | Promise<void>> = {
  remoteLogPaths(assert: AssertModule): void {
    const worktree = path.resolve("/x/wt");
    const folder = path.resolve("/x/main/tmp/agent-workspace");
    const log = (target: string): ReturnType<typeof logFileFor> =>
      logFileFor(path.resolve(worktree, target), worktree, [folder], 2);
    for (const good of ["tmp/a.log", "tmp/a/b.c/run.TXT", "tmp/a b.log"]) {
      assert.deepStrictEqual(log(good), { remote: good, root: worktree, local: good });
    }
    const outside = { root: folder, local: "topic/Run 1.TXT" };
    assert.deepStrictEqual(log(path.join(folder, "topic/Run 1.TXT")), {
      remote: "tmp/job-queue-logs/2.txt",
      ...outside,
    });
    for (const bad of [
      "a.log",
      "src/a.log",
      "tests/a.txt",
      "tmpx/a.log",
      "tmp/a.cs",
      "tmp/a.json",
      "tmp/a",
      "tmp/.log",
      "tmp/T.received.txt",
      "tmp/T.verified.txt",
      "tmp/job-queue-logs/1.log",
      "tmp/Job-Queue-Logs/1.log",
      "../other/tmp/a.log",
      "../main/tmp/a.log",
      "../main/tmp/agent-workspaces/a.log",
      "../main/tmp/agent-workspace/a.cs",
      "../main/tmp/agent-workspace/T.received.txt",
    ]) {
      assert.strictEqual(log(bad), null, bad);
    }
  },

  remoteLogRedirections(assert: AssertModule): void {
    const worktree = fs.realpathSync.native(fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-log-tr-")));
    const outside = path.join(path.dirname(worktree), "job-queue-log-outside");
    try {
      fs.mkdirSync(path.join(worktree, ".git"));
      fs.mkdirSync(path.join(worktree, "scripts"));
      const script = path.join(worktree, "scripts", "a.js");
      fs.writeFileSync(script, "");
      const translate = (command: string, shell: ShellName = "bash"): RemoteCommandPlan | null =>
        translateForRemote(command, {
          cwd: worktree,
          worktree,
          shell,
          places: { [script]: { root: worktree, ignored: false } },
          cpus: 4,
          keepBuildServersWarm: true,
          env: {},
          remoteRules: { ...EmptyRemoteRules, logFolders: [outside] },
        });
      const run = "node scripts/a.js";
      assert.deepStrictEqual(translate(`${run} > tmp/b.log 2>&1 && ${run} > tmp/t.log`)?.logs, [
        { remote: "tmp/b.log", root: worktree, local: "tmp/b.log" },
        { remote: "tmp/t.log", root: worktree, local: "tmp/t.log" },
      ]);
      const shared = `${outside.replace(/\\/g, "/")}/topic/run.log`;
      const mixed = translate(`${run} > tmp/b.log && ${run} > ${shared}`);
      assert.deepStrictEqual(mixed?.logs?.[1], {
        remote: "tmp/job-queue-logs/1.log",
        root: outside,
        local: "topic/run.log",
      });
      assert.ok(
        mixed.bashCommand.endsWith("> tmp/job-queue-logs/1.log") ||
          mixed.bashCommand.endsWith("'tmp/job-queue-logs/1.log'"),
      );
      // PowerShell sends errors to the file in both orders, bash in one
      const power = (command: string): unknown => translate(command, "pwsh");
      assert.ok(power(`${run} > tmp/b.log 2>&1`) !== null);
      assert.strictEqual(power(`${run} 2>&1 > tmp/b.log`), null);
      assert.strictEqual(power(`${run} *>&1 > tmp/b.log`), null);
      // An append to a log this command began is one log; to one it did not begin, the worker has nothing to append to
      assert.strictEqual(translate(`${run} > tmp/b.log && ${run} >> tmp/b.log`)?.logs?.length, 1);
      for (const local of [
        `${run} >> tmp/b.log`,
        `${run} > tmp/b.log && ${run} >> tmp/B.log`,
        `${run} > b.log`,
        `${run} > src/b.txt`,
        `${run} > tmp/b.cs`,
        `${run} > ../b.log`,
      ]) {
        assert.strictEqual(translate(local), null, `stays local: ${local}`);
      }
    } finally {
      fs.rmSync(worktree, { recursive: true, force: true });
    }
  },

  async remoteLogContent(assert: AssertModule): Promise<void> {
    const passed = await runCase({ payload: complete(makeFrame(LogPath, "Passed: 3\n")) });
    assert.strictEqual(passed.log, "Passed: 3\n");
    assert.strictEqual(passed.result.code, 0);
    assert.ok(passed.duringRun?.includes("running on ubuntu (job 18739)"), "the old log is gone while the job runs");
    assert.ok(passed.script.includes(`rm -f -- '${LogPath}'`) || passed.script.includes(`rm -f -- ${LogPath}`));

    const failed = await runCase({ exitCode: 1, payload: complete(makeFrame(LogPath, "Failed Suite.Case\n")) });
    assert.strictEqual(failed.log, "Failed Suite.Case\n");
    assert.strictEqual(failed.result.code, 1);

    // Both streams of a stopped run stay below what the caller reads last
    for (const [exitCode, why] of [
      [124, /was stopped at the time limit; this log is not complete\n$/],
      [255, /lost its connection; this log is not complete\n$/],
    ] as const) {
      const cut = await runCase({ exitCode, payload: complete(makeFrame(LogPath, "Passed: 3\n")) });
      assert.ok(cut.log.startsWith("Passed: 3\n") && why.test(cut.log), cut.log);
      assert.strictEqual(cut.result.code, exitCode);
    }

    const control = await runCase({ payload: complete(makeFrame(LogPath, "a\u001b]52;c;QQ==\u0007b")) });
    assert.strictEqual(control.log, "ab", "no terminal control sequence reaches a reader");

    // The build failed, so the test step wrote nothing
    const notReached = await runCase({ exitCode: 1, payload: complete() });
    assert.ok(notReached.log.includes("did not write this log"), notReached.log);
    assert.strictEqual(notReached.result.code, 1);
  },

  async remoteLogNotCopied(assert: AssertModule): Promise<void> {
    const big = Buffer.alloc(16 * 1024 * 1024 + 1, "x").toString("latin1");
    const cases: Record<string, Buffer | null> = {
      "no transfer": null,
      "cut off before the end record": Buffer.concat([makeFrame("tmp/other.log", "x")]),
      binary: complete(makeFrame(LogPath, "a\0b")),
      "too large": complete(makeFrame(LogPath, big)),
    };
    for (const [name, payload] of Object.entries(cases)) {
      const ended = await runCase({ payload });
      assert.ok(ended.log.startsWith("[job-queue] ") && ended.log.includes("could not be copied"), `${name}: text`);
      assert.strictEqual(ended.result.code, 1, `${name}: never a success`);
      const failed = await runCase({ payload, exitCode: 3 });
      assert.strictEqual(failed.result.code, 3, `${name}: a failure keeps its exit code`);
    }
  },

  async remoteLogOfAnUnfinishedRun(assert: AssertModule): Promise<void> {
    const payload = complete(makeFrame(LogPath, "Passed: 3\n"));
    const stopped = await runCase({ payload, abort: true });
    assert.ok(stopped.log.includes("was stopped"), stopped.log);
    const signaled = await runCase({ payload, signaled: true });
    assert.ok(signaled.log.includes("was stopped"), signaled.log);
    const refused = await runCase({ payload, exitCode: 255, started: false });
    assert.ok(refused.log.includes("did not start"), refused.log);
    assert.strictEqual(refused.result.transportFailed, true);
  },

  async remoteLogBehindALink(assert: AssertModule): Promise<void> {
    const ended = await runCase({
      payload: complete(makeFrame(LogPath, "Passed: 3\n")),
      prepare: (worktree) => {
        fs.renameSync(path.join(worktree, "tmp"), path.join(worktree, "elsewhere"));
        fs.symlinkSync(
          path.join(worktree, "elsewhere"),
          path.join(worktree, "tmp"),
          process.platform === "win32" ? "junction" : "dir",
        );
      },
    });
    assert.strictEqual(ended.result.transportFailed, true, "the command does not start on the worker");
    assert.strictEqual(ended.duringRun, null);
    assert.strictEqual(ended.log, OldText, "nothing is written through a link");
  },
};
