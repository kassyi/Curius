// The command line of the job queue: parses the arguments and runs the mode. The entry script
// (scripts/human/job-queue.js) checks the Node version and loads this module.

import * as path from "node:path";
import {
  DefaultPolicy,
  DefaultFixedJobs,
  DefaultPort,
  MemoryVariable,
  MemoryHeadroomVariable,
  MemoryWatchVariable,
  Policies,
  PolicyVariable,
  PortVariable,
  Shells,
  SlotsVariable,
  CommandVariable,
  UsageExitCode,
  isPolicy,
  isShellName,
  type Policy,
  type ShellName,
} from "./constants.ts";
import { isExclusiveText } from "./exclusive.ts";
import { parseJobRef, type JobRef } from "./job-id.ts";
import { run, usageError, type RunOptions } from "./client.ts";
import {
  accuracy,
  cancel,
  changeMode,
  tune,
  changePriority,
  pause,
  place,
  releaseExclusive,
  resolveJobRef,
  resume,
  startNow,
  status,
  stop,
  wait,
} from "./client-commands.ts";
import { isGrantModeName, type GrantModeName } from "./grant-mode.ts";
import { BudgetForm, parseBudget } from "./job-tuner.ts";
import { localReasonProblem, noteLocalRun } from "./local-reason.ts";
import { gpuSlotsProblem, loadConfig } from "./config.ts";
import { PluginHost } from "./plugin-host.ts";
import { remoteReset } from "./remote/control.ts";
import { remoteSpecsFromConfig } from "./remote/spec.ts";
import { CommandShell } from "./shell.ts";
import { formerQueueVariableError, prefix, resolveStateDirectory, resolveWorktree } from "./system.ts";
import { watch } from "./watch.ts";
import { machineAvailableMb, serve, type ServeOptions } from "./server.ts";

