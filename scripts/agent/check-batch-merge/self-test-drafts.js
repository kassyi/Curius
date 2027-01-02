'use strict';

// The forms of a draft in a merge, as a table: what the draft did, how the merge got its commits, and what is merged. Every
// row runs on a history made up in memory and, when GitHub answers in full, also on that of real merges and rebases in a
// temporary git repository, with the pushes and lists that GitHub would report for them.

const assert = require('assert');
const fs = require('fs');
const os = require('os');
const path = require('path');
const { execFile } = require('child_process');
const { findDrafts } = require('./drafts.js');

const none = '0'.repeat(40);
const emptyTree = '4b825dc642cb6eb9a060e54bf8d69288fbee4904';

// Commits as a map to their parents
function memoryCommits() {
    const parents = new Map([['m0', []]]);
    const create = (...from) => {
        const oid = `c${parents.size}`;
        parents.set(oid, from);
        return oid;
    };
    const since = (oid, main) => {
        const walk = (start, skip) => {
            const found = new Map();
            for (const next = [start]; next.length > 0;) {
                const at = next.pop();
                if (found.has(at) || skip.has(at)) continue;
                found.set(at, parents.get(at));
                next.push(...parents.get(at));
            }
            return found;
        };
        return walk(oid, walk(main, new Map()));
    };
    return {
        root: async () => 'm0',
        commit: async head => create(head),
        merge: async (head, other) => create(head, other),
        rebase: async (head, main) => [...since(head, main)].reduce(base => create(base), main),
        since: async (oid, main) => since(oid, main),
    };
}

// The same by git itself, in a repository of its own
function gitCommits(dir) {
    let time = 1700000000;
    const git = (...args) => new Promise((resolve, reject) => {
        const date = `${++time} +0000`; // so that no two commits are the same
        const env = {
            ...process.env, GIT_CONFIG_GLOBAL: path.join(dir, 'no-config'), GIT_CONFIG_NOSYSTEM: '1',
            GIT_AUTHOR_NAME: 'a', GIT_AUTHOR_EMAIL: 'a@b.c', GIT_COMMITTER_NAME: 'a', GIT_COMMITTER_EMAIL: 'a@b.c', GIT_AUTHOR_DATE: date, GIT_COMMITTER_DATE: date,
        };
        execFile('git', args, { cwd: dir, env, windowsHide: true }, (error, stdout, stderr) => {
            if (error) reject(new Error(`git ${args.join(' ')}: ${stderr || error.message}`));
            else resolve(stdout.trim());
        });
    });
    const add = (...from) => git('commit-tree', emptyTree, '-m', 'x', ...from.flatMap(oid => ['-p', oid]));
    const at = head => git('update-ref', '--no-deref', 'HEAD', head); // every tree is empty
    return {
        root: async () => {
            await git('init', '-q');
            fs.writeFileSync(path.join(dir, 'no-config'), '');
            await git('hash-object', '-t', 'tree', '-w', 'no-config'); // an empty file
            return add();
        },
        commit: head => add(head),
        merge: async (head, other) => {
            await at(head);
            await git('merge', '-q', '--no-ff', '-m', 'x', other);
            return git('rev-parse', 'HEAD');
        },
        rebase: async (head, main) => {
            await at(head);
            await git('rebase', '-q', main);
            return git('rev-parse', 'HEAD');
        },
        since: async (oid, main) => new Map((await git('rev-list', '--parents', oid, `^${main}`)).split('\n')
            .filter(line => line !== '').map(line => line.split(' ')).map(([commit, ...from]) => [commit, from])),
    };
}

