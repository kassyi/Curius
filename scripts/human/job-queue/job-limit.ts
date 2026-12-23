// How many jobs that take memory may run at once on this machine (job-queue.js tune), worked out from what was measured
// here: the memory one running job holds, and the memory everything else holds. Pure functions; the record they read is
// in memory-use.ts. The more jobs run at once, the more often the free memory runs out and Windows moves memory to the
// disk; the person at the keyboard is locked out then, and so are the agents. So the number is the largest one that
// keeps that time within a budget, and never more than the CPU has a use for.
//
// No distribution is assumed (job memory has a long tail, a normal distribution understates it) and no random number
// decides: the distribution of the sum of n jobs is the n-fold convolution of the measured one. The resampling below
// draws from a fixed sequence, so the same record always gives the same answer.

/** The width of a histogram bin, in MB. */
export const BinMb = 256;

/** Minutes of a day: the budget is given in minutes per day, as the budget of a service's downtime. */
export const DayMinutes = 24 * 60;

/** Counts per bin of BinMb; the index is the bin. */
export type Histogram = readonly number[];

const sum = (values: readonly number[]): number => values.reduce((total, value) => total + value, 0);

/**
 * The share of the time that less than the reserve is free with n jobs running, for n = 1 to `maxJobs`: the chance that
 * n independent draws of `use` and one of `outside` add up to more than `roomMb` (the machine's memory less the
 * reserve). Empty when nothing was measured.
 */
export function shortShares(use: Histogram, outside: Histogram, roomMb: number, maxJobs: number): number[] {
  const uses = sum(use);
  const outsides = sum(outside);
  const room = Math.floor(roomMb / BinMb);
  if (uses <= 0 || outsides <= 0) {
    return [];
  }
  const one = use.flatMap((count, bin) => (count > 0 ? [[bin, count / uses] as const] : []));
  // sums[k]: the chance that the jobs so far hold k bins; what goes beyond the room is dropped, as it is short anyway
  let sums = new Float64Array(Math.max(0, room) + 1);
  sums[0] = 1;
  const shares: number[] = [];
  for (let n = 1; n <= maxJobs; n++) {
    const next = new Float64Array(sums.length);
    for (const [bin, chance] of one) {
      for (let k = bin; k < next.length; k++) {
        next[k] = (next[k] as number) + chance * (sums[k - bin] as number);
      }
    }
    sums = next;
    const upTo = new Float64Array(sums.length);
    let total = 0;
    sums.forEach((chance, k) => (upTo[k] = total += chance));
    let fits = 0;
    outside.forEach((count, bin) => {
      if (count > 0 && bin <= room) {
        fits += (count / outsides) * (upTo[room - bin] as number);
      }
    });
    shares.push(Math.max(0, 1 - fits));
  }
  return shares;
}

/** The largest number of jobs whose share stays within `share`; at least 1, since a queue that runs nothing is no use. */
export function jobsWithin(shares: readonly number[], share: number): number {
  const over = shares.findIndex((value) => value > share);
  return Math.max(1, over < 0 ? shares.length : over);
}

/**
 * The number of jobs beyond which one more finishes nothing sooner, when each job running beside another makes it slower
 * by `slowdown` (0.09 is 9 %): n jobs finish n / (1 + slowdown)^(n - 1) times as much as one. An upper bound only, as
 * the slowdown is measured near the number of jobs that ran.
 */
export function cpuLimit(slowdown: number, maxJobs: number): number {
  let jobs = 1;
  while (jobs < maxJobs && (jobs + 1) / jobs > 1 + slowdown) {
    jobs++;
  }
  return jobs;
}

/** One successful run, for the slowdown: `key` is equal for runs of one command in one worktree. */
export interface TimedRun {
  key: string;
  ms: number;
  /** The mean number of other jobs that took memory while it ran. */
  others: number;
}

/** How much slower one more job makes each of the others, with its standard error and the runs it was measured from. */
export interface Slowdown {
  share: number;
  error: number;
  runs: number;
}

