using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Jarvis.Runner.Sandbox;

public static class VerifiedPath
{
    private const uint DeleteAccess = 0x00010000;
    private const uint ReadAttributesAccess = 0x00000080;
    private const int FileDispositionInfoClass = 4;
    private const int AtEmptyPath = 0x1000;
    private const int AtRemovedir = 0x0200;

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
        [MarshalAs(UnmanagedType.U1)] public bool Delete;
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

    [DllImport("libc", SetLastError = true)]
    private static extern int fstat(int fd, byte[] buffer);

    [DllImport("libc", SetLastError = true)]
    private static extern int unlinkat(int dirfd, string pathname, int flags);

    public static SafeFileHandle? OpenFile(string full, FileMode mode, FileAccess access, FileShare share)
    {
        var handle = Verify(full, () => File.OpenHandle(full, mode, access, share));
        if (handle is null) return null;
        if (LinkCount(handle) > 1) return Close(handle);
        return handle;
    }

    public static SafeFileHandle? OpenDirectory(string full)
    {
        if (!OperatingSystem.IsWindows()) return Verify(full, () => File.OpenHandle(full, FileMode.Open,
            FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        var handle = CreateFileW(full, 0x80, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);
        return handle.IsInvalid ? null : VerifyHandle(full, handle);
    }

    public static bool IsHardLinked(string full)
    {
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
            var handle = CreateFileW(full, DeleteAccess | ReadAttributesAccess, 7, IntPtr.Zero, 3, flags, IntPtr.Zero);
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
        if (checkedHandle is null || !OperatingSystem.IsLinux()) return false;
        var unixFlags = (isDir ? AtRemovedir : 0) | AtEmptyPath;
        return unlinkat(checkedHandle.DangerousGetHandle().ToInt32(), "", unixFlags) == 0;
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

    private static uint LinkCount(SafeFileHandle handle)
    {
        if (OperatingSystem.IsWindows())
            return GetFileInformationByHandle(handle, out var info) ? info.Links : 2;
        if (!OperatingSystem.IsLinux()) return 2;
        var stat = new byte[256];
        return fstat(handle.DangerousGetHandle().ToInt32(), stat) == 0
            ? (uint)BitConverter.ToUInt64(stat, 16) : 2;
    }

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
