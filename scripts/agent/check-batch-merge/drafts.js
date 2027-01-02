'use strict';

// Which open drafts a merge would bring into main: unfinished work, or work that the user wants to see or hold. GitHub
// refuses to merge a draft itself, but not a pull request that contains its commits.
//
// The one rule: a commit that the merge shares with a draft is work of the draft, unless the draft took it from another
// open pull request. It did when its first push with that commit also brought a whole head that the other one already had,
// with the commit in it. So a draft stacked on a pull request is free, whatever that one does later, and a draft does not
// get free by merging, rebasing or moving after the merge took its work. What cannot be read counts as work of the draft,
// except a gap in the history of a draft, or a fork that is gone, when nothing of the draft is seen in the merge.
//
// The lists of commits alone cannot tell a draft that is stacked on #1 from one whose work #1 took before the draft merged
// #1 back; the pushes of the branches can. The forms are in the table of self-test-drafts.js.

// The pushes of a branch, oldest first, without its deletions; `gap` says why they are not its whole history up to `head`.
// The order says nothing about a gap: GitHub can list an event twice, and events of one second in any order.
function readHistory(activity, head) {
    const isCommit = oid => !/^0*$/.test(oid);
    const pushes = activity.filter(event => isCommit(event.after));
    const known = new Set(pushes.map(event => event.after));
    const gap = !known.has(head) ? 'its last push is missing'
        : activity.some(event => isCommit(event.before) && !known.has(event.before)) ? 'an earlier push is missing' : null;
    return { pushes, gap };
}

// The part of `commits`, a map of commits to their parents, that `oid` holds: itself and its ancestors.
function withAncestors(oid, commits) {
    const found = new Map();
    for (const next = [oid]; next.length > 0;) {
        const commit = next.pop();
        if (!commits.has(commit) || found.has(commit)) continue;
        found.set(commit, commits.get(commit));
        next.push(...commits.get(commit));
    }
    return found;
}

// Whether the draft took `commit` from another pull request. `pushes` are those of the draft, each with `commits`, what it
// brought that is not in main; `others` are the pushes of the other open pull requests.
function isTaken(commit, pushes, others) {
    const first = pushes.find(push => push.commits.has(commit));
    // At the same time, two branches with the same head may have got it from each other
    return others.some(({ at, after }) => (after === first.after ? at < first.at : at <= first.at)
        && withAncestors(after, first.commits).has(commit));
}

// The commits of `pr` that are work of `draft`: { shared: [oid] }, with `unread` (why) when that is not known. `github` is
//   activity(pr): the pushes of its branch [{ at, before, after }], oldest first
//   commitsSinceMain(oid): the commits up to `oid` that main does not have, as a map to their parents
async function workOf(draft, pr, open, github) {
    const inMerge = new Set(pr.commits);
    if (inMerge.has(draft.head)) return { shared: draft.commits.filter(oid => inMerge.has(oid)), whole: true };
    const listed = draft.commits.filter(oid => inMerge.has(oid));
    let seen = listed;
    // Nobody can push to a fork that is gone, and a draft left over from one must not stop every merge
    if (listed.length === 0 && draft.branch === null) return { shared: [] };
    try {
        // Read for every draft: a commit leaves the list of a pull request by a forced push, also by one before it was
        // opened, and by a change of its base
        const activity = await github.activity(draft);
        // A gap in the history of a draft that has nothing in the merge must not stop every merge: it stays
        const heads = activity.flatMap(({ before, after }) => [before, after]);
        seen = [...new Set([...listed, ...heads.filter(oid => inMerge.has(oid))])];
        if (seen.length === 0) return { shared: [] };
        const { pushes, gap } = readHistory(activity, draft.head);
        if (gap !== null) throw new Error(`the history of its branch is not complete: ${gap}`);
        const latest = await github.commitsSinceMain(draft.head);
        const brought = await Promise.all(pushes.map(async push => ({
            ...push,
            commits: latest.has(push.after) ? withAncestors(push.after, latest) : await github.commitsSinceMain(push.after),
        })));
        const shared = [...new Set(brought.flatMap(push => [...push.commits.keys()]))].filter(oid => inMerge.has(oid));
        if (shared.length === 0) return { shared };
        const others = await Promise.allSettled(open.filter(other => other !== draft).map(other => github.activity(other)));
        const work = shared.filter(oid => !isTaken(oid, brought, others.flatMap(({ value }) => value || [])));
        // The pushes of another one can only take commits away from the draft
        const failed = others.find(({ status }) => status === 'rejected');
        return work.length > 0 && failed !== undefined ? { shared: work, unread: failed.reason.message } : { shared: work };
    } catch (error) {
        return { shared: seen, unread: error.message };
    }
}

// The open drafts whose work is in `pr`: [{ draft, shared, whole, unread }].
async function findDrafts(pr, open, github) {
    const drafts = open.filter(other => other !== pr && other.draft);
    const works = await Promise.all(drafts.map(draft => workOf(draft, pr, open, github)));
    return works.map((work, i) => ({ draft: drafts[i], ...work }))
        .filter(({ shared, unread }) => shared.length > 0 || unread !== undefined);
}

module.exports = { findDrafts };