/** The runs beyond the first of each command that a slowdown needs. */
export const SlowdownRuns = 100;

/**
 * The slowdown per extra job: the slope of ln(run time) over the number of other jobs, each command compared with its
 * own runs alone. Undefined with too few runs, or when it cannot be told from no slowdown (within two standard errors).
 */
export function measureSlowdown(runs: readonly TimedRun[]): Slowdown | undefined {
  const groups = new Map<string, TimedRun[]>();
  for (const run of runs) {
    groups.set(run.key, [...(groups.get(run.key) ?? []), run]);
  }
  const points: [x: number, y: number][] = [];
  let used = 0;
  for (const group of groups.values()) {
    if (group.length < 2) {
      continue;
    }
    used++;
    const x = sum(group.map((run) => run.others)) / group.length;
    const y = sum(group.map((run) => Math.log(run.ms))) / group.length;
    group.forEach((run) => points.push([run.others - x, Math.log(run.ms) - y]));
  }
  const free = points.length - used - 1;
  const spread = sum(points.map(([x]) => x * x));
  if (free < SlowdownRuns || spread <= 0) {
    return undefined;
  }
  const slope = sum(points.map(([x, y]) => x * y)) / spread;
  const error = Math.sqrt(sum(points.map(([x, y]) => (y - slope * x) ** 2)) / free / spread);
  return slope > 2 * error ? { share: Math.exp(slope) - 1, error, runs: points.length } : undefined;
}

/** What was measured in one stretch of time: a job's memory and the rest's, in bins. */
export interface MeasuredBlock {
  use: Histogram;
  outside: Histogram;
}

/** Adds the histograms up. */
export function mergeHistograms(list: readonly Histogram[]): number[] {
  const total: number[] = new Array<number>(Math.max(0, ...list.map((one) => one.length))).fill(0);
  for (const one of list) {
    one.forEach((count, bin) => (total[bin] = (total[bin] as number) + count));
  }
  return total;
}

/** A fixed sequence of numbers in [0, 1) (mulberry32). */
function sequence(seed: number): () => number {
  let state = seed;
  return () => {
    state = (state + 0x6d2b79f5) | 0;
    let t = Math.imul(state ^ (state >>> 15), 1 | state);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

/** How often the blocks are drawn again, and the share of the draws that the answer must hold in. */
const Draws = 200;
const Confidence = 0.95;

/**
 * The shares of shortShares for the whole record and for each of the draws: as many blocks as there are, each taken any
 * number of times (a bootstrap over blocks of time, since readings close to each other are not independent).
 */
export function drawShares(
  blocks: readonly MeasuredBlock[],
  roomMb: number,
  maxJobs: number,
  draws = Draws,
): { whole: number[]; drawn: number[][] } {
  const sharesOf = (picked: readonly MeasuredBlock[]): number[] =>
    shortShares(
      mergeHistograms(picked.map((block) => block.use)),
      mergeHistograms(picked.map((block) => block.outside)),
      roomMb,
      maxJobs,
    );
  const random = sequence(1);
  const drawn = Array.from({ length: blocks.length > 0 ? draws : 0 }, () =>
    sharesOf(blocks.map(() => blocks[Math.floor(random() * blocks.length)] as MeasuredBlock)),
  );
  return { whole: sharesOf(blocks), drawn };
}

/**
 * The number of jobs for a share: the largest one that at least 95 % of the draws allow too, and never more than the
 * whole record allows. A record that is not sure between two numbers thus gives the smaller one.
 */
export function settledJobs({ whole, drawn }: { whole: number[]; drawn: number[][] }, share: number): number {
  const answers = drawn.map((shares) => jobsWithin(shares, share)).sort((a, b) => a - b);
  const low = answers[Math.floor((1 - Confidence) * answers.length)] ?? 1;
  return Math.min(jobsWithin(whole, share), low);
}
