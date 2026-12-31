'use strict';

// Finds the main checkout, which holds tmp/evidence/, from the root of any checkout of the repository without starting
// git: .git is a folder there, and in a worktree a file that names <main>/.git/worktrees/<name>. Any other form throws
// (the shared helper of the job queue falls back to a given folder, which would make a hook see no evidence).

const fs = require('fs');
const path = require('path');

function mainCheckout(root) {
    const git = path.join(root, '.git');
    if (fs.statSync(git).isDirectory()) return root;
    const match = /^gitdir:\s*(.+?)[\\/]\.git[\\/]worktrees[\\/][^\\/]+\s*$/.exec(fs.readFileSync(git, 'utf8'));
    if (match === null) throw new Error('the .git file of this checkout does not name a worktree of a main checkout');
    return path.resolve(root, match[1]);
}

module.exports = { mainCheckout };
