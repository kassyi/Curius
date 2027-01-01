// The folder that a declared script runs in on a worker. It holds the files that the worktree sent and what the
// `build=` of the script built, and nothing else: the workspace itself keeps the build output, the logs and the tmp/ of
// other jobs, which a script would read as its own. No reading of its text can rule that out.
//
//   <workspace>/.job-queue-run/tree    the folder
//                             /key     what its build output belongs to
//                             /built   the state of each file that the build left, separated by NUL

import * as crypto from "node:crypto";
import * as path from "node:path";
import type { CollectPathSpec } from "./artifact-collector.ts";
import { bashQuote, RemoteManifestSha256File, RemoteRunFolder } from "./spec.ts";

/**
 * Prints the state of each file of the build output. Whatever a script does to a file (writes it, touches it, moves
 * another one or a link to its place) gives it another change time or inode, neither of which a script can set back.
 * Of an empty file that matches one of `useMarks`, only that it is there: each build touches it, also one that the
 * script runs and that has nothing to do. The `*` of `find -path` also matches a slash, so a file in a deeper folder is
 * left out by name.
 */
function printBuildOutput(useMarks: readonly string[]): string {
  const marks = useMarks
    .map((mark) => `-path ${bashQuote(`./${mark}`)} ! -path ${bashQuote(`./${path.posix.dirname(mark)}/*/*`)}`)
    .join(" -o ");
  const printMarks = marks === "" ? "" : `-empty \\( ${marks} \\) -printf '- - - - %p\\0' -o `;
  const output = "\\( -path '*/bin/*' -o -path '*/obj/*' \\)";
  return `find . ! -type d ${output} \\( ${printMarks}-printf '%i %C@ %y%m %s %p\\0' \\) | LC_ALL=C sort -z`;
}
const NameOfState = "sed -z 's/^[^ ]* [^ ]* [^ ]* [^ ]* //'";

/** Names the build output that a script may reuse; "" for `build=none`, which reuses none. */
export function cleanRunKey(worktree: string, build: string | null, config: string): string {
  return build === null
    ? ""
    : crypto
        .createHash("sha256")
        .update(
          [
            process.platform === "win32" ? path.resolve(worktree).toLowerCase() : path.resolve(worktree),
            build,
            config,
          ].join("\0"),
        )
        .digest("hex");
}

/** Bash words for after the build, run in `cwdRel` of the folder: remembers the files that the build left. */
export function rememberBuildOutput(cwdRel: string, useMarks: readonly string[]): string {
  const root = path.posix.relative(cwdRel, "") || ".";
  return `( cd ${bashQuote(root)} && ${printBuildOutput(useMarks)} > ../built )`;
}

/**
 * Bash lines that make the folder and go into it. They run under the lock of `$WS`, after its files were compared with
 * the manifest. Exit code 254 asks for another sync and a new attempt, which begins with an empty folder.
 */
export function enterCleanRun(key: string, results: readonly CollectPathSpec[], useMarks: readonly string[]): string[] {
  const manifest = `"$WS/${RemoteManifestSha256File}"`;
  const names = `awk '{print substr($0, 67)}' ${manifest} | tr '\\n' '\\0'`;
  return [
    `RUN="$WS/${RemoteRunFolder}"`,
    // A run that is cut off must not leave the results of an earlier one to be collected
    ...results.map(({ path: file }) => `rm -rf -- "$WS"/${bashQuote(file)}`),
    key === "" ? 'rm -rf -- "$RUN"' : `[ "$(cat -- "$RUN/key" 2>/dev/null)" = ${key} ] || rm -rf -- "$RUN"`,
    // An up-to-date check of the build would keep what a script changed in its output, so then all of it goes
    `if [ -s "$RUN/built" ] && ! ( cd "$RUN/tree" && ${printBuildOutput(useMarks)} |`,
    '  LC_ALL=C comm -z -23 "$RUN/built" - |',
    "  { ! LC_ALL=C grep -qz ''; } ); then rm -rf -- \"$RUN\"; fi",
    'mkdir -p -- "$RUN/tree"',
    `printf '%s\\n' ${bashQuote(key)} > "$RUN/key"`,
    'touch -- "$RUN/built"',
    'cd "$RUN/tree"',
    "fill_tree() {",
    "  set -e",
    `  { ${names}; ${NameOfState} "$RUN/built"; } | LC_ALL=C sort -zu > "$RUN/keep"`,
    '  find . ! -type d -print0 | LC_ALL=C sort -z | LC_ALL=C comm -z -13 "$RUN/keep" - | xargs -0 -r rm -f --',
    "  find . -mindepth 1 -type d -empty -delete",
    // The lines of the manifest that no file here matches. Not the messages of `sha256sum -c`: how they write a name
    // depends on the version. Copied files get the time of the copy, so that the build sees a change also when the
    // file is older than the one it replaces.
    `  ${names} | LC_ALL=C sort -z > "$RUN/sent"`,
    '  find . -type f -print0 | LC_ALL=C sort -z | LC_ALL=C comm -z -12 "$RUN/sent" - |',
    '    xargs -0 -r sha256sum -t -- | LC_ALL=C sort > "$RUN/here"',
    `  LC_ALL=C sort ${manifest} | LC_ALL=C comm -23 - "$RUN/here" | awk '{print substr($0, 67)}' | tr '\\n' '\\0' |`,
    `    ( cd "$WS" && xargs -0 -r cp --remove-destination --parents -t "$RUN/tree" -- )`,
    `  [ ! -s ${manifest} ] || LC_ALL=C sha256sum --status -c ${manifest}`,
    "}",
    // A subshell of its own: `set -e` has no effect in a function that is called as a condition
    "set +e",
    "( fill_tree )",
    "FILLED=$?",
    "set -e",
    'if [ "$FILLED" -ne 0 ]; then rm -rf -- "$RUN"; exit 254; fi',
  ];
}

/** Bash lines that put the results where they are collected from. */
export function leaveCleanRun(results: readonly CollectPathSpec[]): string[] {
  return results.map(({ path: file }) => {
    const [from, to] = [`"$RUN/tree"/${bashQuote(file)}`, `"$WS"/${bashQuote(file)}`];
    return `if [ -e ${from} ]; then mkdir -p -- "$(dirname -- ${to})" && mv -T -- ${from} ${to}; fi`;
  });
}
