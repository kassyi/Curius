// Self-tests of the worker folders (folders.ts): which folder a worktree gets, that two worktrees never share one
// while there is room, what frees the disk of the worker, and that a run, its manifest cache and a reset follow.

import { spawnSync } from "node:child_process";
import * as fs from "node:fs";
import * as os from "node:os";
import * as path from "node:path";
import { gitBashPath } from "../shell.ts";
import { captureStderr, FakeRemoteTransport, makeRemote, type AssertModule } from "./checks-support.ts";
import { validateRemote } from "./config.ts";
import { buildResetScript, resetFolders } from "./control.ts";
import {
  buildFreeDiskScript,
  chooseFolder,
  describeFolders,
  folderTablePath,
  loadFolderTable,
  WorkerFolders,
  type FolderClock,
  type FolderTable,
  type WorkerFolder,
} from "./folders.ts";
import { executeRemotePlan, RemoteRunner } from "./runner.ts";
import { remoteManifestCachePath, RemoteWorkspaceMarkerFile, remoteSpecsFromConfig, type RemoteSpec } from "./spec.ts";

const Now = 1_000_000;

function clock(overrides: Partial<FolderClock> = {}): FolderClock {
  return { now: () => Now, isAlive: () => true, worktreeExists: () => true, ...overrides };
}

function held(folder: number, name: string, lastUsed: number, user?: WorkerFolder["user"]): WorkerFolder {
  return {
    folder,
    worktree: path.resolve(`/wt/${name}`),
    branch: "b",
    commit: "c",
    lastUsed,
    ...(user !== undefined ? { user } : {}),
  };
}

function tableOf(...folders: WorkerFolder[]): FolderTable {
  return { diskCheckedAt: 0, folders };
}

async function inTempDir(body: (dir: string) => void | Promise<void>): Promise<void> {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), "jq-folders-"));
  try {
    await body(dir);
  } finally {
    fs.rmSync(dir, { recursive: true, force: true });
  }
}

function makeWorktree(root: string, name: string): string {
  const worktree = path.join(root, name);
  fs.mkdirSync(worktree, { recursive: true });
  const git = spawnSync("git", ["init", "-q", "-b", `branch-${name}`, worktree], { windowsHide: true });
  if (git.status !== 0) {
    throw new Error(`git init failed: ${git.stderr?.toString("utf8")}`);
  }
  fs.writeFileSync(path.join(worktree, "a.txt"), name);
  return worktree;
}

