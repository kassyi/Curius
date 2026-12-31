'use strict';

// Judges commands against an evidence folder made in a temporary folder, with a junction as on a real machine. The
// commands are only read, never run.

const assert = require('assert');
const fs = require('fs');
const os = require('os');
const path = require('path');
const { spawnSync } = require('child_process');
const { hookAnswer } = require('./hook.js');

// The command that deleted evidence on 2026-12-31: `set -e` does not stop the Bash tool, so the failed comparison ran on
// into rm. Only the path of the checkout is replaced.
const accident = `cd <main>/tmp/evidence && set -e
A=$(find cleanup-2026-12-30/ir-decon-v12 -name '*.gcdump'); B=$(find cleanup-2026-12-30/ir-decon-design/breach-dumps-1230/ir-decon-v12 -name '*.gcdump')
HA=$(sha256sum "$A" | cut -d' ' -f1); HB=$(sha256sum "$B" | cut -d' ' -f1); echo "$HA $HB"; [ "$HA" = "$HB" ]
[ -d cleanup-2026-12-30 ] && find cleanup-2026-12-30 -maxdepth 1 -name 'ir-decon*'
sed -n '1,3p;252,257p' INDEX.md
for d in cleanup-2026-12-26/m1-values-pr1-main cleanup-2026-12-29/m1-values-review cleanup-2026-12-29/m1-values-pr1-review cleanup-2026-12-30/ir-decon-v12; do rm -rf -- "<main>/tmp/evidence/$d"; [ -e "$d" ] && echo "still there $d" || echo "gone $d"; done`;

