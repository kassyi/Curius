---
trigger: always_on
description: tmp/ holds only what may vanish; evidence that must not be lost and stays private goes to tmp/evidence/, which cleanup never touches. Every agent follows it before writing, moving or deleting under tmp/.
---

# tmp/ holds only what may vanish

`tmp/` is ignored by git and is cleaned often: worktree removal, the `/cleanup` skill and disk sweeps delete its content
without warning. A deleted file does not go to the recycle bin and cannot be recovered from the SSD (TRIM is on). Write
only what may vanish there.

## 1. Where things go

| What | Where | Lost when |
| :- | :- | :- |
| Build output, logs a rerun reproduces byte for byte, drafts, probe output | `tmp/agent-workspace/<topic>/` | Any cleanup. Fine |
| Evidence that is painful to lose and must not be published: heap dumps, broken binaries, logs of runs that cannot be repeated, investigation conclusions, design notes | `tmp/evidence/<topic>/` | Never by cleanup. It is a junction to a folder outside the repository |
| A conclusion others should read | An issue or pull request comment | Never. It is searchable |

- Decide by one question: "if this vanished, can it be made again at a reasonable cost?" If not, it is evidence.
- `tmp/` inside a worktree belongs to that worktree and is deleted with it. Write evidence to the main checkout's
  `tmp/evidence/` by absolute path.
- A fresh clone has no `tmp/evidence/`. When it is missing, do not create it as a plain folder, which cleanup would
  delete with the rest of `tmp/`: ask the user to set up the junction.
- Raw logs of a timing run are written to `tmp/agent-workspace/` while the run goes and moved to evidence after it ends:
  sync I/O must not disturb the measurement.

## 2. What agents never do

- Never delete, move or overwrite anything in `tmp/evidence/` except as §3 says, and never touch another chat's topic folder there.
- Never write the real path of the evidence folder (where the junction points) into the repository, an issue, a pull
  request or a commit message.
- Never treat `test-memory`, heap snapshots, breach reports or crash dumps as rebuildable. "Rebuildable" means a file
  the next run reproduces byte for byte. When such a file is in a folder a script owns (§4), copy it to evidence;
  never move it.
- Before deleting a worktree or a folder under `tmp/agent-workspace/`, search `tmp/` for references to it and look for
  evidence inside it. The `/cleanup` skill, which `just update-agents` installs, does both and never touches
  `tmp/evidence/`.
- `git worktree remove` deletes ignored files without a warning; check the worktree's `tmp/` first.

## 3. Registering and discarding evidence

Read [evidence-registry.md](evidence-registry.md) before either. Register each folder you put into `tmp/evidence/`. Discard
only through `scripts/agent/evidence.js`, after the user approved the list that its `discard plan` prints; never with `rm`,
a move or a script of your own. `--include-unique` (files that exist only there) and emptying its trash each need an
approval of their own.

## 4. Other places under tmp/

Scripts own `tmp/tool-owned/`, `tmp/job-queue/` and `tmp/differential-fuzz/`: never write, move or delete anything
there. `tmp/status/`, `tmp/worktree/` and `tmp/handoff/` keep their places.
