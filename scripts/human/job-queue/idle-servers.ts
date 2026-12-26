// The build servers that nobody uses keep their memory until they exit by themselves (a C# compiler server: ten minutes
// after its last compile). While the machine is short of memory, this asks them to stop, one at a time. A server that is
// asked ends what it has begun first, and the next build of its worktree starts a new one, which costs that build some
// seconds: so nothing is asked while enough memory is free.
// Pure but for the runner at the end: the server feeds it what the tracker (memory-tracker.ts) read, a test feeds it
// made-up readings and times.

import { spawn } from "node:child_process";
import { errorMessage } from "./history.ts";
import type { StopCommand } from "./plugin-api.ts";

/** The rule of `compilerMemory.stopIdleServers` in the configuration. */
export interface IdleServerRule {
  /** Servers are asked to stop only while less than this is free, in MB. */
  freeMb: number;
  /** How long a server must have been unused, in ms. */
  idleMs: number;
}

/** One live server, as the tracker knows it. */
export interface ServerReading {
  /** The process: `pid:startMs`. */
  id: string;
  pid: number;
  key: string;
  workingSetMb: number;
  /** The processor time it has used since its start, in ms; undefined when it could not be read. */
  cpuMs: number | undefined;
  /** How it is asked to stop; undefined for one that must be left alone. */
  stop: StopCommand | undefined;
}

/**
 * A server that used no more processor time than this in one window counts as unused: its runtime alone takes a little
 * now and then. A compile of a project takes seconds; one of a few lines may take less than this and is not noticed,
 * which costs its next build a new server and nothing else, since a server that is asked ends its compiles first.
 */
export const IdleCpuMs = 500;
const WindowMs = 30 * 1000;
/**
 * How long the program that asks a server to stop may take, in ms: it ends with the server, and a server that a build
 * began to use a moment ago ends that compile first.
 */
const StopTimeoutMs = 5 * 60 * 1000;

interface Seen {
  /** The processor time at the start of the window. */
  cpuMs: number;
  windowAt: number;
  /** Unused since. */
  since: number;
  /** Asked to stop since it was last used: not asked again. */
  asked: boolean;
}

export interface IdleServersOptions {
  /** The free memory of the machine now, in MB. */
  availableMb: () => number;
  /** Runs the program that asks a server to stop, and calls `done` once with what went wrong (undefined: nothing). */
  run: (command: StopCommand, done: (problem?: string) => void) => void;
  log: (text: string) => void;
}

export class IdleServers {
  readonly rule: IdleServerRule;
  private readonly options: IdleServersOptions;
  private readonly seen = new Map<string, Seen>();
  /** One server is being asked: the next one waits, so that its memory is back before the free memory is read again. */
  private asking = false;

  constructor(rule: IdleServerRule, options: IdleServersOptions) {
    this.rule = rule;
    this.options = options;
  }

  /** Takes the servers of a sample, and asks the largest unused one to stop when the machine is short of memory. */
  read(servers: readonly ServerReading[], now: number): void {
    const present = new Set(servers.map((server) => server.id));
    for (const id of [...this.seen.keys()]) {
      if (!present.has(id)) {
        this.seen.delete(id);
      }
    }
    for (const server of servers) {
      this.follow(server, now);
    }
    if (this.asking) {
      return;
    }
    const [largest] = servers
      .filter((server) => server.stop !== undefined && this.isUnused(server.id, now))
      .sort((a, b) => b.workingSetMb - a.workingSetMb);
    if (largest !== undefined) {
      this.askWhenShort(largest, now);
    }
  }

  private follow({ id, cpuMs }: ServerReading, now: number): void {
    if (cpuMs === undefined) {
      // Not known to be unused: its time begins again with the next reading
      this.seen.delete(id);
      return;
    }
    const seen = this.seen.get(id);
    if (seen === undefined || cpuMs - seen.cpuMs > IdleCpuMs) {
      this.seen.set(id, { cpuMs, windowAt: now, since: now, asked: false });
    } else if (now - seen.windowAt >= WindowMs) {
      seen.cpuMs = cpuMs;
      seen.windowAt = now;
    }
  }

  private isUnused(id: string, now: number): boolean {
    const seen = this.seen.get(id);
    return seen !== undefined && !seen.asked && now - seen.since >= this.rule.idleMs;
  }

  private askWhenShort(server: ServerReading, now: number): void {
    const seen = this.seen.get(server.id);
    const freeMb = this.options.availableMb();
    // A free memory that cannot be read (NaN) is not short
    if (seen === undefined || server.stop === undefined || !(freeMb < this.rule.freeMb)) {
      return;
    }
    const { log, run } = this.options;
    const name = `${server.key} (pid ${server.pid})`;
    seen.asked = true;
    this.asking = true;
    log(
      `memory: ${name} unused for ${Math.round((now - seen.since) / 1000)} s holds ` +
        `${Math.round(server.workingSetMb)} MB and ${Math.round(freeMb)} MB are free; asking it to stop`,
    );
    run(server.stop, (problem) => {
      this.asking = false;
      if (problem !== undefined) {
        log(`memory: the request to stop ${name} failed: ${problem}`);
      }
    });
  }
}

/** Runs the program without a window or output; a failure of any kind is told through `done`, never thrown. */
export function runStopCommand(
  { file, args }: StopCommand,
  done: (problem?: string) => void,
  timeoutMs = StopTimeoutMs,
): void {
  let told = false;
  const tell = (problem?: string): void => {
    if (!told) {
      told = true;
      done(problem);
    }
  };
  try {
    const child = spawn(file, args, { stdio: "ignore", windowsHide: true, timeout: timeoutMs });
    child.on("error", (error) => tell(errorMessage(error)));
    child.on("exit", (code, signal) => tell(code === 0 ? undefined : `exit ${code ?? signal ?? "unknown"}`));
    child.unref();
  } catch (error) {
    tell(errorMessage(error));
  }
}
