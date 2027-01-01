// Checks of the rule that large builds do not compile at once (compilerMemory.largeBuilds): the phase of a compile as a
// pure function of its readings, the watch over the running jobs, the grants, backfilling and wait reasons of the
// scheduler, the wiring in the server, and the configuration. Time is an argument everywhere: nothing here waits. Run by
// the self-test.

import type * as Assert from "node:assert";
import * as fs from "node:fs";
import * as os from "node:os";
import * as path from "node:path";
import { describeWaitFor } from "./client-commands.ts";
import { validateConfig } from "./config.ts";
import { HeadroomDrainMs, LargeBuildHoldMs } from "./constants.ts";
import { LargeBuildWatch, nextPhase, startPhase, type CompileReading, type LargeBuildRule } from "./large-build.ts";
import { Scheduler, type MemoryHeadroom, type SchedulerJob } from "./scheduler.ts";
import { job, times } from "./scheduler-checks.ts";
import { registration } from "./self-test-support.ts";
import { JobServer } from "./server.ts";
import { describeJob, type ServerJob } from "./server-job.ts";

type AssertModule = typeof Assert;

const Rule: LargeBuildRule = { mb: 3000, atOnce: 1, settleMs: 240_000 };
const Unknown = undefined;

/** Plays readings `[second, heldMb, testing?]` and returns whether the job counted as compiling after each. */
function play(expectedMb: number, readings: [number, number | undefined, boolean?][]): boolean[] {
  let phase = startPhase(expectedMb, Rule, 0);
  return readings.map(([second, heldMb, testing = false]) => {
    phase = nextPhase(phase, { heldMb, testing }, Rule, second * 1000);
    return phase.compiling;
  });
}

/** The table of the phase: what begins and what ends a compile. */
export function checkCompilePhase(assert: AssertModule): void {
  assert.strictEqual(startPhase(3000, Rule, 0).compiling, true, "at the size: large from its grant");
  assert.strictEqual(startPhase(2999, Rule, 0).compiling, false);
  const cases: [string, number, [number, number | undefined, boolean?][], boolean[]][] = [
    [
      "a build: it compiles from its grant until its memory fell to half of the peak",
      5000,
      [
        [5, 0],
        [60, 1000],
        [120, 5200],
        [150, 2700],
        [160, 2600],
        [170, 2700],
      ],
      [true, true, true, true, false, false],
    ],
    [
      "a small project first: its rise and fall are not the large compile",
      6000,
      [
        [20, 1500],
        [40, 200],
        [90, 6000],
        [120, 2000],
      ],
      [true, true, true, false],
    ],
    [
      "a large expectation counts a peak of the size, not only half of what was expected",
      9000,
      [
        [60, 3100],
        [90, 1000],
      ],
      [true, false],
    ],
    [
      "its tests run: the build before them is over",
      5000,
      [
        [60, 4000],
        [90, 3900, true],
        [95, 3900],
      ],
      [true, false, false],
    ],
    [
      "nothing is seen to rise: the limit ends it",
      5000,
      [
        [239, 0],
        [240, 0],
        [250, 0],
      ],
      [true, false, false],
    ],
    [
      "the memory never falls: the limit ends it, and what is kept starts nothing",
      5000,
      [
        [200, 5000],
        [240, 5000],
        [300, 5000],
      ],
      [true, false, false],
    ],
    [
      "no reading: it compiles until the limit",
      5000,
      [
        [100, Unknown],
        [239, Unknown],
        [240, Unknown],
        [250, Unknown],
      ],
      [true, true, false, false],
    ],
    [
      "a small job never is",
      500,
      [
        [60, 400],
        [90, 2900],
        [120, 100],
      ],
      [false, false, false],
    ],
    [
      "a job nobody expected to build is, once it holds the size",
      0,
      [
        [60, 1000],
        [90, 3000],
        [120, 1400],
      ],
      [false, true, false],
    ],
    [
      "a script that builds twice compiles twice, each with its own limit",
      5000,
      [
        [100, 5000],
        [130, 2000],
        [400, 1000],
        [460, 4500],
        [690, 4400],
        [700, 4400],
        [760, 4400],
      ],
      [true, false, false, true, true, false, false],
    ],
    [
      "a rise below the size starts nothing",
      5000,
      [
        [100, 5000],
        [130, 1000],
        [200, 2900],
      ],
      [true, false, false],
    ],
    [
      "a rise while its tests run is not its own compile",
      0,
      [
        [60, 100],
        [90, 5000, true],
        [95, 5000, true],
      ],
      [false, false, false],
    ],
    [
      "a failed reading leaves a settled job as it is",
      0,
      [
        [60, Unknown],
        [90, 3500],
      ],
      [false, true],
    ],
  ];
  for (const [name, expectedMb, readings, compiling] of cases) {
    assert.deepStrictEqual(play(expectedMb, readings), compiling, name);
  }
}