const denied = {
    bash: [
        accident,
        'rm -rf tmp/evidence/a',
        'rm -rf ./tmp//evidence/a/../a',
        'rm -rf "<main>/tmp/evidence/a"',
        'rm -rf <real>/a',
        'rm -rf tmp',
        'rm -rf tmp/*',
        'rm -rf tmp/ev*',
        'rm -rf tmp/[e]vidence',
        'rm -rf tmp/{evidence,x}',
        'rm -rf -- tmp/evidence',
        '\\rm -rf tmp/evidence/a',
        '/usr/bin/rm -rf tmp/evidence/a',
        'cd tmp/evidence && rm -rf a',
        'cd tmp/evidence\nrm -rf a',
        'cd tmp && rm -rf evidence/a',
        '(cd tmp/evidence/a && rm -f one.txt)',
        'cd tmp/evidence; cd <main>/missing; rm -rf x',
        'cd tmp/evidence/a; false && cd <main>/tmp/other; rm -rf x',
        '[ -d tmp/evidence/a ] && rm -rf tmp/evidence/a',
        '[[ -d x ]] || rm -rf tmp/[a-f]vidence/a',
        'E=tmp/evidence; rm -rf "$E/a"',
        'E=tmp/evidence/a; false && E=tmp/other; rm -rf $E',
        'E=tmp/evidence/a; rm -rf "${E:?}"',
        'export E=tmp/evidence/a; bash -c \'rm -rf $E\'',
        'for d in a b; do rm -rf tmp/evidence/$d; done',
        'for d in tmp/evidence/a tmp/x; do rm -rf $d; done',
        'D=$(ls -d tmp/evidence/a); rm -rf "$D"',
        'ls -d tmp/evidence/* | xargs rm -rf',
        'ls -d tmp/* | xargs rm -rf',
        'cd tmp && ls | xargs rm -rf',
        'echo "rm -rf tmp/evidence/a" | bash',
        'bash <<\'X\'\nrm -rf tmp/evidence/a\nX',
        'bash -c "rm -rf tmp/evidence/a"',
        'eval "rm -rf tmp/evidence/a"',
        'cmd //c rmdir //s //q tmp\\\\evidence\\\\a',
        'sudo rm -rf tmp/evidence/a',
        'timeout 5 rm -rf tmp/evidence/a',
        'if [ -d x ]; then rm -rf tmp/evidence/a; fi',
        'true || rm -rf tmp/evidence/a',
        'x=$(rm -rf tmp/evidence/a)',
        'echo `rm -rf tmp/evidence/a`',
        'mv tmp/evidence/a tmp/evidence/b',
        'mv tmp/evidence/a /somewhere',
        'mv -t /somewhere tmp/evidence/a',
        'find tmp/evidence -name "*.log" -delete',
        'cd tmp/evidence && find . -type f -exec rm {} +',
        'find -L . -name "*.log" -delete',
        'git clean -fdx',
        'git -C <main> clean -fdX tmp',
        'git stash push --all',
        'rsync -a --delete empty/ tmp/evidence/',
        'node -e "require(\'fs\').rmSync(\'tmp/evidence/a\', {recursive: true})"',
        'python -I -c "import shutil; shutil.rmtree(\'tmp/evidence/a\')"',
        'node - <<\'X\'\nrequire("fs").unlinkSync("tmp/evidence/a/one.txt")\nX',
        'sed -i s/a/b/ tmp/evidence/INDEX.md',
        'echo x >> tmp/evidence/index.json',
        'cat x > "tmp/evidence/INDEX.md"',
        'cp x tmp/evidence/index.json',
        'cp x/INDEX.md tmp/evidence/',
        'mv x tmp/evidence/index.json',
        'cat x | tee tmp/evidence/INDEX.md',
        'python -I -c "open(\'tmp/evidence/INDEX.md\', \'w\')"',
        'git commit -m "x" && rm -rf tmp/evidence/a',
        'cat <<\'X\'\n\'\nX\nrm -rf tmp/evidence/a',
        // The name of the folder on its own, joined to a path by the program
        'node -e "fs.rmSync(path.join(\'tmp\', \'evidence\', \'a\'), {recursive: true})"',
        'python -I - <<\'X\'\nshutil.rmtree(Path(\'tmp\') / \'evidence\' / \'a\')\nX',
        'cd "$(git rev-parse --show-toplevel)/tmp" && rm -rf evidence',
        // A program that reads its code from the pipe
        'cat <<\'X\' | python -I -\nshutil.rmtree(\'tmp/evidence/a\')\nX',
        'echo "rm -rf tmp/evidence/a" | bash -s',
        'python - <<< "shutil.rmtree(\'tmp/evidence/a\')"',
        // An unquoted variable is split at spaces and read as a glob
        'OLD="tmp/other tmp/evidence/a"; rm -rf $OLD',
        'DIRS="tmp/other tmp/evidence/a"; for d in $DIRS; do rm -rf "$d"; done',
        'P="tmp/ev*"; rm -rf $P',
        'RM="rm -rf"; $RM tmp/evidence/a',
        'RM=ls; RM="rm -rf"; $RM tmp/evidence/a',
        'X=$NONE; rm -rf tmp/evidence/a$X',
        'for f; do rm -rf "$f"; done; ls tmp/evidence',
        'git clean -fdx -e .vs',
        'git clean -fdxe .vs',
        'git clean -fdx --exclude=.vs',
        'git clean -fdX -e tmp',
        'git clean -fdx -e tmp -e "!tmp"',
        'mv -T tmp/evidence/a tmp/other/a',
        'mv -vt /somewhere tmp/evidence/a',
        'mv --target-directory=/somewhere tmp/other/a tmp/evidence/a',
        'npx rimraf tmp/evidence/a',
        '7z a -sdel x.7z tmp/evidence/a',
        // tmp as a whole, also next to something that is not read
        'rm -rf tmp; keep=(a b)',
        'rm -rf tmp/* && echo `date`',
        'rm -rf tmp/!(worktree)',
        'cd tmp && rm -rf !(worktree)',
        'find tmp -mindepth 1 -maxdepth 1 -exec rm -rf {} +',
        'find tmp -name "ev*" -exec rm -rf {} +',
        'find . ! -name x -delete',
        'find <real>/.. -name "*.log" -delete',
        'find tmp/other -name x -exec rm -rf tmp/evidence/a {} +',
        'find tmp/other -name x -exec rm -rf <main> \\;',
        'find tmp/other -name x -exec bash -c "rm -rf tmp/evidence/a" \\;',
        // Another link to the same folder
        'rm -rf tmp/alias/a',
        'rm -rf tmp/alias/*',
        'find tmp/alias/a -name x -delete',
        'cd tmp/alias && rm -rf a',
        'cd tmp/alias && rm -rf "$X"',
        'echo x > tmp/alias/INDEX.md',
        'sort -o tmp/evidence/INDEX.md x',
        'sort x --output=tmp/evidence/INDEX.md',
        // A cd holds only while its && chain goes on
        'cd tmp/evidence/a && cd ../../other && ls; rm -rf x',
        'cd tmp/evidence/a; true || cd <main> && rm -rf x',
    ],
    pwsh: [
        'Remove-Item -Recurse -Force tmp\\evidence\\a',
        'Remove-Item -LiteralPath "<main>\\tmp\\evidence\\a" -Recurse',
        'remove-item x,tmp\\evidence\\a',
        'rm -r tmp/evidence/a',
        '$d = "tmp/evidence/a"; Remove-Item $d',
        'Get-ChildItem tmp/evidence | Remove-Item -Recurse',
        'Get-ChildItem tmp/evidence | ForEach-Object { Remove-Item $_.FullName }',
        'Set-Location tmp/evidence; ri a',
        '[IO.Directory]::Delete("tmp/evidence/a", $true)',
        'Move-Item -Path tmp/evidence/a -Destination x',
        'Rename-Item tmp/evidence/a b',
        '& "rm" tmp/evidence/a',
        '& $tool tmp/evidence/a',
        '$d="tmp/evidence/a"; Remove-Item $d',
        '$x=Remove-Item tmp/evidence/a',
        '$x = Remove-Item tmp/evidence/a',
        'cmd /c rmdir /s /q tmp\\evidence\\a',
        'robocopy empty tmp\\evidence /MIR',
        'Set-Content tmp/evidence/INDEX.md x',
        'Remove-Item (Join-Path tmp evidence)',
        'New-Item -Force tmp/evidence/INDEX.md',
        '$e = Join-Path $root \'evidence\'; Remove-Item $e',
        'Get-ChildItem tmp/evidence -Recurse -File | ForEach-Object { $_.Delete() }',
        'Get-ChildItem tmp/evidence | % { $_.MoveTo("x/" + $_.Name) }',
        'Get-ChildItem tmp/evidence | % Delete',
        '(Get-Item tmp/evidence/a).Delete($true)',
        '$d = Get-Item tmp/evidence/a; $d.Delete($true)',
        'Move-Item -Dest x tmp/evidence/a',
        'Remove-Item -Path:tmp/evidence/a x',
        '$p = @{ Path = \'tmp/evidence/a\' }; Remove-Item @p',
        'Remove-Item \u201ctmp/evidence/a\u201d',
        'echo "x\u201d; Remove-Item tmp/evidence/a; echo \u201cy"',
    ],
};

