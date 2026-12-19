// An endless loop that C++ allows clang-cl to delete (a loop without I/O, volatile or atomic accesses is assumed to
// end). C# defines it, so the native build must keep it: the watchdog thread ends the process with exit code 42 while
// the loop still runs, and main returns 0 when the compiler deleted the loop.
#include <windows.h>

static DWORD WINAPI EndWhileStillRunning(void*)
{
    Sleep(1000);
    TerminateProcess(GetCurrentProcess(), 42);
    return 0;
}

__declspec(noinline) static void RunUntilOne(unsigned x)
{
    while (x != 1u) { x = (x & 1u) ? x * 3u + 1u : x >> 1; }
}

int main(int argc, char**)
{
    if (CreateThread(nullptr, 0, EndWhileStillRunning, nullptr, 0, nullptr) == nullptr) return 1;
    RunUntilOne(static_cast<unsigned>(argc) - 1u);
    return 0;
}