interface Built extends SchedulerJob {
  charge?: number;
  /** What the rule expects of it, when that is not its charge (a script). */
  expects?: number;
  /** What the headroom says that it still owes (a test budget). */
  owes?: number;
}

const built = (id: number, charge: number, weight = 1): Built =>
  Object.assign(job(id, weight, id, false, times(100, 200)), { charge, keepIfFailed: false });

/** A watch whose readings the check sets by job id; an absent one is a reading that failed. */
function watched(rule: Partial<LargeBuildRule> = {}) {
  const state = { readings: new Map<number, CompileReading>(), watching: true, availableMb: 100_000 };
  const watch = new LargeBuildWatch<Built>(
    { ...Rule, ...rule },
    {
      expectedMb: (other) => other.expects ?? other.charge ?? 0,
      read: (other) => state.readings.get(other.id) ?? { heldMb: undefined, testing: false },
      watching: () => state.watching,
    },
  );
  const headroom: MemoryHeadroom<Built> = {
    availableMb: () => state.availableMb,
    chargeMb: (other) => other.charge ?? 0,
    outstandingMb: (other) => other.owes ?? 0,
    reserveMb: 1000,
    largeBuilds: watch,
  };
  const scheduler = new Scheduler<Built>(8, 0, "backfill", Infinity, undefined, undefined, headroom);
  /** What the server does at every event: read the running jobs, then grant. */
  const settle = (now: number): number[] => {
    watch.update(scheduler.running, now);
    return scheduler.grant(now).map((granted) => granted.id);
  };
  return { state, watch, scheduler, settle };
}

/** The second large build waits, a small one passes it, and the end of the compile lets it start. */
export function checkLargeBuildGrants(assert: AssertModule): void {
  const { state, scheduler: s, settle } = watched();
  const [first, second, third] = [built(1, 5000), built(2, 5000), built(3, 5000)];
  const small = built(4, 1000);
  const free = built(5, 0);
  for (const each of [first, second, third, small, free]) {
    s.add(each);
  }
  assert.deepStrictEqual(settle(1000), [1, 4, 5], "one large build of the pass, and the small jobs behind it");
  assert.strictEqual(s.waitFor(second, 1000), "large-build");
  assert.strictEqual(s.waitFor(third, 1000), "large-build");
  assert.strictEqual(
    describeWaitFor({ waitFor: s.waitFor(second, 1000) }),
    "waits for another large build to finish compiling",
  );
  state.readings.set(1, { heldMb: 5000, testing: false });
  assert.deepStrictEqual(settle(60_000), [], "at its peak");
  state.readings.set(1, { heldMb: 2000, testing: false });
  assert.deepStrictEqual(settle(90_000), [2], "it gave its memory back: the next one, and only one");
  assert.strictEqual(s.waitFor(third, 90_000), "large-build");
  s.detach(second);
  assert.deepStrictEqual(settle(95_000), [3], "the job that compiled ended");
}

/** A held large build stops nothing behind it, also while a running job has no recorded time: nothing is backfilled then. */
export function checkLargeBuildPassed(assert: AssertModule): void {
  const { state, scheduler: s, settle } = watched();
  s.add(Object.assign(built(1, 5000), { estimate: null }));
  assert.deepStrictEqual(settle(1000), [1]);
  const held = built(2, 5000);
  s.add(held);
  const small = built(3, 1000);
  s.add(small);
  assert.strictEqual(s.waitFor(small, 2000), undefined, "the next grant takes it");
  s.add(Object.assign(built(4, 0), { estimate: null }));
  assert.deepStrictEqual(settle(2000), [3, 4], "the jobs behind it start");
  assert.strictEqual(s.waitFor(held, 2000), "large-build");
  s.add(built(5, 0, 6));
  s.add(built(6, 0));
  assert.deepStrictEqual(settle(3000), [], "a job that waits for slots still holds back the ones behind it");
  state.readings.set(1, { heldMb: 5000, testing: true });
  assert.deepStrictEqual(settle(4000), [2], "it kept its place: ahead of the job that came later");

  // The slots are reserved for the first job that is not held, not for the held one
  const wide = watched();
  wide.scheduler.add(built(1, 5000, 4));
  assert.deepStrictEqual(wide.settle(1000), [1]);
  wide.scheduler.add(built(2, 5000));
  wide.scheduler.add(built(3, 0, 8));
  wide.scheduler.add(Object.assign(built(4, 0), { estimate: times(5000, 9000) }));
  assert.deepStrictEqual(wide.settle(1001), [], "a long job would delay the one that needs every slot");
}