const Usage = [
  "Usage:",
  "  node scripts/human/job-queue.js run [--weight <n>] [--gpu | --gpu-exclusive]",
  "           [--local=<reason> | --remote]",
  "                                       [--after <id> [--keep-if-failed]] [--shell <name>] [--timeout-minutes <n>]",
  '                                       [--exclusive --reason "<why>"] -- "<command>"',
  "  node scripts/human/job-queue.js status [<id>] [--here] [--json | --watch | --accuracy]",
  "  node scripts/human/job-queue.js wait <id> [--json]",
  "  node scripts/human/job-queue.js cancel <id>",
  "  node scripts/human/job-queue.js cancel-all",
  "  node scripts/human/job-queue.js move <id> (--first | --before <id> | --reset)",
  "  node scripts/human/job-queue.js set-weight <id> <n>",
  "  node scripts/human/job-queue.js start <id>",
  "  node scripts/human/job-queue.js pause [--until-idle]",
  "  node scripts/human/job-queue.js resume",
  "  node scripts/human/job-queue.js release-exclusive <id> --force",
  "  node scripts/human/job-queue.js mode [auto | fixed [<n>] | tuned]",
  "  node scripts/human/job-queue.js tune [--budget <time>]",
  '  node scripts/human/job-queue.js priority ["<chat>" <n> | --session <id> <n> | --session <id> --from <id> | --clear]',
  "  node scripts/human/job-queue.js stop",
  "  node scripts/human/job-queue.js remote-reset [<name>] [--clean]",
  "  node scripts/human/job-queue.js serve [--slots <n>] [--memory-mb <n>] [--policy hrrn|backfill|fifo]",
  "                                        [--gpu-slots <n>] [--config <path>] [--no-memory-watch]",
  "                                        [--no-memory-headroom]",
  "  node scripts/human/job-queue.js --self-test [--language-fuzz <n>]",
  "  node scripts/human/job-queue.js --screenshots <dir>",
  "",
  "An <id> is the full number, or the last four digits as the queue shows them: 8739, j8739 or 18739 (the digits name",
  "the running or waiting job that ends so, else the newest that ended; two running or waiting jobs that do, and the",
  "scheduler asks for the full number).",
  "",
  "run         Waits for a slot of the job queue, runs the command in this directory, gives the slot back.",
  "            --weight <n>           Slots the job takes (default 1; a test run also takes its memory budget).",
  "            --gpu                  Wait for the turn at the GPU (one job at a time, in order), then take the GPU",
  "                                   lock (gpu-lock.js); the command's slots are then granted at once. The",
  "                                   plugins decide whether the run may share the GPU with other shared runs.",
  "            --gpu-exclusive        --gpu, and the run uses the GPU alone. A command that --gpu would share or judge",
  "                                   is refused unless --exclusive-reason names why the GPU is needed alone.",
  "            --exclusive-reason <w> With --gpu-exclusive: the word (a-z, 0-9, _, -; for example timing) for the log.",
  "            --exclusive            Run with no other job on this machine, on every slot (a timing of the CPU; with",
  "                                   --gpu, of the GPU on a quiet machine). Nothing new starts here from the moment it is",
  "                                   queued; it runs once the running jobs have ended, and the queue goes on by",
  "                                   itself after it, whatever its outcome. Several run one after the other.",
  "            --reason <text>        With --exclusive: why, on one short line; everybody who waits sees it.",
  "            --local=<reason>       Run on this machine, never on a remote worker, because the command needs",
  "                                   windows (Windows or a program of this machine), msvc (the MSVC compiler),",
  "                                   timing (the speed of this machine) or files (files a worker does not get).",
  "            --remote               Require execution on a configured remote CPU worker (fails if ineligible).",
  "            --after <id>           Start only after job <id> has ended. When it failed, was cancelled or its",
  "                                   client was lost, this job is cancelled too (exit 4), unless --keep-if-failed.",
  "            --shell <name>         bash, pwsh, powershell, cmd or sh (default: the caller's: Git Bash when MSYSTEM",
  "                                   or SHELL is set, else PowerShell on Windows, /bin/sh elsewhere).",
  "            --timeout-minutes <n>  Give up waiting after n minutes and exit with 3 (default 0 = wait forever); with",
  "                                   --gpu, once for the turn at the GPU and once more for the GPU lock.",
  "status      Lists the running and waiting jobs with their ids, the jobs ahead and the expected start and end;",
  "            with <id>, only that job (also ended remote jobs with quarantined artifacts or redirected",
  "            --results-directory; exit 1 when ended without quarantine or unknown); --json prints the same as JSON.",
  "            --here lists only the jobs of the worktree of the current directory (with --json too).",
  "            --accuracy prints how close the expected run times were, per source (own runs, similar commands).",
  "            --watch shows the queue live in the terminal, one line per job with its timeline: arrows select a job,",
  "            c cancels it, s starts, m moves and w re-weights a waiting one, Space pauses or resumes the queue,",
  "            ? lists the keys, q quits (just queue-watch). Below the jobs, the agent chats that wait for you",
  "            (chat-status.js); a hides them.",
  "wait        Waits until job <id> has ended (also across a scheduler restart) and exits with its outcome: 0",
  "            succeeded, 1 failed, 4 cancelled, 5 lost (its client died; the result is unknown), 2 for an unknown",
  "            id. Run it in the background to be told when a job ends; --json prints {id, outcome}.",
  "cancel      Cancels one job: a waiting job leaves the queue, a running job is stopped. Its run exits with 4",
  "            (0 when its command had already succeeded). A GPU holder is cancelled with the --gpu run it serves.",
  "cancel-all  Cancels every job and empties the queue.",
  "move        Puts a waiting job ahead of the policy order: --first before every waiting job, --before <id> right",
  "            before another waiting job; --reset returns it to the policy order.",
  "set-weight  Changes the slots a waiting job takes.",
  "start       Starts a waiting job now, beside the running ones, over the slots and the memory pool (like a GPU",
  "            holder). A job waiting for the GPU becomes the next turn at it and is granted when the GPU has room,",
  "            also while paused. Not for a job waiting for its --after job.",
  "pause       The scheduler starts no waiting job (no slots, no GPU turns) until resume; running jobs finish, and a",
  "            job queued meanwhile waits in its place. start <id> still works, a GPU turn too. The pause survives a",
  "            scheduler restart. --until-idle then waits until no job runs and exits 0 (pause --until-idle && stop).",
  "resume      Lifts the pause; the waiting jobs are granted as usual.",
  "release-exclusive",
  "            Lets other jobs run beside a running --exclusive job, which goes on; its caller is warned. While such a",
  "            job runs or is about to, pause, resume, start and stop are refused. cancel <id> ends it, or takes a",
  "            waiting one out.",
  "mode        How many jobs that take memory (builds, test runs) run at once, within the slots. fixed <n>: at most n",
  "            beside those of start <id> and of the GPU turns; without a number the last one (at first " +
    `${DefaultFixedJobs}).`,
  "            auto (the default): as many as the free memory allows by what this machine's jobs were measured to",
  "            take; until enough is measured, the fixed number.",
  "            tuned: the number that tune works out for this machine, followed one job at a time.",
  "            None starts such a job while less than the reserve is free, unless no local job runs. Kept across",
  "            restarts; mode alone shows it.",
  "tune        How many jobs that take memory may run at once on this machine. The more run at once, the more memory",
  "            Windows moves to the disk, until the keyboard stops responding and the agents cannot be told to stop. So",
  "            it asks for a budget: the minutes a day that the free memory may be below the reserve (at first 7). From",
  "            the measured memory of the jobs and of everything else it works out the most jobs that keep the budget,",
  "            and no more than the CPU has a use for. Without --budget it shows a table and, on a terminal, asks.",
  "            --budget <time>        Sets the budget without asking: 10m or 1h, from 1m to 4h.",
  "            It only shows the number until mode tuned. Kept across restarts; status shows the last 24 hours.",
  "priority    Which chats go first: 1 is the first priority, and a chat that was given none has the last. While jobs of",
  "            several priorities wait, they share the run time (priorities.shares of the configuration, 6:3:1 when it",
  "            names none), slots and GPU turns apart; none starves, a job moved by hand still goes first, and running",
  "            jobs are left alone. The last priority takes a chat's own away, --clear every chat's. Kept across",
  "            restarts; priority alone lists them with who set them. --session takes a session id for the name.",
  "            --from hands the priority of that session over to the one of --session, which keeps one of its own;",
  "            chat-registry.js set --replace does this when a chat takes over from another.",
  "stop        Stops the scheduler; running jobs keep running and register with the next one.",
  "remote-reset",
  "            Terminates stuck build/test processes on a remote worker (or all enabled remotes) over SSH and clears",
  "            manifest caches; with --clean, also wipes bin/, obj/, TestResults/, and tmp/ for a clean rebuild.",
  "serve       Runs the scheduler in the foreground (run starts it on demand). --slots: the CPU pool (default one",
  "            slot per 3 cores, at least 2, or config pools); --memory-mb: the memory pool for test runs (default",
  "            half the physical memory, or config pools); --gpu-slots: the shared GPU turns that run at a time",
  "            (default config resources.gpu.slots, 1; from 1 up to the seats of the GPU lock; a second shared",
  "            turn starts only after the probe of resources.gpu.probe has passed); --config: the configuration",
  "            file (default: JOB_QUEUE_CONFIG, else job-queue.config.json upward from the entry script);",
  "            --no-memory-watch: do not sample the build servers' memory (a client passes it on when",
  `            ${MemoryWatchVariable}=0, as a scheduler started through WMI does not inherit the variable);`,
  "            --no-memory-headroom: grant by the slots and the test memory pool alone, without counting the machine's",
  `            free memory (a client passes it on when ${MemoryHeadroomVariable}=0).`,
  "--screenshots",
  "            Draws the live view from a fixed sample status as SVG files into <dir> (wide.svg, small.svg,",
  "            selected.svg, help.svg, tune.svg; no scheduler). Regenerates the images of the README after a change to the view.",
  "",
  `Environment: ${PortVariable} (default ${DefaultPort}), ${SlotsVariable} (--slots), ${MemoryVariable}`,
  `(--memory-mb), ${PolicyVariable} (default ${DefaultPolicy}; the scheduler keeps the policy it started with).`,
  "Quote the command as one string when it needs pipes or redirection. Steps that belong together (a build and the",
  'test run of what it built) go into one job: run -- "dotnet build X && dotnet test X --no-build". Under --gpu,',
  "run builds a plain dotnet build / dotnet test command first as a job of its own, without the GPU turn.",
].join("\n");

