# Settings of a patrol: `.agents/patrol.json`

Everything that holds only for one repository is in this file. To use the skill in another repository, copy the skill folder and write a new `.agents/patrol.json`. Paths are relative to the root of the repository.

| Key | Meaning |
| :- | :- |
| `sources` | Folders or files to search; `"."` for the whole repository |
| `extensions` | Extensions of the files that count, without the dot |
| `exclude` | Folders or files below `sources` to leave out, such as generated or third-party code. May be missing |
| `maxKilobytes` | The largest area, in units of 1,000 bytes. One subagent has to be able to read it in full, with room left to think: 650 took about 280,000 tokens in all |
| `agents` | Default number of subagents |
| `maxAgents` | A larger number needs a confirmation, also with `/patrol skipinterview` |
| `model`, `effort` | Default model and effort of the subagents |
| `tokensPerAgent` | Usage of one subagent, for the estimate that the person sees |
| `readFirst` | Files that a subagent reads before the area: what the project means by "correct", and its known kinds of defects |
| `definition` | What decides whether a result is correct, in one sentence |
| `coveredElsewhere` | What a machine already checks, so that no subagent looks for it. An empty string when there is nothing |
| `issues` | Command that prints all open and closed issues, one per line, with number, state and title |
| `probeRules` | Rules for building and running a probe |
| `issueRules`, `issueLabels` | How to file an issue, and the labels of a bug found by a patrol |
| `workspace` | Folder for the runs. It may be deleted at any time |
| `log` | The log of all runs, in a folder that no cleanup deletes. Its loss means searching everything again |

An example, for a project with one source folder:

```json
{
    "sources": ["src"],
    "extensions": ["py"],
    "exclude": ["src/vendor"],
    "maxKilobytes": 650,
    "agents": 3,
    "maxAgents": 10,
    "model": "opus",
    "effort": "medium",
    "tokensPerAgent": 300000,
    "readFirst": ["CONTRIBUTING.md"],
    "definition": "The behavior that docs/reference.md describes",
    "coveredElsewhere": "",
    "issues": "gh issue list --state all --limit 10000 --json number,state,title --jq '.[] | \"#\\(.number)\\t\\(.state)\\t\\(.title)\"'",
    "probeRules": ["CONTRIBUTING.md"],
    "issueRules": ["CONTRIBUTING.md"],
    "issueLabels": ["bug"],
    "workspace": "tmp/patrol",
    "log": "patrol-log/runs/log.jsonl"
}
```

`workspace` and `log` are always those of the main checkout, also when the script runs in a worktree.
