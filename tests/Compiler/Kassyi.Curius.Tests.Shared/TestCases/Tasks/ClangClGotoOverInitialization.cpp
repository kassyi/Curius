// A goto that jumps over an initialization. MSVC reports C4533 (an error under /we4533); clang-cl accepts it with a
// warning (-Wmicrosoft-goto) unless that warning is an error, which Curius makes it.
extern "C" __declspec(dllexport) int CuriusGotoOverInitialization(int x)
{
    if (x) goto done;
    {
    }
    int y = x + 1;
done:
    return y;
}
