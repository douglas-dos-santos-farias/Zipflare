using System.Runtime.InteropServices;
using Zipflare.Domain;

namespace Zipflare.Infrastructure.FileSystem;

/// <summary>.NET has no public API to tell a regular file from a FIFO, socket or device.</summary>
internal static partial class LinuxFileType
{
    private const int CurrentDirectory = -100; // AT_FDCWD
    private const int DoNotFollowLinks = 0x100; // AT_SYMLINK_NOFOLLOW
    private const uint TypeOnly = 0x1; // STATX_TYPE
    private const int TypeMask = 0xF000; // S_IFMT
    private const int RegularFile = 0x8000; // S_IFREG

    // struct statx, unlike struct stat, has the same layout on every architecture: 256 bytes, with stx_mode at 28.
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct Statx
    {
        [FieldOffset(28)]
        public ushort Mode;
    }

    [LibraryImport("libc", EntryPoint = "statx", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int GetStatus(int directory, string path, int flags, uint mask, out Statx status);

    public static bool IsRegular(string path) =>
        GetStatus(CurrentDirectory, path, DoNotFollowLinks, TypeOnly, out var status) == 0
            ? (status.Mode & TypeMask) == RegularFile
            : throw new ZipflareException(
                ErrorCode.Failure,
                $"Cannot read the type of '{path}': {Marshal.GetLastPInvokeErrorMessage()}");
}
