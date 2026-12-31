using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AORebirth.ChatbotControl;

/// <summary>
/// Windows: a job object kills the bots when the controller dies for any reason.
/// Linux relies on the service cgroup.
/// </summary>
internal static class ChildProcessJob
{
    private const int ExtendedLimitInformation = 9;
    private const int LimitFlagsOffset = 16;
    private const int KillOnJobClose = 0x2000;

    private static readonly nint Job = Create();

    public static void Add(Process process)
    {
        if (Job != 0 && !AssignProcessToJobObject(Job, process.Handle) && !process.HasExited)
            Console.Error.WriteLine($"Cannot attach bot process {process.Id} to the job object: {new Win32Exception().Message}");
    }

    private static nint Create()
    {
        if (!OperatingSystem.IsWindows())
            return 0;

        nint job = CreateJobObjectW(0, null);
        var information = new byte[nint.Size == 8 ? 144 : 112];
        BitConverter.TryWriteBytes(information.AsSpan(LimitFlagsOffset), KillOnJobClose);
        if (job == 0 || !SetInformationJobObject(job, ExtendedLimitInformation, information, information.Length))
            Console.Error.WriteLine($"Cannot create the bot job object: {new Win32Exception().Message}");
        return job;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateJobObjectW(nint attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(nint job, int informationClass, byte[] information, int length);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(nint job, nint process);
}