const Modes = [
  "run",
  "status",
  "wait",
  "cancel",
  "cancel-all",
  "move",
  "set-weight",
  "start",
  "pause",
  "resume",
  "release-exclusive",
  "mode",
  "tune",
  "priority",
  "stop",
  "remote-reset",
  "serve",
] as const;
type Mode = (typeof Modes)[number] | "self-test" | "screenshots";

interface Options extends RunOptions {
  mode: Mode | "";
  stateDir: string;
  configPath: string;
  commandFromEnv: boolean;
  json: boolean;
  watch: boolean;
  /** status --here: only the jobs of the caller's worktree. */
  here: boolean;
  accuracy: boolean;
  untilIdle: boolean;
  /** run --exclusive; the reason is in `reason`. */
  alone: boolean;
  reason: string | null;
  /** release-exclusive --force. */
  force: boolean;
  /** mode: what to switch to; "" to show it. */
  grantMode: GrantModeName | "tuned" | "";
  /** tune --budget: the minutes a day; null without it. */
  budgetMinutes: number | null;
  /** mode fixed <n>; 0 for the number kept by the scheduler. */
  fixedJobs: number;
  /** priority: the chat and its priority; empty to list them. */
  priorityArgs: string[];
  /** priority --session: the chat by its session id; empty when it is named. */
  prioritySession: string;
  /** priority --from: the session whose priority the chat of --session takes over; empty for none. */
  priorityFrom: string;
  /** priority --clear: takes every chat's priority away. */
  clearPriorities: boolean;
  /** serve --gpu-slots: the shared slots of the GPU resource; 0 for the configuration's. */
  gpuSlots: number;
  /** serve --no-memory-watch: the scheduler samples no build servers. */
  noMemoryWatch: boolean;
  /** serve --no-memory-headroom: the grants do not count the machine's free memory. */
  noMemoryHeadroom: boolean;
  /** What was typed for the job a mode acts on (status, wait, cancel, move, set-weight, start); null for none. */
  jobRef: JobRef | null;
  /** The full id of jobRef: set by parseArgs for a full number, by main (resolveJobRef) for the last digits; 0 for none. */
  jobId: number;
  /** run --after: what was typed; `after` holds the full id once main has resolved it. */
  afterRef: JobRef | null;
  moveFirst: boolean;
  beforeRef: JobRef | null;
  moveBefore: number;
  moveReset: boolean;
  newWeight: number;
  /** --screenshots: the directory the SVG files go to. */
  screenshotDir: string;
  /** remote-reset [<name>]: optional remote worker name (empty = all enabled remotes). */
  remoteTarget: string;
  /** remote-reset --clean: wipe remote bin/, obj/, TestResults/, tmp/. */
  clean: boolean;
  /**
   * --self-test --language-fuzz <n>: cap/run <n> command-language property cases per shell (0 = full pairwise).
   */
  languageFuzz: number;
}

