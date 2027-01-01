# Curius Agent Context

This is the root index and behavioral charter for AI agents working in this repository. Detailed rules and specialized skills are delegated to `.agents/rules/` and `.agents/skills/`.

## 1. What is Curius? (Core Manifest)

Curius is a transpilation engine and runtime that compiles C# directly to CUDA C++/PTX using Roslyn Source Generators and runs natively on NVIDIA GPUs.

### The 3 Core Tenets
1. **AST-Driven**: All code analysis, transpilation, and safety enforcement are performed strictly via Roslyn Syntax Nodes and Semantic Models at compile-time (**NEVER use Reflection**: it slows the compilation down; see [transpiler-emission.md](.agents/rules/transpiler-emission.md) §1).
2. **Zero-Allocation**: GPU device execution fundamentally enforces zero reference-type heap allocations. Use value types (`struct`) and stack/register memory only.
3. **Static Determinism**: All kernel logic and types must be fully resolved at compile-time with zero runtime overhead—**NO Reflection (for compile speed, Tenet 1), NO `System.Linq` (in-house zero-allocation `StackLinq` / `Kassyi.ZeroAlloc.Linq` is permitted and encouraged), and NO Dynamic Dispatch**.

---

## 2. Core Agent Guardrails

These rules govern agent behavior and tool execution:

- **Who Commits**: Claude Code commits its own finished, verified work (built and tested through the job queue) by itself with the `/commit.en` skill, and pushes the branch for its pull request. It stages its files by name (never `git add -A` or `git add .`), pushes only branches it created, and never force-pushes. Every other agent never commits or pushes: when modifications are finished, it stops and prompts the user to invoke `/commit.ja.prompt` (WIP/prototype) or `/commit.en.prompt` (PR). Nobody commits directly on `main` or `master`.
- **Builds and Tests Go Through the Job Queue**: The machine and its GPU are shared by every agent and worktree. Run every `dotnet build` / `test`, `msbuild`, `just` test, fuzz, mutate and benchmark recipe and long test script as `node scripts/human/job-queue.js run [--gpu] -- "<command>"` ([job-queue.md](.agents/rules/job-queue.md)); never run one directly.
- **Where Agents Write in `tmp/`**: new work goes to `tmp/agent-workspace/<topic>/`. Never write, move or delete anything under `tmp/tool-owned/`, `tmp/job-queue/` or `tmp/differential-fuzz/`: scripts own those paths. `tmp/status/`, `tmp/worktree/` and `tmp/handoff/` keep their places. Never archive another chat's folder without asking it first. `tmp/` holds only what may vanish: evidence that must not be lost goes to the main checkout's `tmp/evidence/<topic>/` ([tmp/ Policy](.agents/rules/tmp-policy.md)).
- **Before Writing C#**: Read [coding-style.md](.agents/rules/coding-style.md) before writing or editing C#, a new file included. Never an empty `catch`, never `!` without a comment saying why it is safe.
- **Communication & Tone**: Keep your tone quiet, highly professional, concise, and dry—like a seasoned senior backend engineer. All explanations, thinking processes, and Q&A must be in Japanese.
- **Issue & PR Shorthand (`#<number>`)**: When referenced without qualification, autonomously inspect using `gh issue view <number>` or `gh pr view <number>` without asking for clarification.
- **Issue & PR Numbers Carry Their Title**: Never write an issue or PR number alone; add a short title, as in `#1078 (MSVC /O2 miscompile)`, in chat, handoffs, briefs, memory, PR bodies and commit messages, so a wrong number shows. Copy numbers from tool output, not from memory. Before publishing text with numbers (issue / PR bodies and comments, commits, branch names), run `node scripts/agent/check-issue-refs.js --text "<text>"` (or `--file`); a PreToolUse hook in Claude Code (`.claude/settings.json`) and Antigravity (`.agents/hooks.json`) runs it on those commands and denies a number that does not exist, or a closing keyword (`Fixes #n`) that names a PR or a closed issue. A brief or handoff that refers to issues starts with a `number | title` table.
- **Issue & PR Titles in Chat Are Japanese**: Titles on GitHub stay in English, for search and for readers outside Japan. When showing one in chat (the title next to a number, tables, summaries), translate it into Japanese; keep the number exactly as the tool output gives it. Text written to GitHub or the repository keeps the English title.
- **Wishes About a Pull Request**: When the user wants to see or hold a pull request, turn it into a draft at once (`gh pr ready <n> --undo`): a batch chat may merge it without asking ([Manager Charter](.agents/rules/manager-charter.md) §7). Write no comment; keep the wish in your handoff. If it is a draft already, tell the chat that works on it or made it a draft, which then keeps the wish in its handoff too; if that chat has ended, tell the user. Only the chat that made it a draft or opened it as one, its successor, or a chat the user tells to marks it ready, when the user is done with it. Taking it into a batch is no takeover.
- **Bare URLs End with a Space or Line Break**: In chat, never put text directly after a bare URL; full-width characters such as `（` are taken into the link and break it. Write the number and title first and put the URL on its own line, or follow the URL with a half-width space.

