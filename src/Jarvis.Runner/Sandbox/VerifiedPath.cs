using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Jarvis.Runner.Sandbox;

public static class VerifiedPath
{
    private const uint DeleteAccess = 0x00010000;
    private const int FileDispositionInfoClass = 13;

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint Low, High;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint Attributes;
        public FileTime Created, Accessed, Written;
        public uint VolumeSerial;
        public uint SizeHigh, SizeLow;
        public uint Links;
        public uint IndexHigh, IndexLow;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileDispositionInfo
    {
        [MarshalAs(UnmanagedType.Bool)] public bool Delete;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle, StringBuilder path, uint size, uint flags);

    [DllImport("libc", SetLastError = true)]
    private static extern nint readlink(string path, StringBuilder buffer, nuint size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out ByHandleFileInformation info);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int infoClass,
        ref FileDispositionInfo info, uint size);

    public static SafeFileHandle? OpenFile(string full, FileMode mode, FileAccess access, FileShare share) =>
        Verify(full, () => File.OpenHandle(full, mode, access, share));

    public static SafeFileHandle? OpenDirectory(string full)
    {
        if (!OperatingSystem.IsWindows()) return Verify(full, () => File.OpenHandle(full, FileMode.Open,
            FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        var handle = CreateFileW(full, 0x80, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);
        return handle.IsInvalid ? null : VerifyHandle(full, handle);
    }

    public static bool IsHardLinked(string full)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var handle = File.OpenHandle(full, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            return LinkCount(handle) > 1;
        }
        catch (Exception) { return true; }
    }

    public static bool Delete(string full, bool isDir)
    {
        if (OperatingSystem.IsWindows())
        {
            var flags = isDir ? 0x02000000u : 0u;
            var handle = CreateFileW(full, DeleteAccess, 7, IntPtr.Zero, 3, flags, IntPtr.Zero);
            var verified = handle.IsInvalid ? null : VerifyHandle(full, handle);
            if (verified is null) return false;
            using (verified)
            {
                var info = new FileDispositionInfo { Delete = true };
                return SetFileInformationByHandle(verified, FileDispositionInfoClass, ref info,
                    (uint)Marshal.SizeOf<FileDispositionInfo>());
            }
        }
        using var checkedHandle = Verify(full, () => File.OpenHandle(full, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete));
        if (checkedHandle is null) return false;
        checkedHandle.Dispose();
        if (isDir) Directory.Delete(full, false); else File.Delete(full);
        return true;
    }

    private static SafeFileHandle? Verify(string expected, Func<SafeFileHandle> open) =>
        VerifyHandle(expected, open());

    private static SafeFileHandle? VerifyHandle(string expected, SafeFileHandle handle)
    {
        try
        {
            if (OperatingSystem.IsWindows() && LinkCount(handle) > 1) return Close(handle);
            return RealPath(handle) == Normal(expected) ? handle : Close(handle);
        }
        catch (Exception) { return Close(handle); }
    }

    private static uint LinkCount(SafeFileHandle handle) =>
        GetFileInformationByHandle(handle, out var info) ? info.Links : 2;

    private static SafeFileHandle? Close(SafeFileHandle handle)
    {
        handle.Dispose();
        return null;
    }

    private static string Normal(string path)
    {
        var s = path.Replace('/', '\\').TrimEnd('\\');
        if (s.StartsWith(@"\\?\", StringComparison.Ordinal)) s = s[4..];
        return OperatingSystem.IsWindows() ? s.ToUpperInvariant() : s.Replace('\\', '/');
    }

    private static string RealPath(SafeFileHandle handle)
    {
        if (OperatingSystem.IsWindows())
        {
            var sb = new StringBuilder(4096);
            var n = GetFinalPathNameByHandleW(handle, sb, (uint)sb.Capacity, 0);
            return n == 0 ? "" : Normal(sb.ToString());
        }
        var fd = handle.DangerousGetHandle().ToInt32();
        var buf = new StringBuilder(4096);
        var len = readlink($"/proc/self/fd/{fd}", buf, (nuint)buf.Capacity);
        return len <= 0 ? "" : Normal(buf.ToString());
    }
}