function parsePositive(name: string, text: string | undefined, allowZero = false): number {
  const value = Number(text);
  if (text === undefined || !Number.isInteger(value) || value < 0 || (!allowZero && value === 0)) {
    usageError(`${name} needs a ${allowZero ? "non-negative" : "positive"} integer.`);
  }
  return value;
}

/** A job id typed as j8739, 8739 or the full number; the last digits are resolved later (resolveJobRef). */
function parseRef(name: string, text: string | undefined): JobRef {
  const ref = text === undefined ? null : parseJobRef(text);
  if (ref === null) {
    usageError(`${name} needs a job id: the full number, or its last four digits as in j8739.`);
  }
  return ref;
}

function isMode(text: string): text is (typeof Modes)[number] {
  return (Modes as readonly string[]).includes(text);
}

/**
 * The options of the scheduler that serve starts: with the machine's free memory for the grants (memory headroom),
 * unless --no-memory-headroom or CURIUS_JOB_QUEUE_MEMORY_HEADROOM=0 (a scheduler started through WMI does not
 * inherit the variable, so a client also puts the switch on the command line).
 */
export function withMemoryHeadroom(
  options: ServeOptions & { noMemoryHeadroom?: boolean },
  env: NodeJS.ProcessEnv = process.env,
): ServeOptions {
  if (options.noMemoryHeadroom === true || env[MemoryHeadroomVariable] === "0") {
    return options;
  }
  return { ...options, availableMb: machineAvailableMb };
}

