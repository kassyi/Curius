// Part 18 of the job queue self-test: exclusive runs (run --exclusive) end to end, with real clients: a run waits for
// the running jobs, holds the others, and the queue goes on after a failure, a killed client and a release; a GPU run
// holds the CPU jobs too; a scheduler restart keeps the hold; an older scheduler makes the client leave.

import * as assert from "node:assert";
import * as fs from "node:fs";
import * as net from "node:net";
import * as path from "node:path";
import { spawnSync } from "node:child_process";
import { EntryScript, JobVariable, StartupGraceMs } from "./constants.ts";
import { onMessages } from "./protocol.ts";
import { delay, exitsOf, stopChild, type QueueFixture } from "./self-test-support.ts";

export async function checkExclusiveRuns(fixture: QueueFixture, port: number): Promise<void> {
  const { env, client, dir, ports, startScheduler, jobWith, runningWith, statusOf, waitFor, gated, open } = fixture;
  const cliWith = (extra: NodeJS.ProcessEnv, ...args: string[]) =>
    spawnSync(process.execPath, [EntryScript, ...args], {
      env: { ...env, ...extra },
      encoding: "utf8",
      windowsHide: true,
    });
  const cli = (...args: string[]) => cliWith({}, ...args, "--port", String(port));
  ports.push(port);
  const scheduler = await startScheduler(port, 2);
  await delay(StartupGraceMs);
  let gates = 0;
  const gate = (): { file: string; command: string } => {
    const file = path.join(dir, `gate-18-${gates++}`);
    return { file, command: gated(0, file) };
  };
  const exclusive = (command: string, ...extra: string[]) =>
    client(port, command, ["--exclusive", "--reason", "self-test", ...extra], false);

  // Held from the request on: a slot is free, and the later job does not get it
  const before = gate();
  const running = client(port, before.command);
  await runningWith(port, before.command);
  const asks = gate();
  const nesting = client(port, `${asks.command} && ${nestedRun(port)}`);
  await runningWith(port, `${asks.command} && ${nestedRun(port)}`);
  const failing = path.join(dir, "gate-18-fail");
  const alone = exclusive(gated(3, failing));
  const { id } = await jobWith(port, gated(3, failing));
  // A turn that the command of a running job asks for is not held: that job could never end
  open(asks.file);
  assert.strictEqual(await nesting.done, 0, nesting.said?.());
  const after = gate();
  const later = client(port, after.command);
  await jobWith(port, after.command);
  const draining = cli("status");
  assert.match(draining.stdout, /^EXCLUSIVE j\d{4}: draining, 1 job left.*, 1 waiting \((.+: )?self-test\)$/m);
  assert.match(cli("pause").stdout, /^pause refused: j\d{4} is about to have the machine to itself/);
  open(before.file);
  assert.strictEqual(await running.done, 0);
  await runningWith(port, gated(3, failing));
  assert.deepStrictEqual((await statusOf(port)).running.length, 1, "nothing beside it");
  const stopped = cli("stop");
  assert.deepStrictEqual([stopped.status, /^stop refused: /.test(stopped.stdout)], [1, true], stopped.stdout);
  // A scheduler that crashes keeps the hold: its successor grants nothing before the client is back, or after
  scheduler.kill("SIGKILL");
  await new Promise<void>((resolve) =>
    (scheduler.exitCode ?? scheduler.signalCode) !== null ? resolve() : scheduler.once("exit", () => resolve()),
  );
  await waitFor(port, "the exclusive job is back", (s) =>
    s.exclusive?.id === id && s.running.every((job) => !job.orphan) && s.waiting.every((job) => !job.orphan)
      ? true
      : undefined,
  );
  assert.strictEqual((await statusOf(port)).running.length, 1);
  open(failing);
  assert.strictEqual(await alone.done, 3, alone.said?.());
  assert.match(alone.said?.() ?? "", /runs alone: it starts once the running jobs \(2\) have ended/);
  await runningWith(port, after.command);
  open(after.file);
  assert.strictEqual(await later.done, 0, "the queue goes on after a failure");

  // The client dies with its command: the hold ends without anybody's help
  const killed = gate();
  const dying = exclusive(killed.command);
  await runningWith(port, killed.command);
  const next = gate();
  const waiting = client(port, next.command);
  await jobWith(port, next.command);
  stopChild(dying);
  open(killed.file);
  await runningWith(port, next.command);
  open(next.file);
  assert.strictEqual(await waiting.done, 0, "the queue goes on after the client died");

  // With the GPU: the turn and the command under the lock are one exclusive run, which holds a CPU job
  const gpu = gate();
  const onGpu = exclusive(gpu.command, "--gpu");
  const holder = await waitFor(port, "the exclusive GPU command runs", (s) =>
    s.running.find((job) => job.gpu && job.command === gpu.command && job.commandPid !== null),
  );
  assert.strictEqual(holder.weight, 2, "it has every slot");
  const cpu = gate();
  const held = client(port, cpu.command);
  assert.strictEqual((await jobWith(port, cpu.command)).waitFor, "exclusive");
  // Released: the CPU job starts, the run goes on, and its caller is told now and at the end
  const turn = (await statusOf(port)).exclusive?.id ?? 0;
  assert.strictEqual(cli("release-exclusive", String(turn)).status, 1, "not without --force");
  const released = cli("release-exclusive", String(turn), "--force");
  assert.strictEqual(released.status, 0, released.stdout + released.stderr);
  await runningWith(port, cpu.command);
  open(gpu.file);
  open(cpu.file);
  const ends = await exitsOf([onGpu, held]);
  assert.deepStrictEqual(ends.codes, [0, 0], ends.said);
  assert.match(onGpu.said?.() ?? "", /WARNING: j\d{4} was released/);
  assert.match(onGpu.said?.() ?? "", /did not run alone to its end/);

  // Refused before anything is queued
  const nested = cliWith({ [JobVariable]: "1" }, "run", "--exclusive", "--reason", "x", "--", "exit 0");
  assert.strictEqual(nested.status, 2, nested.stderr);
  for (const args of [["--exclusive"], ["--reason", "x"], ["--exclusive", "--reason", "x", "--weight", "2"]]) {
    assert.strictEqual(cli("run", ...args, "--", "exit 0").status, 2, args.join(" "));
  }
  await checkOlderScheduler(fixture, port + 1);
  await checkOlderSuccessor(fixture, port + 1);
  assert.strictEqual(cli("stop").status, 0);
}

