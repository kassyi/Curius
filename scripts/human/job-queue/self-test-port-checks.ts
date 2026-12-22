// Checks of how the self-test chooses its ports (firstTestPort): a span that holds a port another program listens on,
// on every address, is drawn again, and a span that stays taken fails with the port and why. A listener of the check
// stands for that program; no child processes.

import type * as Assert from "node:assert";
import * as net from "node:net";
import { firstTestPort, randomFirstTestPort, TestPortSpan } from "./self-test-support.ts";

type AssertModule = typeof Assert;

/** Listens on every address (0.0.0.0) at a port the system gives, and returns the server and its port. */
function listenOnAnyAddress(): Promise<{ server: net.Server; port: number }> {
  return new Promise((resolve, reject) => {
    const server = net.createServer((socket) => socket.destroy());
    server.once("error", reject);
    server.listen(0, "0.0.0.0", () => {
      const address = server.address();
      if (address === null || typeof address === "string") {
        server.close();
        reject(new Error(`listener: no port in ${String(address)}`));
        return;
      }
      resolve({ server, port: address.port });
    });
  });
}

function close(server: net.Server): Promise<void> {
  return new Promise((resolve) => server.close(() => resolve()));
}

/**
 * The first span drawn ends at a port a program listens on at 0.0.0.0 (on Windows a scheduler can still listen there
 * on 127.0.0.1, so listening tells nothing), and the run gets a span without it.
 */
async function checkFirstTestPortSkipsAListenerOnAnyAddress(assert: AssertModule): Promise<void> {
  const { server, port } = await listenOnAnyAddress();
  try {
    const taken = port - (TestPortSpan - 1);
    let draws = 0;
    const first = await firstTestPort({
      pick: () => {
        draws++;
        // The span with the listener first, then the usual draws, below the ports the system gives (the listener's
        // port is one of those)
        return draws === 1 ? taken : randomFirstTestPort();
      },
    });
    assert.ok(draws >= 2, `the span ${taken}..${port} with the listener was drawn again (draws: ${draws})`);
    assert.notStrictEqual(first, taken, "the span with the listener is not chosen");
  } finally {
    await close(server);
  }
}

/** A span that stays taken fails after the given attempts, naming the port and that a program accepts on it. */
async function checkFirstTestPortGivesUp(assert: AssertModule): Promise<void> {
  const { server, port } = await listenOnAnyAddress();
  try {
    let draws = 0;
    await assert.rejects(
      firstTestPort({
        pick: () => {
          draws++;
          return port - (TestPortSpan - 1);
        },
        attempts: 3,
      }),
      (error: unknown) =>
        error instanceof Error &&
        error.message.includes("after 3 attempt(s)") &&
        error.message.includes(`${port} (a program accepts connections on it)`),
    );
    assert.strictEqual(draws, 3, "one draw per attempt");
  } finally {
    await close(server);
  }
}

/** A socket that connects nowhere and reports `event`, as the connection to a port would. */
function socketThat(event: "connect" | "timeout" | Error): net.Socket {
  const socket = new net.Socket();
  setImmediate(() => (event instanceof Error ? socket.emit("error", event) : socket.emit(event)));
  return socket;
}

const failure = (code: string): Error => Object.assign(new Error(code), { code });

/** Every port of the span is asked, and one that is taken, wherever it is in the span, refuses the span. */
async function checkFirstTestPortAsksEveryPort(assert: AssertModule): Promise<void> {
  const span = Array.from({ length: TestPortSpan }, (_, i) => 20000 + i);
  const asked: number[] = [];
  const connectTo = (port: number): net.Socket => {
    asked.push(port);
    return socketThat(failure("ECONNREFUSED"));
  };
  assert.strictEqual(await firstTestPort({ pick: () => 20000, attempts: 1, connectTo }), 20000, "all refused: free");
  assert.deepStrictEqual(asked, span, "each port of the span once");
  for (const taken of span) {
    await assert.rejects(
      firstTestPort({
        pick: () => 20000,
        attempts: 1,
        connectTo: (port) => socketThat(port === taken ? "connect" : failure("ECONNREFUSED")),
      }),
      new RegExp(`from 20000: ${taken} \\(a program accepts connections on it\\)$`),
      `port ${taken} is taken`,
    );
  }
}

/** Only a refused connection makes a port free: no answer and any other error count as taken, and say so. */
async function checkFirstTestPortTakesOnlyRefusedAsFree(assert: AssertModule): Promise<void> {
  for (const [event, reason] of [
    ["timeout", /no answer within \d+ ms/],
    [failure("EACCES"), /the connection failed with EACCES/],
    [new Error("no code"), /the connection failed with no code/],
  ] as const) {
    await assert.rejects(
      firstTestPort({ pick: () => 20000, attempts: 1, connectTo: () => socketThat(event) }),
      reason,
      String(reason),
    );
  }
}

/** A first port whose span leaves the port range is refused, not probed. */
async function checkFirstTestPortRefusesASpanPastTheRange(assert: AssertModule): Promise<void> {
  await assert.rejects(firstTestPort({ pick: () => 65535 - TestPortSpan + 2, attempts: 1 }), /is not the first of/);
}

export const SelfTestPortChecks: Record<string, (assert: AssertModule) => Promise<void>> = {
  checkFirstTestPortSkipsAListenerOnAnyAddress,
  checkFirstTestPortGivesUp,
  checkFirstTestPortAsksEveryPort,
  checkFirstTestPortTakesOnlyRefusedAsFree,
  checkFirstTestPortRefusesASpanPastTheRange,
};
