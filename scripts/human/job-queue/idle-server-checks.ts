// Checks of the rule that unused build servers are asked to stop while the machine is short of memory
// (compilerMemory.stopIdleServers): which server counts as unused, when and in which order servers are asked, the runner,
// the wiring from a sample of the sampler to the request, and the configuration. Time is an argument: nothing here
// waits for a server to fall idle. Run by the self-test.

import type * as Assert from "node:assert";
import { spawn } from "node:child_process";
import * as fs from "node:fs";
import * as os from "node:os";
import * as path from "node:path";
import { validateConfig } from "./config.ts";
import { IdleCpuMs, IdleServers, runStopCommand, type ServerReading } from "./idle-servers.ts";
import { MemoryTracker, type SampledProcess } from "./memory-tracker.ts";
import { MemoryWatch, validateHolder } from "./memory-watch.ts";
import type { ExternalMemoryHolder, StopCommand } from "./plugin-api.ts";
import { until } from "./self-test-client.ts";
import { JobServer } from "./server.ts";

type AssertModule = typeof Assert;

const reading = (name: string, cpuMs: number | undefined, more: Partial<ServerReading> = {}): ServerReading => ({
  id: `${name}:1`,
  pid: 1,
  key: `srv:${name}`,
  workingSetMb: 1000,
  cpuMs,
  stop: { file: "stop", args: [name] },
  ...more,
});

/** The rule (6000 MB, 120 s) with a free memory to set and a runner that the check finishes itself. */
function watched() {
  const asked: string[] = [];
  const logs: string[] = [];
  const state = { freeMb: 1000, finish: undefined as ((problem?: string) => void) | undefined };
  const rule = new IdleServers(
    { freeMb: 6000, idleMs: 120_000 },
    {
      availableMb: () => state.freeMb,
      run: ({ args }: StopCommand, done) => {
        asked.push(args[0] as string);
        state.finish = done;
      },
      log: (text) => logs.push(text),
    },
  );
  return {
    asked,
    logs,
    state,
    read: (second: number, ...servers: ServerReading[]) => rule.read(servers, second * 1000),
  };
}

/** A server is unused after its time without processor use; what its runtime takes alone does not count as use. */
export function checkIdleServerUnused(assert: AssertModule): void {
  {
    const { asked, read } = watched();
    read(0, reading("a", 9000));
    read(119, reading("a", 9000));
    assert.deepStrictEqual(asked, [], "one second too early, counted from the first reading");
    read(120, reading("a", 9000));
    assert.deepStrictEqual(asked, ["a"]);
  }
  {
    const { asked, read } = watched();
    read(0, reading("a", 0));
    read(100, reading("a", IdleCpuMs + 1));
    read(219, reading("a", IdleCpuMs + 1));
    assert.deepStrictEqual(asked, [], "it was used: the time begins again");
    read(220, reading("a", IdleCpuMs + 1));
    assert.deepStrictEqual(asked, ["a"]);
  }
  {
    // A little at a time: more than the limit in all, less in each window
    const { asked, read } = watched();
    for (let second = 0; second <= 120; second += 30) {
      read(second, reading("a", second * 10));
    }
    assert.deepStrictEqual(asked, ["a"], "the runtime alone is no use");
  }
  {
    // Many small readings within one window add up
    const { asked, read } = watched();
    for (let second = 0; second <= 130; second += 2) {
      read(second, reading("a", second * 30));
    }
    assert.deepStrictEqual(asked, [], "a slow compile is use");
  }
  {
    // Also after a window in which nothing was used
    const { asked, read } = watched();
    for (let second = 0; second <= 130; second += 2) {
      read(second, reading("a", Math.max(0, second - 40) * 30));
    }
    assert.deepStrictEqual(asked, [], "a slow compile that began later is use");
  }
  {
    const { asked, read } = watched();
    read(0, reading("a", 0));
    read(60, reading("a", undefined));
    read(121, reading("a", 0));
    read(240, reading("a", 0));
    assert.deepStrictEqual(asked, [], "a processor time that was not read tells nothing: counted anew after it");
    read(241, reading("a", 0));
    assert.deepStrictEqual(asked, ["a"]);
  }
  {
    const { asked, read } = watched();
    read(0, reading("a", 0));
    read(60);
    read(121, reading("a", 0));
    assert.deepStrictEqual(asked, [], "a process that was gone is a new one");
  }
}

