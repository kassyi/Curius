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
    assert.ok(
      port < first || port > first + TestPortSpan - 1,
      `the chosen span ${first}..${first + TestPortSpan - 1} leaves out the listener's port ${port}`,
    );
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

/** A first port whose span leaves the port range is refused, not probed. */
async function checkFirstTestPortRefusesASpanPastTheRange(assert: AssertModule): Promise<void> {
  await assert.rejects(firstTestPort({ pick: () => 65535 - TestPortSpan + 2, attempts: 1 }), /is not the first of/);
}

export const SelfTestPortChecks: Record<string, (assert: AssertModule) => Promise<void>> = {
  checkFirstTestPortSkipsAListenerOnAnyAddress,
  checkFirstTestPortGivesUp,
  checkFirstTestPortRefusesASpanPastTheRange,
};
