---
name: patrol
description: Searches a large code base for the bugs that agents typically leave behind. Splits the sources into areas that one agent can read in full, sends read-only subagents to area x method cells, reproduces what they find, and files the confirmed bugs. "/patrol" asks for the number of subagents, the areas and the method first; "/patrol skipinterview" scans at once with the defaults of the project. Use it when asked to patrol, sweep or audit the code base; not for reviewing one change.
---

# Patrol

A patrol run is described by three values: **area x method x amount** (how many subagents). One subagent takes one cell, which is one area searched with one method. The procedure and the methods hold for any repository; everything about this one is in [.agents/patrol.json](../../patrol.json).

A patrol never ends by itself. When a cell stops giving results, change the area, then the method, then the depth (interleavings, rare combinations of conditions); more subagents with the same method on the same area add little.

## 1. Start

1. Read `.agents/patrol.json`. When it is missing, ask for its values and write it; do not guess the definition of a correct result.
2. List the areas: `node .agents/skills/patrol/scripts/split-areas.js`. An area is a set of files that one subagent can read in full.
3. Read the log (§6) to see which cells were searched, when, and with what result.

### With an interview: `/patrol`

Ask everything in one question dialog, with the default first and marked as recommended. The person can also type any other value.

| Question | Choices |
| :- | :- |
| Number of subagents | The default, 1, and a larger number. Show the expected usage of each: the number times `defaults.tokensPerAgent` |
| Areas | The cells that rule §2 picks, a part of the code base the person names, or all areas |
| Method | The methods of rule §2, or one file of [methods/](methods) for every subagent |
| Model and effort | The defaults, or others |

"All areas" needs as many subagents as there are areas. Show that number and its usage before starting, and start them in groups of the chosen number.

### Without an interview: `/patrol skipinterview`

Ask nothing. Take every value from `defaults`, pick the cells with rule §2, say in one line what starts (subagents, model, effort, cells, expected usage), and start. Typing the command approves this amount and no more: a second round needs a new approval.

Any other argument narrows the run and leaves the rest to the interview, or to the defaults when `skipinterview` is given too: a number is the number of subagents, a path is the area, and the name of a method file is the method.

## 2. Choosing the cells

1. Take a cell that was never searched before one that was.
2. Of three subagents, send two next to cells that gave confirmed bugs, and one to an area that no method has covered.
3. After two runs of one cell in a row without a new confirmed bug, do not take it again until its code has changed. Use another method there.
4. Do not send an agent after anything `coveredElsewhere` names. A machine that compares results does that better than a reader.
5. Two methods on one area give an estimate of what is left: total = (found by the first x found by the second) / found by both. Bugs that both methods miss are not in it, so the estimate is low.

## 3. Search

1. Note the commit, and export the open issues to `<workspace>/<date>/open-issues.txt` with the `openIssues` command.
2. Write one brief per subagent from [brief.md](brief.md): fill in the area (its list of files, from `split-areas.js --area <id>`), the method file and the report path. Do not tell a subagent what you expect it to find.
3. Start the subagents together, in the background, with the chosen model and effort. They only read: they run no build and no test, and write only their report.
4. Do not search the same areas while they run.

When a subagent fails or stops early, log the cell as not finished. It does not count as a run without results.

## 4. Check what they found

A candidate is a hypothesis until it was reproduced. In one patrol, four of the ten candidates of high and medium confidence did not happen when they were probed.

1. **Merge by cause.** Two reports of one cause are one candidate. When several candidates share a cause, write the cause down: it is a question for the next patrol, and may be a method file of its own.
2. **Compare with the open and closed issues.** A known one is dropped, or noted on its issue when the report adds something.
3. **Open the code** at the place of each candidate and drop what the reading already refutes.
4. **Probe the rest**, high and medium confidence first: the smallest program that shows the result, in a throwaway worktree at the noted commit, run with `runPrefix`. Take the expected value from the `definition`, by running the original form where possible, and add a control that must pass. See the `review-probing` skill where the project has it.
5. Sort every candidate into **reproduced**, **not reproduced** (say what happened instead) or **not run** (say why). Never report a candidate that was not run as a bug.

## 5. Report and file

Tell the person the reproduced bugs, with the damage of each, the candidates that did not reproduce, and what was not read. Then ask once whether to file the issues. File one issue per cause, by `issueRules` and with `issueLabels`, and state in it the commit, what was run, and what was not.

A patrol changes no product code. A fix is separate work.

## 6. Log

Add one row per cell, also for a cell without results: a later run has to know that it was searched. The log is the issue `logIssue`; while it is null, use `<workspace>/log.md` and say so in the report.

Write the name of an area, not its id: the ids shift when files are added.

| Date | Commit | Area | Method | Candidates (high / medium / low) | Known | Reproduced | Tokens | Time |
| :- | :- | :- | :- | :- | -: | :- | -: | -: |

Count only reproduced, new bugs as results. Update `defaults.tokensPerAgent` when the logged usage moves away from it.
