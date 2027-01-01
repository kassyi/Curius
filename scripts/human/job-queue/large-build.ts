// Which running jobs are in the middle of a large compile, so that the scheduler starts the next large build only once
// that compile gave its memory back. A large build takes several GB for a minute or two and then a fraction of it:
// builds that start together reach their peaks together, and a pause of the queue comes too late, because it stops only
// new jobs.
// Pure: the server feeds it what the tracker (memory-tracker.ts) read, a test or a replay feeds it recorded values.

/** The rule of `compilerMemory.largeBuilds` in the configuration. */
export interface LargeBuildRule {
  /** A job whose compile memory is at least this, expected or measured, is a large build, in MB. */
  mb: number;
  /** How many large builds may be compiling at once. */
  atOnce: number;
  /**
   * The longest that one compile holds back the next large build, in ms. A compile whose memory is never seen to fall
   * (a server that keeps it, a reading that fails, a build with nothing to do) must not hold the others for ever.
   */
  settleMs: number;
  /**
   * One large build more than `atOnce` may compile while this much memory stays free, in MB, once every running job and
   * the new one took all that is expected of them. Undefined: never more than `atOnce`.
   */
  spareMb?: number;
}

/** Where a running job is in its compile. */
export interface CompilePhase {
  /** True while the job is taken to be compiling: from its grant when a large build is expected of it. */
  compiling: boolean;
  /** When this compile began: the grant, or the reading that showed another compile of the same job. */
  since: number;
  /** The most compile memory seen in this compile, in MB. */
  peakMb: number;
  /** The compile memory expected of the job at its grant, in MB. */
  expectedMb: number;
  /** True once the limit ended a compile whose end was not seen: it may still take the rest of what is expected. */
  unseenEnd?: boolean;
}

/** What one reading says about a running job. */
export interface CompileReading {
  /** The compile memory the job holds now, in MB; undefined when the reading is too old or failed. */
  heldMb: number | undefined;
  /** True when one of the job's test hosts runs: the build before it is over. */
  testing: boolean;
}

/** The phase of a job at its grant. */
export function startPhase(expectedMb: number, rule: LargeBuildRule, now: number): CompilePhase {
  return { compiling: expectedMb >= rule.mb, since: now, peakMb: 0, expectedMb };
}

/**
 * The phase after a reading. A compile ends when its memory has fallen to half of its peak, when the job runs its tests,
 * or after `settleMs`. A small project compiled first also rises and falls, so the fall of an expected large build
 * counts only once the peak reached half of what was expected. A job that rises to a large compile later (a script that
 * builds several times, or one that nobody expected to build) is compiling again from then on; memory that a server
 * merely kept from the last compile starts none, since the peak begins again at what is held when a compile ends.
 */
export function nextPhase(
  phase: CompilePhase,
  { heldMb, testing }: CompileReading,
  rule: LargeBuildRule,
  now: number,
): CompilePhase {
  if (phase.compiling) {
    const peakMb = Math.max(phase.peakMb, heldMb ?? 0);
    const rose = peakMb >= Math.min(rule.mb, phase.expectedMb / 2);
    const fell = heldMb !== undefined && rose && heldMb <= peakMb / 2;
    const ended = fell || testing || now - phase.since >= rule.settleMs;
    // peakMb of a settled job is the lowest it held since: the next compile is a rise above that
    const unseenEnd = ended && !fell && !testing;
    return ended ? { ...phase, compiling: false, peakMb: heldMb ?? peakMb, unseenEnd } : { ...phase, peakMb };
  }
  if (testing && phase.unseenEnd === true) {
    phase = { ...phase, unseenEnd: false };
  }
  if (heldMb === undefined) {
    return phase;
  }
  const lowMb = Math.min(phase.peakMb, heldMb);
  // While the job tests, what rises belongs to another build of its worktree, or ends the compile at once again
  if (!testing && heldMb - lowMb >= rule.mb / 2 && heldMb >= rule.mb) {
    return { ...phase, compiling: true, since: now, peakMb: heldMb };
  }
  return { ...phase, peakMb: lowMb };
}

/** What LargeBuildWatch asks about the jobs: the server answers from the history and the tracker. */
export interface LargeBuildSource<J> {
  /** The compile memory expected of the job, in MB; 0 for one that does not compile. */
  expectedMb(job: J): number;
  read(job: J, now: number): CompileReading;
  /**
   * False when no memory is ever read (no sampler on this platform, or switched off): the end of a compile is then not
   * seen, and the rule would only make every large build wait `settleMs` for the one before.
   */
  watching(): boolean;
}

/**
 * The phases of the running jobs, for the grants (LargeBuilds in scheduler.ts). `update` runs before each grant, so a
 * job that left and was granted again (a downgraded GPU turn) was forgotten in between and starts a new phase.
 */
export class LargeBuildWatch<J extends { grantedAt: number }> {
  readonly rule: LargeBuildRule;
  private readonly source: LargeBuildSource<J>;
  private readonly phases = new Map<J, CompilePhase>();

  constructor(rule: LargeBuildRule, source: LargeBuildSource<J>) {
    this.rule = rule;
    this.source = source;
  }

  get atOnce(): number {
    return this.rule.atOnce;
  }

  get spareMb(): number | undefined {
    return this.rule.spareMb;
  }

  expectedMb(job: J): number {
    return this.source.expectedMb(job);
  }

  /**
   * What the compile of a running job is still to take, in MB: 0 for a job that does not compile, all that is expected
   * while no reading tells what it holds. A compile that only the limit ended still owes its rest. Undefined when nobody
   * expected the compile to be large: its peak is not known.
   */
  compileOwedMb(job: J, now: number): number | undefined {
    const phase = this.phases.get(job);
    const compiling = this.isCompiling(job);
    if (!compiling && phase?.unseenEnd !== true) {
      return 0;
    }
    // What its phase began with: what other runs teach meanwhile does not change what this compile takes
    const expectedMb = phase?.expectedMb ?? this.source.expectedMb(job);
    return expectedMb >= this.rule.mb
      ? Math.max(0, expectedMb - (this.source.read(job, now).heldMb ?? 0))
      : compiling
        ? undefined
        : 0;
  }

  /** Takes what is known now of the running jobs, and forgets the ones that no longer run. */
  update(running: readonly J[], now: number): void {
    const present = new Set(running);
    for (const job of [...this.phases.keys()]) {
      if (!present.has(job)) {
        this.phases.delete(job);
      }
    }
    if (!this.source.watching()) {
      return;
    }
    for (const job of running) {
      // From the grant, not from now: a restarted scheduler takes over jobs that compiled long ago
      const phase = this.phases.get(job) ?? startPhase(this.source.expectedMb(job), this.rule, job.grantedAt);
      this.phases.set(job, nextPhase(phase, this.source.read(job, now), this.rule, now));
    }
  }

  /** True when a large compile is expected of the job. */
  isLarge(job: J): boolean {
    return this.source.watching() && this.source.expectedMb(job) >= this.rule.mb;
  }

  /** True while the running job is in a large compile; one granted since the last update is, when it is large. */
  isCompiling(job: J): boolean {
    return this.source.watching() && (this.phases.get(job)?.compiling ?? this.isLarge(job));
  }
}