// The branches, pushes and pull requests over such commits. `pushed` has what GitHub knows, one step of time per push.
async function createWorld(commits) {
    const heads = { main: await commits.root() };
    const pushed = new Map();
    const prs = new Map();
    const calls = [];
    let time = 0;
    const now = () => String(time).padStart(3, '0');
    const world = {
        broken: {}, // what fails: gap, late, twice, gone, activity, lost (commits that cannot be read)
        calls,
        at: branch => heads[branch],
        branch: (name, from = 'main') => { heads[name] = heads[from] || from; },
        commit: async branch => { heads[branch] = await commits.commit(heads[branch]); },
        merge: async (branch, other) => { heads[branch] = await commits.merge(heads[branch], heads[other] || other); },
        fastForward: (branch, other) => { heads[branch] = heads[other]; },
        rebase: async branch => {
            await world.commit('main');
            heads[branch] = await commits.rebase(heads[branch], heads.main);
        },
        push: async (...branches) => {
            time++;
            for (const branch of branches) {
                const before = pushed.get(branch) || { events: [] };
                const after = heads[branch];
                const last = before.events.length === 0 ? none : before.events[before.events.length - 1].after;
                const listed = await commits.since(after, heads.main);
                pushed.set(branch, { events: [...before.events, { at: now(), before: last, after }], listed });
            }
        },
        remove: branch => {
            time++;
            const { events, listed } = pushed.get(branch);
            const before = events[events.length - 1].after;
            pushed.set(branch, { events: [...events, { at: now(), before, after: none }], listed });
        },
        // The list of a pull request with another base holds no commit of that base
        listAgainst: async (branch, base) => {
            pushed.get(branch).listed = await commits.since(heads[branch], heads[base]);
        },
        // A branch with one commit, pushed, and its pull request
        start: async (number, { draft = false, from = 'main', push = true } = {}) => {
            world.branch(`b${number}`, from);
            await world.commit(`b${number}`);
            if (push) await world.push(`b${number}`);
            prs.set(number, { draft });
        },
        work: async branch => {
            await world.commit(branch);
            await world.push(branch);
        },
        take: async (number, others, options) => { // a batch
            world.branch(`b${number}`);
            for (const other of others) await world.merge(`b${number}`, other);
            await world.push(`b${number}`);
            prs.set(number, { draft: false, ...options });
        },
        propose: (number, draft = false) => prs.set(number, { draft }),
        close: number => prs.delete(number),
        open: () => [...prs].map(([number, { draft }]) => {
            const { events, listed } = pushed.get(`b${number}`);
            return {
                number, title: `change ${number}`, draft, base: 'main', head: events[events.length - 1].after,
                commits: [...listed.keys()].reverse(), branch: world.broken.gone === number ? null : { repo: 'o/n', ref: `b${number}` },
            };
        }),
        github: {
            activity: async ({ number }) => {
                calls.push(`activity ${number}`);
                if (world.broken.activity === number || world.broken.gone === number) throw new Error('HTTP 502');
                const { events } = pushed.get(`b${number}`);
                if (world.broken.twice === number) return [events[0], ...events];
                if (world.broken.gap === number) return events.slice(1);
                return world.broken.late === number ? events.slice(0, -1) : events;
            },
            commitsSinceMain: async oid => {
                calls.push('commits');
                if ((world.broken.lost || []).includes(oid)) throw new Error('HTTP 404');
                return commits.since(oid, heads.main);
            },
        },
    };
    return world;
}

// A batch #9 of the ready #1 and #3 and the draft #2
async function taken(w) {
    await w.start(1);
    await w.start(3);
    await w.start(2, { draft: true });
    await w.take(9, ['b1', 'b2', 'b3']);
}

// The ready #1 took the draft #2, and the batch #9 took #1 and #3
async function takenThroughReady(w) {
    await w.start(2, { draft: true });
    await w.start(1);
    await w.merge('b1', 'b2');
    await w.push('b1');
    await w.start(3);
    await w.take(9, ['b1', 'b3']);
}

// The ready #1 took the first of two commits that the draft #2, which began at #1, pushed together; then #2 dropped both
async function takenFromTheMiddle(w) {
    await w.start(1);
    w.branch('first', 'b1');
    w.branch('b2', 'b1');
    await w.push('b2');
    await w.commit('b2');
    w.branch('middle', 'b2');
    await w.work('b2');
    w.branch('old', 'b2');
    await w.merge('b1', 'middle');
    await w.push('b1');
    w.branch('b2', 'first');
    await w.work('b2');
    w.propose(2, true);
}

// A batch #9 of the ready #1 and #3
async function readyBatch(w) {
    await w.start(1);
    await w.start(3);
    await w.take(9, ['b1', 'b3']);
}

