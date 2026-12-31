'use strict';

// Takes a bash or PowerShell command apart for rules.js. It differs from the reader of check-queued-command, which skips
// what it cannot read: this one throws Unreadable, and the caller refuses the command when it could touch evidence.
//
// read(command, dialect) returns a list of items in the order they run:
//   { separator }  ; newline & && || | and the brackets ( ) { }
//   { words, redirects: [{ operator, word }], heredocs: [text], nested: [list], called }
//                  `called`: PowerShell's & stands before it, so a variable at its start is a program and not a value
// A word is a list of parts: { text } as the program gets it, { variable } (null: not known), { glob } (* ? [ ]). A
// variable has `quoted` inside double quotes, and `spelled` where PowerShell calls or names a member ($.Delete, ($)).
// `nested` are the bodies of the substitutions in the command, which run before it.

class Unreadable extends Error {}

const nameAt = /[A-Za-z_][\w]*/y;
// PowerShell reads the typographic quotes as quotes
const otherQuote = /[\u2018-\u201e]/;

function read(command, dialect) {
    const bash = dialect === 'bash';
    const escape = bash ? '\\' : '`';
    let i = 0;
    const waiting = []; // heredocs whose body starts at the next line

    const name = () => {
        nameAt.lastIndex = i;
        const match = nameAt.exec(command);
        if (match === null) return null;
        i += match[0].length;
        return match[0];
    };

    function readList(close) {
        const items = [];
        let current = null;
        let word = null;
        let redirect = null;
        const segment = () => (current ??= { words: [], redirects: [], heredocs: [], nested: [] });
        const text = value => {
            word ??= [];
            const last = word[word.length - 1];
            if (last !== undefined && last.text !== undefined) last.text += value;
            else word.push({ text: value });
        };
        const part = value => (word ??= []).push(value);
        const endWord = () => {
            if (word === null) return;
            if (redirect === null) segment().words.push(word);
            else segment().redirects.push({ operator: redirect, word });
            word = null;
            redirect = null;
        };
        const endSegment = separator => {
            endWord();
            if (redirect !== null) throw new Unreadable('a redirection without a target');
            if (current !== null) items.push(current);
            current = null;
            if (separator !== null) items.push({ separator });
        };
        const nest = (opener, spelled) => {
            i += opener;
            segment().nested.push(readList(')'));
            part({ variable: null, spelled });
        };
        // $ at i, in or outside double quotes
        const dollar = quoted => {
            const next = command[i + 1];
            if (next === '(') return nest(2);
            i++;
            if (next === '{') {
                const end = command.indexOf('}', i);
                const inner = command.slice(i + 1, end);
                if (end < 0 || /[`$(){]/.test(inner)) throw new Unreadable('an expansion that is not read');
                i = end + 1;
                return part({ variable: /^\w+$/.test(inner) ? inner : null, quoted });
            }
            const variable = name();
            if (variable !== null) {
                // $env:NAME and $x.Name are values this reader does not know
                const member = !bash && /[:.[]/.test(command[i] || ' ') && /\w/.test(command[i + 1] || ' ');
                if (!member) return part({ variable, quoted });
                const start = i;
                while (/[\w:.[\]]/.test(command[i] || ' ')) i++;
                return part({ variable: null, spelled: `$${command.slice(start, i)}` });
            }
            if (/[0-9@*#?$!_-]/.test(next || ' ')) {
                i++;
                return part({ variable: null });
            }
            return text('$');
        };
        const doubleQuoted = () => {
            text('');
            for (i++; ; ) {
                const ch = command[i];
                if (ch === undefined) throw new Unreadable('an open quote');
                if (ch === '"') {
                    if (!bash && command[i + 1] === '"') { text('"'); i += 2; continue; }
                    i++;
                    return;
                }
                if (ch === '$') dollar(true);
                else if (ch === escape) {
                    const next = command[i + 1];
                    if (next === undefined) throw new Unreadable('an open quote');
                    if (next === '\n' && bash) text('');
                    else text(!bash || '$`"\\'.includes(next) ? next : ch + next);
                    i += 2;
                } else if (ch === '`') throw new Unreadable('a backtick substitution');
                else if (!bash && otherQuote.test(ch)) throw new Unreadable('a typographic quote');
                else { text(ch); i++; }
            }
        };
        const singleQuoted = () => {
            for (i++; ;) {
                const end = command.indexOf("'", i);
                if (end < 0) throw new Unreadable('an open quote');
                if (!bash && otherQuote.test(command.slice(i, end))) throw new Unreadable('a typographic quote');
                text(command.slice(i, end));
                i = end + 1;
                if (bash || command[i] !== "'") return;
                text("'");
                i++;
            }
        };
        const heredoc = () => {
            const match = /^<<(-?)[ \t]*(?:'([^'\n]+)'|"([^"\n$`\\]+)"|\\?([\w.-]+))/.exec(command.slice(i));
            if (match === null) throw new Unreadable('a heredoc');
            i += match[0].length;
            if (/[^\s;&|<>)]/.test(command[i] || ' ')) throw new Unreadable('a heredoc');
            waiting.push({ word: match[2] || match[3] || match[4], tabs: match[1] === '-', owner: segment() });
        };
        const heredocBodies = () => {
            for (const { word: end, tabs, owner } of waiting.splice(0)) {
                const lines = [];
                for (;;) {
                    if (i >= command.length) throw new Unreadable('a heredoc without its end');
                    let stop = command.indexOf('\n', i);
                    if (stop < 0) stop = command.length;
                    const line = command.slice(i, stop).replace(/\r$/, '');
                    i = stop + 1;
                    if ((tabs ? line.replace(/^\t+/, '') : line) === end) break;
                    lines.push(line);
                }
                owner.heredocs.push(lines.join('\n'));
            }
        };

        while (i < command.length) {
            const ch = command[i];
            const two = command.slice(i, i + 2);
            if (ch === '\\' && bash || ch === '`' && !bash) {
                const line = /^.\r?\n/.exec(command.slice(i, i + 3));
                if (line !== null) { i += line[0].length; continue; }
                if (command[i + 1] === undefined) throw new Unreadable('an escape at the end');
                text(command[i + 1]);
                i += 2;
            } else if (ch === '`') throw new Unreadable('a backtick substitution');
            else if (!bash && word === null && /^@['"]\r?\n/.test(command.slice(i, i + 4))) {
                const end = new RegExp(`\\n${command[i + 1]}@`).exec(command.slice(i));
                if (end === null) throw new Unreadable('an open here-string');
                const body = command.slice(command.indexOf('\n', i) + 1, i + end.index + 1);
                if (command[i + 1] === '"' && body.includes('$')) part({ variable: null });
                text(body);
                i += end.index + 3;
            } else if (ch === "'") singleQuoted();
            else if (ch === '"') doubleQuoted();
            else if (ch === '$') {
                if (bash && (command[i + 1] === "'" || command[i + 1] === '"')) throw new Unreadable('a $ quote');
                dollar(false);
            } else if (!bash && otherQuote.test(ch)) throw new Unreadable('a typographic quote');
            else if (ch === '\n') {
                endSegment('\n');
                i++;
                heredocBodies();
            } else if (/\s/.test(ch)) { endWord(); i++; }
            else if (ch === '#' && word === null) {
                while (i < command.length && command[i] !== '\n') i++;
            } else if (ch === ';') { endSegment(';'); i += two === ';;' ? 2 : 1; }
            else if (two === '&&' || two === '||') { endSegment(two); i += 2; }
            else if (two === '&>' || two === '>&' || two === '<&') {
                endWord();
                const close2 = /^[<>]&(\d+|-)/.exec(command.slice(i));
                if (close2 !== null) i += close2[0].length;
                else { redirect = '>'; segment(); i += 2; if (command[i] === '>') i++; }
            } else if (ch === '&') {
                // The call operator of PowerShell stands before a program
                if (!bash && word === null && (current === null || current.words.length === 0)) { segment().called = true; i++; }
                else { endSegment('&'); i++; }
            } else if (ch === '|') { endSegment('|'); i += two === '|&' ? 2 : 1; }
            else if (ch === '<' || ch === '>') {
                if (word !== null && word.length === 1 && /^\d+$|^\*$/.test(word[0].text ?? word[0].glob)) word = null;
                if (two === '<(' || two === '>(') { nest(2); continue; }
                endWord();
                if (bash && two === '<<' && command[i + 2] !== '<') { heredoc(); continue; }
                const operator = /^(?:<<<|>>|>\||<>|<|>)/.exec(command.slice(i))[0];
                if (redirect !== null) throw new Unreadable('two redirections in a row');
                redirect = operator === '<' || operator === '<<<' ? '<' : '>';
                segment();
                i += operator.length;
            } else if (ch === '(') {
                if (word === null && (current === null || current.words.length === 0)) { endSegment('('); i++; }
                else if (bash) throw new Unreadable('a bracket inside a command');
                else nest(1, '($)');
            } else if (ch === ')') {
                if (close === ')' && !items.reduce((depth, item) =>
                    depth + (item.separator === '(' ? 1 : item.separator === ')' ? -1 : 0), 0)) {
                    endSegment(null);
                    i++;
                    return items;
                }
                endSegment(')');
                i++;
            } else if (!bash && (ch === '{' || ch === '}')) { endSegment(ch); i++; }
            else if (bash && ch === '{' && /^\{[^\s{}]*(?:,|\.\.)[^\s{}]*\}/.test(command.slice(i))) {
                throw new Unreadable('a brace expansion');
            } else if (!bash && ch === ',') { endWord(); i++; }
            else if (word === null && /^(?:\[\[?|\]\]?)(?=[\s;&|)]|$)/.test(command.slice(i, i + 3))) {
                // The test commands [ and [[ and their ends, not a set of a glob
                while (command[i] === ch) { text(ch); i++; }
            } else if (ch === '*' || ch === '?' || ch === '[' || ch === ']') { part({ glob: ch }); i++; }
            else { text(ch); i++; }
        }
        if (close !== null) throw new Unreadable('an open bracket');
        endSegment(null);
        if (waiting.length > 0) throw new Unreadable('a heredoc without its end');
        return items;
    }
    return readList(null);
}

module.exports = { read, Unreadable };
