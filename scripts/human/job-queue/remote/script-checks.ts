// Offline checks of declared scripts: which header lines and commands may go to a worker, what runs there, and what
// lies in the results folder after a run.

import { execFileSync, spawn, spawnSync } from "node:child_process";
import * as crypto from "node:crypto";
import * as fs from "node:fs";
import * as os from "node:os";
import * as path from "node:path";
import { QueuedRun } from "../client-queued-run.ts";
import type { ShellName } from "../constants.ts";
import { PluginApiVersion, type QueuePlugin } from "../plugin-api.ts";
import { PluginHost } from "../plugin-host.ts";
import { until } from "../self-test-client.ts";
import { gitBashPath } from "../shell.ts";
import { EndOfArtifactsRecord, removeReadOnlyTree, type PullArtifactsResult } from "./artifact-collector.ts";
import {
  baseRunOpts,
  captureStderr,
  FakeRemoteTransport,
  makeFrame,
  makeRemote,
  ServerTestHost,
  withRemoteWorkspaceServer,
  type AssertModule,
} from "./checks-support.ts";
import { cleanRunKey, enterCleanRun, leaveCleanRun, rememberBuildOutput } from "./clean-run.ts";
import { translateForRemote, type RemoteCommandPlan } from "./command-translator.ts";
import { RemoteWithFallbackExecutor, resolveOffloadPreference } from "./executor.ts";
import { EmptyRemoteRules } from "./rules.ts";
import { buildExecScript, copyResults, RemoteRunner } from "./runner.ts";
import { parseScriptDeclaration } from "./script-declaration.ts";
import { RemoteManifestSha256File, RemoteMetadataFiles, RemoteRunFolder } from "./spec.ts";
import { buildRemoteFindPruneExpr, formatSha256Manifest } from "./syncer.ts";
import { SshTransport } from "./transport.ts";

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

/** A link to a file; Windows lets only some users make one, and then a folder link does. */
function makeLink(link: string, target: string): void {
  try {
    fs.symlinkSync(target, link);
  } catch {
    fs.symlinkSync(path.dirname(target), link, "junction");
  }
}