// [what happened, the drafts to find, the history, the pull request that is merged (9)]
const rows = [
    // The merge took the draft itself; then the draft ...
    ['stayed', [2], taken],
    ['got a commit', [2], async w => { await taken(w); await w.work('b2'); }],
    ['merged the batch', [2], async w => { await taken(w); await w.merge('b2', 'b9'); await w.push('b2'); }],
    ['was moved forward to the batch and got a commit', [2], async w => {
        await w.start(2, { draft: true });
        await w.start(1);
        w.branch('b9', 'b2'); // a batch that starts at the draft, so that the draft can be moved forward to it
        await w.merge('b9', 'b1');
        await w.push('b9');
        w.propose(9);
        w.fastForward('b2', 'b9');
        await w.push('b2');
        await w.work('b2');
    }],
    ['merged another pull request of the batch', [2], async w => {
        await taken(w);
        await w.merge('b2', 'b1');
        await w.push('b2');
    }],
    ['was rebased', [2], async w => { await taken(w); await w.rebase('b2'); await w.push('b2'); }],
    ['got a commit and was rebased', [2], async w => {
        await taken(w);
        await w.work('b2');
        await w.rebase('b2');
        await w.push('b2');
    }],
    ['was started again from main', [2], async w => { await taken(w); w.branch('b2'); await w.work('b2'); }],
    ['was rebased, merged alone with its old commits', [2], async w => {
        await w.start(2, { draft: true });
        await w.start(1, { from: 'b2' });
        await w.rebase('b2');
        await w.push('b2');
    }, 1],
    ['was rebased, then opened again as a draft', [2], async w => {
        await taken(w);
        w.close(2);
        await w.rebase('b2');
        await w.push('b2');
        w.propose(2, true);
    }],
    ['got a commit, its branch was deleted and pushed again from main', [2], async w => {
        await taken(w);
        w.remove('b2');
        w.branch('b2');
        await w.work('b2');
    }],
    ['got a commit and the batch as its base', [2], async w => {
        await taken(w);
        await w.work('b2');
        await w.listAgainst('b2', 'b9');
    }],
    ['lost a commit from the middle of a push that a ready one took', [2], takenFromTheMiddle, 1],
    // The merge has it through a ready pull request
    ['taken by a ready one, stayed', [2], takenThroughReady],
    ['taken by a ready one, got a commit', [2], async w => { await takenThroughReady(w); await w.work('b2'); }],
    ['taken by a ready one and merged that one back', [2], async w => {
        await takenThroughReady(w);
        await w.merge('b2', 'b1');
        await w.push('b2');
    }],
    ['taken by a ready one and moved forward to it', [2], async w => {
        await takenThroughReady(w);
        w.fastForward('b2', 'b1');
        await w.work('b2');
    }],
    ['a ready one is stacked on it', [2], async w => {
        await w.start(2, { draft: true });
        await w.start(1, { from: 'b2' });
        await w.work('b2');
    }, 1],
    ['a ready one is stacked on it, and it merged that one', [2], async w => {
        await w.start(2, { draft: true });
        await w.start(1, { from: 'b2' });
        await w.merge('b2', 'b1');
        await w.push('b2');
        await w.start(3);
        await w.take(9, ['b1', 'b3']);
    }],
    ['a ready one is stacked on it and was pushed first', [2], async w => {
        await w.start(2, { draft: true, push: false });
        await w.start(1, { from: 'b2' });
        await w.push('b2');
        await w.work('b2');
    }, 1],
    ['a ready one is stacked on it, pushed first, and it merged that one', [2], async w => {
        await w.start(2, { draft: true, push: false });
        await w.start(1, { from: 'b2' });
        await w.push('b2');
        await w.merge('b2', 'b1');
        await w.push('b2');
    }, 1],
    ['a ready one is stacked on a commit in its middle and was pushed first', [2], async w => {
        await w.start(2, { draft: true, push: false });
        await w.start(1, { from: 'b2' });
        await w.work('b2');
    }, 1],
    ['a ready one is stacked on it, both pushed at once', [2], async w => {
        await w.start(2, { draft: true, push: false });
        await w.start(1, { from: 'b2', push: false });
        await w.push('b1', 'b2');
        await w.work('b2');
    }, 1],
    ['a ready one has the same commits, both pushed at once', [2], async w => {
        await w.start(2, { draft: true, push: false });
        w.branch('b1', 'b2');
        await w.push('b1', 'b2');
        w.propose(1);
        await w.work('b1');
        await w.work('b2');
    }, 1],
    ['has a ready one as its base, which took an older head', [2], async w => {
        await w.start(1);
        await w.start(2, { draft: true, from: 'b1' });
        await w.merge('b1', 'b2');
        await w.push('b1');
        await w.work('b2');
        await w.listAgainst('b2', 'b1');
    }, 1],
    // The same histories as when the ready one is stacked on the draft, so nobody can tell
    ['stacked on a commit in the middle of a ready one', [2], async w => {
        w.branch('b1');
        await w.commit('b1');
        await w.start(2, { draft: true, from: 'b1', push: false });
        await w.work('b1');
        await w.push('b2');
        w.propose(1);
    }, 1],
    ['stacked on a ready one and pushed first', [2], async w => {
        await w.start(1, { push: false });
        await w.start(2, { draft: true, from: 'b1' });
        await w.push('b1');
    }, 1],
    // The draft is stacked on what is merged: its own work stays out
    ['stacked on a ready one', [], async w => { await readyBatch(w); await w.start(2, { draft: true, from: 'b1' }); }],
    ['stacked on a ready one with several commits that took other work', [], async w => {
        await w.start(1);
        w.branch('side');
        await w.commit('side');
        await w.merge('b1', 'side');
        await w.push('b1');
        await w.start(3);
        await w.take(9, ['b1', 'b3']);
        await w.start(2, { draft: true, from: 'b1' });
    }],
    ['stacked on a ready one, both pushed at once', [], async w => {
        await w.start(1, { push: false });
        await w.start(2, { draft: true, from: 'b1', push: false });
        await w.push('b1', 'b2');
    }, 1],
    ['merged a ready one into it', [], async w => {
        await readyBatch(w);
        await w.start(2, { draft: true });
        await w.merge('b2', 'b1');
        await w.push('b2');
    }],
    ['stacked on an older head of a ready one', [], async w => {
        await w.start(1);
        await w.start(2, { draft: true, from: 'b1' });
        await w.work('b1');
        await w.start(3);
        await w.take(9, ['b1', 'b3']);
    }],
    ['rebased, then stacked on a ready one', [], async w => {
        await readyBatch(w);
        await w.start(2, { draft: true });
        await w.rebase('b2');
        await w.push('b2');
        await w.merge('b2', 'b1');
        await w.push('b2');
    }],
    ['stacked on a ready one, its branch was deleted and pushed again', [], async w => {
        await w.start(1);
        await w.start(2, { draft: true, from: 'b1' });
        w.remove('b2');
        await w.push('b2');
    }, 1],
    ['stacked on the batch', [], async w => { await readyBatch(w); await w.start(2, { draft: true, from: 'b9' }); }],
    ['stacked on another draft in the batch', [4], async w => {
        await w.start(1);
        await w.start(4, { draft: true });
        await w.take(9, ['b1', 'b4']);
        await w.start(2, { draft: true, from: 'b4' });
    }],
    ['stacked on a pull request that landed in main after the last pushes', [], async w => {
        await w.start(5);
        await w.start(1, { from: 'b5' });
        await w.start(2, { draft: true, from: 'b5' });
        w.fastForward('main', 'b5');
        w.close(5);
    }, 1],
    // The draft is a batch itself
    ['a draft batch took the ready one', [], async w => {
        await w.start(1);
        await w.start(3);
        await w.take(2, ['b1', 'b3'], { draft: true });
    }, 1],
    ['a draft batch took an older head of the ready one', [], async w => {
        await w.start(1);
        await w.start(3);
        await w.take(2, ['b1', 'b3'], { draft: true });
        await w.work('b1');
    }, 1],
    ['a draft batch took the ready one before its rebase', [], async w => {
        await w.start(1);
        await w.start(3);
        await w.take(2, ['b1', 'b3'], { draft: true });
        await w.rebase('b1');
        await w.push('b1');
    }, 1],
    ['a draft batch took the same ready ones as the batch', [], async w => {
        await w.start(1);
        await w.start(3);
        await w.take(2, ['b1', 'b3'], { draft: true });
        await w.work('b1');
        await w.take(9, ['b1', 'b3']);
    }],
    ['the batch is built on a draft batch', [2], async w => {
        await w.start(1);
        await w.start(3);
        await w.take(2, ['b1', 'b3'], { draft: true });
        await w.start(9, { from: 'b2' });
        await w.work('b2');
    }],
    // The commits come from a closed pull request, a draft or not: nobody can tell whose work they are now
    ['continues a closed one that the batch took', [2], async w => {
        await w.start(5);
        await w.start(1);
        await w.take(9, ['b5', 'b1']);
        w.close(5);
        await w.start(2, { draft: true, from: 'b5' });
    }],
    ['stands beside a ready one on a closed one', [2], async w => {
        await w.start(5);
        await w.start(1, { from: 'b5' });
        await w.start(2, { draft: true, from: 'b5' });
        w.close(5);
    }, 1],
    ['a draft batch took a ready one that continues a closed one', [], async w => {
        await w.start(5);
        await w.start(1, { from: 'b5' });
        w.close(5);
        await w.take(2, ['b1'], { draft: true });
        await w.work('b1');
    }, 1],
];