const nestedRun = (port: number): string =>
  `"${process.execPath}" "${EntryScript}" run --gpu-exclusive --port ${port} -- "exit 0"`;

/**
 * The scheduler goes away while the exclusive command runs, and an older one takes the job over: the command goes on,
 * and the caller is told. A release told before that is not asked for again. Another job beside it is told as well, by a
 * scheduler that confirms the run.
 */
async function checkOlderSuccessor(fixture: QueueFixture, port: number): Promise<void> {
  const cases = {
    older: { warning: /WARNING: .*does not know --exclusive/, asksAgain: true },
    released: { warning: /WARNING: j0007 was released/, asksAgain: false },
    "not-alone": { warning: /WARNING: j0009 runs beside j0007/, asksAgain: true },
  };
  for (const [name, { warning, asksAgain }] of Object.entries(cases)) {
    const adopts: unknown[] = [];
    const file = path.join(fixture.dir, `gate-18-${name}`);
    const server = net.createServer((socket) => {
      const say = (message: object) => socket.write(`${JSON.stringify(message)}\n`);
      socket.on("error", () => socket.destroy());
      onMessages(socket, (message) => {
        if (message.type === "request") {
          say({ type: "queued", id: 7, exclusive: { left: 0, waiting: 0 } });
          say({ type: "granted", id: 7, cpus: 1, capacity: 2, protocol: 3, exclusive: true });
        } else if (message.type === "started") {
          if (name !== "older") {
            say({ type: name, id: 7, other: 9 });
          }
          socket.end();
        } else if (message.type === "adopt") {
          adopts.push(message.exclusive !== undefined);
          say({ type: "adopted", id: 7, protocol: 2, ...(name === "not-alone" ? { exclusive: true } : {}) });
          fixture.open(file);
        }
      });
    });
    await new Promise<void>((resolve) => server.listen(port, "127.0.0.1", resolve));
    try {
      const run = fixture.client(port, fixture.gated(0, file), ["--exclusive", "--reason", "x"], false);
      assert.strictEqual(await run.done, 0, run.said?.());
      assert.match(run.said?.() ?? "", warning);
      assert.match(run.said?.() ?? "", /did not run alone to its end/);
      assert.deepStrictEqual(adopts, [asksAgain]);
    } finally {
      await new Promise<void>((resolve) => server.close(() => resolve()));
    }
  }
}

/** A scheduler that answers without confirming the exclusive run, as an older one does: the client does not run it. */
async function checkOlderScheduler(fixture: QueueFixture, port: number): Promise<void> {
  const older = net.createServer((socket) => {
    socket.on("error", () => socket.destroy());
    onMessages(socket, (message) => {
      if (message.type === "request") {
        socket.write(`${JSON.stringify({ type: "queued", id: 7, state: "waiting", ahead: 0, position: 1 })}\n`);
        socket.write(`${JSON.stringify({ type: "granted", id: 7, cpus: 1, capacity: 2, protocol: 3 })}\n`);
      }
    });
  });
  await new Promise<void>((resolve) => older.listen(port, "127.0.0.1", resolve));
  try {
    const ran = path.join(fixture.dir, "ran-18");
    for (const extra of [[], ["--gpu"]]) {
      const args = ["--exclusive", "--reason", "x", ...extra];
      const refused = fixture.client(port, fixture.started(0, ran), args, false);
      assert.strictEqual(await refused.done, 1, refused.said?.());
      assert.match(refused.said?.() ?? "", /does not know --exclusive/);
      assert.strictEqual(fs.existsSync(ran), false, "the command never ran");
    }
  } finally {
    older.close();
  }
}