const allowed = {
    bash: [
        'cat tmp/evidence/INDEX.md',
        'grep -rn "rm -rf" tmp/evidence/a',
        'cp x tmp/evidence/a/two.txt',
        'cp tmp/evidence/INDEX.md tmp/other/',
        'cp -r tmp/evidence/a tmp/other && rm -rf tmp/other/old',
        'mkdir -p tmp/evidence/new && mv tmp/other/x tmp/evidence/new/',
        'echo note >> tmp/evidence/a/notes.md',
        'sed -i s/a/b/ tmp/evidence/a/notes.md',
        'rm -rf tmp/other',
        'rm -rf tmp/evidence-triage tmp/agent-workspace/evidence',
        'rm -f tmp/*.log',
        'rm -rf tmp/[o]ther tmp/x[a-d]*',
        's=$(gh pr checks 1); [ -n "$s" ] && rm -f x; [ "$s" = "x" ] || rm -f "$D"',
        'cd tmp/worktree/one && rm -rf tmp',
        '(cd tmp/evidence/a && ls); rm -rf tmp/other',
        'rm -rf "$D"',
        'find . -name "*.received.*" -delete',
        'find tmp/evidence -type f -exec sha256sum {} +',
        'git clean -fdxn',
        'git clean -fd',
        'git worktree remove tmp/worktree/one',
        'git commit -m "$(cat <<\'EOF\'\nfix: deny rm -rf tmp/evidence\n\nIt\'s (not) a delete.\nEOF\n)"',
        'gh pr create --title x --body "rm -rf tmp/evidence is denied; see INDEX.md"',
        'cat > tmp/other/x.js <<\'EOF\'\nfs.rmSync("tmp/evidence/a")\nEOF',
        'node scripts/agent/evidence.js discard plan a --copies tmp/other',
        'node scripts/agent/evidence.js add a --what "x" --why "rm would lose it" --owner me --discard-when owner:x',
        'node -e "console.log(require(\'fs\').readFileSync(\'tmp/evidence/INDEX.md\', \'utf8\'))"',
        'N=$(ls tmp/evidence | wc -l); echo $N 2>&1; rm -f tmp/other/x',
        'echo "evidence" && rm -rf bin obj',
        'python -I -c "import json; print(len(json.load(open(\'tmp/evidence/index.json\'))[\'entries\']))"',
        'cd tmp/evidence && ls && cd ../.. && rm -rf bin obj',
        'cd tmp/evidence/a && cat one.txt && cd <main> && rm -f tmp/other/x',
        'find tmp/evidence -iname "*move*"',
        'find tmp/evidence -name "*.md" -exec grep -l rename {} +',
        'find . \\( -name bin -o -name obj \\) -exec rm -rf {} +',
        'find tmp -type f -name "*.log" -delete',
        'find tmp/other -name x -exec rm -rf {} +',
        'sort tmp/evidence/INDEX.md -o tmp/other/x',
        'node scripts/agent/evidence.js --self-test > "$LOG"; rm -f "$LOG"',
        'git diff scripts/agent/evidence/store.js; rm -f "$LOG"',
        'git clean -fdx -e tmp',
        'cd tmp && rm -f other/x; cp other/{a,b} other/c',
        'node -e "if (require(\'./tmp/evidence/index.json\').entries.length > 3) console.log(1)"',
        'git clean -fdx -e tmp/ -e .vs',
        'F="one two"; rm -f $F tmp/other/x',
        'Q="node x.js"; $Q status 1; ls tmp/evidence',
        'rm -rf tmp/other/{a,b}',
        'rm -f tmp/*.received.*; echo {a,b}',
        'mv -T tmp/other/a tmp/evidence/a/new',
    ],
    pwsh: [
        'Get-Content tmp/evidence/INDEX.md | Select-Object -First 5',
        'Remove-Item -Recurse -Force tmp\\other',
        'Copy-Item tmp/evidence/a tmp/other -Recurse',
        'Get-ChildItem tmp/evidence | Where-Object { $_.Name -match "a" -and $x -in 1,2 }',
        '$n=Get-ChildItem tmp/evidence; $n.Count -eq 2',
        'Get-ChildItem bin | ForEach-Object { Remove-Item $_.FullName }',
    ],
};

