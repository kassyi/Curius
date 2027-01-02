---
trigger: model_decision
description: Read before putting a folder into tmp/evidence/, or before listing, discarding or emptying evidence there - the register command, the discard conditions, the approvals each step needs.
paths: "scripts/agent/evidence.js, tmp/evidence/**"
---

# Registering and discarding evidence

What counts as evidence and where it goes is in [tmp-policy.md](tmp-policy.md).

- Register a folder when you put it into `tmp/evidence/`: `node scripts/agent/evidence.js add <folder> --what <text>
  --why <text> --owner <chat> --discard-when <condition>`. Without a condition it is refused.
- The condition is `closed:#1,#2` (all closed for 7 days; `+14d` changes that), `date:YYYY-MM-DD` (that day has passed)
  or `owner:<reason>` (the user decides).
- Move a folder only with `node scripts/agent/evidence.js move <folder> <new path>`, which takes its entry along, and only
  after its owner agreed. Then correct the paths that handoffs and other notes name: the command does not.
- A met condition deletes nothing. `list --due` shows the folders that may be discarded now.
- Discard only with `discard plan <folder>...` and then `discard apply <plan>`, which checks every file and its copy
  again before it moves the folder to `tmp/evidence/.trash/`. Get the user's approval on the list that `plan` prints, never on
  your own description of it. `--include-unique` and `trash --empty <id>` need an approval of their own, and
  `trash --empty <id> --include-unique <code>` needs one more, on the files that `trash` names with that code.
- A PreToolUse hook (`check-evidence-delete.js`) denies `rm` and moves in the evidence folder and edits of `index.json`
  and `INDEX.md`. It cannot see into a script file: never delete evidence from a script of your own.