export function parseArgs(argv: string[], now = Date.now()): Options {
  const separator = argv.indexOf("--");
  const own = separator < 0 ? argv : argv.slice(0, separator);
  const command = separator < 0 ? [] : argv.slice(separator + 1);
  const policy = process.env[PolicyVariable];
  const options: Options = {
    mode: "",
    weight: 0,
    gpu: false,
    timeoutMinutes: 0,
    slots: Number(process.env[SlotsVariable]) || 0,
    memoryMb: Number(process.env[MemoryVariable]) || 0,
    policy: isPolicy(policy) ? policy : DefaultPolicy,
    port: Number(process.env[PortVariable]) || DefaultPort,
    commandFromEnv: false,
    shell: "",
    stateDir: "",
    configPath: "",
    gpuSlots: 0,
    noMemoryWatch: false,
    noMemoryHeadroom: false,
    json: false,
    watch: false,
    here: false,
    accuracy: false,
    untilIdle: false,
    alone: false,
    reason: null,
    force: false,
    grantMode: "",
    fixedJobs: 0,
    priorityArgs: [],
    budgetMinutes: null,
    prioritySession: "",
    priorityFrom: "",
    clearPriorities: false,
    jobRef: null,
    jobId: 0,
    after: 0,
    afterRef: null,
    keepIfFailed: false,
    moveFirst: false,
    beforeRef: null,
    moveBefore: 0,
    moveReset: false,
    newWeight: 0,
    screenshotDir: "",
    remoteTarget: "",
    clean: false,
    languageFuzz: 0,
    command: command.join(" "),
    // Several words after `--` are argv that the calling shell has already split: re-quote them for the shell that
    // runs them (see run), instead of joining them into a different command.
    commandWords: command.length > 1 ? command : null,
  };
  let bareLocal = false;
  for (let i = 0; i < own.length; i++) {
    const arg = own[i] as string;
    if (arg.startsWith("--local=")) {
      options.local = true;
      options.localReason = arg.slice("--local=".length);
      continue;
    }
    // Before the modes: a chat may be named like one
    if (options.mode === "priority" && !arg.startsWith("-")) {
      options.priorityArgs.push(arg);
      continue;
    }
    if (isMode(arg)) {
      if (options.mode !== "") {
        usageError(`Unexpected ${arg}.`);
      }
      options.mode = arg;
      if (["wait", "cancel", "move", "set-weight", "start", "release-exclusive"].includes(arg)) {
        options.jobRef = parseRef(arg, own[++i]);
        options.jobId = options.jobRef.kind === "exact" ? options.jobRef.id : 0;
      }
      if (arg === "set-weight") {
        options.newWeight = parsePositive("set-weight <id>", own[++i]);
      }
      continue;
    }
    if (options.mode === "status" && options.jobRef === null && parseJobRef(arg) !== null) {
      options.jobRef = parseRef("status", arg); // status <id>, before or after the options
      options.jobId = options.jobRef.kind === "exact" ? options.jobRef.id : 0;
      continue;
    }
    if (options.mode === "mode" && options.grantMode === "" && (isGrantModeName(arg) || arg === "tuned")) {
      options.grantMode = arg;
      if (arg === "fixed" && own[i + 1] !== undefined && !(own[i + 1] as string).startsWith("--")) {
        options.fixedJobs = parsePositive("mode fixed", own[++i]);
      }
      continue;
    }
    if (options.mode === "remote-reset" && options.remoteTarget === "" && !arg.startsWith("-")) {
      options.remoteTarget = arg;
      continue;
    }
    switch (arg) {
      case "--help":
      case "-h":
        process.stdout.write(`${Usage}\n`);
        process.exit(0);
        break;
      case "--self-test":
        options.mode = "self-test";
        break;
      case "--language-fuzz":
        options.languageFuzz = parsePositive("--language-fuzz", own[++i]);
        break;
      case "--screenshots":
        options.mode = "screenshots";
        options.screenshotDir = own[++i] ?? "";
        if (options.screenshotDir === "") {
          usageError("--screenshots needs a directory.");
        }
        break;
      case "--session":
        options.prioritySession = own[++i] ?? "";
        if (options.prioritySession === "") {
          usageError("--session needs a session id.");
        }
        break;
      case "--from":
        options.priorityFrom = own[++i] ?? "";
        if (options.priorityFrom === "") {
          usageError("--from needs a session id.");
        }
        break;
      case "--clear":
        options.clearPriorities = true;
        break;
      case "--weight":
        options.weight = parsePositive("--weight", own[++i]);
        break;
      case "--gpu":
        options.gpu = true;
        break;
      case "--gpu-exclusive":
        options.gpu = true;
        options.gpuExclusive = true;
        break;
      case "--exclusive-reason": {
        const word = own[++i] ?? "";
        if (!/^[a-z0-9_-]{1,40}$/.test(word)) {
          usageError("--exclusive-reason needs one word of 1 to 40 characters from a-z, 0-9, _ and -.");
        }
        if (word.includes("shared")) {
          // The queue drops an exclusive reason that contains "shared", so the word would be lost without a trace
          usageError('--exclusive-reason cannot contain "shared"; choose another word.');
        }
        options.exclusiveReason = word;
        break;
      }
      case "--exclusive":
        options.alone = true;
        break;
      case "--reason":
        options.reason = own[++i] ?? "";
        break;
      case "--force":
        options.force = true;
        break;
      case "--local":
        bareLocal = options.local = true;
        break;
      case "--remote":
        options.remote = true;
        break;
      case "--clean":
        options.clean = true;
        break;
      case "--after":
        options.afterRef = parseRef("--after", own[++i]);
        options.after = options.afterRef.kind === "exact" ? options.afterRef.id : 0;
        break;
      case "--keep-if-failed":
        options.keepIfFailed = true;
        break;
      case "--first":
        options.moveFirst = true;
        break;
      case "--before":
        options.beforeRef = parseRef("--before", own[++i]);
        options.moveBefore = options.beforeRef.kind === "exact" ? options.beforeRef.id : 0;
        break;
      case "--budget":
        options.budgetMinutes = parseBudget(own[++i] ?? "");
        if (options.budgetMinutes === null) {
          usageError(`--budget needs ${BudgetForm}.`);
        }
        break;
      case "--reset":
        options.moveReset = true;
        break;
      case "--json":
        options.json = true;
        break;
      case "--watch":
        options.watch = true;
        break;
      case "--here":
        options.here = true;
        break;
      case "--accuracy":
        options.accuracy = true;
        break;
      case "--until-idle":
        options.untilIdle = true;
        break;
      case "--timeout-minutes":
        options.timeoutMinutes = parsePositive("--timeout-minutes", own[++i], true);
        break;
      case "--slots":
        options.slots = parsePositive("--slots", own[++i]);
        break;
      case "--memory-mb":
        options.memoryMb = parsePositive("--memory-mb", own[++i]);
        break;
      case "--gpu-slots":
        options.gpuSlots = parsePositive("--gpu-slots", own[++i]);
        break;
      case "--no-memory-watch":
        options.noMemoryWatch = true;
        break;
      case "--no-memory-headroom":
        options.noMemoryHeadroom = true;
        break;
      case "--policy": {
        const value = own[++i];
        if (!isPolicy(value)) {
          usageError(`--policy needs ${Policies.join(", ")}.`);
        }
        options.policy = value as Policy;
        break;
      }
      case "--port": // for the self-test
        options.port = parsePositive("--port", own[++i]);
        break;
      case "--state-dir": // serve: a scheduler started through WMI does not inherit CURIUS_JOB_QUEUE_STATE_DIR
        options.stateDir = own[++i] ?? "";
        break;
      case "--config":
        options.configPath = own[++i] ?? "";
        if (options.configPath === "") {
          usageError("--config needs a path.");
        }
        break;
      case "--command-from-env": // set by the GPU wrapper, which cannot quote the command for the shell
        options.commandFromEnv = true;
        break;
      case "--shell": {
        const value = own[++i] ?? "";
        if (!isShellName(value)) {
          usageError(`--shell needs ${Shells.join(", ")}.`);
        }
        options.shell = value as ShellName;
        break;
      }
      default:
        usageError(`Unknown argument: ${arg}`);
    }
  }
  if (options.mode === "") {
    usageError(`Give a mode: ${Modes.join(", ")}.`);
  }
  if (
    options.mode === "move" &&
    Number(options.moveFirst) + Number(options.beforeRef !== null) + Number(options.moveReset) !== 1
  ) {
    usageError("move needs one of --first, --before <id> or --reset.");
  }
  if (options.watch && (options.mode !== "status" || options.json || options.jobRef !== null)) {
    usageError("--watch goes with status alone (no <id>, no --json).");
  }
  if (options.here && (options.mode !== "status" || options.watch || options.accuracy || options.jobRef !== null)) {
    usageError("--here goes with status alone (no <id>, no --watch, no --accuracy).");
  }
  if (options.accuracy && (options.mode !== "status" || options.watch || options.jobRef !== null)) {
    usageError("--accuracy goes with status alone (no <id>, no --watch).");
  }
  if (options.budgetMinutes !== null && options.mode !== "tune") {
    usageError("--budget goes with tune alone.");
  }
  if (options.untilIdle && options.mode !== "pause") {
    usageError("--until-idle goes with pause alone.");
  }
  const { priorityArgs, prioritySession, priorityFrom, clearPriorities } = options;
  if (options.mode !== "priority" && (prioritySession !== "" || priorityFrom !== "" || clearPriorities)) {
    usageError("--session, --from and --clear go with priority alone.");
  }
  if (options.mode === "priority") {
    if (priorityFrom !== "" && (prioritySession === "" || prioritySession === priorityFrom)) {
      usageError("--from needs --session with another session id, that of the chat that takes over.");
    }
    const wanted = clearPriorities || priorityFrom !== "" ? [0] : prioritySession !== "" ? [1] : [0, 2];
    if (!wanted.includes(priorityArgs.length) || (clearPriorities && prioritySession !== "")) {
      usageError('priority takes "<chat>" <n>, --session <id> <n>, --session <id> --from <id>, --clear, or nothing.');
    }
    if (priorityArgs.length > 0) {
      parsePositive("priority", priorityArgs[priorityArgs.length - 1]);
    }
  }
  if (options.clean && options.mode !== "remote-reset") {
    usageError("--clean goes with remote-reset alone.");
  }
  if (options.languageFuzz > 0 && options.mode !== "self-test") {
    usageError("--language-fuzz goes with --self-test alone.");
  }
  if (options.local && options.remote) {
    usageError("--local and --remote cannot be used together.");
  }
  if (options.local) {
    const problem = localReasonProblem(bareLocal ? undefined : options.localReason, now);
    if (problem !== undefined) {
      usageError(problem);
    }
  }
  if (options.exclusiveReason !== undefined && !options.gpuExclusive) {
    usageError("--exclusive-reason goes with --gpu-exclusive alone.");
  }
  if (options.force && options.mode !== "release-exclusive") {
    usageError("--force goes with release-exclusive alone.");
  }
  if ((options.alone || options.reason !== null) && options.mode !== "run") {
    usageError("--exclusive and --reason go with run alone.");
  }
  if (options.reason !== null && !options.alone) {
    usageError("--reason goes with --exclusive alone (--gpu-exclusive takes --exclusive-reason).");
  }
  if (options.alone) {
    if (!isExclusiveText(options.reason)) {
      usageError(
        '--exclusive needs --reason "<why>": one line of at most 120 characters, shown to everybody who waits.',
      );
    }
    if (options.weight > 0) {
      usageError("--weight cannot be used with --exclusive, which takes every slot.");
    }
    if (options.remote) {
      usageError("--remote cannot be used with --exclusive, which is about this machine.");
    }
    options.exclusive = { reason: options.reason.trim() };
    options.local = true;
    if (options.gpu) {
      // No other job runs beside it, so there is nothing to share the GPU with
      options.gpuExclusive = true;
      options.exclusiveReason ??= "whole-machine";
    }
  }
  if (options.remote && options.gpu) {
    usageError("--remote cannot be used with --gpu or --gpu-exclusive.");
  }
  if (options.keepIfFailed && options.afterRef === null) {
    usageError("--keep-if-failed needs --after <id>.");
  }
  if (options.commandFromEnv) {
    options.command = process.env[CommandVariable] ?? "";
  }
  if (options.mode === "run" && options.command.trim() === "") {
    usageError('No command given. Put it after "--".');
  }
  return options;
}