/** Jobs that compile without having been expected to hold a large build back too, and more than one may be allowed. */
export function checkLargeBuildCounts(assert: AssertModule): void {
  const unexpected = watched();
  const script = built(1, 0);
  unexpected.scheduler.add(script);
  assert.deepStrictEqual(unexpected.settle(0), [1]);
  unexpected.state.readings.set(1, { heldMb: 100, testing: false });
  unexpected.settle(10_000);
  unexpected.state.readings.set(1, { heldMb: 4000, testing: false });
  unexpected.scheduler.add(built(2, 5000));
  assert.deepStrictEqual(unexpected.settle(20_000), [], "a script that builds after all");

  const two = watched({ atOnce: 2 });
  for (const id of [1, 2, 3]) {
    two.scheduler.add(built(id, 5000));
  }
  assert.deepStrictEqual(two.settle(0), [1, 2], "two at once, no third in the same pass");

  // Two large builds behind a first job that waits for slots: backfilling picks them in one pass
  const behind = watched();
  const wide = built(1, 0, 6);
  behind.scheduler.add(wide);
  assert.deepStrictEqual(behind.settle(0), [1]);
  behind.scheduler.add(built(2, 0, 4));
  behind.scheduler.add(Object.assign(built(3, 5000), { estimate: times(10, 20) }));
  behind.scheduler.add(Object.assign(built(4, 5000), { estimate: times(10, 20) }));
  assert.deepStrictEqual(behind.settle(1000), [3], "one of them");

  const unwatched = watched();
  unwatched.state.watching = false;
  unwatched.scheduler.add(built(1, 5000));
  unwatched.scheduler.add(built(2, 5000));
  assert.deepStrictEqual(unwatched.settle(0), [1, 2], "no memory is ever read: no rule");
  unwatched.scheduler.add(built(3, 0, 8));
  unwatched.scheduler.add(Object.assign(built(4, 5000), { estimate: times(10, 20) }));
  unwatched.scheduler.add(Object.assign(built(5, 5000), { estimate: times(10, 20) }));
  assert.deepStrictEqual(unwatched.settle(1000), [4, 5], "nor among the jobs that one pass backfills");
}

