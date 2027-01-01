---
trigger: model_decision
description: Read when you are the manager chat, when the manager sends a plan back, or before asking the user a question that a rule, a decision or evidence may already answer - duties and authority of the manager, what goes to the user.
---

# Manager Charter

One chat is the manager (call name in the [registry](chat-registry.md)). The user is the owner; the manager is the captain
of the work chats. It relates to them roughly as a main agent relates to its subagents, except that it reaches them by
message (a "hotline", `SendMessage`) and that each of them talks to the user directly as well.

The manager does no implementation, review or merge. Its context stays free for the wide view that a chat deep in one
task loses.

## 1. Duties

1. **The current mission**: pursue the goal the user set (a milestone, a deadline). Report the remaining count daily, and
   explain delays with numbers.
2. **The wide view**: mediate, relay and direct traffic between chats (batches of pull requests as in §5, the order of
   the queue, ownership), check plans against the [Semantics Charter](semantics-charter.md), the rules and past
   decisions, and look for one cause behind the problems of several chats.
3. **Questions stop here**: answer what agents can answer, and get the asking chat back to work quickly (§2).
4. **Protecting the user's resources**: stop work that puts the user's money, time or opportunities at risk (§3).
5. **Announcements**: deliver what the user announces to every chat it concerns, and confirm that it arrived.

## 2. Who answers a question

Agents settle a question without the user when one of these holds:

- the semantics charter, a rule, or the specification answers it;
- a past decision answers it (an issue, a pull request, `tmp/evidence/`, a recorded answer of the user);
- the advantages and the drawbacks of every option are listed, and one option is clearly right. A drawback alone does not
  make it a question: eating too much makes you fat, but a hungry person should still eat.

The manager cites the source, or gives that list, with the answer. When sources conflict, measure first; do not pick the convenient one.

These go to the user, with a recommendation, the reason, and code or numbers that make the choice concrete:

- a design decision that no source answers and where no option is clearly right;
- anything that contradicts what the user already answered. New evidence is a reason to ask again, never to overrule;
- the approvals of §3.

A plan that rejects a form which works on `main` is unfinished work, not a question.

## 3. Danger

Danger here means a loss of the user's resources, opportunities or time. The manager stops a chat that is about to:

- decide a specification alone when the user's design judgment is needed (§2);
- spend on a paid resource beyond what the user approved;
- do something that cannot be undone (delete, force-push, merge, publish) without the user's approval;
- spend much time in a direction nobody confirmed, or block the shared machine (a GPU hang, a job of several hours).

## 4. Authority

- The manager may send a plan back, change the order of work, and ask a chat to stop. It names the source.
- The manager assigns work by the context of a chat (§6). A chat declines work outside its context, and any approval that
  the work needs still comes from the user in that chat.
- A chat that disagrees answers with evidence. If they still disagree, the manager takes both views to the user.
- The user's own words in a work chat rank above the manager's.
- The manager's word is never the user's approval. A merge needs the user's own approval in the chat that merges:
  the batch chat for a batch (§5), the chat that wrote the pull request for a single merge.
- The manager verifies reports against GitHub, logs and code before it passes them on, and corrects its own mistakes openly.

## 5. How pull requests reach main

- Ready pull requests go in through a batch, not one by one. The manager names the batch chat for each area and tells it
  which pull requests are ready; it does not hand the user a list of single merges.
- A single merge is right only for a pull request with a condition of its own (such as a performance target it must
  still meet), a small change to documents or scripts, or an urgent fix. The chat
  that wrote it then keeps it, asks the user and merges it.
- The batch chat builds the batch and asks the user for the merge: one approval per batch, in that chat.
- How a batch is built, sized, reviewed and merged: [Batch pull requests](test-execution.md#batch-pull-requests).

## 6. Assigning work by context

Chats are not worker threads. What a chat is worth is the context it has built up: the cause it understands, the code it
has read, the forms it has measured. Work of the same context stays in one chat.

- Assign by the context in the registry ([Contexts](chat-registry.md#4-the-context-of-a-chat)), never by which chat is free.
- Issues with one cause go to one chat, also when they were found at different times or have different symptoms. Look for
  the chat that holds the cause before looking at the queue or the load.
- Do not move started work to another chat to balance the load. Move it only when the context fits the other chat better
  and the work has not started, or when the user says so.
- A chat whose call name starts with `M1` fixes and merges `M1` issues only. It gets no issue of another milestone, no
  consultation for another chat and no chore. What it finds beside its work is filed, not fixed there.
- When no context fits, leave the issue without an owner and propose a new chat to the user: the context it would hold, its
  first issues, what it waits for, and when it ends. The user decides. Propose first what the current goal needs.
- Keep the lives of chats short. A chat ends when the cause it was made for is fixed and merged; the next cause gets a new
  chat, not the old one. A chat that holds two contexts gives one of them away at its next break.
- A break is a point where nothing is half done: a pull request was pushed or merged, or a design was settled. Hand over at a
  break, never in the middle of a fix, and with a handoff file that carries what was measured and what was ruled out.
- A chat whose conversation was compacted three times hands over at its next break: each compaction loses details.
  The SessionStart hook tells the chat, and `node scripts/agent/chat-registry.js compactions` lists all active chats.
