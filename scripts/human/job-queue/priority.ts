// Which chats go first (job-queue.js priority). A person, or the chat that manages the others, gives a chat a priority
// from 1 (first); a chat without one has the last. The priorities share the queue by run time (weighted fair queueing):
// with the shares 6:3:1 and jobs of all three waiting, the jobs of priority 1 get 6 of 10 minutes, and priority 3 still
// gets 1, so that no priority starves another. This file has the shares, with no I/O but the file that keeps the
// priorities (priorities.json of the state directory).
import { readStateFile, saveStateFile } from "./state-file.ts";

export const DefaultPriorityShares: readonly number[] = [6, 3, 1];

/** A chat with a priority of its own. */
export interface PriorityEntry {
  /** The chat's session id, which its jobs carry. */
  session: string;
  /** 1 goes first. */
  level: number;
  /** The name it was given by, for people. */
  name?: string;
  /** The chat that set it; absent when a person did it outside a chat. */
  by?: string;
  /** When it was set, ms since the epoch. */
  at: number;
}

/** What status and priority show. */
export interface PriorityStatus {
  /** By priority, from 1: how much run time each gets while all of them have jobs waiting. */
  shares: readonly number[];
  entries: PriorityEntry[];
}

/** The run time each priority was given, divided by its share: the priority with the least goes next. */
interface Clocks {
  times: number[];
  /** Where a priority that had nothing waiting starts again, so that it saves up nothing while it waits for no one. */
  base: number;
}

/** The priorities of the chats and what each priority was given so far, apart per kind of grant (slots, turns). */
export class PriorityShares {
  readonly shares: readonly number[];
  readonly entries = new Map<string, PriorityEntry>();
  /** Kept in memory only, as the round-robin is: a restarted scheduler starts even. */
  private readonly clocks = new Map<string, Clocks>();

  constructor(shares: readonly number[] = DefaultPriorityShares) {
    this.shares = shares;
  }

  /** The priority of the jobs without one of their own. */
  get last(): number {
    return this.shares.length;
  }

  /** The priority of a chat's jobs; a kept one below the last (the shares were shortened) counts as the last. */
  levelOf(session: string | undefined): number {
    const entry = session === undefined ? undefined : this.entries.get(session);
    return Math.min(entry?.level ?? this.last, this.last);
  }

  private clocksOf(kind: string): Clocks {
    let clocks = this.clocks.get(kind);
    if (clocks === undefined) {
      clocks = { times: this.shares.map(() => 0), base: 0 };
      this.clocks.set(kind, clocks);
    }
    return clocks;
  }

  /**
   * The waiting jobs of one kind with the priorities mixed by their shares; within a priority they keep their order.
   * A job of cost 0 (one that could not be granted from here) goes with the others of its priority, but takes nothing
   * of its share, and does not make its priority one that waits.
   */
  mix<T extends { session?: string }>(kind: string, jobs: T[], costOf: (job: T) => number): T[] {
    const clocks = this.clocksOf(kind);
    const queues: { job: T; cost: number }[][] = this.shares.map(() => []);
    for (const job of jobs) {
      queues[this.levelOf(job.session) - 1]?.push({ job, cost: costOf(job) });
    }
    // Those that wait are at or after the base already, so this moves only those that did not
    clocks.times = clocks.times.map((time) => Math.max(time, clocks.base));
    const waits = clocks.times.filter((_, index) => queues[index]?.some(({ cost }) => cost > 0));
    if (waits.length > 0) {
      clocks.base = Math.max(clocks.base, Math.min(...waits));
    }
    const times = [...clocks.times];
    const result: T[] = [];
    while (result.length < jobs.length) {
      let next = -1;
      queues.forEach((queue, index) => {
        if (queue.length > 0 && (next < 0 || (times[index] as number) < (times[next] as number))) {
          next = index;
        }
      });
      const { job, cost } = queues[next]?.shift() as { job: T; cost: number };
      times[next] = (times[next] as number) + cost / (this.shares[next] as number);
      result.push(job);
    }
    return result;
  }