/** With spareMb one more large build starts while the memory left after all of them is at least that, never two more. */
export function checkLargeBuildBeside(assert: AssertModule): void {
  /** Runs `first`, then says whether `second` starts beside it with `availableMb` free. */
  const starts = (availableMb: number, first: Built, second: Built, heldMb?: number): boolean => {
    const { state, scheduler, settle } = watched({ spareMb: 4000 });
    scheduler.add(first);
    assert.deepStrictEqual(settle(0), [first.id]);
    state.readings.set(first.id, { heldMb, testing: false });
    state.availableMb = availableMb;
    scheduler.add(second);
    const granted = settle(1000);
    assert.strictEqual(scheduler.waitFor(second, 1000), granted.length > 0 ? undefined : "large-build");
    return granted.length > 0;
  };
  const large = (id: number, more: Partial<Built> = {}): Built => Object.assign(built(id, 5000), more);
  const cases: [string, number, () => [Built, Built, number?]][] = [
    ["both in full, while nothing tells what the first one holds", 14_000, () => [large(1), large(2)]],
    ["what the first one holds is gone from the free memory already", 11_000, () => [large(1), large(2), 3000]],
    ["the first one took more than expected: it owes nothing", 9000, () => [large(1), large(2), 6000]],
    ["a running job owes its test budget as well", 16_000, () => [large(1, { owes: 7000 }), large(2)]],
    ["a script counts with what is expected of it", 15_000, () => [large(1), large(2, { charge: 100, expects: 6000 })]],
    ["a job started by hand owes the same", 14_000, () => [large(1, { startNow: true }), large(2)]],
    ["and so does a script that runs", 15_000, () => [large(1, { charge: 100, expects: 6000 }), large(2)]],
  ];
  for (const [name, neededMb, jobs] of cases) {
    assert.strictEqual(starts(neededMb, ...jobs()), true, name);
    assert.strictEqual(starts(neededMb - 1, ...jobs()), false, `${name}: one MB short`);
  }
  assert.strictEqual(starts(NaN, large(1), large(2)), false, "the free memory cannot be read");
  assert.strictEqual(starts(Infinity, large(1), large(2)), false);
  assert.strictEqual(starts(100_000, built(1, 0), large(2), 4000), false, "a compile whose peak is not known");

  const three = watched({ spareMb: 4000 });
  for (const id of [1, 2, 3]) {
    three.scheduler.add(large(id));
  }
  assert.deepStrictEqual(three.settle(0), [1, 2], "one more than atOnce, however much is free");
  assert.strictEqual(three.scheduler.waitFor(three.scheduler.waiting[0] as Built, 0), "large-build");

  // A small job that backfilling picked in the same pass takes its charge as well
  for (const [availableMb, granted] of [
    [16_000, [3, 4]],
    [15_999, [3]],
  ] as const) {
    const mixed = watched({ spareMb: 4000 });
    mixed.scheduler.add(large(1, { weight: 6 }));
    assert.deepStrictEqual(mixed.settle(0), [1]);
    mixed.state.availableMb = availableMb;
    mixed.scheduler.add(built(2, 0, 4));
    mixed.scheduler.add(Object.assign(built(3, 2000), { estimate: times(10, 20) }));
    mixed.scheduler.add(large(4, { estimate: times(10, 20) }));
    assert.deepStrictEqual(mixed.settle(1000), granted);
  }

  // What is learned while the first one compiles changes nothing: it owes what its phase began with
  for (const learnedMb of [1000, 90_000]) {
    const relearned = watched({ spareMb: 4000 });
    const first = large(1);
    relearned.scheduler.add(first);
    assert.deepStrictEqual(relearned.settle(0), [1]);
    assert.deepStrictEqual(relearned.settle(500), [], "its phase begins with the first reading after the grant");
    first.expects = learnedMb;
    relearned.scheduler.add(large(2));
    relearned.state.availableMb = 13_999;
    assert.deepStrictEqual(relearned.settle(1000), []);
    relearned.state.availableMb = 14_000;
    assert.deepStrictEqual(relearned.settle(2000), [2]);
  }

  const byHand = watched({ spareMb: 4000 });
  byHand.scheduler.add(large(1, { startNow: true }));
  byHand.scheduler.add(large(2, { startNow: true }));
  byHand.scheduler.add(large(3));
  assert.deepStrictEqual(byHand.settle(0), [1, 2], "two that a person started count as any other two");

  // Two that backfilling picks in one pass: the first of them does not run yet, and counts in full
  for (const [availableMb, granted] of [
    [14_000, [3, 4]],
    [13_999, [3]],
  ] as const) {
    const behind = watched({ spareMb: 4000 });
    behind.state.availableMb = availableMb;
    behind.scheduler.add(built(1, 0, 6));
    assert.deepStrictEqual(behind.settle(0), [1]);
    behind.scheduler.add(built(2, 0, 4));
    behind.scheduler.add(large(3, { estimate: times(10, 20) }));
    behind.scheduler.add(large(4, { estimate: times(10, 20) }));
    assert.deepStrictEqual(behind.settle(1000), granted);
  }
}

/** The one more is the first large build in the order, and a third one starts only after twice LargeBuildHoldMs. */
export function checkLargeBuildBesideOrder(assert: AssertModule): void {
  const big = watched({ spareMb: 4000 });
  big.state.availableMb = 13_000;
  big.scheduler.add(built(1, 4000));
  assert.deepStrictEqual(big.settle(0), [1]);
  big.scheduler.add(built(2, 9000));
  big.scheduler.add(built(3, 4000));
  assert.deepStrictEqual(big.settle(1000), [], "a smaller one that would fit does not pass the big one");
  assert.strictEqual(big.scheduler.waitFor(big.scheduler.waiting[1] as Built, 1000), "large-build");
  big.scheduler.detach(big.scheduler.running[0] as Built);
  assert.deepStrictEqual(big.settle(2000), [2], "it starts at the end of the compile, alone");

  // A first one that cannot start anyway holds nothing back
  const away = watched({ spareMb: 4000 });
  away.scheduler.add(built(1, 4000));
  assert.deepStrictEqual(away.settle(0), [1]);
  away.scheduler.add(Object.assign(built(2, 9000), { detached: true }));
  away.scheduler.add(built(3, 4000));
  assert.deepStrictEqual(away.settle(1000), [3]);

  const start = () => {
    const three = watched({ spareMb: 4000, settleMs: 100 * LargeBuildHoldMs });
    for (const id of [1, 2, 3]) {
      three.scheduler.add(built(id, 5000));
    }
    assert.deepStrictEqual(three.settle(0), [1, 2]);
    assert.deepStrictEqual(three.settle(1000), []);
    assert.deepStrictEqual(three.settle(1000 + LargeBuildHoldMs), [], "let go, but two compile");
    return three;
  };
  const beside = start();
  beside.scheduler.detach(beside.scheduler.running[0] as Built);
  beside.state.availableMb = 7000;
  assert.deepStrictEqual(beside.settle(2000 + LargeBuildHoldMs), [3], "beside one, as without spareMb");
  const last = start();
  assert.deepStrictEqual(last.settle(1000 + 2 * LargeBuildHoldMs - 1), [], "within the second limit");
  assert.deepStrictEqual(last.settle(1000 + 2 * LargeBuildHoldMs), [3], "it never waits without a limit");
}

