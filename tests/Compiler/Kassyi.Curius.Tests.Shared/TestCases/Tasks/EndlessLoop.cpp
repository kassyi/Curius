// An endless loop that C++ allows a compiler to delete (a loop without I/O, volatile or
// atomic accesses is assumed to end).
// C# defines it, so the native build must keep it: main ends by itself through alarm(1) with exit code 42 while the
// loop still runs, and returns 0 when the compiler deleted the loop.
#include <csignal>
#include <unistd.h>

static void StillRunning(int) { _exit(42); }

__attribute__((noinline)) static void RunUntilOne(unsigned x) {
    while (x != 1u) { x = (x & 1u) ? x * 3u + 1u : x >> 1; }
}

int main(int argc, char**) {
    signal(SIGALRM, StillRunning);
    alarm(1);
    RunUntilOne(static_cast<unsigned>(argc) - 1u);
    return 0;
}
