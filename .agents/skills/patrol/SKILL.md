---
name: patrol
description: Searches a large code base for the bugs that agents typically leave behind. Splits the sources into areas that one agent can read in full, sends read-only subagents to area x method cells, reproduces what they find, and files the confirmed bugs. "/patrol" asks for the number of subagents, the areas and the method first; "/patrol skipinterview" scans at once with the defaults of the project. Use it when asked to patrol, sweep or audit the code base; not for reviewing one change.
---

# Patrol

A patrol run is described by three values: **area x method x amount** (how many subagents). One subagent takes one **cell**: one area, searched with one method. The procedure and the [methods](methods) hold for any repository; everything about this one is in `.agents/patrol.json`, described in [settings.md](settings.md).

When a cell stops giving results, change the area, then the method, then the depth (interleavings, rare combinations of conditions). More subagents with the same method on the same area add little.

The command, and the settings that this file names:

```text
/patrol [skipinterview] [<number of subagents>] [<path>] [<method>]

agents, maxAgents, model, effort, tokensPerAgent      the amount and its expected usage
definition, probeRules                                how a candidate is checked
issues, issueRules, issueLabels                       the known issues, and how to file one
workspace, log                                        where the runs and the log are
```

`patrol.js` below is `node .agents/skills/patrol/scripts/patrol.js`. It splits the sources, picks the cells and keeps the log; `--help` lists its commands.

## 1. Settle the amount

When `.agents/patrol.json` is missing, stop and say so, also with `skipinterview`. Offer to write it with the person from [settings.md](settings.md).

Make a throwaway worktree of the tip of the default branch, below the `workspace` of the main checkout: `git worktree add --detach <main checkout>/<workspace>/tree-<date>-<time> <commit>`. Everything below happens in it, so that the cells the person sees are the ones that are searched, and the code does not change meanwhile. Remove it when the person cancels, and whenever the run stops before the search.

`patrol.js pick --agents <n> [--path <p>] [--method <m>]` shows the cells that a run would take. It changes nothing without `--write`.

### With an interview: `/patrol`

Ask everything in one question dialog, with the default first and marked as recommended. The person can also type any other value.

| Question | Choices |
| :- | :- |
| Number of subagents | `agents`, 1, and a larger number up to `maxAgents`. Show the expected usage of each: the number times `tokensPerAgent` |
| Areas | The cells that `pick` shows for the default, or a folder the person names |
| Method | Mixed (`pick` decides), or one file of `methods/` for every subagent |
| Model and effort | `model` and `effort`, or others |

### Without an interview: `/patrol skipinterview`

Ask nothing. Take `agents`, `model` and `effort` from the settings and let `pick` choose the cells. Say in one line what starts (subagents, model, effort, cells, expected usage), and start.

### Other arguments

They narrow the run, and leave the rest to the interview, or to the defaults with `skipinterview`:

- a number is the number of subagents
- a path is passed as `--path`: only the files at or below it are split and searched. When `patrol.js` finds no source there, report its message and stop
- the name of a method file is passed as `--method`

The command, or the answers of the interview, approve this one run: the number of subagents that was typed, chosen or set as the default. A number above `maxAgents` needs a confirmation, also with `skipinterview`. Another round, and restarting a subagent that failed, need a new approval.

## 2. How cells are picked

`patrol.js pick` applies these rules, so that two agents choose the same cells:

- A cell is open while at least half of its area was not read with its method in the present state of the files. A changed file counts as not read.
- Of every three cells, counted over the whole log, two go to the areas where earlier runs reproduced the most bugs, and one to an area that no method has read. Ties go to such an area too, then to the one with the most to read.
- Areas of which less than half is not read come after every open cell, and then only with the files that are not read.
- A cell that another run took in the last day and has not logged counts as read. `pick` names it. When that run was given up, `record <its cell file> --status unfinished` frees the cell at once.
- The method is the one used least so far. Two cells of one run never share an area.

When it returns fewer cells than asked for, start only those. If it names cells taken by another run, say that these are being searched; otherwise say that a new method is due. A new method is one more file in `methods/`.

## 3. Search

1. In the worktree, run `patrol.js pick` with the chosen values and `--write`. It prints the run folder, with `<cell>.json` and `<cell>.files.txt` for each cell.
2. Run the `issues` command and save its output as `open-and-closed-issues.txt` in the run folder.
3. Write one brief per cell from [brief.md](brief.md), as `<cell>.brief.md` in the run folder; its report goes to `<cell>.report.md` there. Do not tell a subagent what you expect it to find.
4. Start the subagents together, in the background, with the chosen model and effort. They only read. Do not search the same areas yourself while they run.
5. When all have ended, run `git status --short` and `git rev-parse HEAD` in the worktree. The first must be empty and the second the commit of the run: otherwise a subagent broke its brief. Say so in the report and restore the worktree before any probe.

When a subagent fails or stops early, do not restart it. Use the candidates of its report, if there are any, and log its cell as `unfinished`; the cell stays open for a later run.

## 4. Check what they found

A candidate is a hypothesis until it was reproduced. In one patrol, four of the ten candidates of high and medium confidence did not happen when they were probed.

1. **Merge by cause.** Two reports of one cause are one candidate. When several candidates share a cause, write the cause down: it may be a method file of its own.
2. **Compare with the open and closed issues.** Drop a known one, or propose a comment on its issue when the report adds something. A closed issue whose bug still happens is a finding.
3. **Open the code** at the place of each candidate and drop what the reading already refutes.
4. **Probe the rest**, high and medium confidence first: the smallest program that shows the result, in the worktree of the run, by the rules in `probeRules`. Take the expected value from the `definition`, by running the original form where possible, and add a control that must pass.
5. Sort every candidate into **reproduced**, **not reproduced** (say what happened instead) or **not run** (say why). Never report a candidate that was not run as a bug.

## 5. Log

For every cell, also one without results:

```sh
node .agents/skills/patrol/scripts/patrol.js record <run folder>/<cell>.json --status done --candidates 2/8/11 --known 4 --reproduced 6 --tokens 277162 --seconds 511
```

`--candidates` is high/medium/low, `--reproduced` counts new bugs only. Files that the report names as only searched or not read go into a list, one path per line, passed as `--not-read <file>`: they count as not read for a later run. Copy the reports and the results of the probes into the folder of the `log`, as `<run>-<cell>.report.md`: the run folder may be deleted at any time. `patrol.js log` prints the log. Update `tokensPerAgent` when the logged usage moves away from it.

## 6. Report and file

Tell the person the reproduced bugs, with the damage of each, the candidates that did not reproduce, what was not run, and what was not read. Then ask once what to publish: the new issues, and any comments on existing ones. Nothing is written to the issue tracker before the answer, also with `skipinterview`.

File one issue per cause, by `issueRules` and with `issueLabels`, and state in it the commit, what was run, and what was not.

Remove the worktree at the end, after moving out what has to stay. A patrol changes no product code; a fix is separate work.