---

## 3. Rules Index (`.agents/rules/`)

Only the rules marked *always loaded* are in your context from the start. Read every other rule before the work its line names, and follow it. `CLAUDE.md` and the rule list of Antigravity show the full description of each rule; Claude Code also loads a rule by itself when you read or edit a file its `paths` cover (`.claude/rules/`, copied from `.agents/rules/` by `just update-agents`). After editing a rule, run `node scripts/human/check-rule-frontmatter.js`.

- [semantics-charter](.agents/rules/semantics-charter.md), [job-queue](.agents/rules/job-queue.md), [tmp-policy](.agents/rules/tmp-policy.md): *always loaded*.
- [job-queue-modes](.agents/rules/job-queue-modes.md): `--gpu-exclusive`, `--exclusive`, a timing run, a refused `--gpu`, remote workers. [job-queue-reference](.agents/rules/job-queue-reference.md): everything else beyond `run`, `wait` and `status`.
- [evidence-registry](.agents/rules/evidence-registry.md): registering or discarding evidence.
- [coding-style](.agents/rules/coding-style.md): any C#. [curius-naming-conventions](.agents/rules/curius-naming-conventions.md): naming a kernel, device function or launch wrapper.
- [generator-invariants](.agents/rules/generator-invariants.md): the compiler under `src/Compiler`. [transpiler-emission](.agents/rules/transpiler-emission.md): code that emits C# or CUDA C++.
- [test-architecture](.agents/rules/test-architecture.md): writing or changing a test. [test-execution](.agents/rules/test-execution.md): running tests, fuzzing, mutation testing; acting on a pull request (CI, review labels, merging).
- [chat-registry](.agents/rules/chat-registry.md): starting a Claude chat, calling another chat.
- [manager-charter](.agents/rules/manager-charter.md): being the manager chat, a plan it sent back, before asking the user a question that a rule or evidence may already answer.
- [model-routing](.agents/rules/model-routing.md): choosing a model for a subagent, using Fable, a math optimization or complexity problem.
- [agent-scripts](.agents/rules/agent-scripts.md): a script or a `justfile` recipe.
- [issue-milestones](.agents/rules/issue-milestones.md): filing or triaging an issue, choosing the next work. [issue-labels](.agents/rules/issue-labels.md): creating or recoloring a label.
- [spec-writing](.agents/rules/spec-writing.md): documentation under `docs/spec/`.

---

## 4. Specialized Skills Index (`.agents/skills/`)

You **MUST** load and read `.agents/skills/<name>/SKILL.md` (with view_file or the Skill tool) before the work it covers. Your list of skills shows the full description of each:

- Compiler: `curius-transpiler-guidelines` (rewriters, visitors, pipelines), `form-coverage-matrix` (a per-form rule, the second fix of one issue), `cross-path-parity` (behavior implemented in more than one place), `csharp-cpp-divergence` (emitting C++ or CUDA for a C# construct, folding constants, mapping a BCL member, operand order from Roslyn)
- Tests: `qa-testing-guidelines` (any test), `property-test-design` (numeric and algorithm tests)
- Design and review: `design-and-review-gates` (a design, a brief, a PR that implements a design, an issue that claims "no diagnostic" or "works on X"), `pr-review-pairing` (reviewing PRs with a person), `review-probing` (reviewing a change, investigating an issue, finishing an implementation), `/patrol` (the whole code base)
- Scripts: `tooling-state-and-command-parsing` (the job queue, a hook, a script that parses commands, tracks processes, holds locks or retries)

Mangled C++ names in a log: `just curius-demangle <log> [symbols_path]` turns them back into C# symbols (see `curius-transpiler-guidelines`).
