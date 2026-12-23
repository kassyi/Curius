// Checks of script-builds.ts: which script texts build, how a script is found from a command, and that only a script that
// names a large project counts. The forms are those of scripts that agents queued.

import type * as Assert from "node:assert";
import * as fs from "node:fs";
import * as os from "node:os";
import * as path from "node:path";
import { PluginHost } from "../../plugin-host.ts";
import dotnetPlugin from "./plugin.ts";
import { largeProjectsOf, scriptBuilds, textBuilds } from "./script-builds.ts";

type AssertModule = typeof Assert;

function checkTexts(assert: AssertModule): void {
  const cases: [string, boolean][] = [
    ["dotnet build A", true],
    ["set -e\ncd x && DiffEngine_Disabled=true dotnet test A -c Release > log 2>&1", true],
    ["dotnet.exe publish A", true],
    ['"C:/Program Files/dotnet/dotnet.exe" build A', true],
    ["dotnet test A --no-build", false],
    ["dotnet test A \\\n  --filter X \\\n  --no-build", false],
    ["dotnet test A --no-build; dotnet build B", true],
    ["dotnet build B; dotnet test A --no-build", true],
    ["# dotnet build A", false],
    ["  // dotnet build A", false],
    ["dotnet bin/A.dll", false],
    ["dotnet test bin/A.dll --logger trx", false],
    ['dotnet test "bin/A.dll"', false],
    ["dotnet test A.csproj --logger x.dll", true],
    ["run(['dotnet', 'test', 'bin/A.dll'])", false],
    ["dotnet restore A", false],
    ["dotnet build-server shutdown", false],
    ["echo build", false],
    ['run(["dotnet", "build", proj, "-nodeReuse:false"])', true],
    ["spawnSync('dotnet', ['test', p, '--no-build'])", false],
    ["const a = ['build', p];\nspawnSync('dotnet', a, { stdio: 'inherit' });", true],
    ["const a = ['build', p];\nspawnSync('make', a);", false],
    ["execSync(`dotnet build ${p}`)", true],
    ["", false],
  ];
  for (const [text, expected] of cases) {
    assert.strictEqual(textBuilds(text), expected, `builds: ${text}`);
    assert.strictEqual(textBuilds(text.replace(/\n/g, "\r\n")), expected, `with CRLF: ${text}`);
  }
}

