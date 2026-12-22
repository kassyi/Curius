// The small files in the state directory that keep one setting each for the next scheduler (grant-mode.json,
// priorities.json), beside the state file of the jobs, which an idle scheduler leaves behind and a later one may not
// read.
import * as fs from "node:fs";
import * as path from "node:path";
import { errorMessage, replaceFile } from "./history.ts";

/** What `parse` makes of the file, or `standard` when there is none or it is damaged (logged); parse throws on damage. */
export function readStateFile<T>(
  file: string,
  standard: T,
  parse: (value: unknown) => T,
  log: (text: string) => void,
): T {
  let text: string;
  try {
    text = fs.readFileSync(file, "utf8");
  } catch (error) {
    if ((error as NodeJS.ErrnoException).code !== "ENOENT") {
      log(`could not read ${file}: ${errorMessage(error)}; the default is used`);
    }
    return standard;
  }
  try {
    return parse(JSON.parse(text));
  } catch (error) {
    log(`${file} is damaged (${errorMessage(error)}); the default is used`);
    return standard;
  }
}

/** Writes the file whole or not at all; false when it could not be written (logged). */
export function saveStateFile(file: string, value: unknown, log: (text: string) => void): boolean {
  const temporary = `${file}.${process.pid}.tmp`;
  try {
    // A setting can come before the first save of the jobs has made the state directory
    fs.mkdirSync(path.dirname(file), { recursive: true });
    fs.writeFileSync(temporary, JSON.stringify(value));
    replaceFile(temporary, file);
    return true;
  } catch (error) {
    log(`could not write ${file}: ${errorMessage(error)}`);
    try {
      fs.rmSync(temporary, { force: true });
    } catch (cleanupError) {
      log(`could not remove ${temporary}: ${errorMessage(cleanupError)}`);
    }
    return false;
  }
}
