---
trigger: model_decision
description: Read when starting a Claude chat or when asked to call another chat - the registry of chats in tmp/status, the first-reply topic confirmation, resolving a call name to a session before SendMessage.
paths: "scripts/agent/chat-registry.js, tmp/status/**"
---

# Chat Registry and Calls

Several Claude chats work on this repository at once. The registry maps each chat's call name (the name a person uses,
such as a short topic word) to its session reference, so that an agent can send to the right chat.
The registry is `tmp/status/chat-registry.md` in the main checkout. It is shared by every worktree and is not committed.
It keeps no session name: a person can rename a session (`/rename`), so the name is read from `ListAgents` when sending.
(`tmp/status/registry.md` is the file of older versions of the script; the first run of the new one copies its rows.)

## 1. Starting a chat

- A SessionStart hook (`scripts/agent/chat-registry.js --hook`, `.claude/settings.json`) gives the chat its
  session ID and tells it what to do. It writes no row. `set` adds the row, so a chat closed before it registers leaves
  none.
- In the first reply, summarize the topic in one or two lines and ask the user to confirm the topic name. The topic is the
  context of the chat, written as in §4.
- After the user agrees, get your own reference from `ListAgents` (the first line says `This session is <name> [<ref>]`),
  then run `node scripts/agent/chat-registry.js set --session <id> --ref <ref> --call "<call name>" --topic "<topic>"`.
- A chat that takes over the work of another chat adds `--replace <ref of that chat>` to `set`, whatever call name it uses.
  The old row moves to the archive. Leave out `--call` and `--topic` to keep the old call name and topic.
  A priority that the old chat has in the job queue goes to the new one, and the waiting jobs of the old chat get the last
  priority. A new chat that has a priority keeps it. When the queue cannot do it, `set` still registers the chat and prints
  the reason with the command to try again.
- The manager registers with `--role manager`, and a chat that builds batches of pull requests with `--role batch`.
  `set` then prints which rules to read, and the hook repeats it at every start, resume and compaction. Every other chat
  is a work chat, whatever its name says. `set` without `--role` keeps the role, a takeover hands it over, and
  `--role work` removes it.
- `set` changes nothing and exits 1 when another chat has the call name. Use `--replace` for a takeover, or another name.
- A chat that hands its work over writes its own ref and this `--replace` command into the handoff.
  When it is resumed later, it does not register again.

## 2. Calling a chat

- "Call <name>" means an asynchronous message (`SendMessage`), not a live conversation. The receiving chat answers when it
  next runs a tool; nothing is blocked while waiting.
- Resolve the call name first: `node scripts/agent/chat-registry.js resolve "<call name>"` prints the ref.
  Exit 1 means no chat has that name, exit 2 means it is ambiguous. Ask the user in both cases; do not guess.
- Find the row with that ref in `ListAgents`. No row means the chat has ended: tell the user instead of sending.
- Load `SendMessage` with ToolSearch before sending, and send to `<name shown in that row> [<ref>]`.
- Never send to a ref that is not in the registry, and never ask a chat to do work outside its context (§4).
  The manager assigns work by context as well ([Manager Charter](../../.agents/rules/manager-charter.md) §6).

## 3. Keeping it current

- A chat whose context changes asks the user first, then runs `set` again with the same session ID.
- A row for a chat that has ended stays until `archive` moves it; `ListAgents` has no row with its ref, so nothing is sent to it.
- To move the rows of ended chats to `tmp/status/chat-registry-archive.md`, call `ListAgents` and pass the ref of every live
  chat that has a row, your own included: `node scripts/agent/chat-registry.js archive <ref> <ref> ...`.
  - Every other registered row moves. No row is deleted, and `resolve` does not read the archive.
  - Run it right after `ListAgents`, and read the `archived:` lines: a chat that registered in between moves as well. Such
    a chat runs `set` again.
  - It changes nothing and exits 1 when a ref has no row, or when the row of the calling chat would move. Leave out live
    chats that never registered, and check the refs of the rest again.
  - A `pending registration` row (written by older versions of the hook) stays, because its chat may have just started. When
    you know that the chat has ended (the user says so), add `--ended <session ID>[,<session ID>...]`. A missing
    transcript proves nothing: a new chat has none until its first prompt.

## 4. The context of a chat

The context of a chat is one cause or mechanism that it understands, with the code that holds it. It is not a list of
issues: issues come and go, the understanding stays. The `Topic` column states it in one line, in this form:

`<the mechanism, in one phrase>; code: <folders or types>; takes: <milestones or kind of work>; now: <issues and PRs>`

For example: `changes to by-value and out parameters that a barrier loses on the CPU; code: ParameterChanges,
OutParameterSplit; takes: M1; now: #<n>, PR #<m>`

- Only `now:` changes as the work goes on. A change of the other parts is a new context: it belongs to another chat, unless
  the user says so.
- When the mechanism is fixed and merged, the chat ends. It does not look for other work.
- An issue belongs to the chat whose mechanism causes it, not to the chat whose symptom looks alike.
- A chat that is asked for work outside its context declines and names the chat that holds that context, if it knows one.
- When two chats have to agree on one predicate, one type or one file for their fixes, their contexts overlap: the manager
  gives the shared part to one of them.