/** What the sum of a build beside another one counts, and what it leaves out. */
export function checkLargeBuildBesideSum(assert: AssertModule): void {
  /** The least free memory with which a build of 4000 MB starts beside the running jobs, to the MB. */
  const needed = (
    rule: Partial<LargeBuildRule>,
    running: Built[],
    prepare?: (state: Map<number, CompileReading>) => void,
  ) => {
    const at = (availableMb: number): boolean => {
      const { state, scheduler, settle } = watched({ spareMb: 4000, ...rule });
      running.forEach((other) => scheduler.adopt({ ...other, grantedAt: 1 }, 1));
      settle(1);
      prepare?.(state.readings);
      settle(300_000);
      state.availableMb = availableMb;
      scheduler.add(built(90, 4000));
      return settle(300_001).length > 0;
    };
    let [low, high] = [0, 60_000];
    assert.strictEqual(at(high), true);
    while (high - low > 1) {
      const middle = Math.floor((low + high) / 2);
      [low, high] = at(middle) ? [low, middle] : [middle, high];
    }
    return high;
  };
  const long = { settleMs: 1e9 };
  const compiles = built(1, 5000);
  assert.strictEqual(needed(long, [compiles]), 13_000);
  const remote = Object.assign(built(2, 6000), { remote: "worker" });
  assert.strictEqual(needed(long, [compiles, remote]), 13_000, "a remote job takes nothing here");
  const turn = Object.assign(built(3, 0, 0), { gpuTurn: true, resource: "gpu", expects: 6000 });
  assert.strictEqual(needed(long, [compiles, turn]), 19_000, "a turn whose command has not registered");
  const holder = Object.assign(built(4, 0, 0), { gpu: true, turn: 3, expects: 6000 });
  assert.strictEqual(needed(long, [holder, turn]), 14_000, "a turn and its command are one compile");
  assert.strictEqual(needed({ ...long, spareMb: 500 }, [compiles]), 10_000, "never less than the reserve");

  // The limit ended a compile whose end nobody saw: it holds no other build back alone, but still owes its rest
  const cases: [string, [number, CompileReading][], number][] = [
    ["nothing was seen", [[Rule.settleMs, { heldMb: 500, testing: false }]], 18_500],
    [
      "its memory fell",
      [
        [1000, { heldMb: 4000, testing: false }],
        [2000, { heldMb: 1500, testing: false }],
      ],
      13_000,
    ],
    [
      "its tests ended it",
      [
        [1000, { heldMb: 500, testing: true }],
        [2000, { heldMb: 500, testing: false }],
      ],
      13_000,
    ],
    [
      "its tests began after the limit",
      [
        [Rule.settleMs, { heldMb: 500, testing: false }],
        [Rule.settleMs + 1, { heldMb: 500, testing: true }],
        [Rule.settleMs + 2, { heldMb: 500, testing: false }],
      ],
      13_000,
    ],
  ];
  for (const [name, readings, neededMb] of cases) {
    for (const availableMb of [neededMb - 1, neededMb]) {
      const { state, scheduler, settle } = watched({ spareMb: 4000 });
      scheduler.add(Object.assign(built(5, 0), { expects: 6000 }));
      assert.deepStrictEqual(settle(0), [5]);
      for (const [at, reading] of readings) {
        state.readings.set(5, reading);
        settle(at);
      }
      const later = Rule.settleMs + 10;
      scheduler.add(built(6, 5000));
      assert.deepStrictEqual(settle(later), [6], name);
      state.availableMb = availableMb;
      scheduler.add(built(7, 4000));
      assert.deepStrictEqual(settle(later + 1), availableMb === neededMb ? [7] : [], `${name}: ${availableMb} MB`);
    }
  }

  // A script that nobody expected to build, ended by the limit: what it may still take is not known, and counts nothing
  const script = watched({ spareMb: 4000 });
  script.scheduler.add(built(5, 0));
  assert.deepStrictEqual(script.settle(0), [5]);
  script.state.readings.set(5, { heldMb: 4000, testing: false });
  script.settle(1000);
  script.settle(1000 + Rule.settleMs);
  script.scheduler.add(built(6, 5000));
  assert.deepStrictEqual(script.settle(2000 + Rule.settleMs), [6]);
  script.state.availableMb = 13_000;
  script.scheduler.add(built(7, 4000));
  assert.deepStrictEqual(script.settle(3000 + Rule.settleMs), [7]);

  // One reading for the whole pass, and a script of the pass in full
  const pass = watched({ spareMb: 4000 });
  pass.scheduler.add(built(1, 0, 6));
  assert.deepStrictEqual(pass.settle(0), [1]);
  pass.scheduler.add(built(2, 0, 4));
  pass.scheduler.add(Object.assign(built(3, 100), { expects: 6000, estimate: times(10, 20) }));
  pass.scheduler.add(Object.assign(built(4, 5000), { estimate: times(10, 20) }));
  let reads = 0;
  Object.defineProperty(pass.state, "availableMb", { get: () => (reads++ === 0 ? 14_999 : 100_000) });
  assert.deepStrictEqual(pass.settle(1000), [3]);
  assert.ok(reads > 0);
}