function run() {
    const temporary = fs.realpathSync.native(fs.mkdtempSync(path.join(os.tmpdir(), 'evidence-hook-')));
    let count = 0;
    try {
        const main = path.join(temporary, 'main');
        const real = path.join(temporary, 'elsewhere', 'kept');
        for (const folder of [path.join(real, 'a'), path.join(main, 'tmp', 'other'), path.join(main, 'tmp', 'worktree', 'one')]) {
            fs.mkdirSync(folder, { recursive: true });
        }
        fs.symlinkSync(real, path.join(main, 'tmp', 'evidence'), 'junction');
        fs.symlinkSync(real, path.join(main, 'tmp', 'alias'), 'junction');
        const evidence = { folder: path.join(main, 'tmp', 'evidence'), real, indexNames: ['index.json', 'INDEX.md'] };
        const fill = text => text.replaceAll('<main>', main.replaceAll('\\', '/')).replaceAll('<real>', real.replaceAll('\\', '/'));
        const answer = (tool, input, cwd = main) =>
            hookAnswer(JSON.stringify({ tool_name: tool, tool_input: input, cwd }), evidence);
        const failures = [];
        const expect = (name, result, deny) => {
            count++;
            if ((result !== null) !== deny) failures.push(`${deny ? 'not denied' : 'denied'}: ${name}`);
            // The place of the real folder is private
            else if (result !== null && JSON.stringify(result).includes('elsewhere')) failures.push(`names the real path: ${name}`);
        };
        for (const [list, deny] of [[denied, true], [allowed, false]]) {
            for (const [tool, dialect] of [['Bash', 'bash'], ['PowerShell', 'pwsh']]) {
                for (const text of list[dialect]) expect(`${dialect}: ${text}`, answer(tool, { command: fill(text) }), deny);
            }
        }
        expect('rm inside the folder', answer('Bash', { command: 'rm x' }, path.join(real, 'a')), true);
        expect('rm in a worktree', answer('Bash', { command: 'rm -rf tmp' }, path.join(main, 'tmp', 'worktree', 'one')), false);
        expect('Edit of the index', answer('Edit', { file_path: path.join(main, 'tmp', 'evidence', 'INDEX.md') }), true);
        expect('Write of the index by its real path', answer('Write', { file_path: path.join(real, 'index.json') }), true);
        expect('Edit of the index by another link', answer('Edit', { file_path: path.join(main, 'tmp', 'alias', 'INDEX.md') }), true);
        expect('Write of a note', answer('Write', { file_path: path.join(real, 'a', 'INDEX.md') }), false);
        const antigravity = hookAnswer(JSON.stringify({
            toolCall: { name: 'run_command', args: { CommandLine: 'Remove-Item tmp/evidence/a -Recurse', Cwd: main } },
        }), evidence);
        assert.strictEqual(antigravity.decision, 'deny');
        assert.strictEqual(hookAnswer(JSON.stringify({ tool_name: 'Bash', tool_input: { command: 'rm -rf tmp' }, cwd: main }), null), null);

        // The failure of the hook itself: a payload that cannot be read is denied only when it can matter
        const hook = path.join(__dirname, '..', 'check-evidence-delete.js');
        const exitCode = input => spawnSync(process.execPath, [hook, '--hook'], { input, encoding: 'utf8' }).status;
        assert.strictEqual(exitCode('{"command": "rm -rf tmp/evidence'), 2);
        assert.strictEqual(exitCode('{"command": "ls'), 0);
        assert.strictEqual(exitCode('{"tool_name": "Bash", "tool_input": {"command": "ls"}}'), 0);
        count += 5;
        assert.deepStrictEqual(failures, []);
    } finally {
        fs.rmSync(temporary, { recursive: true, force: true });
    }
    console.log(`check-evidence-delete: ${count} checks passed`);
    return 0;
}

module.exports = { run };
