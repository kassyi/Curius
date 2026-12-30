// Offline checks of declared scripts: which header lines and commands may go to a worker, what runs there, and what
// lies in the results folder after a run.

import { execFileSync } from "node:child_process";
import * as fs from "node:fs";
import * as os from "node:os";
import * as path from "node:path";
import { EndOfArtifactsRecord, removeReadOnlyTree } from "./artifact-collector.ts";
import {
  baseRunOpts,
  captureStderr,
  FakeRemoteTransport,
  makeFrame,
  makeRemote,
  ServerTestHost,
  type AssertModule,
} from "./checks-support.ts";
import { translateForRemote, type RemoteCommandPlan } from "./command-translator.ts";
import { RemoteWithFallbackExecutor, resolveOffloadPreference } from "./executor.ts";
import { EmptyRemoteRules } from "./rules.ts";
import { RemoteRunner, runnerOfPlan } from "./runner.ts";
import { parseScriptDeclaration } from "./script-declaration.ts";

const Header = "# job-queue: remote-ok";

interface Outcome {
  readonly plan: RemoteCommandPlan | null;
  readonly reason: string;
}

/** A worktree with `files`, of which `tracked` are in the index of git. */
function withWorktree(
  files: Record<string, string>,
  tracked: readonly string[],
  body: (worktree: string) => void,
): void {
  const worktree = fs.realpathSync.native(fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-script-")));
  try {
    execFileSync("git", ["init", "-q", worktree], { windowsHide: true });
    for (const [name, text] of Object.entries(files)) {
      fs.mkdirSync(path.dirname(path.join(worktree, name)), { recursive: true });
      fs.writeFileSync(path.join(worktree, name), text);
    }
    if (tracked.length > 0) {
      execFileSync("git", ["-C", worktree, "add", "--", ...tracked], { windowsHide: true, stdio: "ignore" });
    }
    body(worktree);
  } finally {
    removeReadOnlyTree(worktree);
  }
}

function translate(
  worktree: string,
  command: string,
  env: NodeJS.ProcessEnv = {},
  cwd = worktree,
  remoteRules = EmptyRemoteRules,
): Outcome {
  let reason = "";
  const plan = translateForRemote(command, {
    cwd,
    worktree,
    shell: "bash",
    places: {},
    cpus: 4,
    keepBuildServersWarm: true,
    env,
    remoteRules,
    scriptsOnly: true,
    onLocal: (why) => (reason = why),
  });
  return { plan, reason };
}

export const RemoteScriptChecks: Record<string, (assert: AssertModule) => void | Promise<void>> = {
  remoteScriptHeader(assert: AssertModule): void {
    const good = (text: string): unknown => {
      const parsed = parseScriptDeclaration(text);
      return parsed?.ok === true ? parsed.value : parsed;
    };
    assert.deepStrictEqual(good(`#!/bin/bash\n${Header}\n`), {});
    assert.deepStrictEqual(good("// job-queue: remote-ok out=a/b build=x/App.csproj\r\n"), {
      out: "a/b",
      build: "x/App.csproj",
    });
    assert.strictEqual(parseScriptDeclaration("echo 'job-queue: remote-ok'\n"), null);
    assert.strictEqual(parseScriptDeclaration(`${"\n".repeat(9)}${Header}`)?.ok, true, "line 10 is read");
    assert.strictEqual(parseScriptDeclaration(`${"\n".repeat(10)}${Header}`), null, "line 11 is not");
    for (const bad of [
      "# job-queue:",
      "# job-queue: out=a",
      `${Header} fast`,
      `${Header} remote-ok`,
      `${Header} out=a out=b`,
      `${Header} out=`,
      `${Header} out=../a`,
      `${Header} out=/a`,
      `${Header} build=C:/a.csproj`,
      `${Header} config=Release`,
      `${Header} build=a.csproj config=release`,
      `${Header} build=a.csproj config=Debug config=Release`,
      `${Header}\n${Header}`,
    ]) {
      assert.strictEqual(parseScriptDeclaration(bad)?.ok, false, bad);
    }
  },

  remoteScriptCommands(assert: AssertModule): void {
    const files = {
      "probe/go.sh": `${Header} build=probe/App/App.csproj out=probe/out\nNODEPS=1 echo "$CASE"\n`,
      "probe/App/App.csproj": "<Project/>",
      "probe/plain.sh": "echo\n",
      "probe/a.py": `${Header}\n`,
      "probe/a.js": `// job-queue: remote-ok\n`,
      "probe/crlf.sh": `${Header}\r\n`,
      "probe/nodeps.sh": `${Header}\nNODEPS=1 dotnet build\n`,
      "probe/tracked.sh": `${Header} out=src\n`,
      "probe/self.sh": `${Header} out=probe\n`,
      "probe/tmp.sh": `${Header} out=tmp\n`,
      "probe/release.sh": `${Header} build=probe/App/App.csproj config=Release\ndotnet run -c Release --no-build\n`,
      "probe/other.sh": `${Header} build=probe/App/App.csproj\ndotnet run -c Release --no-build\n`,
      "probe/dll.sh": `#!/usr/bin/env bash\n${Header}\ndotnet probe/App/bin/Debug/net10.0/App.dll\n`,
      "probe/env.sh": `#!/bin/bash\n${Header}\n/usr/bin/env bash -c "echo $HOME"\n`,
      "probe/getenv.py": `${Header}\nimport os\nprint(os.getenv("CASE"))\n`,
      "probe/app.sh": `${Header} build=probe/App/App.csproj out=probe/App\n`,
      "probe/new.sh": `${Header} out=probe/new\n`,
      "probe/new/a.cs": "",
      "probe/dot.sh": `${Header} out=.job-queue-slot.lock\n`,
      "probe/case.sh": `${Header} out=Probe/out\n`,
      "probe/deep.sh": `${Header} out=tmp/a/b\n`,
      "probe/notproj.sh": `${Header} build=probe/plain.sh\n`,
      "probe/missing.sh": `${Header} build=probe/No.csproj\n`,
      "probe/ignored.sh": `${Header}\n`,
      "tmp/a.sh": `${Header}\n`,
      "src/a.cs": "",
      ".gitignore": "ignored.sh\n",
    };
    withWorktree(files, ["src/a.cs", ".gitignore"], (worktree) => {
      const built = translate(worktree, "bash probe/go.sh GU6p:auto x").plan;
      assert.ok(built !== null);
      assert.strictEqual(built.resultsOut, "probe/out");
      assert.deepStrictEqual(built.collectPaths, [{ path: "probe/out", kind: "dir" }]);
      assert.match(
        built.bashCommand,
        /^dotnet build '?probe\/App\/App\.csproj'? -c Debug -v q -nologo -m:4 && '?bash'? '?probe\/go\.sh'? '?GU6p:auto'? '?x'? && if find '?probe\/out'? .* exit 1; fi$/,
      );
      const release = translate(worktree, "bash probe/release.sh").plan;
      assert.match(release?.bashCommand ?? "", /^dotnet build \S+ -c Release /);
      assert.ok(
        translate(worktree, "bash probe/env.sh", { HOME: "/h" }).plan !== null,
        "/bin/ and /usr/bin/ are no build folders",
      );
      // Set on every machine, sent by the queue, or not named by the script: no reason to stay local
      assert.ok(translate(worktree, "bash probe/go.sh", { OTHER: "1" }).plan !== null);
      const sends = {
        ...EmptyRemoteRules,
        allowedEnv: new Set(["CASE"]),
        allowedEnvLower: new Map([["case", "CASE"]]),
      };
      const forwarded = translate(worktree, "bash probe/go.sh", { CASE: "4" }, worktree, sends).plan;
      assert.strictEqual(forwarded?.env.CASE, "4");
      const below = translate(worktree, "bash go.sh x", {}, path.join(worktree, "probe")).plan;
      assert.match(
        below?.bashCommand ?? "",
        /^dotnet build '?App\/App\.csproj'? /,
        "build= is relative to the worktree",
      );
      assert.strictEqual(below?.remoteCwdRel, "probe");

      assert.match(
        translate(worktree, "python -I probe/a.py 3").plan?.bashCommand ?? "",
        /^'?python3'? '?-I'? '?probe\/a\.py/,
      );
      assert.ok(translate(worktree, "node probe/a.js > tmp/a.log 2>&1").plan?.logs?.length === 1);
      const own = translate(worktree, "CASE=3 bash probe/go.sh", { CASE: "4" }).plan;
      assert.match(own?.bashCommand ?? "", / && CASE='?3'? '?bash'? /);

      // Not declared: local without a word, as before
      for (const silent of [
        "bash probe/plain.sh",
        "bash probe/none.sh",
        "bash -c x",
        "bash",
        "node -e 1",
        "python -V",
      ]) {
        assert.deepStrictEqual(translate(worktree, silent), { plan: null, reason: "" }, silent);
      }
      // A line of several commands is no declared script
      assert.strictEqual(translate(worktree, "bash probe/go.sh && bash probe/go.sh").plan, null);
      assert.strictEqual(translate(worktree, "bash probe/go.sh | tail -3").plan, null);

      // The translator refuses these before the script is read, so there may be no reason to show
      for (const early of ["/p/x", "--out=C:/x", "../x"]) {
        assert.strictEqual(translate(worktree, `bash probe/go.sh ${early}`).plan, null, early);
      }

      const mixed = translateForRemote("node probe/a.js && bash probe/plain.sh", {
        cwd: worktree,
        worktree,
        shell: "bash",
        places: {},
        cpus: 4,
        keepBuildServersWarm: true,
        env: {},
      });
      assert.strictEqual(mixed, null, "bash runs only as the one declared script of a command");

      const local: [string, RegExp, NodeJS.ProcessEnv?][] = [
        ["python probe/a.py", /only with -I/],
        [`bash ${worktree.replace(/\\/g, "/")}/probe/go.sh`, /relative to the worktree/],
        ["bash tmp/a.sh", /does not get this file/],
        ["bash probe/ignored.sh", /git ignores this file/],
        ["bash probe/crlf.sh", /CRLF/],
        ["bash probe/nodeps.sh", /earlier build output/],
        ["node probe/a.js --no-build", /earlier build output/],
        ["NODEPS=1 node probe/a.js", /earlier build output/],
        ["bash probe/go.sh a,/p/x", /outside the worktree/],
        ["bash probe/go.sh '(/p/x)'", /outside the worktree/],
        ["bash probe/go.sh -o/p/x", /outside the worktree/],
        ["bash probe/go.sh case:../x", /outside the worktree/],
        ["bash probe/go.sh x/../y", /outside the worktree/],
        ["bash probe/go.sh ~/x", /outside the worktree/],
        ["bash probe/go.sh 'a\\b'", /outside the worktree/],
        ["bash probe/missing.sh", /not a project/],
        ["bash probe/tracked.sh", /git tracks/],
        ["bash probe/self.sh", /folder of its own/],
        ["bash probe/tmp.sh", /folder of its own/],
        ["bash probe/go.sh", /names CASE/, { CASE: "4" }],
        ["python -I probe/getenv.py", /names CASE/, { CASE: "4" }],
        ["bash probe/other.sh", /names Release/],
        ["bash probe/dll.sh", /earlier build output/],
        ["bash probe/app.sh", /folder of its own/],
        ["bash probe/new.sh", /holds probe\/new\/a\.cs/],
        ["bash probe/dot.sh", /folder of its own/],
        ["bash probe/deep.sh", /folder of its own/],
        ["bash probe/case.sh", /another case/],
        ["bash probe/notproj.sh", /not a project/],
        ...(fs.existsSync(path.join(worktree, "PROBE"))
          ? [["bash Probe/go.sh", /another case/] as [string, RegExp]]
          : []),
      ];
      for (const [command, why, env] of local) {
        const outcome = translate(worktree, command, env);
        assert.strictEqual(outcome.plan, null, command);
        assert.match(outcome.reason, why, command);
      }
    });
  },

  remoteScriptPreference(assert: AssertModule): void {
    const files = { "a.sh": `${Header}\n`, "b.sh": `${Header} what\n`, "c.sh": "echo\n" };
    withWorktree(files, [], (worktree) => {
      const decide = (command: string, remote?: boolean): ReturnType<typeof resolveOffloadPreference> =>
        resolveOffloadPreference({
          options: baseRunOpts(command, { remotes: [makeRemote()], ...(remote === true ? { remote } : {}) }),
          inGpuLock: false,
          classifiedOffloadable: false,
          classifiedLocalReason: undefined,
          memoryMb: 0,
          cwd: worktree,
          worktree,
          shell: "bash",
          places: {},
          remoteRules: EmptyRemoteRules,
          env: {},
        });
      const sent = { ok: true, syncWorktree: worktree, declaredScript: true };
      assert.deepStrictEqual(decide("bash a.sh"), { ...sent, offload: "auto" });
      assert.deepStrictEqual(decide("bash a.sh", true), { ...sent, offload: "force" });
      const refused = decide("bash b.sh");
      assert.ok(
        refused.ok && refused.offload === "never" && /^running locally: b\.sh: .*"what"/.test(refused.reason ?? ""),
      );
      assert.deepStrictEqual(decide("bash c.sh"), { ok: true, offload: "never" });
      assert.strictEqual(decide("bash b.sh", true).ok, false);
      for (const form of ["bash a.sh; echo done", "bash a.sh /p/x"]) {
        const plain = decide(form);
        assert.ok(plain.ok && /only as one plain command/.test(plain.reason ?? ""), form);
      }
    });
  },

  async remoteScriptResults(assert: AssertModule): Promise<void> {
    const end = makeFrame(EndOfArtifactsRecord, "");
    const good = makeFrame("probe/out/r.json", "new");
    const cases: { name: string; payload: Buffer | null; exit?: number; code: number; text: string }[] = [
      { name: "copied", payload: Buffer.concat([good, end]), code: 0, text: "new" },
      { name: "a failed script", payload: Buffer.concat([good, end]), exit: 3, code: 3, text: "new" },
      { name: "cut off", payload: good, code: 1, text: "new" },
      { name: "a failed script, cut off", payload: good, exit: 3, code: 3, text: "new" },
      { name: "lost connection", payload: Buffer.concat([good, end]), exit: 255, code: 255, text: "new" },
      { name: "nothing written", payload: end, code: 1, text: "old" },
      { name: "no transfer", payload: null, code: 1, text: "old" },
      {
        name: "a file that may not come back",
        payload: Buffer.concat([good, makeFrame("probe/out/x.cs", "x"), end]),
        code: 1,
        text: "new",
      },
    ];
    for (const { name, payload, exit, code, text } of cases) {
      const top = fs.realpathSync.native(fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-out-")));
      try {
        const worktree = path.join(top, "wt");
        const local = path.join(worktree, "probe", "out", "r.json");
        fs.mkdirSync(path.dirname(local), { recursive: true });
        fs.writeFileSync(local, "old");
        const transport = new FakeRemoteTransport(makeRemote());
        transport.interactiveHandler = (script, callbacks) => {
          callbacks.onStdout(Buffer.from(`${/__JQ_START_[0-9a-f]+__/.exec(script)?.[0]}\n`));
          return { code: exit ?? 0, signaled: false };
        };
        transport.binaryHandler = () => payload;
        const plan: RemoteCommandPlan = {
          worktree,
          remoteCwdRel: "",
          bashCommand: "bash probe/go.sh",
          env: {},
          collectPaths: [{ path: "probe/out", kind: "dir" }],
          resultsOut: "probe/out",
        };
        let result = -1;
        const said = await captureStderr(async () => {
          const runner = new RemoteRunner(transport, path.join(top, "state"));
          result = (await runner.execute(plan, () => {}, { "probe/go.sh": "a".repeat(64) }, undefined, 18739)).code;
        });
        assert.strictEqual(result, code, name);
        assert.strictEqual(fs.readFileSync(local, "utf8"), text, name);
        assert.ok(!fs.existsSync(path.join(worktree, "probe", "out", "x.cs")), name);
        assert.strictEqual(
          said.includes("do not use them"),
          code === 1 || /cut off|lost/.test(name),
          `${name}: ${said}`,
        );
        const script = transport.interactiveCalls[0] ?? "";
        const emptied = script.search(/^rm -rf -- '?probe\/out'?$/m);
        assert.ok(emptied >= 0 && emptied < script.indexOf("bash probe/go.sh"), `${name}: emptied before the run`);
      } finally {
        removeReadOnlyTree(top);
      }
    }
  },

  async remoteScriptOldResultsAreNotSent(assert: AssertModule): Promise<void> {
    const top = fs.realpathSync.native(fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-sent-")));
    try {
      const worktree = path.join(top, "wt");
      execFileSync("git", ["init", "-q", worktree], { windowsHide: true });
      fs.mkdirSync(path.join(worktree, "probe", "out"), { recursive: true });
      fs.writeFileSync(path.join(worktree, "probe", "go.sh"), Header);
      fs.writeFileSync(path.join(worktree, "probe", "out", "old.json"), "old");
      const sent = async (resultsOut?: string): Promise<string[]> => {
        const transport = new FakeRemoteTransport(makeRemote());
        const plan: RemoteCommandPlan = {
          worktree,
          remoteCwdRel: "",
          bashCommand: "bash probe/go.sh",
          env: {},
          collectPaths: [],
          ...(resultsOut !== undefined ? { resultsOut } : {}),
        };
        const runner = runnerOfPlan(
          transport,
          plan,
          path.join(top, `state-${resultsOut ?? "none"}`.replace("/", "-")),
          EmptyRemoteRules,
        );
        await captureStderr(async () => {
          await runner.execute(plan, () => {}, undefined, undefined, 18739);
        });
        return transport.uploadCalls.flatMap((call) => call.files);
      };
      assert.ok((await sent()).includes("probe/out/old.json"), "the check can see a sent file");
      const files = await sent("probe/out");
      assert.ok(files.includes("probe/go.sh") && !files.includes("probe/out/old.json"), files.join(", "));
    } finally {
      removeReadOnlyTree(top);
    }
  },

  async remoteScriptEditedWhileItWaits(assert: AssertModule): Promise<void> {
    const worktree = fs.realpathSync.native(fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-edit-")));
    try {
      execFileSync("git", ["init", "-q", worktree], { windowsHide: true });
      const script = path.join(worktree, "a.js");
      const run = async (text: string): Promise<{ remote: boolean; local: boolean | undefined }> => {
        fs.writeFileSync(script, text);
        let remote = false;
        const host = new ServerTestHost(() => 0);
        host.runRemoteCommand = () => {
          remote = true;
          return Promise.resolve({ code: 0, signaled: false });
        };
        let local: boolean | undefined;
        await captureStderr(async () => {
          const request = {
            jobId: 7,
            cpus: 4,
            weight: 1,
            waitedSec: 0,
            cwd: worktree,
            worktree,
            shell: "bash" as const,
            places: {},
            options: baseRunOpts("node a.js", { remotes: [makeRemote()], shell: "bash" }),
            remoteName: "ubuntu",
            declaredScript: true,
          };
          const result = await new RemoteWithFallbackExecutor(host, () => {}).execute(request, () => {});
          local = result.fallbackToLocal;
        });
        return { remote, local };
      };
      assert.deepStrictEqual(await run("// job-queue: remote-ok\n"), { remote: true, local: undefined });
      assert.deepStrictEqual(await run("// the line is gone\n"), { remote: false, local: true });
    } finally {
      removeReadOnlyTree(worktree);
    }
  },
};
