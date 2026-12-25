namespace Kassyi.Curius.Runtime.Interop;

/// <summary>
/// The driver calls of <see cref="RelaxedDriverCalls.LaunchCooperativeWithScratch{TDriver}"/>. The members are static and
/// the type argument is a struct, so the calls are direct; a test makes one of them fail, which the driver does not do on
/// request (a release).
/// </summary>
internal interface IScratchLaunchDriver
{
    static abstract CUresult Allocate(out IntPtr scratch, IntPtr bytes, IntPtr stream);

    static abstract CUresult Launch(in CooperativeLaunch launch);

    static abstract CUresult Free(IntPtr scratch, IntPtr stream);
}
