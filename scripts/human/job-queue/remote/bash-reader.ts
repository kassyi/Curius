// Decides whether a bash script may list every variable. It reads the whole text word by word, as bash does, because only
// that shows whether a word is a command, an argument or a part of a string, an array or a here-document.
//
// A script passes only when both hold:
//   1. the reader knows every form in it, up to the end of the text, and
//   2. each listing word is in a comment, or is a command whose next word shows that it lists nothing.
// Every other form is refused, so a form that is missing here costs a local run and never a wrong answer.

/** Commands that print every variable when they run without an operand. */
const ListingCommands = ["env", "set", "export", "declare", "typeset"];
/** One of them as a word in a text; not a part of a name, another path or `$env`. */
const ListingWord =
  /(?:(?<![\w.$/-]|\$\{)|(?<=(?<![\w.-])(?:[\w./~-]*\/)?bin\/))(?:env|set|export|declare|typeset)(?![\w.=/:-])/;

const Blanks = " \t";
/** Characters that end a word. */
const Meta = " \t\n;&|()<>";
/** Reserved words with a command after them, and those that end one. */
const BeforeCommand = new Set(["if", "then", "elif", "else", "while", "until", "do", "!", "time", "{"]);
const AfterCommand = new Set(["fi", "done", "}"]);
/** Stands in `Word.shown` for what the shell puts there when it runs. */
const Expansion = "\0";
/** Deeper than any script that a person writes; the reader calls itself for each level. */
const MaxDepth = 40;

/** A form that the reader does not know, or a listing word that may list. */
class Refusal extends Error {}

const isIn = (set: string, char: string): boolean => char !== "" && set.includes(char);
const isLetter = (char: string): boolean => (char >= "a" && char <= "z") || (char >= "A" && char <= "Z");
const isDigit = (char: string): boolean => char >= "0" && char <= "9" && char.length === 1;
const isNameChar = (char: string): boolean => char.length === 1 && (isLetter(char) || isDigit(char) || char === "_");
const isNumber = (text: string): boolean => text !== "" && [...text].every(isDigit);
const isName = (text: string): boolean => text !== "" && !isDigit(text.charAt(0)) && [...text].every(isNameChar);
/** `-eu`, `+x`: no long option and no `-` alone. */
const isOption = (text: string): boolean =>
  text.length > 1 && isIn("-+", text.charAt(0)) && [...text.slice(1)].every(isLetter);

/** `NAME`, `NAME+` or `NAME[key]` before a `=`. */
function isAssignable(text: string): boolean {
  const target = text.endsWith("+") ? text.slice(0, -1) : text;
  const bracket = target.indexOf("[");
  return isName(bracket > 0 && target.endsWith("]") ? target.slice(0, bracket) : target);
}

/** What the text shows of a word. */
interface Word {
  /** Everything that it says, without its quotes; `Expansion` stands for what it does not say. */
  shown: string;
  /** What the shell makes of it; null when the text does not show that. */
  value: string | null;
  /** No quote, backslash or expansion: only such a word can be a reserved one. */
  plain: boolean;
  /** Some of it stands outside quotes, where the shell may split or expand it. */
  bare: boolean;
  /** `NAME=...` or `NAME+=...` with a name outside quotes. */
  assigns: boolean;
}

interface HereDocument {
  end: string;
  quoted: boolean;
  tabs: boolean;
}

class BashReader {
  private readonly text: string;
  private at = 0;
  private depth = 0;
  /** Those whose text begins after the next line break. */
  private documents: HereDocument[] = [];

  constructor(text: string) {
    this.text = text;
  }

  /** Reads commands up to the end of the text, the `)` of a substitution, or the end of one branch of a `case`. */
  commands(end: "text" | ")" | "branch"): "esac" | undefined {
    this.enter();
    let isStart = true; // the next word is a command
    let isReserved = true; // and it may be a reserved word: no assignment or redirection stands before it
    const begin = (): void => {
      isStart = true;
      isReserved = true;
    };
    for (;;) {
      this.skipBlanks();
      const char = this.char();
      if (char === "") {
        if (end !== "text" || this.documents.length > 0) {
          this.refuseForm("the text ends too early");
        }
        return this.leave(undefined);
      }
      if (char === "\n") {
        this.lineBreak();
        begin();
      } else if (char === "#") {
        this.skipComment();
      } else if (char === ")") {
        if (end !== ")" || this.documents.length > 0) {
          this.refuseForm(") without its (");
        }
        this.at++;
        return this.leave(undefined);
      } else if (this.isNext(";;") || this.isNext(";&")) {
        if (end !== "branch") {
          this.refuseForm(";; outside case");
        }
        this.at += this.isNext(";;&") ? 3 : 2;
        return this.leave(undefined);
      } else if (this.isNext("&>")) {
        this.at += this.isNext("&>>") ? 3 : 2;
        this.redirectionTarget();
        isReserved = false;
      } else if (isIn(";&|", char)) {
        this.at++;
        begin();
      } else if (char === "(") {
        if (!isStart || !isReserved) {
          this.refuseForm("( after a word");
        }
        if (this.isNext("((")) {
          this.at += 2;
          this.arithmetic();
        } else {
          this.at++;
          this.commands(")");
        }
        isStart = false;
      } else if (this.isRedirection()) {
        this.redirection();
        isReserved = false;
      } else {
        const from = this.at;
        const word = this.word();
        if (this.isRedirection()) {
          if (word.plain && isNumber(word.shown)) {
            continue; // `2>`
          }
          if (this.text.charAt(from) === "{") {
            this.refuseForm("{name} before a redirection");
          }
        }
        if (!isStart) {
          this.refuseListing(word.shown, "an argument");
        } else if (word.assigns) {
          this.refuseListing(word.shown, "a value");
          isReserved = false;
        } else if (isReserved && word.plain && BeforeCommand.has(word.shown)) {
          // The next word is a command as well
        } else if (isReserved && word.plain && word.shown === "esac") {
          if (end !== "branch") {
            this.refuseForm("esac without its case");
          }
          return this.leave("esac");
        } else if (isReserved && word.plain && word.shown === "for") {
          this.skipBlanks();
          isStart = this.isNext("((");
          if (isStart) {
            this.at += 2;
            this.arithmetic();
          }
        } else if (isReserved && word.plain && this.compound(word.shown)) {
          isStart = false;
        } else if (isReserved && word.plain && this.isFunctionHead(word)) {
          this.refuseListing(word.shown, "the name of a function");
          begin();
        } else {
          isStart = false;
          this.command(word);
        }
      }
    }
  }

  /** Reads what follows the first word of a command when that decides what it does. */
  private command(word: Word): void {
    if (word.value === "set") {
      const operand = this.operand()?.value ?? "";
      if (operand !== "--" && !isOption(operand)) {
        this.refuse("set without an option or -- right after it");
      }
    } else if (word.value === "export" || word.value === "declare" || word.value === "typeset") {
      let operand = this.operand();
      while (operand !== null && (operand.value === "--" || isOption(operand.value ?? ""))) {
        operand = this.operand();
      }
      if (operand === null || !this.isNamed(operand)) {
        this.refuse(`${word.value} without a plain NAME or NAME=value`);
      }
      this.refuseListing(operand.shown, "an argument");
    } else if (word.value === "env" || word.value?.endsWith("/env") === true) {
      this.refuse("env: write NAME=value before the command, without env");
    } else if (word.value === "alias") {
      this.refuseForm("alias");
    } else {
      this.refuseListing(word.shown, "a command");
    }
  }

  /** Whether `word` names a variable whatever the variables of the script hold: no `A*`, which may match nothing. */
  private isNamed(word: Word): boolean {
    if (word.assigns || (word.value !== null && isName(word.value) && (word.plain || !word.bare))) {
      return true;
    }
    return !word.bare && isName(word.shown.slice(0, Math.max(0, word.shown.indexOf("="))));
  }

  /** The next word of a command; null at its end or before a redirection. */
  private operand(): Word | null {
    this.skipBlanks();
    if (this.char() === "" || this.char() === "#" || isIn(Meta, this.char())) {
      return null;
    }
    const word = this.word();
    return this.isRedirection() ? null : word;
  }

  /** Reads `case ... esac`, `[[ ... ]]`, or the end of another compound command; false when `word` is none of these. */
  private compound(word: string): boolean {
    if (word === "case") {
      this.caseBranches();
    } else if (word === "[[") {
      this.test();
    } else if (word === "coproc") {
      this.refuseForm("coproc");
    } else if (!AfterCommand.has(word)) {
      return false;
    }
    return true;
  }

  /** Reads the rest of `name ()` or `function name`; false when `word` begins none. */
  private isFunctionHead(word: Word): boolean {
    const isKeyword = word.shown === "function";
    if (isKeyword) {
      this.skipBlanks();
      this.refuseListing(this.word().shown, "the name of a function");
    }
    const from = this.at;
    this.skipBlanks();
    if (this.char() !== "(") {
      this.at = from;
      return isKeyword;
    }
    this.at++;
    this.skipBlanks();
    if (this.char() !== ")") {
      this.refuseForm("( after a word");
    }
    this.at++;
    return true;
  }

  private caseBranches(): void {
    this.skipBlanks();
    this.refuseListing(this.word().shown, "a case");
    this.skipLines();
    const keyword = this.word();
    if (!keyword.plain || keyword.shown !== "in") {
      this.refuseForm("case without in");
    }
    do {
      this.skipLines();
      const hasParenthesis = this.char() === "(";
      if (hasParenthesis) {
        this.at++;
        this.skipBlanks();
      }
      let pattern = this.word();
      if (!hasParenthesis && pattern.plain && pattern.shown === "esac") {
        return;
      }
      for (;;) {
        this.refuseListing(pattern.shown, "a pattern");
        this.skipBlanks();
        if (this.char() !== "|") {
          break;
        }
        this.at++;
        this.skipBlanks();
        pattern = this.word();
      }
      if (this.char() !== ")") {
        this.refuseForm("a pattern of case");
      }
      this.at++;
    } while (this.commands("branch") !== "esac");
  }

  /** Reads the rest of `[[ ... ]]`. */
  private test(): void {
    for (;;) {
      this.skipBlanks();
      if (this.char() === "\n") {
        this.lineBreak();
      } else if (this.isNext("&&") || this.isNext("||")) {
        this.at += 2;
      } else if (isIn("()<>", this.char())) {
        this.at++;
      } else if (this.char() === "" || isIn("#;&|", this.char())) {
        this.refuseForm("the text of [[");
      } else {
        const word = this.word();
        if (word.plain && word.shown === "]]") {
          return;
        }
        this.refuseListing(word.shown, "[[");
        if (word.plain && word.shown === "=~") {
          this.regularExpression();
        }
      }
    }
  }

  /** Reads the right side of `=~`, in which `(`, `|` and `)` end no word. */
  private regularExpression(): void {
    this.skipBlanks();
    const word = newWord();
    for (let open = 0; open > 0 || !isIn(" \t\n", this.char()); ) {
      const char = this.char();
      open += char === "(" ? 1 : char === ")" ? -1 : 0;
      if (char === "" || char === "\n" || open < 0) {
        this.refuseForm("a pattern of =~");
      }
      if (isIn(Meta, char) || char === "#") {
        word.shown += char;
        this.at++;
      } else {
        this.part(word);
      }
    }
    this.refuseListing(word.shown, "a pattern");
  }

  /** Reads up to the `))`. */
  private arithmetic(): void {
    const word = newWord();
    for (let open = 0; open > 0 || this.char() !== ")"; ) {
      const char = this.char();
      if (char === "" || isIn("'\"`\\\n", char)) {
        this.refuseForm("an arithmetic expression");
      }
      open += char === "(" ? 1 : char === ")" ? -1 : 0;
      if (char === "$") {
        this.dollar(word, false);
      } else {
        word.shown += char;
        this.at++;
      }
    }
    if (!this.isNext("))")) {
      this.refuseForm("an arithmetic expression"); // `((` may also begin two subshells
    }
    this.at += 2;
    this.refuseListing(word.shown, "an arithmetic expression");
  }

  private isRedirection(): boolean {
    return isIn("<>", this.char()) && this.text.charAt(this.at + 1) !== "(";
  }

  private redirection(): void {
    if (this.isNext("<<") && !this.isNext("<<<")) {
      this.at += 2;
      const tabs = this.char() === "-";
      this.at += tabs ? 1 : 0;
      const word = this.redirectionTarget();
      if (word.value === null || word.value.includes("\n")) {
        this.refuseForm("the end of a here-document");
      }
      this.documents.push({ end: word.value, quoted: !word.plain, tabs });
      return;
    }
    const operator = ["<<<", ">>", ">&", ">|", "<&", "<>", ">", "<"].find((text) => this.isNext(text)) ?? "";
    this.at += operator.length;
    this.redirectionTarget();
  }

  private redirectionTarget(): Word {
    this.skipBlanks();
    const word = this.word();
    this.refuseListing(word.shown, "a redirection");
    return word;
  }

  /** Goes to the next line, behind the here-documents that begin there. */
  private lineBreak(): void {
    this.at++;
    for (const { end, quoted, tabs } of this.documents.splice(0)) {
      const from = this.at;
      for (;;) {
        if (this.at >= this.text.length) {
          this.refuseForm("a here-document without its end");
        }
        const start = this.at;
        const lineEnd = this.text.indexOf("\n", start);
        let line = this.text.slice(start, lineEnd < 0 ? undefined : lineEnd);
        while (tabs && line.startsWith("\t")) {
          line = line.slice(1);
        }
        if (line === end) {
          this.refuseListing(this.text.slice(from, start), "a here-document");
          this.at = lineEnd < 0 ? this.text.length : lineEnd + 1;
          break;
        }
        if (!quoted && line.endsWith("\\")) {
          this.refuseForm("a joined line in a here-document");
        }
        this.at = lineEnd < 0 ? this.text.length : lineEnd + 1;
      }
    }
  }

  private word(): Word {
    const from = this.at;
    const word = newWord();
    for (let isAfterEquals = false; ; ) {
      const char = this.char();
      if (this.isNext("<(") || this.isNext(">(")) {
        this.at += 2;
        this.commands(")");
        hide(word);
        isAfterEquals = false;
      } else if (char === "(" && isAfterEquals) {
        this.at++;
        this.arrayWords();
        hide(word);
        isAfterEquals = false;
      } else if (char === "" || isIn(Meta, char)) {
        break;
      } else {
        isAfterEquals = char === "=" && word.plain && !word.assigns && isAssignable(word.shown);
        word.assigns ||= isAfterEquals;
        this.part(word);
      }
    }
    if (this.at === from) {
      this.refuseForm("a word is missing");
    }
    if (this.documents.length > 0 && this.text.slice(from, this.at).includes("\n")) {
      this.refuseForm("a here-document that begins inside a word"); // versions of bash differ
    }
    if (word.value === "expand_aliases" || word.value === "posix") {
      this.refuseForm(word.value); // from there on an alias may change how the rest is read
    }
    return word;
  }

  private arrayWords(): void {
    for (;;) {
      this.skipLines();
      if (this.char() === ")") {
        this.at++;
        return;
      }
      this.refuseListing(this.word().shown, "an array");
    }
  }

  /** Reads one character, quoted text or expansion of a word. */
  private part(word: Word): void {
    const char = this.char();
    if (this.isNext("\\\n")) {
      this.at += 2;
    } else if (char === "\\") {
      add(word, this.text.charAt(this.at + 1));
      word.plain = false;
      word.bare = true;
      this.at += 2;
    } else if (char === "'") {
      const end = this.text.indexOf("'", this.at + 1);
      if (end < 0) {
        this.refuseForm("a quote without its end");
      }
      add(word, this.text.slice(this.at + 1, end));
      word.plain = false;
      this.at = end + 1;
    } else if (char === '"') {
      this.at++;
      word.plain = false;
      this.doubleQuoted(word);
    } else if (char === "$") {
      word.bare = true;
      this.dollar(word, false);
    } else if (char === "`" || char < " " || char === "\x7f") {
      this.refuseForm(char === "`" ? "a backquote" : "a control character");
    } else {
      add(word, char);
      word.bare = true;
      this.at++;
    }
  }

  /** Reads up to the closing `"`. */
  private doubleQuoted(word: Word): void {
    for (; this.char() !== '"'; ) {
      const char = this.char();
      if (char === "" || char === "`") {
        this.refuseForm(char === "" ? "a quote without its end" : "a backquote");
      }
      if (char === "$") {
        this.dollar(word, true);
      } else if (char === "\\") {
        const next = this.text.charAt(this.at + 1);
        add(word, next === "\n" ? "" : isIn('$"\\`', next) ? next : char + next);
        this.at += 2;
      } else {
        add(word, char);
        this.at++;
      }
    }
    this.at++;
  }

  private dollar(word: Word, isQuoted: boolean): void {
    this.enter();
    const next = this.text.charAt(this.at + 1);
    if (this.isNext("$((")) {
      this.at += 3;
      this.arithmetic();
      hide(word);
    } else if (next === "(") {
      this.at += 2;
      const documents = this.documents;
      this.documents = [];
      this.commands(")");
      this.documents = documents;
      hide(word);
    } else if (next === "{") {
      this.at += 2;
      this.braces(word, isQuoted);
    } else if (isNameChar(next) || isIn("@*#?-$!", next)) {
      this.at += 2;
      while (isNameChar(next) && !isDigit(next) && isNameChar(this.char())) {
        this.at++;
      }
      hide(word);
    } else if (next === "'" && !isQuoted) {
      const from = this.at + 2;
      for (this.at = from; this.char() !== "'"; this.at += this.char() === "\\" ? 2 : 1) {
        if (this.char() === "") {
          this.refuseForm("a quote without its end");
        }
      }
      word.shown += this.text.slice(from, this.at);
      hide(word);
      this.at++;
    } else if (next === "[" || this.isNext("$\\\n") || (next === '"' && !isQuoted)) {
      this.refuseForm(`$${next}`);
    } else {
      add(word, "$");
      word.plain = false;
      this.at++;
    }
    this.depth--;
  }

  /** Reads the rest of `${...}`. */
  private braces(word: Word, isQuoted: boolean): void {
    if (this.char() === "" || isIn(" \t\n|", this.char())) {
      this.refuseForm("${ with a command");
    }
    hide(word);
    this.at += isIn("!#", this.char()) ? 1 : 0;
    while (isNameChar(this.char())) {
      this.at++;
    }
    while (this.char() !== "}") {
      const char = this.char();
      if (char === "" || char === "`" || (char === "'" && isQuoted)) {
        this.refuseForm("the text of ${"); // whether ' quotes in a string depends on the operator
      }
      if (char === "$") {
        this.dollar(word, isQuoted);
      } else if (isIn("'\"\\", char)) {
        this.part(word);
      } else {
        word.shown += char;
        this.at++;
      }
    }
    this.at++;
    hide(word);
  }

  private char(): string {
    return this.text.charAt(this.at);
  }

  private isNext(text: string): boolean {
    return this.text.startsWith(text, this.at);
  }

  private skipBlanks(): void {
    while (isIn(Blanks, this.char()) || this.isNext("\\\n")) {
      this.at += this.char() === "\\" ? 2 : 1;
    }
  }

  private skipComment(): void {
    while (this.char() !== "" && this.char() !== "\n") {
      this.at++;
    }
  }

  /** Skips blanks, line breaks and comments. */
  private skipLines(): void {
    for (this.skipBlanks(); isIn("\n#", this.char()); this.skipBlanks()) {
      if (this.char() === "#") {
        this.skipComment();
      } else {
        this.lineBreak();
      }
    }
  }

  private enter(): void {
    if (++this.depth > MaxDepth) {
      this.refuseForm("commands nested too deeply");
    }
  }

  private leave<T>(result: T): T {
    this.depth--;
    return result;
  }

  private refuseListing(shown: string, place: string): void {
    const word = ListingWord.exec(shown)?.[0] ?? (shown.endsWith("/env") ? "env" : undefined);
    if (word !== undefined) {
      this.refuse(`${word} in ${place}`);
    }
  }

  private refuseForm(form: string): never {
    this.refuse(`a form that is not read here (${form})`);
  }

  private refuse(what: string): never {
    throw new Refusal(`line ${this.text.slice(0, this.at).split("\n").length} has ${what}`);
  }
}

function newWord(): Word {
  return { shown: "", value: "", plain: true, bare: false, assigns: false };
}

function add(word: Word, text: string): void {
  word.shown += text;
  if (word.value !== null) {
    word.value += text;
  }
}

function hide(word: Word): void {
  word.shown += Expansion;
  word.value = null;
  word.plain = false;
}

/** Why the bash script `text` may list every variable; undefined when the text shows that it does not. */
export function listingProblemOf(text: string): string | undefined {
  const joined = text.replaceAll("\\\n", "").replace(/['"\\]/g, "");
  if (!ListingCommands.some((word) => joined.includes(word))) {
    return undefined;
  }
  if (text.includes(Expansion)) {
    return "it holds a zero byte";
  }
  try {
    new BashReader(text).commands("text");
    return undefined;
  } catch (error) {
    if (error instanceof Refusal) {
      return error.message;
    }
    throw error;
  }
}