/** Servers are asked only when memory is short, the largest first, one at a time and once each. */
export function checkIdleServerAsked(assert: AssertModule): void {
  const { asked, logs, state, read } = watched();
  const servers = [
    reading("small", 0, { workingSetMb: 100 }),
    reading("large", 0, { workingSetMb: 3000 }),
    reading("shared", 0, { workingSetMb: 9000, stop: undefined }),
  ];
  read(0, ...servers);
  state.freeMb = 6000;
  read(120, ...servers);
  state.freeMb = Number.NaN;
  read(121, ...servers);
  assert.deepStrictEqual(asked, [], "enough is free at the limit, and a memory that cannot be read is not short");
  state.freeMb = 5999;
  read(122, ...servers);
  assert.deepStrictEqual(asked, ["large"], "the largest, never one without a way to stop it");
  assert.match(logs[0] as string, /^memory: srv:large \(pid 1\) unused for 122 s holds 3000 MB and 5999 MB are free/);
  read(124, ...servers);
  assert.deepStrictEqual(asked, ["large"], "the next one waits for the first request");
  state.finish?.();
  state.freeMb = 7000;
  read(126, ...servers);
  assert.deepStrictEqual(asked, ["large"], "its memory was enough");
  state.freeMb = 5000;
  read(128, ...servers);
  assert.deepStrictEqual(asked, ["large", "small"]);
  state.finish?.("exit 1");
  assert.match(logs[2] as string, /^memory: the request to stop srv:small \(pid 1\) failed: exit 1$/);
  read(500, ...servers);
  assert.deepStrictEqual(asked, ["large", "small"], "one that did not stop is not asked again while unused");
  read(502, reading("large", 5000));
  read(622, reading("large", 5000));
  assert.deepStrictEqual(asked, ["large", "small", "large"], "used since: asked again");
}

/** The runner tells how the program ended, once, and never throws. */
export async function checkIdleServerRunner(assert: AssertModule): Promise<void> {
  const run = (file: string, args: string[]): Promise<string | undefined> =>
    new Promise((resolve) => runStopCommand({ file, args }, resolve));
  const missing = path.join(os.tmpdir(), "job-queue-no-such-program.exe");
  const [good, bad, none, invalid] = await Promise.all([
    run(process.execPath, ["-e", "0"]),
    run(process.execPath, ["-e", "process.exit(3)"]),
    run(missing, []),
    run("a\0b", []),
  ]);
  assert.strictEqual(good, undefined);
  assert.strictEqual(bad, "exit 3");
  assert.match(none ?? "", /ENOENT/);
  assert.ok((invalid ?? "") !== "", "a throw of the start itself");
  const hanging = { file: process.execPath, args: ["-e", "setInterval(() => {}, 1000)"] };
  let ended: string | undefined;
  runStopCommand(hanging, (problem) => (ended = problem), 300);
  await until("a program that hangs to be ended", () => ended !== undefined);
  assert.strictEqual(ended, "exit SIGTERM");
}

const Holder: ExternalMemoryHolder = {
  name: "srv",
  processNames: ["Srv"],
  identify: (command) => ({ key: command, attributable: !command.startsWith("shared") }),
  stopCommand: (command) => {
    if (command === "throws") {
      throw new Error("no");
    }
    return { file: "stop", args: [command] };
  },
};

const sampleOf = (commands: string[], cpuMs?: number) => ({
  processes: commands.map((_, index) => ({
    pid: 10 + index,
    startMs: 1,
    name: "Srv",
    privateMb: 900,
    workingSetMb: 800,
    ...(cpuMs !== undefined ? { cpuMs } : {}),
  })),
  commands: new Map(commands.map((command, index) => [10 + index, command])),
});

/** From a sample to the reading: the shared server and one whose holder throws have no way to be stopped. */
export function checkIdleServerTracker(assert: AssertModule): void {
  const logs: string[] = [];
  const tracker = new MemoryTracker(
    (text) => logs.push(text),
    () => false,
  );
  tracker.setHolders([Holder]);
  tracker.ingest(sampleOf(["wa", "shared", "throws"], 70), []);
  const stop = { file: "stop", args: ["wa"] };
  const common = { workingSetMb: 800, cpuMs: 70 };
  assert.deepStrictEqual(tracker.servers(), [
    { id: "10:1", pid: 10, key: "srv:wa", ...common, stop },
    { id: "11:1", pid: 11, key: "srv:shared", ...common, stop: undefined },
    { id: "12:1", pid: 12, key: "srv:throws", ...common, stop: undefined },
  ]);
  assert.strictEqual(logs.filter((line) => /stopCommand failed: no/.test(line)).length, 1);
  const [grown] = sampleOf(["wa"], 70).processes;
  tracker.ingest({ processes: [{ ...(grown as SampledProcess), workingSetMb: 2000 }] }, []);
  assert.strictEqual(tracker.servers()[0]?.workingSetMb, 2000, "what it holds now, not at first sight");
  tracker.ingest(sampleOf(["wa"]), []);
  assert.strictEqual(tracker.servers().length, 1, "the ended ones are gone");
  assert.strictEqual(tracker.servers()[0]?.cpuMs, undefined, "an old processor time does not stand for a new one");
  assert.strictEqual(validateHolder({ ...Holder, stopCommand: 1 }), "stopCommand must be a function when given");
  assert.strictEqual(typeof validateHolder({ ...Holder }), "object");
}