// The same where GitHub does not say all
const unreadRows = [
    ['the history of the draft has a gap', [2], async w => {
        await w.start(1);
        await w.start(2, { draft: true, from: 'b1' });
        await w.work('b2');
        w.broken.gap = 2;
    }, 1],
    ['the last push of a rebased draft is not listed yet', [2], async w => {
        await taken(w);
        await w.rebase('b2');
        await w.push('b2');
        w.broken.late = 2;
    }],
    ['the first push of a rebased draft that the batch took is missing', [2], async w => {
        await taken(w);
        await w.rebase('b2');
        await w.push('b2');
        w.broken.gap = 2;
    }],
    ['the first push of a draft that has nothing in the merge is missing', [], async w => {
        await readyBatch(w);
        await w.start(2, { draft: true });
        await w.work('b2');
        w.broken.gap = 2;
    }],
    ['a push of the draft is listed twice', [], async w => {
        await w.start(1);
        await w.start(2, { draft: true, from: 'b1' });
        w.broken.twice = 2;
    }, 1],
    ['the history of an unrelated ready one cannot be read', [], async w => {
        await w.start(1);
        await w.start(7);
        await w.start(2, { draft: true, from: 'b1' });
        w.broken.activity = 7;
    }, 1],
    ['the history of a rebased draft cannot be read', [2], async w => {
        await readyBatch(w);
        await w.start(2, { draft: true });
        await w.rebase('b2');
        await w.push('b2');
        w.broken.activity = 2;
    }],
    ['the history of the one it is stacked on cannot be read', [2], async w => {
        await w.start(1);
        await w.start(2, { draft: true, from: 'b1' });
        w.broken.activity = 1;
    }, 1],
    ['the commits of the draft cannot be read', [2], async w => {
        await w.start(1);
        await w.start(2, { draft: true, from: 'b1' });
        w.broken.lost = [w.at('b2')];
    }, 1],
    ['lost such a commit, and that push cannot be read', [2], async w => {
        await takenFromTheMiddle(w);
        w.broken.lost = [w.at('old')];
    }, 1],
    ['its fork is gone, and it has nothing in the merge', [], async w => {
        await readyBatch(w);
        await w.start(2, { draft: true });
        w.broken.gone = 2;
    }],
    ['its fork is gone, and it is stacked on a ready one', [2], async w => {
        await w.start(1);
        await w.start(2, { draft: true, from: 'b1' });
        w.broken.gone = 2;
    }, 1],
    ['an old head of the draft is gone', [2], async w => {
        await w.start(1);
        await w.start(2, { draft: true });
        w.broken.lost = [w.at('b2')];
        w.branch('b2', 'b1');
        await w.work('b2');
    }, 1],
];

