// The agent chats by the names people call them, from the chat registry (chat-registry.js show --json).

import { execFileSync } from "node:child_process";
import * as fs from "node:fs";
import type { NamedChat } from "../../plugin-api.ts";

/** The rows of the registry that name a chat; one whose state says that it ended or was handed off is left out. */
export function namedChats(rows: unknown): NamedChat[] {
  if (!Array.isArray(rows)) {
    throw new Error("the registry is not a list");
  }
  const text = (value: unknown): string => (typeof value === "string" ? value : "");
  return rows
    .map((row: Record<string, unknown> | null) => ({
      name: text(row?.call),
      session: text(row?.session),
      state: text(row?.state),
    }))
    .filter(({ name, session, state }) => {
      const named = name !== "" && name !== "-" && name !== "(not set)";
      return named && session !== "" && session !== "-" && !/^(ended|handed off)\b/i.test(state);
    })
    .map(({ name, session }) => ({ name, session }));
}

/** The chats the registry script names; undefined without that script, or when it fails (logged). */
export function registeredChats(script: string, log: (text: string) => void): NamedChat[] | undefined {
  if (!fs.existsSync(script)) {
    return undefined;
  }
  try {
    const output = execFileSync(process.execPath, [script, "show", "--json"], {
      encoding: "utf8",
      timeout: 10000,
      windowsHide: true,
    });
    return namedChats(JSON.parse(output));
  } catch (error) {
    log(`the chat registry could not be read: ${error instanceof Error ? error.message : String(error)}`);
    return undefined;
  }
}
