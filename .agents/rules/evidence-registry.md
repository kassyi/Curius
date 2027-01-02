---
trigger: model_decision
description: Read before putting a folder into tmp/evidence/, before listing, discarding or emptying evidence there, or before saving a version of an IR design or looking one up - the register command, the discard conditions, the approvals each step needs, the folder of the IR designs.
paths: "scripts/agent/evidence.js, scripts/agent/ir-designs.js, tmp/evidence/**"
---

# Registering and discarding evidence

What counts as evidence and where it goes is in [tmp-policy.md](tmp-policy.md).

- Register a folder when you put it into `tmp/evidence/`: `node scripts/agent/evidence.js add <folder> --what <text>
  --why <text> --owner <chat> --discard-when <condition>`. Without a condition it is refused.
- The condition is `closed:#1,#2` (all closed for 7 days; `+14d` changes that), `date:YYYY-MM-DD` (that day has passed)
  or `owner:<reason>` (the user decides).
- A met condition deletes nothing. `list --due` shows the folders that may be discarded now.
- Discard only with `discard plan <folder>...` and then `discard apply <plan>`, which checks every file and its copy
  again before it moves the folder to `tmp/evidence/.trash/`. Get the user's approval on the list that `plan` prints, never on
  your own description of it. `--include-unique` and `trash --empty <id>` need an approval of their own, and
  `trash --empty <id> --include-unique <code>` needs one more, on the files that `trash` names with that code.
- A PreToolUse hook (`check-evidence-delete.js`) denies `rm` and moves in the evidence folder and edits of `index.json`
  and `INDEX.md`. It cannot see into a script file: never delete evidence from a script of your own.

## IR designs

`tmp/evidence/ir-designs/README.md` is the entry page of every design of the IR: its latest version and state, the chat
that works on it, why it has its form, and what it depends on. Start there to find a design.

- Write only `<name>/design.yaml` (and `index.yaml`, the words of the page). `README.md` is generated: never edit it. The
  chats share these files: changing them so is allowed in spite of [tmp-policy.md](tmp-policy.md) §2.
- The files of a saved version `v<n>/` never change. Never make `v<n>/` yourself: `save` would take the number for used.
  Add probes and logs to its `records/` after the save.
- On the day the text of a design changes, and before the chat is handed over, save it:
  `node scripts/agent/ir-designs.js save <name> --state <state>`. Before that, write the number of the new version into
  the text, so that a design has one number only: `check` shows it once the text has changed.
- When a state changes, edit `state` and run `build`. When an option is rejected, add one `history` entry with the
  counterexample or the measurement that rejected it.
- `check` lists the designs whose text is not saved. The manager runs it once a day and tells the chat of each.
- A new design: `new <name>`, a name that says what it is about, never a letter or a number.
- Former letters, version numbers and `tmp/` paths are internal. Never write them in a pull request, an issue, a commit, a
  branch name or code: give the issue number with its title, or say what the code does.
