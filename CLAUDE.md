<!-- BEGIN Antigravity global AGENTS MANAGED -->
@AGENTS.md

Rules read on demand: read the file before the work its description names, and follow it.
(.claude/rules/ holds the rules loaded at start and those loaded with the files their paths cover.)
- .agents/rules/agent-scripts.md: Read before writing or changing a script under scripts/ or .agents/, or a justfile recipe - language, folders, conventions, and the catalog of scripts.
- .agents/rules/agent-tool-mapping.md: Read before following a workflow or skill written with Antigravity tool names, or before starting a subagent - the tool name mapping and when delegating is worth it.
- .agents/rules/chat-registry.md: Read when starting a Claude chat or when asked to call another chat - the registry of chats in tmp/status, the first-reply topic confirmation, the names of chats, resolving a call name to a session before SendMessage.
- .agents/rules/coding-style.md: Read before writing or editing any C# - no empty catch, no null-forgiving operator, naming, zero allocation, the StackLinq policy, kernel files.
- .agents/rules/curius-naming-conventions.md: Read before naming a kernel, a device function or a generated launch wrapper in C# - suffixes, no underscores or prefixes.
- .agents/rules/evidence-registry.md: Read before putting a folder into tmp/evidence/, before listing, discarding or emptying evidence there, or before saving a version of an IR design or looking one up - the register command, the discard conditions, the approvals each step needs, the folder of the IR designs.
- .agents/rules/generator-invariants.md: Read before changing the compiler under src/Compiler - diagnostics, original spans, struct guards, ref/out, design-time I/O, evaluation order.
- .agents/rules/issue-labels.md: Read before creating or recoloring a GitHub label - three tiers by style, one hue family per label, the dark-mode check.
- .agents/rules/issue-milestones.md: Read before filing or triaging an issue, choosing a milestone, or picking what to work on next - milestones M1 to M5 and Future, how to assign one, the order of work.
- .agents/rules/job-queue-modes.md: Read before a benchmark or timing measurement, before --gpu-exclusive, --exclusive, --local or --remote, when a CPU test run needs this machine (Windows, MSVC, local files), or when run --gpu refuses a command - who shares the GPU, who holds it alone, remote workers.
- .agents/rules/job-queue-reference.md: Read before using the job queue beyond run, wait and status - ordering, --after dependencies, moves, pause, slots and memory budgets, GPU turns, scheduler restarts, the hook rules.
- .agents/rules/manager-charter.md: Read when you are the manager chat, when the manager sends a plan back, or before asking the user a question that a rule, a decision or evidence may already answer - duties and authority of the manager, what goes to the user.
- .agents/rules/model-routing.md: Read before choosing a model for a subagent, using Fable, or meeting a math optimization or complexity problem to hand to the user.
- .agents/rules/spec-writing.md: Read before writing or editing documentation under docs/spec/ - paragraph length, code-first snippets, user-facing vs compiler internals split, flat lookup tables, and the MSDN API page template.
- .agents/rules/test-architecture.md: Read before writing or changing a test - test tiers, snapshot rules, test attributes and names, the test analyzers, the APIs banned in tests.
- .agents/rules/test-execution.md: Read before running tests, fuzzing or mutation testing, or acting on a pull request (CI, review labels, merging) - just recipes, GPU fault tests, memory budgets, CI.
- .agents/rules/transpiler-emission.md: Read before changing code that emits C# or CUDA C++ - no reflection, SourceWriter and scoped brackets, dense output, plan then emit.
<!-- END Antigravity global AGENTS MANAGED -->