export async function main(argv: string[]): Promise<void> {
  const options = parseArgs(argv);
  const formerVariable = formerQueueVariableError();
  if (formerVariable !== null) {
    usageError(formerVariable);
  }
  let plugins: PluginHost | undefined;
  if (options.mode !== "" && options.mode !== "serve" && options.mode !== "self-test") {
    const loaded = loadConfig({
      mode: options.mode,
      configPath: options.configPath || undefined,
      stateDir: options.stateDir || resolveStateDirectory(),
      warn: prefix,
    });
    if (loaded.path !== null) {
      options.configPath = loaded.path;
    } else if (options.configPath !== "") {
      options.configPath = path.resolve(options.configPath);
    }
    // Slots and memory left at 0 are worked out by the scheduler it starts, from that scheduler's own code and config
    options.defaultTestMemoryMb = loaded.config.pools?.defaultTestMemoryMb ?? 0;
    options.remotes = remoteSpecsFromConfig(loaded.config);
    if (
      options.mode === "run" ||
      options.mode === "priority" ||
      options.mode === "release-exclusive" ||
      (options.mode === "status" && options.watch) ||
      options.mode === "screenshots" ||
      options.mode === "remote-reset"
    ) {
      plugins = await PluginHost.load(loaded.config, loaded.configRoot);
    }
  }
  if (options.mode !== "serve" && options.gpuSlots > 0) {
    usageError("--gpu-slots goes with serve alone.");
  }
  if (options.mode !== "serve" && options.noMemoryWatch) {
    usageError("--no-memory-watch goes with serve alone.");
  }
  if (options.mode !== "serve" && options.noMemoryHeadroom) {
    usageError("--no-memory-headroom goes with serve alone.");
  }
  if (options.mode === "serve" && options.gpuSlots > 0) {
    const configured = loadConfig({ mode: "serve", configPath: options.configPath || undefined, warn: prefix });
    const problem = gpuSlotsProblem(options.gpuSlots, configured.config);
    if (problem !== null) {
      usageError(problem);
    }
  }
  try {
    // The last digits of an id are resolved by the scheduler, which knows the jobs; wait ends 2 for an unknown job
    const failCode = options.mode === "wait" ? UsageExitCode : 1;
    // wait and run start the scheduler when none listens, as they do for a full number
    const start = options.mode === "wait" || options.mode === "run";
    if (options.jobRef !== null) {
      options.jobId = await resolveJobRef(options, options.jobRef, failCode, start);
    }
    if (options.beforeRef !== null) {
      options.moveBefore = await resolveJobRef(options, options.beforeRef, failCode);
    }
    if (options.afterRef !== null) {
      options.after = await resolveJobRef(options, options.afterRef, failCode, start);
    }
    switch (options.mode) {
      case "run":
        if (plugins === undefined) {
          throw new Error("run: the plugins were not loaded");
        }
        // --exclusive stays here as well, and has its own reason
        if (options.local && !options.alone) {
          const stateDir = options.stateDir || resolveStateDirectory();
          noteLocalRun(stateDir, options.localReason, resolveWorktree(process.cwd()), Date.now());
        }
        await run(options, plugins);
        break;
      case "status":
        await (options.accuracy
          ? accuracy(options.json)
          : options.watch
            ? watch(options.port, plugins)
            : status(options.port, options.jobId, options.json, options.here ? resolveWorktree(process.cwd()) : null));
        break;
      case "wait":
        await wait(options, options.jobId, options.json);
        break;
      case "cancel":
        await cancel(options.port, options.jobId);
        break;
      case "cancel-all":
        await cancel(options.port, "all");
        break;
      case "move":
        await place(
          options.port,
          options.moveFirst
            ? { type: "move", id: options.jobId, first: true }
            : options.moveReset
              ? { type: "move", id: options.jobId, reset: true }
              : { type: "move", id: options.jobId, before: options.moveBefore },
        );
        break;
      case "set-weight":
        await place(options.port, { type: "set-weight", id: options.jobId, weight: options.newWeight });
        break;
      case "start":
        await startNow(options.port, options.jobId);
        break;
      case "pause":
        await pause(options.port, options.untilIdle);
        break;
      case "resume":
        await resume(options.port);
        break;
      case "release-exclusive":
        await releaseExclusive(options.port, plugins, options.jobId, options.force);
        break;
      case "mode":
        await changeMode(options.port, options.grantMode, options.fixedJobs);
        break;
      case "tune":
        await tune(options.port, options.budgetMinutes);
        break;
      case "priority": {
        const [name, level] =
          options.prioritySession !== "" ? [undefined, ...options.priorityArgs] : options.priorityArgs;
        await changePriority(options.port, plugins, {
          ...(name !== undefined ? { name } : {}),
          ...(options.prioritySession !== "" ? { session: options.prioritySession } : {}),
          ...(level !== undefined ? { level: Number(level) } : {}),
          ...(options.priorityFrom !== "" ? { from: options.priorityFrom } : {}),
          ...(options.clearPriorities ? { clear: true as const } : {}),
        });
        break;
      }
      case "stop":
        await stop(options.port);
        break;
      case "remote-reset": {
        const cwd = process.cwd();
        const remoteRules = plugins?.remoteOffload({
          cwd,
          worktree: cwd,
          configRoot: plugins.configRoot,
          shell: CommandShell.resolve(options.shell).name,
          env: process.env,
          log: prefix,
        });
        const code = await remoteReset(
          options.remotes ?? [],
          options.remoteTarget,
          options.clean,
          options.stateDir || resolveStateDirectory(),
          remoteRules,
        );
        if (code !== 0) {
          process.exitCode = code;
        }
        break;
      }
      case "serve":
        serve(withMemoryHeadroom(options));
        break;
      case "self-test": {
        const { selfTest } = await import("./self-test.ts");
        await selfTest(options.languageFuzz > 0 ? { languageFuzz: options.languageFuzz } : undefined);
        break;
      }
      case "screenshots": {
        const { writeScreenshots } = await import("./screenshot.ts");
        for (const file of writeScreenshots(options.screenshotDir, plugins)) {
          process.stdout.write(`${file}
`);
        }
        break;
      }
      case "":
        break;
    }
  } catch (error) {
    process.stderr.write(`[job-queue] ${error instanceof Error ? (error.stack ?? error.message) : String(error)}\n`);
    process.exit(1);
  }
}