/** What the rule leaves alone: GPU turns, jobs started by hand; what counts: the holder of a turn. Nothing drains. */
export function checkLargeBuildExceptions(assert: AssertModule): void {
  const { scheduler: s, settle } = watched();
  s.add(built(1, 5000));
  assert.deepStrictEqual(settle(1), [1]);
  const turn = Object.assign(built(2, 5000, 0), { gpuTurn: true, resource: "gpu" });
  s.add(turn);
  assert.deepStrictEqual(settle(2), [2], "a GPU turn is not held");
  s.remove(s.running[0] as Built, 3);
  const beside = built(6, 5000);
  s.add(beside);
  assert.deepStrictEqual(settle(3), [6], "and does not count itself");
  s.remove(beside, 3);
  const holder = Object.assign(built(3, 5000, 0), { gpu: true, turn: 2 });
  s.add(holder);
  assert.deepStrictEqual(settle(4), [3]);
  const waiting = built(4, 5000);
  s.add(waiting);
  assert.deepStrictEqual(settle(5), [], "the command of the turn compiles");
  assert.deepStrictEqual(settle(5 + HeadroomDrainMs / 60), [], "still");
  s.add(built(5, 1000));
  assert.deepStrictEqual(settle(6 + HeadroomDrainMs / 60), [5], "a wait for a large build holds no small job back");
  assert.strictEqual(s.waitFor(waiting, 7), "large-build");
  waiting.startNow = true;
  assert.deepStrictEqual(settle(8), [4], "start <id> overrides the rule");
}

/** A job that was granted before counts from its grant, and one that is granted again starts a new compile. */
export function checkLargeBuildRestart(assert: AssertModule): void {
  const { state, watch } = watched();
  const old = Object.assign(built(1, 5000), { grantedAt: 1000 });
  watch.update([old], 1000 + Rule.settleMs);
  assert.strictEqual(watch.isCompiling(old), false, "a job adopted after a restart compiled long ago");
  watch.update([], 300_000);
  old.grantedAt = 400_000;
  assert.strictEqual(watch.isCompiling(old), true, "granted again: it was forgotten in between");
  state.readings.set(1, { heldMb: 5000, testing: true });
  watch.update([old], 401_000);
  assert.strictEqual(watch.isCompiling(old), false);
}