export const RemoteFolderChecks: Record<string, (assert: AssertModule) => void | Promise<void>> = {
  remoteFolderChoice(assert: AssertModule) {
    const choose = (table: FolderTable, name: string, max: number, over: Partial<FolderClock> = {}): number | null =>
      chooseFolder(table, path.resolve(`/wt/${name}`), max, clock(over))?.folder ?? null;

    assert.strictEqual(choose(tableOf(), "a", 3), 1, "the first worktree takes the configured workspace");
    assert.strictEqual(choose(tableOf(held(1, "a", 5)), "a", 3), 1, "a worktree keeps its folder");
    assert.strictEqual(choose(tableOf(held(1, "a", 5)), "b", 3), 2, "another worktree takes a folder of its own");
    assert.strictEqual(choose(tableOf(held(2, "a", 5)), "b", 3), 1, "a gap is filled first");

    const twelve = Array.from({ length: 12 }, (_, i) => held(i + 1, `w${i + 1}`, 100 + ((i + 5) % 12)));
    // Folder 8 has the smallest last use
    assert.strictEqual(choose(tableOf(...twelve), "new", 12), 8, "the 13th worktree takes the least recently used");
    const busy = { pid: 7, until: Now + 1 };
    const oldestBusy = twelve.map((f) => (f.folder === 8 ? { ...f, user: busy } : f));
    assert.strictEqual(choose(tableOf(...oldestBusy), "new", 12), 9, "never a folder in use");
    assert.strictEqual(
      choose(tableOf(...oldestBusy), "new", 12, { isAlive: () => false }),
      8,
      "a dead client uses nothing",
    );
    const expired = twelve.map((f) => (f.folder === 8 ? { ...f, user: { pid: 7, until: Now } } : f));
    assert.strictEqual(choose(tableOf(...expired), "new", 12), 8, "a use ends at its time limit");
    assert.strictEqual(choose(tableOf(...twelve.map((f) => ({ ...f, user: busy }))), "new", 12), null);
    const reused = chooseFolder(tableOf(held(1, "a", 9), held(2, "b", 5)), path.resolve("/wt/new"), 9, clock(), true);
    assert.strictEqual(reused?.folder, 2, "without room for a new folder, the least recently used one");

    const gone = path.resolve("/wt/b");
    const exists = (worktree: string): boolean => worktree !== gone;
    const two = tableOf(held(1, "a", 1), held(2, "b", 9));
    assert.strictEqual(choose(two, "new", 3, { worktreeExists: exists }), 2, "a deleted worktree's folder goes first");
    const busyGone = tableOf(held(1, "a", 1), held(2, "b", 9, busy));
    assert.strictEqual(choose(busyGone, "new", 3, { worktreeExists: exists }), 3, "but not while a job uses it");
    assert.strictEqual(choose(tableOf(held(3, "c", 1)), "c", 2), 1, "a folder above a lowered limit is not used");
  },

  async remoteFolderRunsAreSeparate(assert: AssertModule) {
    await inTempDir(async (dir) => {
      const stateDir = path.join(dir, "state");
      const one = makeWorktree(dir, "one");
      const two = makeWorktree(dir, "two");
      const remote = makeRemote({ workspace: "~/repo", folders: 2 });
      const used: string[] = [];
      let duringRun: WorkerFolder | undefined;
      const run = async (worktree: string): Promise<string> => {
        used.length = 0;
        return await captureStderr(async () => {
          const result = await executeRemotePlan(
            remote,
            { worktree, remoteCwdRel: "", bashCommand: "true", env: {}, collectPaths: [] },
            () => {},
            stateDir,
            undefined,
            undefined,
            1,
            (spec) => {
              const transport = new FakeRemoteTransport(spec);
              transport.interactiveHandler = () => {
                used.push(spec.workspace);
                duringRun = loadFolderTable(stateDir, remote.name).folders.find((f) => f.worktree === worktree);
                return { code: 0, signaled: false };
              };
              return transport;
            },
          );
          assert.strictEqual(result.code, 0);
        });
      };

      const text = await run(one);
      assert.deepStrictEqual(used, ["~/repo"]);
      assert.ok(text.includes("folder 1/2 (~/repo) holds one, branch-one"), text);
      assert.strictEqual(duringRun?.user?.pid, process.pid, "the folder is marked while the job runs");
      assert.strictEqual(loadFolderTable(stateDir, remote.name).folders[0]?.user, undefined, "and free after it");
      await run(two);
      assert.deepStrictEqual(used, ["~/repo-w2"]);
      await run(one);
      assert.deepStrictEqual(used, ["~/repo"]);

      const cacheOf = (folder: number): string =>
        fs.readFileSync(remoteManifestCachePath(stateDir, { name: remote.name, folder }), "utf8");
      assert.notStrictEqual(cacheOf(1), cacheOf(2), "each folder remembers its own files");
      assert.ok(fs.existsSync(path.join(stateDir, "remote-manifest-ubuntu.json")), "folder 1 keeps the older name");
      const line = describeFolders(stateDir, remote.name) ?? "";
      assert.ok(line.includes("1 one (branch-one)") && line.includes("2 two (branch-two)"), line);
      assert.strictEqual(describeFolders(stateDir, "other"), null);

      fs.writeFileSync(folderTablePath(stateDir, remote.name), '{"folders":[{"folder":"1"},null,5]}');
      assert.deepStrictEqual(loadFolderTable(stateDir, remote.name).folders, [], "bad entries are dropped");
      await run(two);
      assert.deepStrictEqual(used, ["~/repo"], "a lost table assigns again");
    });
  },

  async remoteFolderWithLittleDisk(assert: AssertModule) {
    await inTempDir(async (dir) => {
      const stateDir = path.join(dir, "state");
      const worktrees = ["one", "two", "three"].map((name) => makeWorktree(dir, name));
      const remote = makeRemote({ workspace: "~/repo", folders: 12, minFreeMb: 1000 });
      const used: string[] = [];
      let looks = 0;
      let freeMb = 900;
      let started = true;
      const run = async (worktree: string): Promise<string> =>
        await captureStderr(async () => {
          await executeRemotePlan(
            remote,
            { worktree, remoteCwdRel: "", bashCommand: "true", env: {}, collectPaths: [] },
            () => {},
            stateDir,
            undefined,
            undefined,
            1,
            (spec) => {
              const transport = new FakeRemoteTransport(spec);
              transport.execHandler = (script) => {
                const look = script.includes("FREE_MB");
                looks += look ? 1 : 0;
                return { code: started ? 0 : 255, stdout: look && started ? `FREE_MB ${freeMb}\n` : "", stderr: "" };
              };
              transport.interactiveHandler = () => {
                used.push(path.posix.basename(spec.workspace));
                return { code: started ? 0 : 255, signaled: false };
              };
              return transport;
            },
          );
        });

      for (let round = 0; round < 3; round++) {
        for (const worktree of worktrees) {
          const text = await run(worktree);
          assert.ok(!text.includes("to free disk space"), text);
          assert.strictEqual(text.includes("so no new folder"), round > 0 || worktree !== worktrees[0], text);
        }
      }
      assert.deepStrictEqual([...new Set(used)], ["repo"], "too little space: the worktrees share the first folder");

      // Room again: the next worktree gets a folder of its own
      freeMb = 5000;
      used.length = 0;
      await run(worktrees[0] as string);
      await run(worktrees[1] as string);
      assert.deepStrictEqual(used, ["repo-w2", "repo-w3"].slice(0, used.length));

      // An assignment that never reached the worker is not kept, so that the next run looks at the disk again
      started = false;
      const four = makeWorktree(dir, "four");
      const before = looks;
      await run(four);
      assert.ok(!loadFolderTable(stateDir, remote.name).folders.some((f) => f.worktree === four));
      await run(four);
      assert.strictEqual(looks, before + 2);

      // Nor is one whose job was cancelled during the look
      started = true;
      const cancelled = new AbortController();
      const five = makeWorktree(dir, "five");
      await captureStderr(async () => {
        const plan = { worktree: five, remoteCwdRel: "", bashCommand: "true", env: {}, collectPaths: [] };
        const connect = (spec: RemoteSpec): FakeRemoteTransport => {
          const transport = new FakeRemoteTransport(spec);
          transport.execHandler = () => {
            cancelled.abort();
            return { code: 1, stdout: "", stderr: "" };
          };
          return transport;
        };
        await executeRemotePlan(remote, plan, () => {}, stateDir, undefined, cancelled.signal, 1, connect);
      });
      assert.ok(!loadFolderTable(stateDir, remote.name).folders.some((f) => f.worktree === five));
    });
  },

  async remoteFolderFreesDisk(assert: AssertModule) {
    await inTempDir(async (dir) => {
      const remote = makeRemote({ workspace: "~/repo", folders: 8, minFreeMb: 1000 });
      const mine = path.resolve("/wt/mine");
      const table = tableOf(
        held(1, "a", 1),
        held(2, "b", 30),
        held(3, "c", 20, { pid: 7, until: Now + 1 }),
        { ...held(4, "d", 10), worktree: mine },
        held(5, "e", 5),
        held(6, "recent", DiskHour * 30 - DiskHour * 24 + 1),
        held(7, "gone", DiskHour * 30 - 1),
      );
      fs.writeFileSync(folderTablePath(dir, remote.name), JSON.stringify(table));
      const cache2 = remoteManifestCachePath(dir, { name: remote.name, folder: 2 });
      fs.writeFileSync(cache2, "{}");
      let time = DiskHour * 30;
      const gone = path.resolve("/wt/gone");
      const folders = new WorkerFolders(remote, dir, clock({ now: () => time, worktreeExists: (w) => w !== gone }));
      // Folder 3 is in use at this time too
      table.folders[2] = held(3, "c", 20, { pid: 7, until: time * 9 });
      fs.writeFileSync(folderTablePath(dir, remote.name), JSON.stringify(table));
      const transport = new FakeRemoteTransport(remote);
      transport.execHandler = () => ({ code: 0, stdout: "REMOVED 3\nFREE_MB 2000\n", stderr: "" });
      const text = await captureStderr(async () => {
        assert.strictEqual(await folders.freeDisk(transport, mine, false), false, "enough space now");
      });
      const script = transport.execCalls[0] ?? "";
      const order = [...script.matchAll(/remove_folder (\d) "\$HOME"\/(\S+);/g)].map((m) => `${m[1]} ${m[2]}`);
      assert.deepStrictEqual(
        order,
        ["0 repo-w8", "1 repo-w7", "2 repo-w5", "3 repo-w2"],
        "unknown, of a deleted worktree, oldest; not 1, not one in use, not the job's own, not one of the last day",
      );
      assert.deepStrictEqual(
        loadFolderTable(dir, remote.name).folders.map((f) => f.folder),
        [1, 3, 4, 5, 6, 7],
        "a deleted folder leaves the table",
      );
      assert.ok(!fs.existsSync(cache2), "and so do its remembered files");
      assert.ok(text.includes("deleted 1 folder(s)"), text);

      await folders.freeDisk(transport, mine, false);
      assert.strictEqual(transport.execCalls.length, 1, "not again within the hour");
      transport.execHandler = () => ({ code: 0, stdout: "FREE_MB 999\n", stderr: "" });
      assert.strictEqual(await folders.freeDisk(transport, mine, true), true, "still too little");
      assert.strictEqual(transport.execCalls.length, 2, "but at each new folder");
      time += DiskHour;
      transport.execHandler = () => ({ code: 255, stdout: "", stderr: "offline" });
      await folders.freeDisk(transport, mine, false);
      await folders.freeDisk(transport, mine, false);
      assert.strictEqual(transport.execCalls.length, 4, "a failed look is repeated");
      fs.rmSync(folderTablePath(dir, remote.name));
      await folders.freeDisk(transport, mine, true);
      const lost = transport.execCalls.at(-1) ?? "";
      assert.ok(lost.includes("repo-w2") && !/remove_folder \d+ "\$HOME"\/'?repo'?;/.test(lost), "never folder 1");
      const single = new WorkerFolders({ ...remote, folders: 1 }, dir, clock({ now: () => time * 9 }));
      await single.freeDisk(transport, mine, true);
      assert.strictEqual(transport.execCalls.length, 5, "one shared folder is never deleted");
    });
  },

  async remoteFolderDiskScript(assert: AssertModule) {
    const bash = gitBashPath();
    if (process.platform === "win32" && bash === "bash") {
      return;
    }
    await inTempDir((dir) => {
      const make = (name: string, marker = true): string => {
        const folder = path.join(dir, name);
        fs.mkdirSync(path.join(folder, "src"), { recursive: true });
        if (marker) {
          fs.writeFileSync(path.join(folder, RemoteWorkspaceMarkerFile), "");
        }
        return folder;
      };
      const [w2, w3, w4, w5] = [make("repo-w2"), make("repo-w3", false), make("repo-w4"), make("repo-w5")];
      const w6 = make("repo-w6");
      const cutOff = make("repo-w9.deleted", false);
      // 100 MB free, and 500 more for each deleted folder; the lock of w2 is held
      const stubs = [
        'df() { local n=0; for w in 2 3 4 5; do [ -d "$HOME/repo-w$w" ] || n=$((n + 1)); done',
        '  printf "h\\n/dev/x 1 1 %s 1 /\\n" $((100 + n * 500)); }',
        // Windows does not rename a folder that holds an open file, which the lock is
        'mv() { exec 9>&-; command mv "$@"; }',
        // Another client deletes w6 before the lock is taken, and a job makes it again
        'flock() { local w; w=$(readlink -f /proc/self/fd/9 | sed "s,.*repo-w,,;s,/.*,,")',
        '  if [ "$w" = 6 ]; then rm -f "$HOME/repo-w6/.job-queue-slot.lock"; : > "$HOME/repo-w6/.job-queue-slot.lock"; fi',
        '  [ "$w" != 2 ]; }',
      ].join("\n");
      const script = buildFreeDiskScript(
        "~/repo",
        ["~/repo-w9", "~/repo-w2", "~/repo-w3", "~/repo-w6", "~/repo-w4", "~/repo-w5"],
        600,
      );
      const result = spawnSync(bash, ["-c", `${stubs}\n${script}`], {
        encoding: "utf8",
        env: { ...process.env, HOME: dir.replace(/\\/g, "/") },
        windowsHide: true,
      });
      assert.strictEqual(result.status, 0, result.stderr);
      assert.deepStrictEqual(result.stdout.trim().split(/\r?\n/), ["REMOVED 4", "FREE_MB 600"], result.stderr);
      assert.ok(!fs.existsSync(cutOff), "a deletion that was cut off is finished");
      assert.ok(fs.existsSync(path.join(w2, "src")), "a folder whose lock is held stays");
      assert.ok(fs.existsSync(path.join(w3, "src")), "a folder without the marker file is not ours");
      assert.ok(fs.existsSync(path.join(w6, "src")), "a folder that was made again meanwhile stays");
      assert.ok(!fs.existsSync(w4) && !fs.existsSync(`${w4}.deleted`), "the next one is deleted");
      assert.ok(fs.existsSync(path.join(w5, "src")), "and no more than needed");
    });
  },

  async remoteFolderResetScript(assert: AssertModule) {
    const bash = gitBashPath();
    if (process.platform === "win32" && bash === "bash") {
      return;
    }
    await inTempDir((dir) => {
      const digest = ".job-queue-manifest.digest";
      for (const name of ["repo", "repo-w2", "repo-w3"]) {
        fs.mkdirSync(path.join(dir, name, "App", "bin"), { recursive: true });
        fs.writeFileSync(path.join(dir, name, digest), "x");
        if (name !== "repo-w2") {
          fs.writeFileSync(path.join(dir, name, RemoteWorkspaceMarkerFile), "");
        }
      }
      // Two processes, one of them holds a lock; both are gone at the second look
      const stubs = [
        'ps() { echo ps >> "$HOME/log"; [ -f "$HOME/killed" ] || echo "111 timeout"; }',
        'fuser() { echo "fuser ${1#"$HOME"/}" >> "$HOME/log"; [ -f "$HOME/killed" ] || echo " 222"; }',
        'kill() { echo "kill $*" >> "$HOME/log"; : > "$HOME/killed.now"; }',
        'sleep() { mv "$HOME/killed.now" "$HOME/killed"; }',
      ].join("\n");
      const script = buildResetScript(["~/repo", "~/repo-w2", "~/repo-w3", "~/repo-w4"], true);
      const run = (): { status: number | null; stdout: string; stderr: string } =>
        spawnSync(bash, ["-c", `${stubs}\n${script}`], {
          encoding: "utf8",
          env: { ...process.env, HOME: dir.replace(/\\/g, "/") },
          windowsHide: true,
        });
      const result = run();
      assert.strictEqual(result.status, 0, result.stderr);
      assert.match(result.stdout, /^RESET_OK killed=2 mem_mb=/, result.stderr);
      const log = fs.readFileSync(path.join(dir, "log"), "utf8").trim().split(/\r?\n/);
      const locks = ["repo", "repo-w3"].map((name) => `fuser ${name}/.job-queue-slot.lock`);
      assert.deepStrictEqual(
        [...log].sort(),
        ["ps", "ps", ...locks, ...locks, "kill -TERM 111", "kill -TERM 222"].sort(),
        "each process is stopped once, before any folder is cleaned",
      );
      const left = (name: string): boolean[] =>
        [digest, "App/bin"].map((file) => fs.existsSync(path.join(dir, name, file)));
      assert.deepStrictEqual(left("repo"), [false, false]);
      assert.deepStrictEqual(left("repo-w2"), [true, true], "a folder without the marker file is not ours");
      assert.deepStrictEqual(left("repo-w3"), [false, false]);

      fs.mkdirSync(path.join(dir, "repo", digest)); // rm -f cannot remove it
      fs.writeFileSync(path.join(dir, "repo-w3", digest), "x");
      const failed = run();
      assert.strictEqual(failed.status, 1, "a folder that cannot be cleaned is reported");
      assert.match(failed.stderr, /cannot remove/);
      assert.deepStrictEqual(left("repo-w3"), [false, false], "and the folders after it are cleaned");
    });
  },

  async remoteFolderDeletedWhileWaiting(assert: AssertModule) {
    const bash = gitBashPath();
    if (process.platform === "win32" && bash === "bash") {
      return;
    }
    await inTempDir(async (dir) => {
      const worktree = makeWorktree(dir, "wt");
      const transport = new FakeRemoteTransport(makeRemote({ workspace: "~/repo" }));
      transport.execHandler = () => ({ code: 0, stdout: "", stderr: "" });
      transport.interactiveHandler = () => ({ code: 0, signaled: false });
      await captureStderr(async () => {
        const plan = { worktree, remoteCwdRel: "", bashCommand: "true", env: {}, collectPaths: [] };
        await new RemoteRunner(transport, path.join(dir, "state")).execute(plan, () => {});
      });
      const upload = path.join(dir, "upload.sh");
      fs.writeFileSync(upload, (transport.uploadCalls[0]?.remoteCommand ?? "").replace(/^bash -c /, "printf %s "));
      const unquoted = spawnSync(bash, [upload.replace(/\\/g, "/")], { encoding: "utf8", windowsHide: true }).stdout;
      const workspace = path.join(dir, "repo");
      const lock = path.join(workspace, ".job-queue-slot.lock");
      for (const [what, script] of [
        ["the run", transport.interactiveCalls[0] ?? ""],
        ["the upload", unquoted],
      ] as const) {
        const entered = /^cd "\$WS".*$/m.exec(script);
        assert.ok(entered !== null, what);
        const start = `${script.slice(0, entered.index + entered[0].length)}\necho "in $(basename "$PWD")"\n`;
        const enter = (flock: string): { status: number | null; stdout: string } => {
          fs.rmSync(workspace, { recursive: true, force: true });
          fs.mkdirSync(workspace);
          fs.writeFileSync(path.join(workspace, RemoteWorkspaceMarkerFile), "");
          if (flock === "") {
            fs.mkdirSync(lock); // cannot be opened, as in a folder that is gone
          }
          const { status, stdout } = spawnSync(bash, ["-c", `flock() { ${flock || ":"}; }\n${start}`], {
            encoding: "utf8",
            env: { ...process.env, HOME: dir.replace(/\\/g, "/") },
            windowsHide: true,
          });
          return { status, stdout: stdout.trim() };
        };
        assert.deepStrictEqual(enter(":"), { status: 0, stdout: "in repo" }, what);
        const again = 'rm -f "$WS/.job-queue-slot.lock"; : > "$WS/.job-queue-slot.lock"';
        assert.deepStrictEqual(enter(again), { status: 254, stdout: "" }, `${what}: deleted and made again`);
        assert.deepStrictEqual(enter(""), { status: 254, stdout: "" }, `${what}: deleted before it was opened`);
      }
    });
  },

  async remoteFolderResetAndConfig(assert: AssertModule) {
    await inTempDir(async (dir) => {
      const remote = makeRemote({ workspace: "~/repo", folders: 3 });
      fs.writeFileSync(folderTablePath(dir, remote.name), JSON.stringify(tableOf(held(1, "a", 1), held(3, "c", 1))));
      const cache3 = remoteManifestCachePath(dir, { name: remote.name, folder: 3 });
      fs.writeFileSync(cache3, "{}");
      let script = "";
      const reset = await resetFolders(remote, false, dir, undefined, (spec) => {
        const transport = new FakeRemoteTransport(spec);
        transport.execHandler = (text) => {
          assert.strictEqual(script, "", "one call: a second one would stop a job that began after the first");
          script = text;
          return { code: 0, stdout: "RESET_OK killed=2 mem_mb=5\n", stderr: "" };
        };
        return transport;
      });
      assert.strictEqual(
        script,
        buildResetScript(["~/repo", "~/repo-w2", "~/repo-w3"], false),
        "a reset reaches every folder, also one not in the table",
      );
      assert.deepStrictEqual(reset, { ok: true, killed: "2", memMb: "5" });
      assert.ok(!fs.existsSync(cache3));
    });

    const parse = (extra: object, workspace = "~/repo"): ReturnType<typeof remoteSpecsFromConfig>[number] => {
      const raw = { host: "h", workspace, cpus: 1, memoryMb: 1, ...extra };
      const remote = validateRemote("ubuntu", raw, () => assert.fail("no probe"), assert.fail);
      return remoteSpecsFromConfig({
        version: 1,
        entry: "e",
        plugins: [],
        remotes: { ubuntu: remote },
      })[0] as ReturnType<typeof remoteSpecsFromConfig>[number];
    };
    assert.strictEqual(parse({}).folders, 12);
    assert.strictEqual(parse({}).minFreeMb, 40960);
    assert.strictEqual(parse({}, "/srv/jobrunner/repo").folders, 1, "no folders beside an absolute workspace");
    assert.strictEqual(parse({ folders: 4 }, "/srv/jobrunner/repo").folders, 4);
    for (const bad of [{ folders: 0 }, { folders: 51 }, { folders: 1.5 }, { minFreeMb: -1 }, { minFreeMb: "1" }]) {
      assert.throws(() => parse(bad), /must be/, JSON.stringify(bad));
    }
  },
};

const DiskHour = 60 * 60 * 1000;
