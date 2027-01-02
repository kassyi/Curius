'use strict';

// Gives a folder of the evidence another path, together with its entry in the record. Nothing is copied or read: the folder
// is renamed, so its files stay the same ones. A sealed folder is not moved on its own; one inside the folder goes along unread.

const fs = require('fs');
const path = require('path');
const store = require('./store.js');

const { entryOver, isInside } = store;

// The new path, spelled as the file system does. Its parent must exist, so that a misspelt one makes no folder.
function resolveTarget(context, input) {
    const full = path.resolve(context.root, input);
    const parent = path.dirname(full);
    const inRoot = fs.existsSync(parent) && fs.realpathSync.native(parent) === fs.realpathSync.native(context.root);
    const folder = inRoot ? '' : store.resolveFolder(context, parent);
    const name = path.basename(full);
    // Node makes such a name on Windows, but other programs cannot open it, and a colon names a stream of another file
    if (/[<>:"|?*\\\x00-\x1f]|[. ]$|^(con|prn|aux|nul|com\d|lpt\d)(\.|$)/i.test(name)) throw new Error(`${input} is no name that every program can open`);
    if (inRoot && (name === store.trashName || store.rootFiles.has(name))) throw new Error(`${input} is a name of the record itself`);
    if (fs.lstatSync(full, { throwIfNoEntry: false }) !== undefined) throw new Error(`${input} exists already`);
    return folder === '' ? name : `${folder}/${name}`;
}

function move(context, input, targetInput) {
    store.withLock(context, () => {
        const index = store.load(context);
        const name = store.resolveFolder(context, input);
        const target = resolveTarget(context, targetInput);
        for (const at of [name, target]) if (store.isSealed(at)) throw new Error(`${at} is sealed: it is not moved here`);
        if (isInside(target, name)) throw new Error(`${target} lies inside ${name}`);
        // An entry left from a folder that is gone would count for the moved one
        const stale = index.entries.find(other => isInside(other.folder, target));
        if (stale !== undefined) throw new Error(`${stale.folder} has an entry but no folder: settle that entry first`);
        const entry = entryOver(index, name);
        if (entry === undefined) throw new Error(`${name} is not registered: add it first`);
        // A folder without an entry of its own would change its owner and its condition without a word
        if (entry.folder !== name && entryOver(index, target) !== entry) {
            throw new Error(`${name} belongs to ${entry.folder}: register it on its own before it leaves that folder`);
        }

        const from = path.join(context.root, name);
        const to = path.join(context.root, target);
        context.rename(from, to);
        try {
            store.save(context, {
                ...index,
                entries: index.entries.map(other => (isInside(other.folder, name)
                    ? { ...other, folder: target + other.folder.slice(name.length) } : other)),
            });
        } catch (error) {
            try {
                context.rename(to, from);
            } catch (failure) {
                throw new Error(`${error.message}\nNOT PUT BACK: ${name} is now ${target}: ${failure.code || failure.message}`);
            }
            throw new Error(`the folder is back in its place: ${error.message}`);
        }
        context.print(`moved: ${name} -> ${target}. Paths that other files name were not changed`);
    });
}

module.exports = { move };
