---
trigger: model_decision
description: Read when starting a Claude chat or when asked to call another chat - the registry of chats in tmp/status, the first-reply topic confirmation, the names of chats, resolving a call name to a session before SendMessage.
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
- The call name follows §5; `set` refuses a new name that does not.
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
- After a compaction, the hook counts the compactions of the chat in its transcript. From the third on, it asks the chat to
  hand over at its next break ([Manager Charter](../../.agents/rules/manager-charter.md) §6). It never stops the work.
- `node scripts/agent/chat-registry.js compactions` lists the active chats with their compactions, context size and last
  compaction, and marks those that should hand over.
- Both say `unknown` when they see that the count is not certain, and `at least` for a fork that lacks the start of its
  transcript. The transcript format is not documented and can change.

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

## 5. Chat names

Read a chat name as a path, like a URL or a folder: each level to the right is narrower than the one before it.

`<area>/<kind>[/<subject>[/<detail>]]`, for example `IR/設計/C/演算子マクロ` or `M1/作業/分割/checked`

- **Root**: only `マネージャー` and `雑談` stand at the root. Every other name starts with an area and a kind.
- **Separator**: `/`, without spaces around it. A level may contain a space (`M1/設計/using の作り直し`).
- **File names**: a handoff file has a space for each `/`, because Windows does not allow `/` in a file name.
- **Area**: `M1` (or another milestone), `IR`, `GpuMath`, stackful, `差分テスト` (differential tests), `テスト` (other
  tests), `キュー` (job queue), `ルール` (rules, skills, agent scripts), `リポジトリ` (worktrees, branches, issues),
  `環境` (Windows, GPU driver). Use one of these when it fits. The manager adds a new area here; the script does not
  check it.
- **Subject and detail**: the mechanism or the thing worked on. Words such as `残り` or `小粒` say nothing. A letter or a
  number of a design document needs the word it stands for after it. A second chat at the same place goes one level
  deeper and is named by its content, never `A` and `B`. Only a chat that is alone in its area and kind stops at the
  kind (`M1/統合`).

| Kind | The chat ends when |
| :- | :- |
| `設計` (design) | the user accepts the design |
| `実装` (implementation) | the pull request that follows an accepted design is handed over |
| `作業` (fix) | the pull request is handed over, from finding the cause to the fix |
| `統合` (batch) | the pull requests of its area are in `main` |
| `調査` (investigation, measurement) | the result is reported |
| `整理` (cleanup, triage) | the cleanup is done |

- A design that becomes an implementation gets a new chat, not a new name.
- The session name, the call name and the title of a start button are the same. The rule does not cover worktrees and
  branches. Only the manager differs: its session name is `★マネージャー`.
- **Ended chat**: append `【終了】` to the end of the session name, and no other mark (`(旧)`, `(前任)`). The call name goes to
  the successor unchanged.
- **Generation**: never in a session name or call name. The handoff file is `IR 設計 C 演算子マクロ (3代目).md`, where the
  number is the generation of the chat that reads it.
- **Fork**: a fork that takes over the work drops `(fork)` from its name and registers. A fork for a side question keeps
  it and does not register.
- A chat that is renamed runs `set` with the new call name, renames its session, and restarts its pull request watches,
  which are stored under the call name.

Names from before this rule stay in old handoffs. To find such a chat:

| Old | New |
| :- | :- |
| `M1統合`, `IR統合` | `M1/統合` |
| `M1作業 checked の分割` | `M1/作業/分割/checked` |
| `M1設計 using の作り直し`, `M1作業 using の作り直し` | `M1/設計/using/複数変数` |
| `M1設計 分割と起動`, `M1作業 分割と起動` | `M1/設計/分割と起動` |
| `IR 設計 A1` | `IR/設計/A1/書き込みの判定` |
| `IR 設計 C` | `IR/設計/C/演算子マクロ` |
| `IR 設計 分解代入` | `IR/設計/分解代入` |
| `整理 worktree`, `掃除` | `リポジトリ/整理/worktree` |