async function checkRow(row, commits) {
    const [name, expected, history, number = 9] = row;
    const world = await createWorld(commits);
    await history(world);
    const open = world.open();
    const found = await findDrafts(open.find(pr => pr.number === number), open, world.github);
    assert.deepStrictEqual(found.map(entry => entry.draft.number), expected, name);
    // A row that only ends well because something could not be read tests nothing
    assert.ok(found.every(entry => (entry.unread !== undefined) === unreadRows.includes(row)), `${name}: ${found[0]?.unread}`);
    return { found, calls: world.calls };
}

async function checkWithGit(row) {
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'check-batch-merge-'));
    try {
        await checkRow(row, gitCommits(dir));
    } finally {
        fs.rmSync(dir, { recursive: true, force: true });
    }
}

// Runs the rows in git, a few at a time; returns what failed
async function checkAllWithGit() {
    const waiting = [...rows];
    const failures = [];
    await Promise.all(Array.from({ length: 12 }, async () => {
        for (let row = waiting.shift(); row !== undefined; row = waiting.shift()) {
            await checkWithGit(row).catch(error => failures.push(`${row[0]}: ${error.message}`));
        }
    }));
    return failures;
}

const draftCases = {
    ...Object.fromEntries([...rows, ...unreadRows].map(row => [`draft: ${row[0]}`, () => checkRow(row, memoryCommits())])),
    'the same drafts are found in the histories of a git repository': async () => {
        assert.deepStrictEqual(await checkAllWithGit(), []);
    },
    'a denial for a gap names the commits that were seen': async () => {
        const row = unreadRows.find(([name]) => name === 'the first push of a rebased draft that the batch took is missing');
        const { found } = await checkRow(row, memoryCommits());
        assert.strictEqual(found[0].shared.length, 1);
    },
    'a draft that has nothing in the merge costs one question': async () => {
        const calls = async history => (await checkRow(['calls', [], history], memoryCommits())).calls;
        const unrelated = async w => { await readyBatch(w); await w.start(2, { draft: true }); };
        assert.deepStrictEqual(await calls(unrelated), ['activity 2']);
        assert.deepStrictEqual(await calls(async w => { await unrelated(w); await w.rebase('b2'); await w.push('b2'); }),
            ['activity 2']);
    },
};

module.exports = { draftCases };