function translate(
  worktree: string,
  command: string,
  env: NodeJS.ProcessEnv = {},
  cwd = worktree,
  remoteRules = EmptyRemoteRules,
  shell: ShellName = "bash",
): Outcome {
  let reason = "";
  const plan = translateForRemote(command, {
    cwd,
    worktree,
    shell,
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
    assert.deepStrictEqual(good(`${Header} build=none`), { build: null });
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
      `${Header} build=none config=Debug`,
      `${Header} build=none build=a.csproj`,
      `${Header} build=a.csproj build=none`,
    ]) {
      assert.strictEqual(parseScriptDeclaration(bad)?.ok, false, bad);
    }
  },

  remoteScriptCommands(assert: AssertModule): void {
    const files = {
      "probe/go.sh": `${Header} build=probe/App/App.csproj out=probe/out\nNODEPS=1 echo "$CASE"\n`,
      "probe/App/App.csproj": "<Project/>",
      "probe/plain.sh": "echo\n",
      "probe/a.py": `${Header} build=none\n`,
      "probe/a.js": `// job-queue: remote-ok build=none\n`,
      "probe/crlf.sh": `${Header} build=none\r\n`,
      "probe/nodeps.sh": `${Header} build=none\nNODEPS=1 dotnet build\n`,
      "probe/tracked.sh": `${Header} build=none out=src\n`,
      "probe/self.sh": `${Header} build=none out=probe\n`,
      "probe/tmp.sh": `${Header} build=none out=tmp\n`,
      "probe/release.sh": `${Header} build=probe/App/App.csproj config=Release\ndotnet run -c Release --no-build\n`,
      "probe/other.sh": `${Header} build=probe/App/App.csproj\ndotnet run -c Release --no-build\n`,
      "probe/dll.sh": `#!/usr/bin/env bash\n${Header} build=none\ndotnet probe/App/bin/Debug/net10.0/App.dll\n`,
      "probe/env.sh": `#!/bin/bash\n${Header} build=none\n/usr/bin/env bash -c "echo $HOME"\n`,
      "probe/getenv.py": `${Header} build=none\nimport os\nprint(os.getenv("CASE"))\n`,
      "probe/app.sh": `${Header} build=probe/App/App.csproj out=probe/App\n`,
      "probe/new.sh": `${Header} build=none out=probe/new\n`,
      "probe/new/a.cs": "",
      "probe/dot.sh": `${Header} build=none out=.job-queue-slot.lock\n`,
      "probe/case.sh": `${Header} build=none out=Probe/out\n`,
      "probe/deep.sh": `${Header} build=none out=tmp/a/b\n`,
      "probe/notproj.sh": `${Header} build=probe/plain.sh\n`,
      "probe/missing.sh": `${Header} build=probe/No.csproj\n`,
      "probe/ignored.sh": `${Header} build=none\n`,
      "probe/unsaid.sh": `${Header}\ncat probe/App/b*/Debug/app.txt\n`,
      "tmp/a.sh": `${Header} build=none\n`,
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
        /^dotnet build '?probe\/App\/App\.csproj'? -c Debug -v q -nologo -m:4 && \( cd \. && find \. .* > \.\.\/built \) && '?bash'? '?probe\/go\.sh'? '?GU6p:auto'? '?x'? && if find '?probe\/out'? .* exit 1; fi$/,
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

      assert.strictEqual(translate(worktree, "IN=/p/x bash probe/go.sh").plan, null);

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
        // Git Bash rewrites these for a Windows program
        ...["_/b", "a=_/b", "a=-b/", "_-a/b", "a/:.", "a/b:.x", ".:.a/"].map(
          (word) => [`bash probe/go.sh ${word}`, /outside the worktree/] as [string, RegExp],
        ),
        ["bash probe/missing.sh", /not a project/],
        ["bash probe/tracked.sh", /git tracks/],
        ["bash probe/self.sh", /folder of its own/],
        ["bash probe/tmp.sh", /folder of its own/],
        ["bash probe/go.sh", /names CASE/, { CASE: "4" }],
        ["python -I probe/getenv.py", /names CASE/, { CASE: "4" }],
        ["bash probe/other.sh", /names Release/],
        ["bash probe/dll.sh", /earlier build output/],
        ["bash probe/unsaid.sh", /say build=/],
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

  remoteScriptOfAnotherWorktree(assert: AssertModule): void {
    const files = { "probe/go.sh": `${Header} build=none out=probe/out\n`, ".gitignore": "mine/\n", "mine/a.txt": "" };
    withWorktree(files, [], (worktree) => {
      // A worktree inside the first one, as `git worktree add tmp/worktree/B` makes it
      const inner = path.join(worktree, "tmp", "worktree", "B");
      fs.mkdirSync(path.join(inner, "probe"), { recursive: true });
      execFileSync("git", ["init", "-q", inner], { windowsHide: true });
      fs.writeFileSync(path.join(inner, "probe", "go.sh"), files["probe/go.sh"]);
      fs.mkdirSync(path.join(worktree, "probe", "out"));
      fs.writeFileSync(path.join(worktree, "probe", "out", "a.txt"), "an earlier result");
      fs.mkdirSync(path.join(worktree, "empty"));
      assert.ok(translate(inner, "bash probe/go.sh", {}, inner).plan !== null);
      assert.ok(translate(worktree, "bash ./go.sh", {}, path.join(worktree, "probe")).plan !== null);
      for (const [command, cwd] of [
        ["bash tmp/worktree/B/probe/go.sh", worktree],
        ["bash ../../../probe/go.sh", inner],
        ["bash ../probe/go.sh", path.join(worktree, "tmp")],
        ["bash ../probe/go.sh", path.join(worktree, "mine")],
        ["bash ../probe/go.sh", path.join(worktree, "empty")],
        ["bash ../go.sh", path.join(worktree, "probe", "out")],
        ...(fs.existsSync(path.join(worktree, "Probe")) ? [["bash go.sh", path.join(worktree, "Probe")] as const] : []),
      ] as const) {
        const outcome = translate(worktree, command, {}, cwd);
        assert.strictEqual(outcome.plan, null, `${command} in ${cwd}`);
        assert.match(
          outcome.reason,
          /own worktree|which the worker empties|another case on the disk/,
          `${command} in ${cwd}`,
        );
      }
    });
  },

  remoteScriptBuildOutput(assert: AssertModule): void {
    const project = "probe/App/App.csproj";
    const bodies = [
      "dotnet run --no-build",
      'fs.readFileSync(path.join("probe", "App", "bin", "Debug", "app.txt"))',
      'open(os.path.join("probe", "App", "obj"))',
      'Path("probe") / "App" / "bin" / "Debug"',
      "D=probe/App/bin; cat $D/Debug/app.txt",
      "cd probe/App/bin; cat Debug/app.txt",
      'cat "probe/App/bin"/Debug/app.txt',
      "cat probe/App/{bin,obj}/x",
      'cat "$APP"/bin/x',
      "dotnet test probe/App -p:NoBuild=true",
      "dotnet msbuild probe/App -t:VSTest",
      "dotnet $(dotnet msbuild probe/App -getProperty:TargetPath)",
      "dotnet $(dotnet msbuild probe/App /getproperty:OutputPath)",
    ];
    withWorktree({ [project]: "<Project/>" }, [], (worktree) => {
      const reasonOf = (build: string, body: string): string => {
        fs.writeFileSync(path.join(worktree, "a.sh"), `${Header}${build}\n${body}\n`);
        const { plan, reason } = translate(worktree, "bash a.sh");
        assert.strictEqual(plan === null, reason !== "", body);
        return reason;
      };
      for (const body of bodies) {
        assert.match(reasonOf(" build=none", body), /says build=none/, body);
        assert.strictEqual(reasonOf(` build=${project}`, body), "", body);
      }
      // What no list of signs finds: the line has to say it
      for (const body of [...bodies, "find probe -name app.txt | xargs cat", "cat probe/App/b*/Debug/app.txt"]) {
        assert.match(reasonOf("", body), /say build=/, body);
      }
      for (const body of ["/bin/ls", "/usr/bin/env bash -c true", "/usr/local/bin/x", "cabin=1; echo robin", "true"]) {
        assert.strictEqual(reasonOf(" build=none", body), "", body);
      }
    });
  },

  remoteScriptArguments(assert: AssertModule): void {
    const files = {
      "probe/go.sh": `${Header} build=none out=probe/out\n`,
      "data/x.json": "",
      "mixed/a.txt": "",
      "mixed/a.secret": "",
      "logs/a.log": "",
      "tmp/in.txt": "",
      "probe/mine.txt": "",
      ".gitignore": "*.secret\n/probe/mine.txt\n",
    };
    withWorktree(files, ["logs/a.log"], (worktree) => {
      const cwd = path.join(worktree, "probe");
      fs.mkdirSync(path.join(worktree, "empty"));
      makeLink(path.join(worktree, "mixed", "link.txt"), path.join(worktree, "data", "x.json"));
      const run = (command: string, from = worktree): Outcome => translate(worktree, command, {}, from);
      for (const word of [
        "s/x/y/",
        "./data/x.json",
        "data/",
        "--opt=./x",
        "GU6p:auto",
        "probe/out/a.log",
        "mixed/a.txt",
        "new.secret",
        "a.b",
        "logs.json",
        "x.tmp",
        "x/tmp",
        "1..5",
        "a.",
        "a_b/c",
        "a-b/c-d",
        "x/y:auto",
      ]) {
        const plan = run(`bash probe/go.sh ${word}`).plan;
        assert.ok(plan !== null, word);
        assert.ok(plan.bashCommand.includes(` probe/go.sh ${word} `), `${plan.bashCommand}: as it is written`);
      }
      for (const word of [
        "tmp/in.txt",
        "tmp",
        "tmp/new",
        "--in=tmp/in.txt",
        "-itmp/in.txt",
        "-itmp",
        "--in=@tmp/in.txt",
        "x@tmp/in.txt",
        "'{tmp/in.txt}'",
        "empty",
        "mixed/link.txt",
        "data/x.json,tmp/in.txt",
        "a.log",
        "mixed/a.secret",
        "mixed",
        "logs",
        ".",
        "probe/App/bin/x",
        "node_modules",
        // Where case makes no difference, these are files here and none on the worker; elsewhere they are on neither
        ...(fs.existsSync(path.join(worktree, "DATA")) ? ["Data/x.json", "DATA"] : []),
      ]) {
        const command = `bash probe/go.sh ${word}`;
        assert.strictEqual(run(command).plan, null, command);
        assert.match(run(command).reason, /does not get as it is here|says build=none|outside the worktree/, command);
      }
      assert.match(run(`bash probe/go.sh ${"a+".repeat(40)}`).reason, /does not get/, "too long to look through");
      assert.match(run("IN=mixed bash probe/go.sh").reason, /does not get as it is here/, "a value counts");
      assert.match(run("bash go.sh mine.txt", cwd).reason, /does not get/, "seen from the folder it starts in");
      assert.ok(run("bash probe/go.sh mine.txt").plan !== null, "another file of that name");
      assert.strictEqual(run("bash probe/go.sh nul").plan, null, "a device on Windows, a file on Linux");
      const renamed = run("bash 'probe\\go.sh' x").plan?.bashCommand ?? "";
      // Only Windows takes a backslash for a separator; elsewhere no file has this name
      assert.strictEqual(renamed.includes(" probe/go.sh x "), process.platform === "win32", renamed);
      assert.match(run("export IN=mixed; bash probe/go.sh").reason, /does not get/, "a value set before it");
      const earlier = path.join(worktree, "probe", "out", "base", "old.txt");
      assert.ok(run("bash probe/go.sh probe/out/base/old.txt").plan !== null, "a result to be written");
      fs.mkdirSync(path.dirname(earlier), { recursive: true });
      fs.writeFileSync(earlier, "42");
      for (const word of ["probe/out/base/old.txt", "probe/out/base", "--in=probe/out/base/old.txt"]) {
        assert.match(run(`bash probe/go.sh ${word}`).reason, /does not get as it is here/, word);
      }
      for (const word of ["probe/out", "probe/out/", "probe/out/new.txt"]) {
        assert.ok(run(`bash probe/go.sh ${word}`).plan !== null, word);
      }
      // The script would find the old result here and not on the worker; out= in another case is another folder there
      fs.rmSync(path.join(worktree, "probe", "mine.txt"));
      for (const word of ["probe", "--in=probe", "probe/OUT/new.txt", "probe/OUT"]) {
        assert.match(run(`bash probe/go.sh ${word}`).reason, /does not get as it is here/, word);
      }
      fs.rmSync(path.join(worktree, "probe", "out", "base"), { recursive: true });
      assert.ok(run("bash probe/go.sh probe").plan !== null, "an empty out= is the same on both sides");
      fs.rmdirSync(path.join(worktree, "probe", "out"));
      for (const word of ["probe", ".", "--in=probe"]) {
        assert.match(
          run(`bash probe/go.sh ${word}`).reason,
          /does not get as it is here/,
          "only the worker makes out=",
        );
      }
      assert.ok(run("bash probe/go.sh probe/out probe/out/new.txt").plan !== null, "the results themselves");
      const rules = { ...EmptyRemoteRules, syncExcludePrefixes: ["data/"] };
      const outcome = translate(worktree, "bash probe/go.sh data/x.json", {}, worktree, rules);
      assert.match(outcome.reason, /does not get/, "a folder that a plugin excludes");
    });
  },

  remoteScriptWordsOfOtherShells(assert: AssertModule): void {
    const files = { "p/go.sh": `${Header} build=none\n`, "p/a.py": `${Header} build=none\n`, "d/x1.txt": "" };
    withWorktree(files, [], (worktree) => {
      const reasonOf = (shell: ShellName, command: string): string => {
        const { plan, reason } = translate(worktree, command, {}, worktree, EmptyRemoteRules, shell);
        assert.ok(plan === null || reason === "", command);
        return plan === null ? reason || "no plan" : "";
      };
      const bare = ["GU6p:auto", "d/x1.txt", "--opt=./d/x1.txt", "--opt=1.5", "-n", "a=b", "1.50", '"a b"', '"-a.b"'];
      for (const shell of ["pwsh", "powershell", "cmd", "bash"] as const) {
        for (const word of bare) {
          assert.strictEqual(reasonOf(shell, `bash p/go.sh ${word}`), "", `${shell}: ${word}`);
        }
      }
      for (const shell of ["pwsh", "powershell"] as const) {
        assert.strictEqual(reasonOf(shell, "bash p/go.sh 'a b'"), "");
        for (const set of ["$env:IN='1.50';", "$env:IN = '1.50';", '$env:IN  =  "a b" ;']) {
          assert.strictEqual(reasonOf(shell, `${set} python -I p/a.py x`), "", `${shell}: ${set}`);
        }
        // Only Windows takes a backslash for a separator; elsewhere no file has this name
        const isWindows = process.platform === "win32";
        assert.strictEqual(reasonOf(shell, "python -I p\\a.py x"), isWindows ? "" : "no plan");
        // Git's bash.exe expands the first ones itself, PowerShell changes the others
        for (const word of ["'d/x?.txt'", "'d/x[12].txt'", "'d/*'", "'a''b'", "-a.b", "-n=1.5", "-x:", "a\u3000b"]) {
          assert.notStrictEqual(reasonOf(shell, `bash p/go.sh ${word}`), "", `${shell}: ${word}`);
        }
        for (const word of [
          "\u201ca b\u201d",
          "\u2018ab\u2019",
          "\u2013x",
          "a,b",
          "@x",
          "~",
          "''",
          "{a}",
          "#a",
          "%a",
        ]) {
          assert.notStrictEqual(reasonOf(shell, `bash p/go.sh ${word}`), "", `${shell}: ${word}`);
        }
        for (const value of ["0x10", "1.50", "abc", "''", "1,2", "'a*'", " 0x10", "  ''"]) {
          assert.notStrictEqual(reasonOf(shell, `$env:IN=${value}; bash p/go.sh`), "", `${shell}: ${value}`);
        }
      }
      for (const word of ['"d/x?.txt"', "d/*", "'a", "x;", "a,b", "a^b", "%V%", "!a", "~", "x\u3000", "'ab'"]) {
        assert.notStrictEqual(reasonOf("cmd", `bash p/go.sh ${word}`), "", `cmd: ${word}`);
      }
      assert.match(reasonOf("bash", "bash p/go.sh a\u00a0"), /not a plain one/);
      assert.match(reasonOf("pwsh", "bash p/go.sh -a.b"), /call it from bash/);
    });
  },

  remoteScriptWholeWorktree(assert: AssertModule): void {
    withWorktree({ "a.sh": `${Header} build=none\n`, "b/c.txt": "" }, [], (worktree) => {
      assert.ok(translate(worktree, "bash a.sh .").plan !== null, "all of it is sent; .git is no file of it");
    });
  },

  remoteScriptEnvironment(assert: AssertModule): void {
    const reasonOf = (file: string, body: string, env: NodeJS.ProcessEnv, prefix = "", platform = "win32"): string => {
      let reason = "";
      withWorktree(
        { [file]: `${file.endsWith("js") ? "//" : "#"} job-queue: remote-ok build=none\n${body}\n` },
        [],
        (wt) => {
          const program = file.endsWith("js") ? "node" : file.endsWith("py") ? "python -I" : "bash";
          const plan = translateForRemote(`${prefix}${program} ${file}`, {
            cwd: wt,
            worktree: wt,
            shell: "bash",
            places: {},
            cpus: 4,
            keepBuildServersWarm: true,
            env,
            platform: platform as NodeJS.Platform,
            remoteRules: {
              ...EmptyRemoteRules,
              allowedEnv: new Set(["SENT"]),
              allowedEnvLower: new Map([["sent", "SENT"]]),
            },
            scriptsOnly: true,
            onLocal: (why) => (reason = why),
          });
          assert.strictEqual(plan === null, reason !== "", body);
        },
      );
      return reason;
    };
    const set = { Probe_Case: "4", Sent: "1" };
    assert.match(reasonOf("a.js", "process.env.PROBE_CASE", set), /names PROBE_CASE/);
    assert.match(reasonOf("a.js", 'process.env["probe_case"]', set), /names probe_case/);
    assert.strictEqual(reasonOf("a.js", "public int F; // process.env.X1", { PUBLIC: "p" }), "", "a word of C#");
    assert.match(reasonOf("a.sh", "echo $PUBLIC", { PUBLIC: "p" }), /names PUBLIC/);
    assert.match(reasonOf("a.sh", 'echo "${EMPTY-unset}"', { EMPTY: "" }), /names EMPTY/, "empty is not unset");
    assert.strictEqual(reasonOf("a.js", "process.env.PROBE_CASE", set, "", "linux"), "", "another variable on Linux");
    assert.match(reasonOf("a.js", "process.env.X1", {}, "x1=2 "), /names X1, which is sent in another case/);
    assert.strictEqual(reasonOf("a.js", "process.env.x1", {}, "x1=2 "), "");
    assert.strictEqual(reasonOf("a.js", "process.env.SENT", set), "", "sent under its own name");
    assert.match(reasonOf("a.js", "process.env.Sent", set), /names Sent, which is sent in another case/);
    assert.strictEqual(reasonOf("a.sh", 'case "$CASE" in *) ;; esac', {}, "CASE=2 "), "", "case is no variable");
    assert.match(reasonOf("a.js", "process.env.LANG", { LANG: "ja_JP.UTF-8" }), /names LANG/);
    for (const [file, body] of [
      ["a.js", "Object.keys(process.env)"],
      ["a.js", "const { A, ...others } = process.env;"],
      ["a.js", "process.env[name]"],
      ["a.js", "process.env.hasOwnProperty(name)"],
      ["a.js", 'import { env } from "node:process";'],
      ["a.js", 'process["env"][name]'],
      ["a.py", "for name in os.environ: pass"],
      ["a.py", "os.environ[name]"],
      ["a.py", "from os import environ as e"],
      ["a.py", "os.getenv(name)"],
      ["a.sh", "env | sort"],
      ["a.sh", "x=$(env)"],
      ["a.sh", "env -0 | sort -z"],
      ["a.sh", "env --null > a.txt"],
      ["a.sh", "env -u HOME"],
      ["a.sh", "env A=1 B='x y'"],
      ["a.sh", "env 2>/dev/null"],
      ["a.sh", "command env"],
      ["a.sh", "\\env"],
      ["a.sh", "/bin/env"],
      ["a.sh", "A=1 env"],
      ["a.sh", 'A="x y" B=2 env | sort'],
      ["a.sh", "if env; then :; fi"],
      ["a.sh", "f() { env; }"],
      ["a.sh", "case x in x) env;; esac"],
      ["a.sh", "command set"],
      ["a.sh", "export | sort"],
      ["a.sh", "declare > a.txt"],
      ...[
        ...["'env'", '"env"', "env --", "env -- | sort", "env -S env", "env env", "env A=1 env", "env -u A env"],
        ...["env bash -c env", "bash -c env", "sh -c 'env'", "eval env", "eval 'env -0'", "time -p env", "nice env"],
        ...["coproc env; cat", "timeout 5 env", "xargs env </dev/null", "xargs -0 env </dev/null", "command -p env"],
        ...["env\\\n", "env \\\n -0", "env #x", "A+=1 env", "2>/dev/null env", "</dev/null env", "cmd=env; $cmd"],
        ...["$(echo env)", "eval set", 'bash -c "set"', "time -p export", "2>/dev/null declare", "/usr/bin/env"],
        // An operand that a value takes away, or that is none
        ...["env A=$(echo 1)", "env A=a\\ b", "env $empty", 'env "$@"', "env ${none}", "env $(true)", 'env "$tool" x'],
        ...[
          "set $empty",
          'set "$@"',
          "set 12>a",
          "export $empty",
          "export -n",
          "export --",
          "declare +x",
          "declare --",
        ],
        // Another command gets the word
        ...["trap env EXIT", "trap set EXIT", "trap ' ' env EXIT", "declare e=env f; $e", 'a=(env x); "${a[0]}"'],
        // A comment goes on in no other line, and a line that looks like one may end a string
        ...[
          "# a \\\nenv",
          "true # a\\\nenv",
          "en\\\nv",
          "echo '# \\'\nenv",
          "echo '\n#'; env",
          "echo a\\\n#b; env",
          "env \\\n# x\ntrue",
        ],
        "awk 'BEGIN { for (k in ENVIRON) print k }'",
        "perl -e 'print %ENV'",
      ].map((body) => ["a.sh", body] as const),
      ["a.sh", "printenv"],
      ["a.sh", "export -p"],
      ["a.sh", "declare -x > a.txt"],
      ["a.sh", 'echo "${!name}"'],
      ["a.sh", "tr '\\0' '\\n' < /proc/self/environ"],
    ] as const) {
      assert.match(reasonOf(file, body, {}), /without naming them/, body);
    }
    for (const [file, body] of [
      ["a.js", "const { A, B: b = '1' } = process.env; process.env.C ?? process.env['D'];"],
      ["a.js", 'if ("A" in process.env) {}'],
      ["a.py", 'os.environ.get("A", "1") + os.environ["B"] + os.getenv("C")'],
      ["a.sh", 'env A=1 true; printenv A; set -euo pipefail; for i in "${!list[@]}"; do :; done; declare -x B=1'],
      ["a.sh", "env -u A B=1 true; A=1 env -i true\n # reads no env\nexport A=1; set -- a b; environment=1"],
      ["a.sh", "if true; then set -e; fi; env -- true; env A=1 \\\n true; env A='x y' ./run"],
      [
        "a.sh",
        "# set a name\n(set -e; true); bash -c 'set -e'; x=$(env A=$y true); set -- $x; export A=\"$x\" B; ! env A=1 x",
      ],
      ["a.sh", "cat .env conf/env env.txt data-set; env=1; echo $env --env=2 ${set}; declare -a list; set +e"],
    ] as const) {
      assert.strictEqual(reasonOf(file, body, {}), "", body);
    }
  },

  remoteScriptPreference(assert: AssertModule): void {
    const files = { "a.sh": `${Header} build=none\n`, "b.sh": `${Header} build=none what\n`, "c.sh": "echo\n" };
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
      { name: "no folder", payload: Buffer.concat([good, end]), code: 1, text: "" },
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
        const out = path.dirname(local);
        fs.mkdirSync(out, { recursive: true });
        fs.writeFileSync(local, "old");
        const transport = new FakeRemoteTransport(makeRemote());
        transport.binaryFailure = "ssh: no route";
        transport.interactiveHandler = (script, callbacks) => {
          callbacks.onStdout(Buffer.from(`${/__JQ_START_[0-9a-f]+__/.exec(script)?.[0]}\n`));
          return { code: exit ?? 0, signaled: false };
        };
        transport.binaryHandler = () => {
          if (name === "no folder") {
            // Something replaced it by a file while the script ran
            fs.rmSync(out, { recursive: true });
            fs.writeFileSync(out, "");
          }
          return payload;
        };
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
        assert.strictEqual(name === "no folder" ? "" : fs.readFileSync(local, "utf8"), text, name);
        assert.strictEqual(said.includes("cannot fetch the results: ssh: no route"), payload === null, said);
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

  async remoteFetchWithoutSsh(assert: AssertModule): Promise<void> {
    const PATH = process.env.PATH;
    const reasons: string[] = [];
    try {
      process.env.PATH = "";
      const fetched = new SshTransport(makeRemote()).execBinary("true", 1, undefined, (reason) => reasons.push(reason));
      assert.strictEqual(await fetched, null);
      // The "close" of a failed start comes a little after its "error": two more failed starts are later than that
      for (let i = 0; i < 2; i++) {
        const later = spawn("ssh", [], { stdio: "pipe" }).on("error", () => {});
        await new Promise((resolve) => later.on("close", resolve));
      }
    } finally {
      process.env.PATH = PATH;
    }
    assert.strictEqual(reasons.length, 1, reasons.join(" | "));
    assert.match(reasons[0] ?? "", /ENOENT/);
  },

  async remoteSyncSaysWhyItFailed(assert: AssertModule): Promise<void> {
    const top = fs.realpathSync.native(fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-list-")));
    try {
      const transport = new FakeRemoteTransport(makeRemote());
      transport.execHandler = () => ({ code: 255, stdout: "", stderr: "ssh: Could not resolve hostname\n" });
      const plan = { worktree: top, remoteCwdRel: "", bashCommand: "bash a.sh", env: {}, collectPaths: [] };
      const said = await captureStderr(async () => {
        const runner = new RemoteRunner(transport, path.join(top, "state"));
        const result = await runner.execute(plan, () => {}, { "a.sh": "a".repeat(64) }, undefined, 18739);
        assert.deepStrictEqual(result, { code: 255, signaled: false, transportFailed: true });
      });
      assert.match(said, /cannot list the files of the workspace: ssh: Could not resolve hostname\n/);
      assert.strictEqual(transport.interactiveCalls.length, 0);
    } finally {
      removeReadOnlyTree(top);
    }
  },

  async remoteScriptResultsDeletedAgain(assert: AssertModule): Promise<void> {
    const top = fs.realpathSync.native(fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-gone-")));
    try {
      const [worktree, quarantineDir] = [path.join(top, "wt"), path.join(top, "pulled")];
      fs.mkdirSync(path.join(worktree, "out"), { recursive: true });
      fs.mkdirSync(path.join(quarantineDir, "out"), { recursive: true });
      const names = ["out/a.txt", "out/b.txt"];
      names.forEach((name) => fs.writeFileSync(path.join(quarantineDir, name), name));
      for (const [gone, older] of [
        ["", 0],
        ["", 1],
        ["out/a.txt", 0],
        ["out/a.txt", 1],
        ["out/a.txt", 2],
        ["out", 1],
      ] as const) {
        // Files of an earlier run, which must not stand in for a result that is gone
        fs.rmSync(path.join(worktree, "out"), { recursive: true, force: true });
        fs.mkdirSync(path.join(worktree, "out"));
        for (let i = 0; i < older; i++) {
          fs.writeFileSync(path.join(worktree, "out", `old${i}.txt`), "");
        }
        const files = (function* (): Generator<string> {
          yield* names;
          if (gone !== "") {
            fs.rmSync(path.join(worktree, gone), { recursive: true });
          }
        })();
        const writtenFiles = { filter: () => files } as unknown as string[];
        const pulled = {
          complete: true,
          rejectedFiles: [],
          writtenFiles,
          quarantineDir,
        } as unknown as PullArtifactsResult;
        let all: boolean | undefined;
        const said = await captureStderr(() => {
          all = copyResults(worktree, "out", pulled, "w", null);
        });
        assert.strictEqual(all, gone === "", `${gone}, ${older}: ${said}`);
        assert.strictEqual(said.includes("do not use them"), gone !== "", said);
        assert.strictEqual(said.includes("out/a.txt: gone right after it was copied"), gone !== "", said);
        assert.strictEqual(said.includes(`; ${older} other file(s)`), older > 0 && gone !== "out", said);
      }
    } finally {
      removeReadOnlyTree(top);
    }
  },

  async remoteScriptNeverStarted(assert: AssertModule): Promise<void> {
    const top = fs.realpathSync.native(fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-254-")));
    try {
      const transport = new FakeRemoteTransport(makeRemote());
      transport.interactiveHandler = () => ({ code: 254, signaled: false });
      transport.binaryHandler = () => assert.fail("the results of another worktree");
      const plan: RemoteCommandPlan = {
        worktree: top,
        remoteCwdRel: "",
        bashCommand: "bash probe/go.sh",
        env: {},
        collectPaths: [{ path: "probe/out", kind: "dir" }],
        resultsOut: "probe/out",
      };
      const said = await captureStderr(async () => {
        const runner = new RemoteRunner(transport, path.join(top, "state"));
        const result = await runner.execute(plan, () => {}, { "probe/go.sh": "a".repeat(64) }, undefined, 18739);
        assert.deepStrictEqual(result, { code: 255, signaled: false, transportFailed: true });
      });
      assert.strictEqual(transport.interactiveCalls.length, 2);
      assert.ok(!said.includes("copied"), said);
    } finally {
      removeReadOnlyTree(top);
    }
  },

  async remoteScriptOwn254(assert: AssertModule): Promise<void> {
    const top = fs.realpathSync.native(fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-own254-")));
    try {
      const transport = new FakeRemoteTransport(makeRemote());
      transport.interactiveHandler = (script, callbacks) => {
        if (transport.interactiveCalls.length === 2) {
          callbacks.onStdout(Buffer.from(`${/__JQ_START_[0-9a-f]+__/.exec(script)?.[0]}\n`));
        }
        return { code: 254, signaled: false };
      };
      const plan = { worktree: top, remoteCwdRel: "", bashCommand: "bash a.sh", env: {}, collectPaths: [] };
      await captureStderr(async () => {
        const runner = new RemoteRunner(transport, path.join(top, "state"));
        const result = await runner.execute(plan, () => {}, { "a.sh": "a".repeat(64) }, undefined, 18739);
        assert.deepStrictEqual(result, { code: 254, signaled: false }, "the script itself ended with 254");
      });
    } finally {
      removeReadOnlyTree(top);
    }
  },

  remoteScriptCleanRun(assert: AssertModule): void {
    const bash = gitBashPath();
    if (process.platform === "win32" && bash === "bash") {
      return;
    }
    const top = fs.realpathSync.native(fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-clean-")));
    try {
      const at = (...parts: string[]): string => path.join(top, "ws", ...parts);
      const write = (name: string, text: string): void => {
        fs.mkdirSync(path.dirname(at(name)), { recursive: true });
        fs.writeFileSync(at(name), text);
      };
      const list = (folder: string): string[] =>
        fs
          .readdirSync(folder, { recursive: true, withFileTypes: true })
          .filter((entry) => !entry.isDirectory())
          .map((entry) => path.relative(folder, path.join(entry.parentPath, entry.name)).split(path.sep).join("/"))
          .sort();
      const results = [{ path: "probe/out", kind: "dir" as const }];
      const marks = ["obj/marks/*.used"];
      let sources: Record<string, string> = {};
      const send = (files: Record<string, string>): void => {
        Object.keys(sources).forEach((name) => fs.rmSync(at(name)));
        sources = files;
        Object.entries(files).forEach(([name, text]) => write(name, text));
        const sha = (text: string): string => crypto.createHash("sha256").update(text).digest("hex");
        write(
          RemoteManifestSha256File,
          formatSha256Manifest(Object.fromEntries(Object.entries(files).map(([name, text]) => [name, sha(text)]))),
        );
      };
      /** Runs `body` as the script of a declaration with this key; the files it found and the exit code. */
      const run = (key: string, body = ":"): { code: number | null; saw: string[]; stderr: string } => {
        const make =
          "mkdir -p App/bin obj/marks/deep && echo built >> App/bin/a.dll && touch obj/marks/{1,deep/2}.used obj/stamp";
        const build = `${make} && ${rememberBuildOutput("", marks)}`;
        const lines = [
          "set -euo pipefail",
          'cd "$WS"',
          ...enterCleanRun(key, results, marks),
          ...(key === "" ? [] : [build]),
          'find . ! -type d | LC_ALL=C sort > "$WS/../saw"',
          body,
          ...leaveCleanRun(results),
        ];
        fs.rmSync(path.join(top, "saw"), { force: true });
        const { status, stderr } = spawnSync(bash, ["-c", lines.join("\n")], {
          encoding: "utf8",
          env: { ...process.env, WS: at().replace(/\\/g, "/") },
          windowsHide: true,
        });
        const saw = path.join(top, "saw");
        const found = fs.existsSync(saw) ? fs.readFileSync(saw, "utf8").trim().split(/\r?\n/) : [];
        return { code: status, saw: found.map((name) => name.replace("./", "")), stderr };
      };

      const first = { "probe/go.sh": "1", "App/a.cs": "old", "data/x y.txt": "x", "data/linked to.txt": "l" };
      send(first);
      for (const foreign of ["App/bin/a.dll", "Lib/obj/l.dll", "tmp/in.txt", "a.log", "probe/out/old.txt"]) {
        write(foreign, "of another job");
      }
      const names = Object.keys(first).sort();
      const plain = run("");
      assert.strictEqual(plain.code, 0, plain.stderr);
      assert.deepStrictEqual(plain.saw.sort(), names, "only what was sent");
      assert.ok(!fs.existsSync(at("probe", "out")), "the results of an earlier run are not collected");

      const messy = [
        "mkdir -p probe/out/deep tmp App/bin/Release Lib/bin empty && echo new > probe/out/deep/r.txt",
        "echo x > tmp/x; echo x > App/bin/Release/a.dll; echo x > Lib/bin/l.dll; echo changed > App/a.cs; rm probe/go.sh",
        "echo x > $'new\\nline'",
        'ln -f "$WS/../outside" "data/linked to.txt"; ln -s "$WS/../same" probe/go.sh',
      ].join("\n");
      fs.writeFileSync(path.join(top, "outside"), "of the machine");
      fs.writeFileSync(path.join(top, "same"), first["probe/go.sh"]);
      const built = [...names, "App/bin/a.dll", "obj/marks/1.used", "obj/marks/deep/2.used", "obj/stamp"].sort();
      const tree = at(RemoteRunFolder, "tree");
      const key = cleanRunKey("/wt/a", "App/App.csproj", "Debug");
      assert.strictEqual(key === cleanRunKey("/wt/A", "App/App.csproj", "Debug"), process.platform === "win32");
      assert.deepStrictEqual(run(key, messy).saw.sort(), built, "the sources and its own build");
      assert.deepStrictEqual(list(at("probe", "out")), ["deep/r.txt"], "the results are where they are collected");
      const copied = fs.statSync(path.join(tree, "data", "x y.txt")).mtimeMs;
      const again = run(key);
      assert.deepStrictEqual(again.saw.sort(), built, "nothing that the script itself left");
      assert.strictEqual(fs.readFileSync(path.join(tree, "App", "bin", "a.dll"), "utf8"), "built\nbuilt\n", "built on");
      assert.strictEqual(fs.readFileSync(path.join(tree, "App", "a.cs"), "utf8"), "old", "a changed source is back");
      assert.strictEqual(
        fs.statSync(path.join(tree, "data", "x y.txt")).mtimeMs,
        copied,
        "the rest is not copied again",
      );
      assert.strictEqual(fs.readFileSync(path.join(top, "outside"), "utf8"), "of the machine", "not written through");
      assert.ok(!fs.lstatSync(path.join(tree, "probe", "go.sh")).isSymbolicLink(), "a file again");
      assert.ok(!fs.existsSync(path.join(tree, "empty")));
      assert.ok(!fs.existsSync(at("probe", "out")), "no result of the run before");

      // What a build of the script does to the mark of a use is no change of the output
      assert.strictEqual(run(key, "touch -d 2099-01-01 obj/marks/1.used").code, 0);
      assert.deepStrictEqual(run(key).saw.sort(), built, "the mark stays");
      assert.strictEqual(fs.readFileSync(path.join(tree, "App", "bin", "a.dll"), "utf8"), "built\n".repeat(4), "kept");

      // A build takes its output for up to date, whatever a script made of it: then the whole folder is built anew
      const dll = path.join(tree, "App", "bin", "a.dll");
      for (const change of [
        // The same size and time of writing: only the change time tells
        "touch -r App/bin/a.dll k; printf X | dd of=App/bin/a.dll conv=notrunc status=none; touch -r k App/bin/a.dll",
        "cp -p App/bin/a.dll k; echo hacke > App/bin/a.dll; touch -r k App/bin/a.dll",
        "cp App/bin/a.dll k; mv k App/bin/a.dll",
        "touch -d 2099-01-01 App/bin/a.dll",
        "mv App/bin/a.dll k; ln -s ../../k App/bin/a.dll",
        "rm App/bin/a.dll",
        "rm -r App/bin",
        "echo x > obj/marks/1.used",
        "rm obj/marks/1.used",
        "ln -sf ../../App/a.cs obj/marks/1.used",
        "touch obj/stamp",
        "touch obj/marks/deep/2.used",
      ]) {
        assert.strictEqual(run(key, change).code, 0, change);
        assert.strictEqual(run(key).code, 0, change);
        assert.strictEqual(fs.readFileSync(dll, "utf8"), "built\n", change);
      }

      // An older file than the one it replaces: the build must see it as changed
      send({ ...first, "App/a.cs": "older" });
      const past = new Date(Date.now() - 86_400_000);
      fs.utimesSync(at("App/a.cs"), past, past);
      assert.strictEqual(run(key).code, 0);
      assert.ok(fs.statSync(path.join(tree, "App", "a.cs")).mtimeMs > past.getTime() + 3_600_000);

      for (const other of [
        cleanRunKey("/wt/b", "App/App.csproj", "Debug"),
        cleanRunKey("/wt/b", "App/App.csproj", "Release"),
        cleanRunKey("/wt/b", "Lib/Lib.csproj", "Release"),
      ]) {
        assert.strictEqual(run(other).code, 0);
        assert.strictEqual(fs.readFileSync(path.join(tree, "App", "bin", "a.dll"), "utf8"), "built\n", "a new build");
      }
      assert.deepStrictEqual(run("").saw.sort(), names, "build=none sees no build");

      fs.writeFileSync(at("App/a.cs"), "changed after the comparison with the manifest");
      const torn = run(key);
      assert.deepStrictEqual([torn.code, torn.saw], [254, []], "another sync, and nothing ran");
      assert.ok(!fs.existsSync(at(RemoteRunFolder)));
    } finally {
      removeReadOnlyTree(top);
    }
  },

  remoteScriptRunsInItsFolder(assert: AssertModule): void {
    const files = { "probe/a.sh": `${Header} build=none out=probe/out\n`, "probe/App/App.csproj": "<Project/>" };
    withWorktree(files, [], (worktree) => {
      const plan = translate(worktree, "bash a.sh", {}, path.join(worktree, "probe")).plan;
      assert.ok(plan !== null && plan.cleanRun === "");
      const base = { workspace: "~/repo", maxJobMinutes: 1, pruneExpr: "", expectedDigest: "d", verifyIntegrity: true };
      const script = buildExecScript({ ...base, plan, remoteRules: EmptyRemoteRules });
      const order = ["sha256sum --quiet", 'cd "$RUN/tree"', "cd -- 'probe'", "setsid timeout", "mv -T", "exit $RC"];
      const places = order.map((text) => script.replace("cd -- probe", "cd -- 'probe'").indexOf(text));
      assert.ok(
        places.every((place, i) => place > (places[i - 1] ?? 0)),
        places.join(", "),
      );
      const { cleanRun: _, ...ordinary } = plan;
      assert.ok(!buildExecScript({ ...base, plan: ordinary, remoteRules: EmptyRemoteRules }).includes("$RUN"));
      // The folder is no source: neither compared with the manifest nor deleted by a sync
      assert.ok(buildRemoteFindPruneExpr({}, RemoteMetadataFiles).includes(`-path './${RemoteRunFolder}'`));
    });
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
        const runner = new RemoteRunner(transport, path.join(top, `state-${resultsOut ?? "none"}`.replace("/", "-")));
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

  async remoteScriptEditedWhileItsClientWaits(assert: AssertModule): Promise<void> {
    for (const lost of [false, true]) {
      await withRemoteWorkspaceServer(async ({ server, port, wt }) => {
        const declared = "// job-queue: remote-ok build=none\n";
        fs.writeFileSync(path.join(wt, "scripts", "holder.js"), declared);
        fs.writeFileSync(path.join(wt, "scripts", "a.js"), declared);
        const plugin: QueuePlugin = {
          name: "asked",
          apiVersion: PluginApiVersion,
          classify: () => ({}),
          checkOffload: () => assert.fail("the author of a declared script answered for it"),
        };
        const plugins = new PluginHost([plugin], [undefined], wt, () => {});
        const start = (script: string, local: boolean): ServerTestHost => {
          const host = new ServerTestHost(() => port);
          const options = baseRunOpts(`node scripts/${script}`, {
            port,
            local,
            remotes: [makeRemote()],
            shell: "bash",
          });
          const placement = { weight: 1, pin: null, before: null };
          void new QueuedRun(options, placement, false, false, host, plugins).run();
          return host;
        };
        await captureStderr(async () => {
          const done = { code: 0, signaled: false };
          const worker = start("holder.js", false);
          await until("the worker is taken", () => worker.remoteCalls.length === 1);
          const slot = start("holder.js", true);
          await until("the local slot is taken", () => slot.commands.length === 1);
          const waiting = start("a.js", false);
          await until("the third job waits", () => server.records.size === 3);
          if (lost) {
            fs.writeFileSync(path.join(wt, "scripts", "a.js"), "// the line is gone\n");
          }
          worker.remoteCalls[0]?.end(done);
          await until("the worker is free", () => worker.exits.length === 1);
          if (!lost) {
            await until("it runs on the worker", () => waiting.remoteCalls.length === 1);
          }
          slot.commands[0]?.end(done);
          await until("it runs", () => waiting.remoteCalls.length + waiting.commands.length === 1);
          assert.strictEqual(waiting.commands.length, lost ? 1 : 0, `the line is lost: ${lost}`);
          (waiting.remoteCalls[0] ?? waiting.commands[0])?.end(done);
          await until("it ends", () => slot.exits.length === 1 && waiting.exits.length === 1);
        });
      });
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
      assert.deepStrictEqual(await run("// job-queue: remote-ok build=none\n"), { remote: true, local: undefined });
      assert.deepStrictEqual(await run("// the line is gone\n"), { remote: false, local: true });
    } finally {
      removeReadOnlyTree(worktree);
    }
  },
};