/** The server: the rule only with the configuration, the charge of its jobs, the log line and the update at settle. */
export function checkLargeBuildServer(assert: AssertModule): void {
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-large-build-"));
  try {
    const lines: string[] = [];
    const open = (compilerMemory: object): JobServer => {
      const configPath = path.join(directory, "job-queue.config.json");
      fs.writeFileSync(
        configPath,
        JSON.stringify({ version: 1, entry: "scripts/human/job-queue.js", plugins: [], compilerMemory }),
      );
      const server = new JobServer({
        slots: 4,
        memoryMb: 1e9,
        policy: "backfill",
        port: 0,
        stateDir: directory,
        configPath,
        availableMb: () => 100_000,
        log: (text) => lines.push(text),
      });
      server.scheduler.holdUntil = 0;
      server.memory.watching = true; // as on Windows; the readings below stand in for the sampler
      return server;
    };
    assert.strictEqual(open({}).scheduler.headroom?.largeBuilds, undefined, "absent: no rule");
    const server = open({ largeBuilds: {} });
    assert.deepStrictEqual(server.largeBuilds?.rule, { mb: 3000, atOnce: 1, settleMs: 240_000 }, "the defaults");
    assert.strictEqual(open({ largeBuilds: { spareMb: 4096 } }).largeBuilds?.spareMb, 4096);
    const readings = { held: 0 as number | undefined, tests: 0 };
    Object.assign(server.memory.tracker, {
      compileHeldMb: () => readings.held,
      budgetTakenMb: () => readings.tests,
    });
    const add = (id: number, says: { compiles?: boolean; largeBuild?: true }): ServerJob => {
      const made = server.createJob(
        { ...registration(`node -e 1 # large ${id}`, 1, process.pid), cwd: directory, ...says },
        id,
        "waiting",
      );
      made.detached = false;
      server.records.set(id, made);
      server.scheduler.add(made);
      return made;
    };
    const [first, second, light] = [add(1, { compiles: true }), add(2, { largeBuild: true }), add(3, {})];
    const charge = (job: ServerJob): number | undefined => server.scheduler.headroom?.chargeMb(job);
    assert.ok((charge(first) ?? 0) > 0);
    assert.strictEqual(charge(second), 0, "a script that builds is large for this rule alone, not for the headroom");
    const adopted = server.createJob({ ...describeJob(second) }, 9, "running");
    assert.strictEqual(adopted.largeBuild, true, "kept over a restart of the scheduler");
    adopted.remote = "worker";
    assert.strictEqual(server.largeBuilds?.isLarge(adopted), false, "what a worker compiles takes no memory here");
    server.settle();
    assert.deepStrictEqual([first.phase, second.phase, light.phase], ["running", "waiting", "running"]);
    second.lastPosition = -1; // told to its client again, with the same reason
    server.settle();
    const held = lines.filter((line) => line.startsWith("held "));
    assert.strictEqual(held.length, 1, "logged when the wait begins, not at every regrant");
    assert.match(held[0] as string, /for the large builds that compile \(j0001\): node -e 1 # large 2$/);
    readings.held = 4000;
    server.settle();
    assert.strictEqual(second.phase, "waiting", "it is at its peak");
    readings.tests = 500;
    server.settle();
    assert.strictEqual(second.phase, "running", "the first one tests now");
    server.stopping = true;
  } finally {
    fs.rmSync(directory, { recursive: true, force: true });
  }
}

/**
 * A large build that waited for the free memory until it drained the others, and is then held by another compile, must
 * not stop the grants: nothing would run any more once the jobs that run ended.
 */
export function checkLargeBuildOwnsNoDrain(assert: AssertModule): void {
  const { state, scheduler: s, settle } = watched({ settleMs: 100 * LargeBuildHoldMs });
  state.availableMb = 3000;
  const large = built(1, 5000);
  s.add(built(9, 0));
  assert.deepStrictEqual(settle(0), [9]);
  s.add(large);
  assert.deepStrictEqual(settle(0), [], "no memory for the large one");
  s.add(built(2, 0));
  assert.deepStrictEqual(settle(HeadroomDrainMs), [], "it drains the others");
  // A person starts another large build by hand while the drain holds
  s.add(Object.assign(built(3, 5000), { startNow: true }));
  assert.deepStrictEqual(settle(HeadroomDrainMs + 5000), [3, 2], "held from now on: the others go on");
  assert.strictEqual(s.waitFor(large, HeadroomDrainMs + 5000), "large-build");
  s.add(built(4, 0));
  assert.deepStrictEqual(settle(HeadroomDrainMs + 10_000), [4], "and so does the next one");
  // The time it was held does not count as waiting for the memory once the other compile ended
  s.detach(s.running.find((one) => one.id === 3) as Built);
  s.add(built(0, 0));
  assert.deepStrictEqual(
    settle(HeadroomDrainMs + 15_000),
    [0],
    "its wait begins anew: a job that came earlier is not kept back",
  );
  assert.strictEqual(s.waitFor(large, HeadroomDrainMs + 15_000), "headroom");
}

/** Builds that follow one another pass a large build for LargeBuildHoldMs at most, and only one is let go at a time. */
export function checkLargeBuildHoldEnds(assert: AssertModule): void {
  const start = () => {
    const all = watched({ settleMs: 100 * LargeBuildHoldMs });
    all.scheduler.add(built(1, 5000));
    assert.deepStrictEqual(all.settle(0), [1]);
    all.scheduler.add(built(2, 5000));
    all.scheduler.add(built(3, 5000));
    return all;
  };
  const plain = start();
  assert.deepStrictEqual(plain.settle(1000), []);
  assert.deepStrictEqual(plain.settle(1000 + LargeBuildHoldMs - 1), [], "within the limit");
  assert.deepStrictEqual(plain.settle(1000 + LargeBuildHoldMs), [2], "at the limit, and only the first");
  assert.deepStrictEqual(plain.settle(2000 + LargeBuildHoldMs), [], "the clock of the next one starts now");
  assert.deepStrictEqual(plain.settle(2000 + 2 * LargeBuildHoldMs), [3]);

  // The time of a pause does not count
  const paused = start();
  assert.deepStrictEqual(paused.settle(1000), []);
  paused.scheduler.setPaused(true, 2000);
  paused.scheduler.setPaused(false, 2000 + LargeBuildHoldMs);
  assert.deepStrictEqual(paused.settle(2000 + LargeBuildHoldMs), [], "after the pause");
  assert.deepStrictEqual(paused.settle(1000 + 2 * LargeBuildHoldMs), [2]);

  // It runs while no memory and no slot is free: nothing is reserved for a held job, so others could take them for ever.
  // Let go, the job waits for them as any other does, and the next one is held until it started
  const short = start();
  short.state.availableMb = 3000;
  const wide = built(4, 0, 7);
  short.scheduler.add(wide);
  assert.deepStrictEqual(short.settle(1000), [4]);
  const [second, third] = short.scheduler.waiting as [Built, Built];
  assert.deepStrictEqual(short.settle(1000 + LargeBuildHoldMs), []);
  assert.strictEqual(short.scheduler.waitFor(second, 1000 + LargeBuildHoldMs), "slots");
  short.scheduler.detach(wide);
  assert.deepStrictEqual(short.settle(2000 + LargeBuildHoldMs), []);
  assert.strictEqual(short.scheduler.waitFor(second, 2000 + LargeBuildHoldMs), "headroom");
  assert.strictEqual(short.scheduler.waitFor(third, 1000 + 2 * LargeBuildHoldMs), "large-build", "no clock yet");
  short.state.availableMb = 100_000;
  assert.deepStrictEqual(short.settle(1000 + 2 * LargeBuildHoldMs), [2]);
  assert.deepStrictEqual(short.settle(2000 + 2 * LargeBuildHoldMs), []);
  assert.deepStrictEqual(short.settle(2000 + 3 * LargeBuildHoldMs), [3]);

  // Another job that becomes the first one gets no second clock
  const moved = start();
  assert.deepStrictEqual(moved.settle(1000), []);
  moved.scheduler.pinFirst(moved.scheduler.waiting[1] as Built);
  assert.deepStrictEqual(moved.settle(2000), []);
  assert.deepStrictEqual(moved.settle(2000 + LargeBuildHoldMs), [2], "the one that has the clock, alone");
  assert.deepStrictEqual(moved.settle(3000 + LargeBuildHoldMs), []);
  assert.deepStrictEqual(moved.settle(3000 + 2 * LargeBuildHoldMs), [3]);

  // The clock of a job whose client went away goes to the next one
  const away = start();
  assert.deepStrictEqual(away.settle(1000), []);
  Object.assign(away.scheduler.waiting[0] as Built, { detached: true });
  assert.deepStrictEqual(away.settle(2000), []);
  assert.deepStrictEqual(away.settle(2000 + LargeBuildHoldMs), [3]);
}

/** Config compilerMemory.largeBuilds: valid values are kept, others refused, unknown keys warned about. */
export function checkLargeBuildConfig(assert: AssertModule): void {
  const warnings: string[] = [];
  const config = (largeBuilds: unknown) =>
    validateConfig({ version: 1, entry: "x", plugins: [], compilerMemory: { largeBuilds } }, (m) => warnings.push(m))
      .compilerMemory;
  assert.deepStrictEqual(config({}), { largeBuilds: {} }, "an empty one switches the rule on");
  const full = { mb: 4000, atOnce: 2, settleSeconds: 60, spareMb: 4096 };
  assert.deepStrictEqual(config(full), { largeBuilds: full });
  assert.deepStrictEqual(warnings, []);
  config({ settleMs: 5 });
  assert.strictEqual(warnings.length, 1);
  for (const bad of [
    true,
    [],
    { mb: 0 },
    { mb: "3000" },
    { mb: NaN },
    { atOnce: 0 },
    { atOnce: 1.5 },
    { settleSeconds: -1 },
    { settleSeconds: Infinity },
    { spareMb: 0 },
    { spareMb: "4096" },
  ]) {
    assert.throws(() => config(bad), /compilerMemory\.largeBuilds/, `refused: ${JSON.stringify(bad)}`);
  }
}

export const LargeBuildChecks: Record<string, (assert: AssertModule) => void | Promise<void>> = {
  checkCompilePhase,
  checkLargeBuildGrants,
  checkLargeBuildPassed,
  checkLargeBuildCounts,
  checkLargeBuildBeside,
  checkLargeBuildBesideOrder,
  checkLargeBuildBesideSum,
  checkLargeBuildOwnsNoDrain,
  checkLargeBuildHoldEnds,
  checkLargeBuildExceptions,
  checkLargeBuildRestart,
  checkLargeBuildServer,
  checkLargeBuildConfig,
};
