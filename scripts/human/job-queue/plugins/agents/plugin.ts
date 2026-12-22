// Built-in agents plugin: the chat session id of a job (`session`, from the agent's environment variables, which
// `volatileEnv` also names so that the environment hash leaves them out) and the lower
// panel of the live view with the chats that wait for the person (`panel`). The PreToolUse hook rules are in
// hook-io.js and hook-checks.js.
//
// `chats` names the chats of the registry (chat-registry.js), so that a person can give one a priority by its name.
//
// Options: `sessionEnv` (variables to read, in order; default CLAUDE_CODE_SESSION_ID, ANTIGRAVITY_CONVERSATION_ID) and
// `chatStatus` and `chatRegistry` (chat-status.js and chat-registry.js relative to the config folder; defaults
// scripts/human/chat-status.js and scripts/agent/chat-registry.js).

import * as path from "node:path";
import {
  PluginApiVersion,
  type ClientContext,
  type NamedChat,
  type QueuePlugin,
  type ViewPanel,
} from "../../plugin-api.ts";
import { panelFor } from "./panel.ts";
import { registeredChats } from "./registry.ts";

export const DefaultSessionEnv: readonly string[] = ["CLAUDE_CODE_SESSION_ID", "ANTIGRAVITY_CONVERSATION_ID"];
export const DefaultChatStatus = "scripts/human/chat-status.js";
export const DefaultChatRegistry = "scripts/agent/chat-registry.js";

function strings(value: unknown, fallback: readonly string[]): readonly string[] {
  return Array.isArray(value) && value.every((item) => typeof item === "string") ? (value as string[]) : fallback;
}

const plugin = {
  name: "agents",
  apiVersion: PluginApiVersion,

  session(context: ClientContext): string | undefined {
    for (const name of strings(context.options.sessionEnv, DefaultSessionEnv)) {
      const value = context.env[name];
      if (value !== undefined && value !== "") {
        return value;
      }
    }
    return undefined;
  },

  /** The session variables differ for every chat: the environment hash leaves them out. */
  volatileEnv(context: ClientContext): readonly string[] {
    return strings(context.options.sessionEnv, DefaultSessionEnv);
  },

  chats(context: ClientContext): NamedChat[] | undefined {
    const file = context.options.chatRegistry;
    const script = typeof file === "string" && file !== "" ? file : DefaultChatRegistry;
    return registeredChats(path.resolve(context.configRoot, script), context.log);
  },

  panel(context: ClientContext): ViewPanel | undefined {
    const file = context.options.chatStatus;
    return panelFor(context.configRoot, typeof file === "string" && file !== "" ? file : DefaultChatStatus);
  },
} satisfies QueuePlugin;

export default plugin;