  /**
   * Records a grant: its priority was given that much run time. `alone`: no other priority waited for it, so it took
   * nothing from them, and they start again where it is now.
   */
  charge(kind: string, session: string | undefined, cost: number, alone = false): void {
    const clocks = this.clocksOf(kind);
    const index = this.levelOf(session) - 1;
    const time = (clocks.times[index] as number) + cost / (this.shares[index] as number);
    clocks.times[index] = time;
    if (alone) {
      clocks.base = Math.max(clocks.base, time);
    }
  }

  /** Lets every priority start even again in the kinds that nothing waits for or runs in: what was owed is over. */
  settle(busy: ReadonlySet<string>): void {
    for (const [kind, clocks] of this.clocks) {
      if (!busy.has(kind)) {
        clocks.base = Math.max(clocks.base, ...clocks.times);
      }
    }
  }

  /** A copy to play the queue forward on. */
  copy(): PriorityShares {
    const copy = new PriorityShares(this.shares);
    this.entries.forEach((entry, session) => copy.entries.set(session, entry));
    this.clocks.forEach(({ times, base }, kind) => copy.clocks.set(kind, { times: [...times], base }));
    return copy;
  }

  status(): PriorityStatus {
    const entries = [...this.entries.values()].sort((a, b) => a.level - b.level || a.at - b.at);
    return { shares: this.shares, entries };
  }
}

/** Text a client sends to be shown and logged: one line of at most 200 characters. */
export const isPriorityText = (value: unknown): value is string =>
  typeof value === "string" && value.trim() !== "" && value.length <= 200 && !/[\u0000-\u001f\u007f]/.test(value);

export const isPriorityLevel = (value: unknown): value is number =>
  typeof value === "number" && Number.isSafeInteger(value) && value >= 1;

function parseEntry(value: unknown): PriorityEntry {
  const { session, level, name, by, at } = (value ?? {}) as Record<string, unknown>;
  if (
    !isPriorityText(session) ||
    !isPriorityLevel(level) ||
    !(name === undefined || isPriorityText(name)) ||
    !(by === undefined || isPriorityText(by)) ||
    typeof at !== "number"
  ) {
    throw new Error("not a list of { session, level, name?, by?, at }");
  }
  return { session, level, ...(name !== undefined ? { name } : {}), ...(by !== undefined ? { by } : {}), at };
}

/** The kept priorities; none when there is no file or it is damaged (logged). */
export function readPriorities(file: string, log: (text: string) => void): PriorityEntry[] {
  const parse = (value: unknown): PriorityEntry[] => {
    if (!Array.isArray(value)) {
      throw new Error("not a list");
    }
    return value.map(parseEntry);
  };
  return readStateFile(file, [], parse, log);
}

/** Keeps the priorities for the next scheduler; false when they could not be written (logged). */
export function savePriorities(file: string, entries: PriorityEntry[], log: (text: string) => void): boolean {
  return saveStateFile(file, entries, log);
}

/** One line for people: the shares and the chats with a priority. */
export function describePriorities({ shares, entries }: PriorityStatus): string {
  const chats = entries.map(({ level, name, session }) => `${level} ${name ?? session}`).join(", ");
  return `shares ${shares.join(":")}; ${chats === "" ? "no chat has one" : `${chats}; other chats ${shares.length}`}`;
}

/** describePriorities, and a line per chat with who set it and when. */
export function listPriorities(status: PriorityStatus): string[] {
  const lines = status.entries.map(({ session, level, name, by, at }) => {
    const chat = name !== undefined ? `${name} (${session})` : session;
    const when = new Date(at);
    const day = `${when.getMonth() + 1}/${when.getDate()} ${when.toTimeString().slice(0, 5)}`;
    return `  ${level}  ${chat}, set ${day}${by !== undefined ? ` by ${by}` : ""}`;
  });
  return [describePriorities(status), ...lines];
}