function checkCommands(assert: AssertModule, directory: string): void {
  const write = (name: string, text: string): void => {
    fs.mkdirSync(path.dirname(path.join(directory, name)), { recursive: true });
    fs.writeFileSync(path.join(directory, name), text);
  };
  write("large.sh", "dotnet build tests/A.Tests.Big/A.Tests.Big.csproj\n");
  write("small.sh", "dotnet build probe/Probe.csproj\n");
  write("argument.sh", 'dotnet build "$1"\n');
  write("model.sh", "dotnet build tests/A.Tests.BigModel\n");
  write("remark.sh", "# not Tests.Big\ndotnet build probe\n");
  write("run.mjs", 'spawnSync("dotnet", ["build", "tests/A.Tests.Big"]);\n');
  write("run.py", 'subprocess.run(["dotnet", "build", "tests/A.Tests.Big"])\n');
  write("sub/outer.sh", 'A=sub/deep\nbash $A/inner.sh one\nbash "$(dirname "$0")/next.sh"\n');
  write("sub/deep/inner.sh", "echo nothing\n");
  write("sub/next.sh", "source large.sh\n");
  write("loop.sh", "bash loop.sh\n");
  write("moves.sh", "cd sub/deep\nbash moved.sh\n");
  write("sub/deep/moved.sh", "cd .. && node --max-old-space-size=8192 down.mjs\n");
  write("sub/down.mjs", 'spawnSync("dotnet", ["build", "tests/A.Tests.Big"]);\n');
  write("nested.sh", "(cd sub; echo a)\nbash large.sh\n");
  write("many.sh", `${Array.from({ length: 30 }, (_, i) => `bash $X/${i}.sh`).join("\n")}\nbash large.sh\n`);
  write("lost.sh", 'cd "$1"\nbash large.sh\n');
  write("unknown.sh", "bash $1/large.sh\n");
  const cases: [string, true | undefined][] = [
    ["bash large.sh", true],
    ["./large.sh", true],
    ["bash -x large.sh > log 2>&1", true],
    [`bash ${directory.split("\\").join("/")}/large.sh`, true],
    ["cd sub && bash ../large.sh", true],
    ["echo a && bash large.sh", true],
    ["node run.mjs a b", true],
    ["python -I run.py", true],
    ["node --max-old-space-size=8192 run.mjs", true],
    ["node --require run.mjs other.mjs", undefined],
    ["bash moves.sh", true],
    ["bash nested.sh", true],
    ["bash lost.sh", true],
    ["bash many.sh", true],
    ["bash small.sh", undefined],
    ["bash argument.sh tests/A.Tests.Big", true],
    ["bash argument.sh tests/A.Tests.Big --no-build", undefined],
    ["bash argument.sh probe", undefined],
    ["bash model.sh", undefined],
    ["bash remark.sh", undefined],
    ["bash sub/outer.sh", true],
    ["bash loop.sh", undefined],
    ["bash unknown.sh", undefined],
    ["bash missing.sh", undefined],
    ["bash sub", undefined],
    ["bash", undefined],
    ["bash -c large.sh", undefined],
    ["node -e 1", undefined],
    ["bash $(pwd)/large.sh", undefined],
    ["cat large.sh", undefined],
  ];
  for (const [command, expected] of cases) {
    assert.strictEqual(scriptBuilds(command, directory, ["Tests.Big"]), expected, `script: ${command}`);
  }
  if (process.platform === "win32") {
    const msys = directory
      .split("\\")
      .join("/")
      .replace(/^([A-Za-z]):/, (_, drive: string) => `/${drive.toLowerCase()}`);
    assert.strictEqual(scriptBuilds(`bash ${msys}/large.sh`, "X:/__dummy__", ["Tests.Big"]), true, "a Git Bash path");
  }
  assert.strictEqual(scriptBuilds("bash large.sh", directory, []), undefined, "no large projects: no script is read");
  write("huge.sh", `dotnet build tests/A.Tests.Big\n${"#".repeat(600 * 1024)}`);
  assert.strictEqual(scriptBuilds("bash huge.sh", directory, ["Tests.Big"]), undefined, "too long to be a script");
}

/** Through the host: the plugin gets its options and the directory, and `compiles` says nothing about a script. */
function checkHost(assert: AssertModule, directory: string): void {
  const context = {
    cwd: directory,
    worktree: directory,
    shell: "bash" as const,
    env: {},
    configRoot: directory,
    log: () => {},
  };
  const warnings: string[] = [];
  const host = new PluginHost([dotnetPlugin], [{ largeProjects: ["Tests.Big"] }], directory, (m) => warnings.push(m));
  assert.strictEqual(host.largeBuild("bash large.sh", context), true);
  assert.strictEqual(host.largeBuild("bash small.sh", context), false);
  assert.strictEqual(host.compiles("bash large.sh", "bash"), undefined, "the memory headroom counts what it did");
  assert.deepStrictEqual(warnings, []);
  const plain = new PluginHost([dotnetPlugin], [{}], directory, () => {});
  assert.strictEqual(plain.largeBuild("bash large.sh", context), false, "without the option");
  assert.deepStrictEqual(largeProjectsOf({ largeProjects: ["A", 1, " ", "B"] }), ["A", "B"]);
  assert.deepStrictEqual(largeProjectsOf({ largeProjects: "A" }), []);
}

export function checkScriptBuilds(assert: AssertModule): void {
  checkTexts(assert);
  const directory = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-script-builds-"));
  try {
    checkCommands(assert, directory);
    checkHost(assert, directory);
  } finally {
    fs.rmSync(directory, { recursive: true, force: true });
  }
}