/** The server: the rule only with its key and a memory headroom, with the defaults. */
export function checkIdleServerConfig(assert: AssertModule): void {
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-idle-servers-"));
  try {
    const open = (compilerMemory: object, headroom = true): JobServer => {
      const configPath = path.join(directory, "job-queue.config.json");
      const config = { version: 1, entry: "scripts/human/job-queue.js", plugins: [], compilerMemory };
      fs.writeFileSync(configPath, JSON.stringify(config));
      return new JobServer({
        slots: 4,
        memoryMb: 1e9,
        policy: "backfill",
        port: 0,
        stateDir: directory,
        configPath,
        ...(headroom ? { availableMb: () => 100_000 } : {}),
        log: () => {},
      });
    };
    assert.strictEqual(open({}).idleServers, undefined, "absent: no rule");
    assert.strictEqual(open({ stopIdleServers: {} }, false).idleServers, undefined, "no free memory to read");
    assert.strictEqual(open({ stopIdleServers: {}, grant: false }).idleServers, undefined);
    assert.deepStrictEqual(open({ stopIdleServers: {} }).idleServers?.rule, { freeMb: 6144, idleMs: 120_000 });
    const own = open({ stopIdleServers: { freeMb: 4000, idleSeconds: 30 } }).idleServers;
    assert.deepStrictEqual(own?.rule, { freeMb: 4000, idleMs: 30_000 });
  } finally {
    fs.rmSync(directory, { recursive: true, force: true });
  }
  const warnings: string[] = [];
  const config = (stopIdleServers: unknown) =>
    validateConfig({ version: 1, entry: "x", plugins: [], compilerMemory: { stopIdleServers } }, (m) =>
      warnings.push(m),
    );
  config({ freeMb: 1, other: 2 });
  assert.strictEqual(warnings.length, 1);
  assert.match(warnings[0] as string, /other/);
  for (const bad of [true, [], { freeMb: 0 }, { freeMb: "1" }, { idleSeconds: -1 }, { idleSeconds: Infinity }]) {
    assert.throws(() => config(bad), /compilerMemory\.stopIdleServers/, `refused: ${JSON.stringify(bad)}`);
  }
}

/** A line of the sampler reaches the rule: the watch calls onSample once the tracker has the sample, and the server reads. */
export async function checkIdleServerWiring(assert: AssertModule): Promise<void> {
  const row = [7, 1, 1048576 * 5, 1048576 * 4, "VBCSCompiler", 0, 0, 0, 1234];
  const line = JSON.stringify({ t: 1, p: [row], new: { 7: '"X:/__dummy__/VBCSCompiler.exe" "-pipename:curius-aa"' } });
  const code = `process.stdout.write(${JSON.stringify(line)} + "\\n"); setInterval(() => {}, 1000);`;
  let seen: ServerReading[] = [];
  const watch: MemoryWatch = new MemoryWatch({
    config: { version: 1, entry: "x", plugins: [{ name: "dotnet" }] },
    configRoot: os.tmpdir(),
    log: () => {},
    running: () => [],
    onSample: () => {
      seen = watch.tracker.servers();
    },
    sampler: {
      spawnChild: () => spawn(process.execPath, ["-e", code], { stdio: ["ignore", "pipe", "pipe"], windowsHide: true }),
    },
    anyPlatform: true,
  });
  watch.watching = true; // also where the environment switches the watch off
  try {
    await watch.start();
    await until(
      "the line of the stand-in sampler",
      () => seen.length > 0,
      () => "",
      20000,
    );
  } finally {
    watch.stop();
  }
  assert.strictEqual(seen.length, 1);
  assert.strictEqual(seen[0]?.cpuMs, 1234);
  assert.strictEqual(seen[0]?.key, "compiler-server:curius-aa");
  assert.deepStrictEqual(seen[0]?.stop?.args, ["-pipename:curius-aa", "-shutdown"], "the holder of the dotnet plugin");

  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-idle-wiring-"));
  try {
    const configPath = path.join(directory, "job-queue.config.json");
    const compilerMemory = { stopIdleServers: { idleSeconds: 1e-6 } };
    fs.writeFileSync(configPath, JSON.stringify({ version: 1, entry: "x", plugins: [], compilerMemory }));
    const server = new JobServer({
      slots: 4,
      memoryMb: 1e9,
      policy: "backfill",
      port: 0,
      stateDir: directory,
      configPath,
      availableMb: () => 1000,
      log: () => {},
    });
    // Two servers whose stop program really runs: the second is asked once the first request has ended
    const marks = ["a", "b"].map((name) => path.join(directory, name));
    const servers = marks.map((mark, index) =>
      reading(`s${index}`, 0, {
        stop: { file: process.execPath, args: ["-e", "fs.writeFileSync(process.argv[1], '')", mark] },
      }),
    );
    Object.assign(server.memory.tracker, { servers: () => servers });
    await until("both stop programs to run", () => {
      server.memory["options"].onSample?.();
      return marks.every((mark) => fs.existsSync(mark));
    });
  } finally {
    fs.rmSync(directory, { recursive: true, force: true });
  }
}

export const IdleServerChecks: Record<string, (assert: AssertModule) => void | Promise<void>> = {
  checkIdleServerUnused,
  checkIdleServerAsked,
  checkIdleServerRunner,
  checkIdleServerTracker,
  checkIdleServerConfig,
  checkIdleServerWiring,
};
